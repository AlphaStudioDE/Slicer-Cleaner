using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
namespace SlicerCleaner
{
    public sealed class Registration
    {
        public RegistryHive Hive;
        public RegistryView View;
        public string SubKey, DisplayName, InstallPath, OriginalLocation, OriginalUninstall, Publisher, DisplayIcon;
        public string DisplayVersion, BundleProviderKey, BundleCachePath, DremelComponents;
        public ManagedPackage BootstrapPackage;
        public int WindowsInstaller,ChildKeys;
        public Product Product;
        public IRegistrationStore Store;
        public string Location { get { return Hive + " / " + View + " / " + SubKey; } }
        public bool ManagedPackage { get { return WindowsInstaller != 0 || Regex.IsMatch(OriginalUninstall ?? "", @"(?:^|[\\\s\""'])msiexec(?:\.exe)?(?:[\s\""']|$)", RegexOptions.IgnoreCase); } }
        public RegistrationState State() { return new RegistrationState { DisplayName = DisplayName, InstallLocation = OriginalLocation, UninstallString = OriginalUninstall, Publisher = Publisher, DisplayIcon = DisplayIcon, WindowsInstaller = WindowsInstaller, Children=ChildKeys, DremelComponents=DremelComponents, DisplayVersion=DisplayVersion, BundleProviderKey=BundleProviderKey, BundleCachePath=BundleCachePath }; }
        public bool RemoveIfUnchanged(ExecutionScope scope)
        {
            string prefix = Discovery.UninstallKey + "\\";
            if (Product == null || !Product.CanClean || !Product.Matches(DisplayName) || ManagedPackage ||
                (Hive != RegistryHive.CurrentUser && Hive != RegistryHive.LocalMachine) || String.IsNullOrEmpty(SubKey) || !SubKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || SubKey.Length == prefix.Length || SubKey.Substring(prefix.Length).Contains('\\')) throw new IOException("Unapproved registration identity/package.");
            if (scope == null || Store == null) throw new IOException("An explicit registry provider is required.");
            scope.AssertTarget(InstallPath); scope.AssertStore(Store);
            if(BootstrapPackage!=null){
                ManagedIdentity.Validate(BootstrapPackage,Product,scope);
                if(!BootstrapRegistrations.Matches(this,BootstrapPackage)||scope.Packages.Lookup(BootstrapPackage,CancellationToken.None)!=null)throw new IOException("Bootstrap registration is retained until its exact Windows MSI package is absent.");
            }
            return Store.RemoveIfUnchanged(this);
        }
    }
    public sealed class Installation
    {
        public Product Product;
        public Registration Registration;
        public string InstallPath;
        public bool DataOnly;
        public bool UserConfirmedData;
        public string CustomDataPath;
        public ManagedPackage Package;
        public string OrphanFamilyPath;
        public string Description;
        public readonly List<Registration> RelatedRegistrations=new List<Registration>();
        public bool CanClean { get { return Product.CanClean; } }
    }
    public sealed class InventorySnapshot
    {
        public readonly List<Installation> Installations = new List<Installation>();
        public readonly List<Registration> Raw = new List<Registration>();
        public readonly List<string> Notes = new List<string>();
        public readonly Dictionary<string, string> Bases = new Dictionary<string, string>();
        public readonly List<ResidueHint> ResidueHints = new List<ResidueHint>();
        public bool Virtual;
        public bool RegistrationsComplete=true;
    }
    public static class Discovery
    {
        public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        public static bool UnknownCandidate(string display)
        {
            if (String.IsNullOrWhiteSpace(display) || display.Any(c => Char.IsControl(c)) || Regex.IsMatch(display.Trim(), @"^(?:3D\s+)?Slicer(?:\s+\d[^\r\n]*)?$", RegexOptions.IgnoreCase)) return false;
            return Regex.IsMatch(display, @"slicer", RegexOptions.IgnoreCase) && !Regex.IsMatch(display, @"(?:plugin|driver|SDK|runtime|library|extension|helper|updater|companion|cleaner|clean[\s_-]*up|uninstall(?:er)?)", RegexOptions.IgnoreCase);
        }
        public static Product Unknown(string name, string publisher = null)
        {
            string identity = Regex.Replace(name ?? "", @"\s+v?\d+(?:\.\d+)*(?:[-+._][a-z0-9.-]+)?$", "", RegexOptions.IgnoreCase).Trim();
            string[] aliases = new[] { identity, identity.Replace(" ", ""), identity.Replace(" ", "_") }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            string id;
            using (System.Security.Cryptography.SHA256 hash = System.Security.Cryptography.SHA256.Create()) id = "local-" + BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity.ToLowerInvariant() + "|" + (publisher ?? "").ToLowerInvariant()))).Replace("-", "").Substring(0, 16);
            bool evidence = !String.IsNullOrWhiteSpace(publisher);
            return new Product { Id = id, Name = identity, Category = "Locally detected", Coverage = evidence ? "Runtime identity verification required" : "Missing publisher identity", Family = evidence ? "Win32" : "", RequireMetadataProof = evidence, FolderAliases = aliases, Aliases = aliases, Executables = new string[0], Data = new DataLocation[0], Publishers = evidence ? new[] { publisher } : new string[0], Source = "", Notes = "Local registration metadata, not a catalog-certified layout. Exact PE product/company evidence and a dedicated folder are required. No data path is guessed; dedicated residues require explicit confirmation." };
        }

        public static InventorySnapshot ReadInventory(CancellationToken token)
        {
            RuntimeIsolation.RequireProductionAccess();
            InventorySnapshot result = new InventorySnapshot();
            result.Bases.Add("Roaming", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            result.Bases.Add("Local", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            result.Bases.Add("Temp", Path.GetTempPath());
            result.Bases.Add("Profile", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            result.Bases.Add("LocalLow", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"));
            result.Bases.Add("ProgramData", Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            result.Bases.Add("Programs64",Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            result.Bases.Add("Programs32",Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            result.Bases.Add("UserPrograms",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs"));
            ReadRegistrations(result,token);
            MatchRegistrations(result);
            ManagedIdentity.Attach(result,new WindowsPackageRuntime(),token);
            RegistryResidueHints.Read(result,token);
            KnownUnregisteredApplications.Add(result,p=>new WindowsExecutionScope(p),token);
            DiscoverResidues(result,p=>new WindowsExecutionScope(p),token);
            ManagedIdentity.FindOrphans(result,new WindowsExecutionScope(Catalog.Get("orca")),token);
            result.Notes.Add("Automatic discovery probes current-user platform data/cache/temp bases, product/version namespaces, verified installation metadata and scoped path hints. It does not search entire drives, other user profiles or cloud accounts. No manual folder selection is needed for supported layouts.");
            return result;
        }
        internal static InventorySnapshot ReadRegistrationInventory(CancellationToken token){RuntimeIsolation.RequireProductionAccess();InventorySnapshot result=new InventorySnapshot();ReadRegistrations(result,token);MatchRegistrations(result);return result;}
        private static void ReadRegistrations(InventorySnapshot result,CancellationToken token){RuntimeIsolation.RequireProductionAccess();
            foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                if (view == RegistryView.Registry64 && !Environment.Is64BitOperatingSystem) continue;
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey uninstall = baseKey.OpenSubKey(UninstallKey, false))
                    {
                        if (uninstall == null) continue;
                        foreach (string key in uninstall.GetSubKeyNames())
                        {
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                using (RegistryKey entry = uninstall.OpenSubKey(key, false))
                                {
                                    if (entry == null) continue;
                                    RegistrationState s = ReadState(entry);
                                    result.Raw.Add(new Registration { Hive = hive, View = view, SubKey = UninstallKey + "\\" + key, DisplayName = s.DisplayName, OriginalLocation = s.InstallLocation, InstallPath = NormalizeOptional(s.InstallLocation), OriginalUninstall = s.UninstallString, Publisher = s.Publisher, DisplayIcon = s.DisplayIcon, WindowsInstaller = s.WindowsInstaller, ChildKeys=s.Children, DremelComponents=s.DremelComponents, DisplayVersion=s.DisplayVersion, BundleProviderKey=s.BundleProviderKey, BundleCachePath=s.BundleCachePath, Store = new WindowsRegistrationStore() });
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { result.RegistrationsComplete=false;result.Notes.Add("Registry entry unreadable: " + key + " | " + ex.Message); }
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { result.RegistrationsComplete=false;result.Notes.Add("Registry view unavailable: " + hive + " / " + view + " | " + ex.Message); }
            }
        }
        public static void DiscoverResidues(InventorySnapshot result, Func<Product,ExecutionScope> scopeFor, CancellationToken token)
        {
            foreach (Product product in Catalog.All.Where(p => p.CanClean))
            {
                token.ThrowIfCancellationRequested();
                if (result.Installations.Any(i => i.Product == product)) continue;
                ExecutionScope scope = scopeFor(product);
                bool found=false;
                foreach (DataLocation d in product.Data)
                {
                    string path = Path.Combine(result.Bases[d.Base], d.Relative);
                    if(result.Installations.Any(i=>i.Product!=product&&!ResidueDiscovery.SharedOrphanNamespace(result,product,i.Product,path)&&((d.Conflicts??new string[0]).Contains(i.Product.Id,StringComparer.OrdinalIgnoreCase)||!i.DataOnly&&i.Product.Data.Any(other=>other.Base==d.Base&&String.Equals(other.Relative,d.Relative,StringComparison.OrdinalIgnoreCase)))))continue;
                    try
                    {
                        scope.AssertTarget(path);
                        if (scope.Storage.Exists(path, true)) { found=true; break; }
                    }
                    catch (Exception ex) { result.Notes.Add("Data location skipped: " + path + " | " + ex.Message); }
                }
                if(!found){ResidueDiscoveryResult automatic=ResidueDiscovery.Locate(result,product,scope,token);found=automatic.Matches.Count>0;result.Notes.AddRange(automatic.Notes);}
                if(found)result.Installations.Add(new Installation { Product=product,DataOnly=true,Description="Automatically discovered data/cache/residues; no Win32 registration. Review includes recognized product locations." });
            }
        }
        internal static RegistrationState ReadState(RegistryKey entry)
        {
            RuntimeIsolation.RequireProductionAccess();
            RegistrationState state=new RegistrationState { DisplayName = Convert.ToString(entry.GetValue("DisplayName")), InstallLocation = Convert.ToString(entry.GetValue("InstallLocation")), UninstallString = Convert.ToString(entry.GetValue("UninstallString")), Publisher = Convert.ToString(entry.GetValue("Publisher")), DisplayIcon = Convert.ToString(entry.GetValue("DisplayIcon")), WindowsInstaller = Convert.ToInt32(entry.GetValue("WindowsInstaller", 0)), Children = entry.SubKeyCount, DisplayVersion=Convert.ToString(entry.GetValue("DisplayVersion")), BundleProviderKey=Convert.ToString(entry.GetValue("BundleProviderKey")), BundleCachePath=Convert.ToString(entry.GetValue("BundleCachePath")) };
            state.DremelComponents=WindowsDremelComponents.Read(entry,state.DisplayName,state.Children);return state;
        }
        private static string NormalizeOptional(string path) { try { return String.IsNullOrWhiteSpace(path) ? null : PathRules.Normalize(path.Trim().Trim('"')); } catch { return null; } }
        public static void MatchRegistrations(InventorySnapshot inventory)
        {
            foreach (Registration r in inventory.Raw)
            {
                Product p = Catalog.Match(r.DisplayName);
                if (p == null && UnknownCandidate(r.DisplayName)) p = Unknown(r.DisplayName, r.Publisher);
                if (p != null && p.Id.StartsWith("local-", StringComparison.Ordinal)) p = inventory.Installations.Select(i => i.Product).FirstOrDefault(existing => existing.Id == p.Id) ?? p;
                if (p == null) continue;
                r.Product = p;
                if (p.CanClean && (String.IsNullOrEmpty(r.InstallPath) || !DedicatedLeaf(p, r.InstallPath))) {
                    string iconRoot = InstallFromIcon(p, r.DisplayIcon);
                    if (iconRoot != null && (r.InstallPath == null || PathRules.Within(iconRoot, r.InstallPath))) r.InstallPath = iconRoot;
                    if(!r.ManagedPackage&&(ProductIdentity.PublisherMatches(p,r.Publisher)||p.AllowMissingRegistrationPublisher&&(p.RegistrationExecutableHashes??new string[0]).Length>0)){
                        string uninstallRoot=InstallFromUninstall(p,r.OriginalUninstall);
                        if(uninstallRoot!=null&&(r.InstallPath==null||!DedicatedLeaf(p,r.InstallPath)&&PathRules.Within(uninstallRoot,r.InstallPath)))r.InstallPath=uninstallRoot;
                    }
                }
                inventory.Installations.Add(new Installation { Product = p, Registration = r, InstallPath = r.InstallPath, Description = r.ManagedPackage ? "MSI package: data-only cleanup available; application removal requires Windows" : (p.CanClean ? "Product cleanup policy; runtime ownership checks required" : "Identity evidence missing; cleanup blocked") });
            }
        }
        public static string InstallFromIcon(Product product, string icon)
        {
            if (String.IsNullOrWhiteSpace(icon)) return null;
            Match match = Regex.Match(icon.Trim(), "^(?:\"([^\"]+\\.exe)\"|([^\"]+\\.exe))(?:,\\s*-?\\d+)?$", RegexOptions.IgnoreCase);
            if (!match.Success) return null;
            try {
                string path = PathRules.Normalize(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
                string parent = Path.GetDirectoryName(path);
                return (product.RequireMetadataProof || product.Executables.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase) || (product.UninstallIconNames??new string[0]).Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase)) && DedicatedLeaf(product, parent) ? parent : null;
            } catch { return null; }
        }
        public static bool HasExecutable(Product product, string path, ExecutionScope scope)
        { return ProductIdentity.FindMainFiles(product, path, scope).Length > 0; }

        internal static string InstallFromUninstall(Product product,string command){
            if(String.IsNullOrWhiteSpace(command)||command.Any(Char.IsControl))return null;
            Match match=Regex.Match(command.Trim(),"^(?:\"([^\"]+\\.exe)\"|([A-Za-z]:\\\\[^\"]+\\.exe))(?:\\s+/(?:S|SILENT|VERYSILENT|NORESTART|SUPPRESSMSGBOXES|SP-))*$",RegexOptions.IgnoreCase);
            if(!match.Success)return null;
            try{string exe=PathRules.Normalize(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value);if(!Regex.IsMatch(Path.GetFileName(exe),@"^(?:uninstall|uninst|unins\d*)\.exe$",RegexOptions.IgnoreCase))return null;string folder=Path.GetDirectoryName(exe);return DedicatedLeaf(product,folder)?folder:null;}catch(IOException){return null;}
        }
        public static void AddPortable(InventorySnapshot inventory, Product product, string path, ExecutionScope scope)
        {
            if (!product.CanClean) throw new IOException("This product has no reviewed portable cleanup rules.");
            path = PathRules.Normalize(path); scope.AssertTarget(path);
            if (!DedicatedLeaf(product, path)) throw new IOException("Choose a dedicated product folder with its product name. Generic folders are blocked.");
            bool app = HasExecutable(product, path, scope);
            bool data = !app && product.Data.Any(d => scope.Storage.Exists(Path.Combine(path, d.Relative + ".ini"), false) || scope.Storage.Exists(Path.Combine(path, d.Relative + ".conf"), false));
            if (!app && !data) throw new IOException("No recognized product executable or configuration marker found.");
            if (inventory.Installations.Any(i => (i.InstallPath != null && PathRules.Same(i.InstallPath, path) || i.CustomDataPath != null && PathRules.Same(i.CustomDataPath, path)))) throw new IOException("Installation already listed.");
            inventory.Installations.Add(new Installation { Product = product, InstallPath = app ? path : null, DataOnly = data, CustomDataPath = data ? path : null, Description = data ? "Dedicated custom data folder explicitly selected by user" : "Portable folder explicitly selected by user" });
        }
        public static void AddConfirmedData(InventorySnapshot inventory, Product product, string path, ExecutionScope scope, bool userConfirmed)
        {
            if (!userConfirmed || !product.CanClean) throw new IOException("Explicit product/data ownership confirmation is required.");
            path = PathRules.Normalize(path); scope.AssertTarget(path);
            bool sourced = product.Data.Any(d => PathRules.Same(path, Path.Combine(inventory.Bases[d.Base], d.Relative)));
            if (!DedicatedLeaf(product, path) && !sourced) throw new IOException("Select the dedicated product data folder, not a vendor or general parent.");
            if (!scope.Storage.Exists(path, true)) throw new IOException("Data folder missing.");
            foreach (Registration r in inventory.Raw.Where(r => r.InstallPath != null))
                if (PathRules.Within(path, r.InstallPath) || PathRules.Within(r.InstallPath, path)) throw new IOException("Application/data root overlap: use the installation entry instead.");
            if (inventory.Installations.Any(i => i.CustomDataPath != null && PathRules.Same(i.CustomDataPath, path))) throw new IOException("Data folder already listed.");
            inventory.Installations.Add(new Installation { Product = product, DataOnly = true, CustomDataPath = path, UserConfirmedData = true, Description = "Dedicated residue folder: ownership explicitly confirmed by user" });
        }
        public static bool DedicatedLeaf(Product product, string path)
        {
            string leaf = Path.GetFileName(PathRules.Normalize(path));
            return product.Matches(leaf) || (product.FolderAliases ?? product.Aliases).Any(a => Regex.IsMatch(leaf, "^" + Regex.Escape(a) + @"(?:[-_ ]v?\d+(?:\.\d+)*(?:[-+._][a-z0-9.-]+)?(?: (?:alpha|beta|rc|nightly|x64|x86|64-bit|32-bit)(?:[ ._-]?\d+)?)?)?$", RegexOptions.IgnoreCase));
        }
    }
    public static class PlanBuilder
    {
        public static CleanupPlan Build(InventorySnapshot inventory, IEnumerable<Installation> selection, bool includeShared, ExecutionScope scope, CancellationToken token, Action<string> progress, bool includeApplications = true, bool allowEmpty = false)
        {
            Installation[] selected = selection.Distinct().ToArray();
            if (selected.Length == 0 || selected.Any(i => !inventory.Installations.Contains(i))) throw new IOException("Select detected installations first.");
            Product p = selected[0].Product;
            if (!p.CanClean || selected.Any(i => i.Product != p || !i.CanClean)) throw new IOException("Select one reviewed product. Managed packages require Windows uninstall first.");
            if (inventory.Virtual != scope.IsFixture) throw new IOException("Inventory/provider mode mismatch.");
            CleanupPlan plan = new CleanupPlan { Scope = scope, Product = p };
            SafetyChecks.CaptureProductRegistrations(plan,inventory);
            foreach (Installation installation in inventory.Installations.Where(i => i.Product == p && !i.DataOnly))
            {
                if (!String.IsNullOrEmpty(installation.InstallPath)) {
                    try { foreach (string main in ProductIdentity.FindMainFiles(p, installation.InstallPath, scope)) scope.TrackExecutable(Path.GetFileName(main)); }
                    catch (Exception ex) { plan.Notes.Add("Process identity unavailable for " + installation.InstallPath + " | " + ex.Message + ". Close the product before data cleanup."); }
                }
            }
            foreach (Installation installation in selected.Where(i => !i.DataOnly && includeApplications))
            {
                string path = installation.InstallPath;
                if (String.IsNullOrEmpty(path)) throw new IOException("InstallLocation missing or invalid. Add a verified portable folder or use Windows uninstall.");
                scope.AssertTarget(path);
                if (!Discovery.DedicatedLeaf(p, path)) throw new IOException("Installation leaf is not dedicated to " + p.Name + ": " + path);
                Registration r = installation.Registration;
                if(r!=null&&r.ManagedPackage)throw new IOException("Windows owns this package; use its managed uninstall workflow.");
                bool stale=r!=null&&!scope.Storage.Exists(path,true);
                EvidenceFile unregisteredProof=null;
                if(r==null&&(p.UnregisteredExecutableHashes??new string[0]).Length>0){unregisteredProof=KnownUnregisteredApplications.Witness(p,path,scope,token);if(unregisteredProof==null)throw new IOException("Unregistered application version is no longer verified; refresh discovery before cleanup.");}
                string[] applications = ProductIdentity.FindMainFiles(p, path, scope);
                EvidenceFile registeredMainProof=null;
                if(r!=null&&!stale&&applications.Length==0&&(p.RegistrationExecutableHashes??new string[0]).Length>0){
                    registeredMainProof=KnownUnregisteredApplications.Witness(p,path,scope,token,p.RegistrationExecutableHashes);
                    if(registeredMainProof!=null){applications=new[]{registeredMainProof.Path};scope.TrackExecutable(Path.GetFileName(registeredMainProof.Path));}
                }
                EvidenceFile registrationProof=null;
                if(r!=null&&!RegistrationPublisherProof.Accepts(p,r,path,applications,scope,token,out registrationProof))throw new IOException("Publisher/package identity is not reviewed. Use Windows uninstall first.");
                if (applications.Length == 0&&!stale) throw new IOException("No main executable passed the product identity checks; application cleanup and registry removal are blocked. Review the actual layout/metadata or use data-only cleanup.");
                if(stale)plan.Notes.Add("The dedicated application folder is absent. Only its unchanged stale uninstall entry and reviewed product data can be removed.");
                foreach (Registration other in inventory.Raw.Where(x => x != r && !String.IsNullOrEmpty(x.InstallPath)))
                    if ((PathRules.Within(other.InstallPath, path) || PathRules.Within(path, other.InstallPath)) && !(other.Product == p && PathRules.Same(other.InstallPath, path) && selected.Any(i => i.Registration == other))) throw new IOException("Overlapping registered software blocks removal: " + other.DisplayName);
                AddRoot(plan, path, RootKind.Installation, "Explicit selection; product executable identity, dedicated folder and publisher/package checked");
                plan.Roots.Single(root => PathRules.Same(root.Path, path)).VerifiedApplications = applications;
                if(unregisteredProof!=null)plan.Roots.Single(root=>PathRules.Same(root.Path,path)).AutomaticProof.Add(unregisteredProof);
                if(registrationProof!=null)plan.Roots.Single(root=>PathRules.Same(root.Path,path)).AutomaticProof.Add(registrationProof);
                if(registeredMainProof!=null)plan.Roots.Single(root=>PathRules.Same(root.Path,path)).AutomaticProof.Add(registeredMainProof);
                if (r != null) plan.Registrations.Add(r);
            }
            bool standardData = includeShared || selected.Any(i => i.CustomDataPath != null && p.Data.Any(d => PathRules.Same(i.CustomDataPath, Path.Combine(inventory.Bases[d.Base], d.Relative))));
            bool anyData = includeShared || selected.Any(i => i.CustomDataPath != null);
            if (standardData && inventory.Installations.Any(i => i.Product == p && !i.DataOnly && !selected.Contains(i))) throw new IOException("Shared data is used by another detected installation. Include all versions or leave shared data unchecked.");
            if (anyData && p.Id == "orca" && inventory.Installations.Any(i => i.Product.Id == "anycubic-next")) throw new IOException("Anycubic Slicer Next may share OrcaSlicer identities. Orca data cleanup is blocked.");
            foreach (Installation installation in selected.Where(i => !String.IsNullOrEmpty(i.CustomDataPath)))
            {
                string path = installation.CustomDataPath;
                scope.AssertTarget(path);
                if (!installation.UserConfirmedData && (!Discovery.DedicatedLeaf(p, path) || !p.Data.Any(d => scope.Storage.Exists(Path.Combine(path, d.Relative + ".ini"), false) || scope.Storage.Exists(Path.Combine(path, d.Relative + ".conf"), false)))) throw new IOException("Custom data identity changed. Add the folder again after checking it.");
                AddRoot(plan, path, RootKind.Data, installation.UserConfirmedData ? "Dedicated data folder ownership explicitly confirmed by user" : "Dedicated custom data folder explicitly selected and verified by product marker");
                RootTarget target = plan.Roots.Single(root => PathRules.Same(root.Path, path));
                target.UserConfirmedData = installation.UserConfirmedData;
                target.DataRule = p.Data.FirstOrDefault(d => PathRules.Same(path, Path.Combine(inventory.Bases[d.Base], d.Relative)));
            }
            if(includeShared)foreach(Installation installation in inventory.Installations.Where(i=>i.Product==p&&(i.OrphanFamilyPath!=null||i.Package!=null&&i.Package.DataPath!=null))){
                string path=installation.OrphanFamilyPath??installation.Package.DataPath;
                if(ManagedIdentity.FamilyProduct(Path.GetFileName(path))!=p&&installation.Package==null)throw new IOException("Orphan family identity changed.");
                if(!PathRules.Same(path,Path.Combine(inventory.Bases["Local"],@"Packages\"+Path.GetFileName(path))))throw new IOException("Package-family data scope mismatch.");
                scope.AssertTarget(path);if(scope.Storage.Exists(path,true))AddRoot(plan,path,RootKind.Data,"Automatic MSIX package-family data, including LocalCache/VFS, settings and TempState");
            }
            if (includeShared)
            {
                foreach (DataLocation d in p.Data)
                {
                    string path = Path.Combine(inventory.Bases[d.Base], d.Relative);
                    string sharedPath=Path.Combine(inventory.Bases[d.Base],d.Relative);
                    if(inventory.Installations.Any(i=>i.Product!=p&&!ResidueDiscovery.SharedOrphanNamespace(inventory,p,i.Product,sharedPath)&&((d.Conflicts??new string[0]).Contains(i.Product.Id,StringComparer.OrdinalIgnoreCase)||i.Product.Data.Any(o=>o.Base==d.Base&&String.Equals(o.Relative,d.Relative,StringComparison.OrdinalIgnoreCase)))))throw new IOException("Ambiguous shared data namespace.");
                    scope.AssertTarget(path);
                    if (scope.Storage.Exists(path, true)) {
                        AddRoot(plan, path, RootKind.Data, "Documented product namespace; all versions/channels; " + d.Source);
                        plan.Roots.Single(root => PathRules.Same(root.Path, path)).DataRule = d;
                    }
                }
                ResidueDiscoveryResult automatic=ResidueDiscovery.Locate(inventory,p,scope,token);
                plan.Notes.AddRange(automatic.Notes);
                foreach(ResidueMatch match in automatic.Matches){
                    if(plan.Roots.Any(r=>!r.SingleFile&&PathRules.Within(match.Path,r.Path)))continue;
                    if(inventory.Raw.Any(r=>r.InstallPath!=null && r.Product!=p && (PathRules.Within(match.Path,r.InstallPath)||PathRules.Within(r.InstallPath,match.Path)))){plan.Notes.Add("Automatic residue overlaps other registered software; preserved "+match.Path);continue;}
                    RootKind kind=inventory.Bases.ContainsKey("Temp")&&PathRules.Within(match.Path,inventory.Bases["Temp"])?RootKind.Temporary:RootKind.Data;
                    AddRoot(plan,match.Path,kind,match.Evidence);
                    RootTarget target=plan.Roots.Single(r=>PathRules.Same(r.Path,match.Path));target.SingleFile=match.SingleFile;target.AutomaticProof.AddRange(match.Proof);
                }
                plan.Notes.Add("Shared data applies to all versions and channels of " + p.Name + ". Unregistered portable/MSIX copies cannot be ruled out automatically.");
            }
            else plan.Notes.Add("Shared settings/cache/logs were excluded. Select Include shared product data to review them. Other detected versions must also be included.");
            if (!includeApplications) plan.Notes.Add("Application/installer registration excluded. This is data-only cleanup; managed packages remain installed.");
            foreach(RootTarget root in plan.Roots.Where(r=>r.Kind!=RootKind.ManagedPayload&&SafetyChecks.ManagedOverlap(r,inventory)).ToArray()){plan.Roots.Remove(root);plan.Notes.Add("Installer-owned payload excluded from direct cleanup: "+root.Path);}
            SafetyChecks.Ownership(plan,inventory);
            if (plan.Roots.Count == 0 && !allowEmpty) throw new IOException("No product-owned cleanup locations were found. Enable automatic shared-data discovery or select the installed application.");
            if (!scope.IsFixture) ShortcutDiscovery.Add(plan, token);
            foreach(RootTarget child in plan.Roots.ToArray()){
                RootTarget parent=plan.Roots.FirstOrDefault(r=>r!=child&&!r.SingleFile&&PathRules.Within(child.Path,r.Path));
                if(parent!=null){parent.AutomaticProof.AddRange(child.AutomaticProof);plan.Roots.Remove(child);}
            }
            foreach (RootTarget root in plan.Roots.ToArray())
            {
                if (plan.Roots.Any(other => other != root && PathRules.Within(root.Path, other.Path))) throw new IOException("Overlapping cleanup roots are blocked.");
                if(root.DataRule!=null&&(root.DataRule.Conflicts??new string[0]).Any(id=>inventory.Installations.Any(i=>i.Product.Id==id&&i.Product!=p&&!ResidueDiscovery.SharedOrphanNamespace(inventory,p,i.Product,root.Path))))throw new IOException("Data namespace is shared with another detected product; preserved.");
                token.ThrowIfCancellationRequested(); if (progress != null) progress("Reviewing " + root.Path); Scanner.Scan(root, plan, token, progress);
            }
            plan.Notes.Add("Automatic shared-data discovery includes verified product storage namespaces, version variants and internal cache. Uncheck shared data to exclude these locations.");
            plan.Notes.Add("Known model/project/CAD/job filename extensions and compound model backups are preserved. ALL other files inside the approved roots are removable, including databases, sessions, unknown payloads, archives and images. Embedded/renamed projects in cache are intentionally not protected. No third-party uninstaller is executed.");
            plan.Notes.Add("No guarantee of zero residues: unrecognized custom layouts, installer-managed components, other users, registry preferences, associations and locked files may remain. Review log after cleanup.");
            plan.Seal(); return plan;
        }
        internal static void AddRoot(CleanupPlan plan, string path, RootKind kind, string evidence)
        {
            path = PathRules.Normalize(path); plan.Scope.AssertTarget(path);
            if (plan.Roots.Any(r => PathRules.Same(r.Path, path))) return;
            plan.Roots.Add(new RootTarget { Product = plan.Product, Path = path, Kind = kind, Evidence = evidence, SingleFile = kind == RootKind.Shortcut });
        }
    }
}
