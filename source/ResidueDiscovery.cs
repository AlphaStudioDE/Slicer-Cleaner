using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
namespace SlicerCleaner
{
    public sealed class ResidueHint { public string ProductId, Path, Evidence; }
    public sealed class EvidenceFile { public string Path; public FileStamp Stamp; public bool Executable; }
    public sealed class ResidueMatch
    {
        public string Path, Namespace, Evidence;
        public bool SingleFile;
        public readonly List<EvidenceFile> Proof = new List<EvidenceFile>();
    }
    public sealed class ResidueDiscoveryResult
    {
        public readonly List<ResidueMatch> Matches = new List<ResidueMatch>();
        public readonly List<string> Notes = new List<string>();
        public int Candidates;
    }
    public static class ResidueDiscovery
    {
        internal static readonly string[] CacheChildren = { "Cache", ".cache", "Caches", "Code Cache", "GPUCache", "ShaderCache", "CacheStorage", "Local Storage", "Session Storage", "IndexedDB", "databases", "blob_storage", "Sessions", "Session", "Recovery", "Autosave", "Backups", "Backup", "Logs", "Log", "Temp", "Tmp", "Crashpad", "CrashDumps", "QtWebEngine", "WebView2", "EBWebView", "WebCache" };
        private static readonly HashSet<string> GenericNames = new HashSet<string>(new[] { "app", "application", "data", "cache", "temp", "tmp", "config", "settings", "studio", "composer", "maker", "central", "desktop", "client", "slicer", "cura", "electron", "autodesk", "creality", "materialise", "makerbot", "flashforge", "anycubic", "qidi" }, StringComparer.OrdinalIgnoreCase);
        internal static string Token(string value) { return Regex.Replace(value ?? "", @"[^\p{L}\p{N}]", "").ToLowerInvariant(); }
        internal static bool GenericName(string value) { return GenericNames.Contains(value) || GenericNames.Contains(Token(value)); }
        internal static bool IdentityValue(Product p, string value)
        { string token = Token(value); return token.Length >= 4 && !GenericName(value) && p.Aliases.Concat(p.Automatic == null ? new string[0] : p.Automatic.IdentityKeys).Any(k => Token(k) == token); }
        private static bool Exists(IStorage storage, string path, bool directory)
        { try { return storage.Exists(path, directory); } catch (FileNotFoundException) { return false; } catch (DirectoryNotFoundException) { return false; } }
        internal static bool Qualified(Product p, string path)
        {
            int versions=0;while(Version(Path.GetFileName(path))){if(++versions>80)return false;path=Path.GetDirectoryName(path);}
            string leaf = Path.GetFileName(path); string key = Token(Regex.Replace(leaf, @"[-_ .]?v?\d+(?:[._-]\d+)*(?:[-_ .](?:alpha|beta|rc|backup|bak|old)\d*)?$", "", RegexOptions.IgnoreCase));
            if (p.Automatic.VendorContainers.Any(v => Token(Path.GetFileName(Path.GetDirectoryName(path))) == Token(v))) return true;
            return !GenericName(key) && p.FolderAliases.Concat(p.Aliases).Concat(p.Automatic.IdentityKeys).Any(a => Token(a).Length >= 5 && !GenericName(a) && (key == Token(a) || Token(leaf.TrimStart('.')) == Token(a)));
        }
        internal static bool Variant(string actual, string expected)
        {
            if (String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
            return Regex.IsMatch(actual, "^" + Regex.Escape(expected) + @"(?:(?:[-_ .]?v?\d+(?:[._-]\d+)*(?:[-_ .](?:alpha|beta|rc|nightly)\d*)?)|(?:[-_ .]?(?:backup|bak|old)(?:[-_ .]?\d+)*))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        private static bool Version(string name)
        { return Regex.IsMatch(name, @"^v?\d{1,4}(?:[._-]\d{1,8})*(?:[-_ .](?:alpha|beta|rc|nightly)\d*)?$", RegexOptions.IgnoreCase); }
        private static IEnumerable<string> Entries(IStorage storage, string parent)
        {
            if (!Exists(storage, parent, true)) return new string[0]; storage.AssertNoLinks(parent);
            string[] entries = storage.Entries(parent).Take(5001).ToArray();
            if (entries.Length > 5000) throw new IOException("Automatic directory-entry limit reached.");
            return entries;
        }
        private static bool PlainDirectory(IStorage storage, string path)
        {
            if (!Exists(storage, path, true)) return false;
            return (storage.Attributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        private static string Text(IStorage storage, string path, CancellationToken token, out FileStamp proof)
        {
            FileStamp stamp = storage.Snapshot(path, false);
            proof=null; if (stamp.Links != 1 || stamp.Length > 262144) return null;
            byte[] bytes = storage.ReadSlice(path, 0, 262144);
            string reason;proof=storage.SnapshotContent(path,token,out reason,false,true);
            using(System.Security.Cryptography.SHA256 hash=System.Security.Cryptography.SHA256.Create()) {
                string digest=Convert.ToBase64String(hash.ComputeHash(bytes));
                if(reason!=null||bytes.Length!=stamp.Length||!stamp.SameFile(proof)||!String.Equals(proof.Hash,digest,StringComparison.Ordinal))throw new IOException("Ownership marker changed while reading.");
            }
            if (bytes.Length >= 2 && bytes[0] == 255 && bytes[1] == 254) return new UnicodeEncoding(false, true, true).GetString(bytes, 2, bytes.Length-2);
            if (bytes.Length >= 2 && bytes[0] == 254 && bytes[1] == 255) return new UnicodeEncoding(true, true, true).GetString(bytes, 2, bytes.Length-2);
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        private static bool DeclaresIdentity(Product p, string text)
        {
            if (text == null) return false;
            foreach (Match match in Regex.Matches(text, @"(?im)(?:^\s*(?:applicationName|app_name|appId|productName|softwareName)\s*=\s*([^\r\n]+)$)|(?:""(?:applicationName|app_name|appId|productName|softwareName)""\s*:\s*""([^""\r\n]+)"")"))
                if (IdentityValue(p, match.Groups[1].Success ? match.Groups[1].Value.Trim().Trim('"') : match.Groups[2].Value)) return true;
            return Regex.Matches(text, @"(?m)^\s*\[([^\]\r\n]+)\]\s*$").Cast<Match>().Any(m => IdentityValue(p, m.Groups[1].Value));
        }
        private static EvidenceFile Marker(Product p, string path, ExecutionScope scope, CancellationToken token)
        {
            string[] productMarkers = p.Automatic.MarkerFiles;
            foreach (string name in productMarkers.Concat(new[] { "settings.json", "config.json", "preferences.json", "settings.ini", "config.ini", "SoftwareConfig.cfgx", "package.json" }).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested(); string file = Path.Combine(path, name);
                if (!Exists(scope.Storage, file, false)) continue;
                FileStamp stamp; string text;
                try{scope.AssertPath(file);text=Text(scope.Storage,file,token,out stamp);}catch(IOException){continue;}catch(DecoderFallbackException){continue;}
                if (text == null) continue;
                bool specific = productMarkers.Contains(name, StringComparer.OrdinalIgnoreCase) && !GenericName(Path.GetFileNameWithoutExtension(name));
                if (!specific && !DeclaresIdentity(p, text)) continue;
                if (stamp.Links == 1) return new EvidenceFile { Path = file, Stamp = stamp };
            }
            return null;
        }
        private static EvidenceFile InstalledWitness(InventorySnapshot inventory, Product p, ExecutionScope scope, List<string> notes)
        {
            foreach (Installation i in inventory.Installations.Where(i => i.Product == p && !i.DataOnly && i.InstallPath != null))
            {
                try {
                    foreach (string main in ProductIdentity.FindMainFiles(p, i.InstallPath, scope))
                        if (ProductIdentity.Matches(p, scope.Storage.ReadExecutableIdentity(main))) return new EvidenceFile { Path = main, Stamp = scope.Storage.Snapshot(main, false), Executable = true };
                    EvidenceFile published=KnownUnregisteredApplications.Witness(p,i.InstallPath,scope,CancellationToken.None);if(published!=null)return published;
                } catch (Exception ex) { notes.Add("Automatic identity unavailable: " + p.Name + " | " + ex.Message); }
            }
            return null;
        }
        internal static bool SharedNamespace(Product p, Product other, string path)
        {
            if(p.Automatic==null||other.Automatic==null||!p.Data.Any(d=>(d.Conflicts??new string[0]).Contains(other.Id,StringComparer.OrdinalIgnoreCase)&&other.Data.Any(o=>o.Base==d.Base&&String.Equals(o.Relative,d.Relative,StringComparison.OrdinalIgnoreCase)&&(o.Conflicts??new string[0]).Contains(p.Id,StringComparer.OrdinalIgnoreCase))))return false;
            string normalized=PathRules.Normalize(path);
            return p.Automatic.Namespaces.Intersect(other.Automatic.Namespaces,StringComparer.OrdinalIgnoreCase).Any(relative=>normalized.EndsWith("\\"+relative,StringComparison.OrdinalIgnoreCase));
        }
        internal static bool SharedOrphanNamespace(InventorySnapshot inventory, Product p, Product other, string path)
        {
            if(!SharedNamespace(p,other,path)||inventory.Raw.Any(r=>r.Product==other)||inventory.Installations.Any(i=>i.Product==other&&!i.DataOnly))return false;
            foreach(string platform in p.Automatic.Bases.Intersect(other.Automatic.Bases,StringComparer.OrdinalIgnoreCase)){
                string basis;if(!inventory.Bases.TryGetValue(platform,out basis))continue;
                foreach(string relative in p.Automatic.Namespaces.Intersect(other.Automatic.Namespaces,StringComparer.OrdinalIgnoreCase))
                    if(PathRules.Same(Path.Combine(basis,relative),path))return true;
            }
            return false;
        }
        private static bool Conflicts(InventorySnapshot inventory, Product p, string path)
        {
            foreach (Product other in inventory.Installations.Select(i => i.Product).Distinct().Where(o => o != p))
            {
                if(SharedOrphanNamespace(inventory,p,other,path))continue;
                foreach (DataLocation d in other.Data) { string basePath; if (inventory.Bases.TryGetValue(d.Base, out basePath) && PathRules.Same(Path.Combine(basePath, d.Relative), path)) return true; }
                if (other.Automatic != null)
                    foreach (string relative in other.Automatic.Namespaces)
                        foreach (string platform in other.Automatic.Bases) { string basePath; if (inventory.Bases.TryGetValue(platform, out basePath) && PathRules.Same(Path.Combine(basePath, relative), path)) return true; }
            }
            return p.Id == "orca" && inventory.Installations.Any(i => i.Product.Id == "anycubic-next");
        }
        private static void Add(ResidueDiscoveryResult result, ResidueMatch match)
        {
            if (result.Matches.Any(m => !m.SingleFile && PathRules.Within(match.Path, m.Path) || PathRules.Same(m.Path, match.Path))) return;
            result.Matches.RemoveAll(m => !match.SingleFile && PathRules.Within(m.Path, match.Path));
            result.Matches.Add(match);
        }
        public static ResidueDiscoveryResult Locate(InventorySnapshot inventory, Product p, ExecutionScope scope, CancellationToken token)
        {
            ResidueDiscoveryResult result = new ResidueDiscoveryResult();
            if (!p.CanClean || p.Automatic == null) return result;
            Dictionary<string,string[]> listing=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            Func<string,IEnumerable<string>> entries=delegate(string parent){string[] values;if(!listing.TryGetValue(parent,out values)){values=Entries(scope.Storage,parent).ToArray();listing.Add(parent,values);}return values;};
            HashSet<string> candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> candidate = delegate(string path) { path = PathRules.Normalize(path); if (candidates.Count >= 2500) throw new IOException("Automatic candidate limit reached."); candidates.Add(path); };
            EvidenceFile installed = InstalledWitness(inventory, p, scope, result.Notes);
            bool packageKnown=inventory.Installations.Any(i=>i.Product==p&&i.Package!=null&&ManagedIdentity.Product(i.Package)==p&&i.Package.ProductId==p.Id);
            List<PackageStorageName> packages = installed == null ? new List<PackageStorageName>() : PackageIdentity.StorageNames(p, Path.GetDirectoryName(installed.Path), scope, result.Notes, token).ToList();
            List<string> extraNames=packages.Select(k=>k.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string platform in p.Automatic.Bases)
            {
                token.ThrowIfCancellationRequested(); string basePath; if (!inventory.Bases.TryGetValue(platform, out basePath)) continue;
                foreach (string relative in p.Automatic.Namespaces.Concat(extraNames).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string path = Path.Combine(basePath, relative); candidate(path);
                    string parent = Path.GetDirectoryName(path), expected = Path.GetFileName(path);
                    try { foreach (string entry in entries(parent)) if (Variant(Path.GetFileName(entry), expected) && PlainDirectory(scope.Storage, entry)) candidate(entry); }
                    catch (Exception ex) { result.Notes.Add("Automatic variant probe skipped: " + parent + " | " + ex.Message); }
                }
            }
            string profile;
            if (inventory.Bases.TryGetValue("Profile", out profile)) foreach (string relative in p.Automatic.ProfileNamespaces) candidate(Path.Combine(profile, relative));
            foreach (ResidueHint hint in inventory.ResidueHints.Where(h => h.ProductId == p.Id)) {
                string path = PathRules.Normalize(hint.Path);
                if (!inventory.Bases.Values.Any(b=>PathRules.Same(path,b)) && !GenericName(Path.GetFileName(path)) && !new[]{"Programs","Apps","Packages","Microsoft","Google","Mozilla"}.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase) && inventory.Bases.Where(b=>b.Key!="Profile").Any(b => PathRules.Within(path, b.Value))) candidate(path);
                else result.Notes.Add("Automatic path hint outside allowed data bases: preserved " + path);
            }
            foreach (string path in candidates.ToArray())
            {
                token.ThrowIfCancellationRequested();
                try {
                    if (!PlainDirectory(scope.Storage, path)) continue; scope.AssertTarget(path);
                    if (p.Automatic.VersionChildren) foreach (string child in entries(path)) if (Version(Path.GetFileName(child)) && PlainDirectory(scope.Storage, child)) candidate(child);
                } catch (Exception ex) { result.Notes.Add("Automatic namespace skipped: " + path + " | " + ex.Message); }
            }
            foreach (string path in candidates)
            {
                token.ThrowIfCancellationRequested();
                try {
                    if (!PlainDirectory(scope.Storage, path)) continue; scope.AssertTarget(path); result.Candidates++;
                    if(inventory.Installations.Where(i=>!i.DataOnly&&i.InstallPath!=null).Any(i=>PathRules.Same(path,i.InstallPath)||PathRules.Within(i.InstallPath,path)))continue;
                    if(inventory.Installations.Where(i=>i.Package!=null).Any(i=>i.Package.PayloadPaths.Any(r=>PathRules.Within(path,r)||PathRules.Within(r,path))))continue;
                    if (Conflicts(inventory, p, path)) { result.Notes.Add("Automatic shared namespace preserved: " + path); continue; }

                    if (p.Automatic.VendorContainers.Any(v => Token(Path.GetFileName(path)) == Token(v))) continue;
                    if(Catalog.All.Where(x=>x==p||SharedOrphanNamespace(inventory,p,x,path)).Any(x=>((x.UnregisteredExecutableHashes??new string[0]).Length>0||(x.RegistrationExecutableHashes??new string[0]).Length>0)&&x.Executables.Any(exe=>Exists(scope.Storage,Path.Combine(path,exe),false)))){result.Notes.Add("Unregistered application version is unverified; its complete folder is preserved: "+path);continue;}
                    EvidenceFile marker = Marker(p, path, scope, token);
                    if (marker != null) {
                        ResidueMatch match = new ResidueMatch { Path = path, Namespace = path, Evidence = "Automatic: product-specific configuration marker " + Path.GetFileName(marker.Path) }; match.Proof.Add(marker); if(installed!=null)match.Proof.Add(installed); Add(result, match); continue;
                    }
                    bool qualified = Qualified(p, path) || extraNames.Any(n => Variant(Path.GetFileName(path), n));
                    string[] cache = CacheChildren.Select(c => Path.Combine(path,c)).Where(c => PlainDirectory(scope.Storage,c)).ToArray();
                    if ((installed != null || packageKnown) && qualified) {
                        ResidueMatch match = new ResidueMatch { Path = path, Namespace = path, Evidence = "Automatic: verified installed product + dedicated product storage namespace" }; match.Proof.Add(installed);
                        if(installed==null)match.Proof.Clear();
                        foreach(PackageStorageName package in packages.Where(k=>Variant(Path.GetFileName(path),k.Name)))match.Proof.Add(package.Proof);
                        Add(result,match);
                    } else if (!inventory.Installations.Any(i=>i.Product==p&&!i.DataOnly) && qualified && (cache.Length>0 || new[]{"settings.json","preferences.json","config.json","settings.ini","config.ini","preferences.ini"}.Any(f=>Exists(scope.Storage,Path.Combine(path,f),false)) || inventory.Bases.Where(b=>b.Key=="Programs64"||b.Key=="Programs32"||b.Key=="UserPrograms").Any(b=>!PathRules.Same(path,b.Value)&&PathRules.Within(path,b.Value))&&entries(path).Any(f=>new[]{".dll",".exe",".log",".ini",".json"}.Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase)))) {

                        Add(result,new ResidueMatch { Path=path, Namespace=path, Evidence="Automatic: orphan product namespace + cache/storage layout; no registered installation" });
                    } else if (cache.Length > 0) result.Notes.Add("Automatic candidate lacks product ownership evidence: preserved " + path);
                } catch (OperationCanceledException) { throw; }
                catch (Exception ex) { result.Notes.Add("Automatic residue skipped: " + path + " | " + ex.Message); }
            }
            if (installed != null) foreach (Installation installation in inventory.Installations.Where(i => i.Product==p && !i.DataOnly && i.InstallPath!=null)) {
                try {
                    if (!ProductIdentity.FindMainFiles(p,installation.InstallPath,scope).Any()) continue;
                    foreach(string name in CacheChildren.Concat(new[]{"data_dir"})) { string child=Path.Combine(installation.InstallPath,name); if(!PlainDirectory(scope.Storage,child))continue; scope.AssertTarget(child); ResidueMatch match=new ResidueMatch{Path=child,Namespace=installation.InstallPath,Evidence="Automatic: internal cache/data of verified installation"};match.Proof.Add(installed);Add(result,match); }
                    if(p.Automatic.InstallIniFiles) foreach(string file in entries(installation.InstallPath)) if(Path.GetExtension(file).Equals(".ini",StringComparison.OrdinalIgnoreCase)&&Exists(scope.Storage,file,false)){scope.AssertTarget(file);ResidueMatch match=new ResidueMatch{Path=file,Namespace=installation.InstallPath,SingleFile=true,Evidence="Automatic: documented portable INI configuration"};match.Proof.Add(installed);Add(result,match);}
                } catch(Exception ex){result.Notes.Add("Internal residue probe skipped: "+ex.Message);}
            }
            return result;
        }
        public static void ValidateProof(RootTarget root, ExecutionScope scope, CancellationToken token)
        {
            foreach(EvidenceFile evidence in root.AutomaticProof) {
                scope.AssertPath(evidence.Path); FileStamp current;
                if(evidence.Executable){current=scope.Storage.Snapshot(evidence.Path,false);if(!ProductIdentity.Matches(root.Product,scope.Storage.ReadExecutableIdentity(evidence.Path)))throw new IOException("Automatic product identity changed.");}
                else {string reason;current=scope.Storage.SnapshotContent(evidence.Path,token,out reason,false,true);if(reason!=null||current.Hash!=evidence.Stamp.Hash)throw new IOException("Automatic ownership marker changed.");}
                if(!evidence.Stamp.SameFile(current))throw new IOException("Automatic ownership evidence changed; review again.");
            }
        }
    }
    public static class RegistryResidueHints
    {
        public static void Read(InventorySnapshot inventory, CancellationToken token)
        {
            RuntimeIsolation.RequireProductionAccess();
            string[] values={"DataPath","DataDir","DataDirectory","ConfigPath","ConfigDir","CachePath","CacheDir","TempPath","TempDir","LogPath","SettingsPath","ProfileDirectory"};
            foreach(Product p in Catalog.All.Where(p=>p.CanClean)) foreach(string key in p.Automatic.RegistryKeys)
            foreach(RegistryHive hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})foreach(RegistryView view in new[]{RegistryView.Registry64,RegistryView.Registry32}) {
                token.ThrowIfCancellationRequested();
                if(view==RegistryView.Registry64&&!Environment.Is64BitOperatingSystem)continue;
                try{using(RegistryKey basis=RegistryKey.OpenBaseKey(hive,view))using(RegistryKey entry=basis.OpenSubKey(key,false)) {if(entry==null)continue;foreach(string name in values){object value=entry.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);if(!(value is string))continue;try{string path=PathRules.Normalize(Environment.ExpandEnvironmentVariables((string)value).Trim().Trim('"'));inventory.ResidueHints.Add(new ResidueHint{ProductId=p.Id,Path=path,Evidence=hive+"/"+key+"/"+name});}catch(IOException){}}}}
                catch(Exception ex){inventory.Notes.Add("Scoped path hint unavailable: "+p.Name+" | "+ex.Message);}
            }
        }
    }
}
