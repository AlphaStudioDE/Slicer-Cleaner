using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SlicerCleaner
{
    internal sealed class PresetDestinationException : IOException
    {
        internal PresetDestinationException(Exception error) : base(error.Message, error) { }
    }

    internal sealed partial class PresetArchive
    {
        private static readonly Dictionary<string, string> Namespaces = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "snapmaker-orca", "Snapmaker_Orca" }, { "orca", "OrcaSlicer" }, { "bambu", "BambuStudio" },
            { "qidi-studio", "QIDIStudio" }, { "elegoo", "ElegooSlicer" }, { "orca-flashforge", "" }, { "flash-studio", "" }, { "anycubic-next", "" }, { "creality-print", "" }
        };
        private static readonly Dictionary<string, string> SettingIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "machine", "printer_settings_id" }, { "filament", "filament_settings_id" }, { "process", "print_settings_id" }
        };
        private static readonly string[] ConnectionFields =
        {
            "print_host", "print_host_webui", "printhost_apikey", "printhost_cafile",
            "printhost_user", "printhost_password", "printhost_port"
        };
        private const int FileLimit = 2 * 1024 * 1024;
        private const int TotalLimit = 32 * 1024 * 1024;
        private readonly CleanupPlan Plan;
        private readonly Dictionary<string, FileStamp> Sources = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FileStamp> Copies = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        internal string Folder { get; private set; }

        private sealed class Preset
        {
            internal string Path, Group, Type, Name, Parent;
            internal Dictionary<string, object> Fields;
            internal byte[] Original;
        }

        private PresetArchive(CleanupPlan plan) { Plan = plan; }

        internal static bool Supported(Product product) { return product != null && (Namespaces.ContainsKey(product.Id) || OriginalFormats.ContainsKey(product.Id) || CuraProducts.Contains(product.Id) || IniProducts.Contains(product.Id)); }

        private static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes));
        }

        private static string Field(Dictionary<string, object> fields, string name)
        {
            object value;
            return fields.TryGetValue(name, out value) ? value as string : null;
        }

        private static bool ProfileFolder(string[] parts, int type)
        {
            return type < parts.Length && SettingIds.ContainsKey(parts[type]) &&
                (parts.Length == type + 2 || parts.Length == type + 3 && parts[type + 1].Equals("base", StringComparison.OrdinalIgnoreCase));
        }

        private static string[] Relative(string path, string root)
        {
            return path.Substring(root.Length).TrimStart('\\').Split('\\');
        }

        private static string UserGroup(string[] parts, out string type)
        {
            type = null;
            if (parts.Length < 4 || !parts[0].Equals("user", StringComparison.OrdinalIgnoreCase)) return null;
            if (ProfileFolder(parts, 2)) { type = parts[2]; return parts[1]; }
            if (parts.Length >= 6 && parts[2].Equals("_local", StringComparison.OrdinalIgnoreCase) && ProfileFolder(parts, 4))
            { type = parts[4]; return parts[1] + "/_local/" + parts[3]; }
            return null;
        }

        private static bool JsonFile(PlanItem item)
        {
            return !item.IsDirectory && Path.GetExtension(item.Path).Equals(".json", StringComparison.OrdinalIgnoreCase);
        }

        private static string DataFolder(CleanupPlan plan, string path)
        {
            string fixedName = Namespaces[plan.Product.Id];
            foreach (string name in fixedName.Length == 0 ? plan.Product.Automatic.Namespaces : new[] { fixedName })
            {
                string root = Path.Combine(plan.Scope.RoamingData, name);
                if (!PathRules.Within(path, root)) continue;
                string first = Relative(path, root)[0];
                Version version;
                if (fixedName.Length == 0 && Version.TryParse(first, out version)) root = Path.Combine(root, first);
                return root;
            }
            return null;
        }

        private static IEnumerable<PlanItem> UserFiles(CleanupPlan plan)
        {
            if (!Supported(plan.Product)) return Enumerable.Empty<PlanItem>();
            if (OriginalFormats.ContainsKey(plan.Product.Id)) return OriginalFiles(plan);
            if (CuraProducts.Contains(plan.Product.Id)) return CuraFiles(plan);
            if (IniProducts.Contains(plan.Product.Id)) return IniFiles(plan, false);
            return plan.Items.Where(item =>
            {
                string root = DataFolder(plan, item.Path);
                if (root == null || !item.Root.Enabled || item.Root.Kind != RootKind.Data || !JsonFile(item) || !PathRules.Within(item.Path, root)) return false;
                string type;
                return UserGroup(Relative(item.Path, root), out type) != null;
            });
        }

        internal static bool Relevant(CleanupPlan plan)
        {
            return plan != null && Supported(plan.Product) && UserFiles(plan).Any();
        }

        private byte[] Read(PlanItem item, CancellationToken token, bool remember)
        {
            token.ThrowIfCancellationRequested();
            Plan.AssertAuthorized(item.Root);
            Plan.Scope.AssertPath(item.Path);
            FileStamp stamp = Plan.Scope.Storage.FingerprintForCopy(item.Path, token);
            if (stamp.Length > FileLimit) throw new IOException("Preset exceeds the safe backup limit: " + Path.GetFileName(item.Path));
            byte[] bytes = Plan.Scope.Storage.ReadSlice(item.Path, 0, (int)stamp.Length);
            if (bytes.Length != stamp.Length || Hash(bytes) != stamp.Hash)
                throw new IOException("A preset changed during backup: " + Path.GetFileName(item.Path));
            if (remember) Sources.Add(item.Path, stamp);
            return bytes;
        }

        private static Preset Parse(string path, string group, string type, byte[] bytes)
        {
            var preset = new Preset { Path = path, Group = group, Type = type.ToLowerInvariant(), Original = bytes };
            try
            {
                preset.Fields = DeferredCleanup.Json.Deserialize<Dictionary<string, object>>(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
                if (preset.Fields != null)
                {
                    preset.Name = Field(preset.Fields, "name");
                    preset.Parent = Field(preset.Fields, "inherits");
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return preset;
        }

        private static string Key(string type, string name) { return type + "|" + name; }

        private static bool Importable(Preset preset)
        {
            if (preset.Fields == null || String.IsNullOrWhiteSpace(preset.Name) ||
                !String.Equals(Field(preset.Fields, "type"), preset.Type, StringComparison.OrdinalIgnoreCase)) return false;
            if (preset.Name.IndexOfAny(new[] { '/', '\\' }) >= 0 || preset.Name.Length > 160) return false;
            string file = @"C:\Preset\" + preset.Name + ".json";
            try { if (!String.Equals(PathRules.Normalize(file), file, StringComparison.Ordinal)) return false; }
            catch (IOException) { return false; }
            string version = Field(preset.Fields, "version");
            return version != null && System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+\.\d+\.\d+(?:\.\d+)?(?:[-+][0-9A-Za-z.+-]+)?$") &&
                preset.Fields.ContainsKey(SettingIds[preset.Type]) &&
                !String.Equals(Field(preset.Fields, "from"), "system", StringComparison.OrdinalIgnoreCase);
        }

        private static byte[] ForImport(Preset preset, Dictionary<string, object> fields)
        {
            foreach (string key in ConnectionFields) fields.Remove(key);
            fields["name"] = preset.Name;
            fields["type"] = preset.Type;
            fields["version"] = Field(preset.Fields, "version");
            fields["from"] = "User";
            fields[SettingIds[preset.Type]] = preset.Fields[SettingIds[preset.Type]];
            return Encoding.UTF8.GetBytes(DeferredCleanup.Json.Serialize(fields));
        }

        private Dictionary<string, List<PlanItem>> FactoryCandidates(string data)
        {
            var factory = new Dictionary<string, List<PlanItem>>(StringComparer.OrdinalIgnoreCase);

            foreach (PlanItem item in Plan.Items.Where(JsonFile))
            {
                string[] parts;
                if (item.Root.Kind == RootKind.Installation || item.Root.Kind == RootKind.ManagedPayload)
                {
                    parts = Relative(item.Path, item.Root.Path);
                    if (parts.Length != 5 || !parts[0].Equals("resources", StringComparison.OrdinalIgnoreCase) ||
                        !parts[1].Equals("profiles", StringComparison.OrdinalIgnoreCase)) continue;
                }
                else if (item.Root.Kind == RootKind.Data && PathRules.Within(item.Path, data))
                {
                    parts = Relative(item.Path, data);
                    if (parts.Length != 4 || !parts[0].Equals("system", StringComparison.OrdinalIgnoreCase)) continue;
                }
                else continue;
                string type = parts[parts.Length - 2];
                if (!SettingIds.ContainsKey(type)) continue;
                string key = Key(type, Path.GetFileNameWithoutExtension(item.Path));
                List<PlanItem> list;
                if (!factory.TryGetValue(key, out list)) factory.Add(key, list = new List<PlanItem>());
                list.Add(item);
            }
            return factory;
        }

        private Preset FindBase(string key, string type, string name, Dictionary<string, Preset> own,
            Dictionary<string, List<PlanItem>> factory, Dictionary<string, Preset> resolved, CancellationToken token)
        {
            Preset parent;
            if (own.TryGetValue(key, out parent) || resolved.TryGetValue(key, out parent)) return parent;
            List<PlanItem> choices;
            if (!factory.TryGetValue(key, out choices)) return null;
            foreach (PlanItem item in choices.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            {
                Preset candidate = Parse(item.Path, null, type, Read(item, token, false));
                if (!String.Equals(candidate.Name, name, StringComparison.Ordinal) || candidate.Fields == null ||
                    !String.Equals(Field(candidate.Fields, "type"), type, StringComparison.OrdinalIgnoreCase)) continue;
                if (parent != null && !parent.Original.SequenceEqual(candidate.Original)) { parent = null; break; }
                parent = candidate;
            }
            resolved.Add(key, parent);
            return parent;
        }

        private byte[] Recover(Preset preset, Dictionary<string, Preset> own, Dictionary<string, List<PlanItem>> factory,
            Dictionary<string, Preset> resolved, HashSet<string> bases, CancellationToken token)
        {
            var chain = new List<Preset> { preset };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Key(preset.Type, preset.Name) };
            while (!String.IsNullOrEmpty(chain.Last().Parent))
            {
                string name = chain.Last().Parent, key = Key(preset.Type, name);
                if (chain.Count >= 40 || !seen.Add(key)) throw new IOException("Circular or overly long base chain: " + name);
                Preset parent = FindBase(key, preset.Type, name, own, factory, resolved, token);
                if (parent == null) throw new IOException("Missing or ambiguous base: " + name);
                chain.Add(parent);
                bases.Add(parent.Path);
            }
            var fields = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (Preset part in Enumerable.Reverse(chain))
                foreach (var field in part.Fields) fields[field.Key] = field.Value;
            foreach (string metadata in new[] { "inherits", "setting_id", "base_id", "sync_info", "user_id", "instantiation" })
                fields.Remove(metadata);
            return ForImport(preset, fields);
        }

        private static byte[] Zip(IEnumerable<KeyValuePair<string, byte[]>> entries)
        {
            using (var buffer = new MemoryStream())
            {
                using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
                    foreach (var entry in entries)
                        using (Stream stream = zip.CreateEntry(entry.Key).Open())
                            stream.Write(entry.Value, 0, entry.Value.Length);
                return buffer.ToArray();
            }
        }

        private static KeyValuePair<string, byte[]> Entry(string path, byte[] bytes)
        { return new KeyValuePair<string, byte[]>(path, bytes); }

        private static IEnumerable<Preset> InImportOrder(Dictionary<string, Preset> own)
        {
            var pending = own.Values.OrderBy(x => x.Type == "machine" ? 0 : 1).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0)
            {
                int index = pending.FindIndex(p => String.IsNullOrEmpty(p.Parent) ||
                    !own.ContainsKey(Key(p.Type, p.Parent)) || emitted.Contains(Key(p.Type, p.Parent)));
                if (index < 0) yield break;
                Preset preset = pending[index];
                pending.RemoveAt(index);
                emitted.Add(Key(preset.Type, preset.Name));
                yield return preset;
            }
        }


        private static readonly string[] IniProducts = { "slic3r", "prusa", "super", "qidi-slicer", "flsun" };
        private static readonly string[] IniTypes = { "printer", "filament", "print", "sla_print", "sla_material" };

        private static string IniRoot(CleanupPlan plan, string path)
        {
            return plan.Product.Automatic.Namespaces.Select(n => Path.Combine(plan.Scope.RoamingData, n))
                .FirstOrDefault(r => PathRules.Within(path, r));
        }

        private static IEnumerable<PlanItem> IniFiles(CleanupPlan plan, bool vendor)
        {
            return plan.Items.Where(i => {
                if (!i.Root.Enabled || i.Root.Kind != RootKind.Data || i.IsDirectory ||
                    !Path.GetExtension(i.Path).Equals(".ini", StringComparison.OrdinalIgnoreCase)) return false;
                string root = IniRoot(plan, i.Path);
                if (root == null) return false;
                string[] parts = Relative(i.Path, root);
                return parts.Length == 2 && (vendor ? parts[0].Equals("vendor", StringComparison.OrdinalIgnoreCase)
                    : IniTypes.Contains(parts[0], StringComparer.OrdinalIgnoreCase));
            }).GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First());
        }

        private static string IniSection(string key, Dictionary<string,string> fields)
        {
            return "[" + key + "]\r\n" + String.Join("\r\n", fields.Select(f => f.Key + " = " + f.Value)) + "\r\n\r\n";
        }

        private static Dictionary<string,string> FlattenIni(string key, Dictionary<string,Dictionary<string,string>> all, HashSet<string> stack)
        {
            Dictionary<string,string> fields;
            if (stack.Count >= 40 || !stack.Add(key) || !all.TryGetValue(key, out fields) || fields == null) return null;
            var result = new Dictionary<string,string>();
            string parent;
            if (fields.TryGetValue("inherits", out parent) && parent.Length != 0)
            {
                if (parent.Contains(";") || parent.Contains("\"")) return null;
                result = FlattenIni(key.Substring(0,key.IndexOf(':')+1) + parent, all, stack);
                if (result == null) return null;
            }
            foreach (var f in fields) if (f.Key != "inherits") result[f.Key] = f.Value;
            return result;
        }

        private Dictionary<string,byte[]> BuildIni(CancellationToken token)
        {
            var output = new Dictionary<string,byte[]>();
            var originals = new List<KeyValuePair<string,byte[]>>();
            var notes = new StringBuilder("In the same slicer choose File > Import > Import Config Bundle. Start with 01. Use 02 or an individual INI if needed. Check printer and material settings before printing. Keep Originals.zip private.\r\n");
            int set = 0, total = 0;
            foreach (var group in IniFiles(Plan,false).GroupBy(i => IniRoot(Plan,i.Path), StringComparer.OrdinalIgnoreCase))
            {
                string prefix = "Set-" + (++set).ToString("000") + "/";
                notes.AppendLine(prefix + " " + Path.GetFileName(group.Key));
                var all = new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
                var users = new List<string>();
                foreach (var item in group.Concat(IniFiles(Plan,true).Where(i => PathRules.Within(i.Path,group.Key))))
                {
                    byte[] bytes = Read(item,token,true);
                    total += bytes.Length;
                    if (total > TotalLimit || originals.Count >= 1000) throw new IOException("INI backup exceeds the safety limit.");
                    string[] parts = Relative(item.Path,group.Key);
                    originals.Add(Entry(prefix + String.Join("/",parts),bytes));
                    bool vendor = parts[0].Equals("vendor",StringComparison.OrdinalIgnoreCase);
                    string key = vendor ? null : parts[0].ToLowerInvariant() + ":" + Path.GetFileNameWithoutExtension(parts[1]);
                    if (!vendor) users.Add(key);
                    Dictionary<string,string> fields = null;
                    foreach (string raw in ("[start]\n" + new UTF8Encoding(false,true).GetString(bytes).TrimStart('\ufeff')).Split('\n'))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        if (line.StartsWith("["))
                        {
                            if (!vendor && fields != null) throw new IOException("Unexpected section in " + parts[1]);
                            if (vendor) key = line.EndsWith("]") ? line.Substring(1,line.Length-2) : null;
                            fields = null;
                            if (key == null || !IniTypes.Any(t => key.StartsWith(t + ":",StringComparison.Ordinal))) continue;
                            if (key.Contains("[") || key.Contains("]") || all.ContainsKey(key)) throw new IOException("Ambiguous INI profile: " + key);
                            fields = new Dictionary<string,string>();
                            all.Add(key,fields);
                            continue;
                        }
                        if (fields == null) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0 || line.IndexOfAny(new[]{'\r','\0'}) >= 0) throw new IOException("Invalid INI line in " + parts[1]);
                        string option = line.Substring(0,eq).Trim();
                        if (option.StartsWith("printhost",StringComparison.OrdinalIgnoreCase) || option.StartsWith("print_host",StringComparison.OrdinalIgnoreCase)) continue;
                        if (fields.ContainsKey(option)) throw new IOException("Duplicate INI option in " + parts[1]);
                        fields.Add(option,line.Substring(eq+1).Trim());
                    }
                }
                var primary = new StringBuilder();
                var rescue = new StringBuilder();
                int number = 0;
                foreach (string key in users)
                {
                    if (all[key].Count == 0) throw new IOException("Empty profile: " + key);
                    primary.Append(IniSection(key,all[key]));
                    var flat = FlattenIni(key,all,new HashSet<string>());
                    if (flat == null || flat.Count == 0) { notes.AppendLine("Original and primary only. Check inheritance for " + key); continue; }
                    string section = IniSection(key,flat);
                    byte[] data = Encoding.UTF8.GetBytes(section);
                    total += data.Length;
                    if (total > TotalLimit) throw new IOException("INI recovery exceeds the safety limit.");
                    rescue.Append(section);
                    string file = prefix + "03 - Individual/" + (++number).ToString("000") + ".ini";
                    output.Add(file,data);
                    notes.AppendLine(file + " " + key);
                }
                output.Add(prefix + "01 - My presets.ini",Encoding.UTF8.GetBytes(primary.ToString()));
                if (rescue.Length > 0) output.Add(prefix + "02 - Rescue presets.ini",Encoding.UTF8.GetBytes(rescue.ToString()));
            }
            output.Add("Originals.zip",Zip(originals));
            output.Add("Read me.txt",Encoding.UTF8.GetBytes(notes.ToString()));
            return output;
        }

        private Dictionary<string, byte[]> Build(CancellationToken token)
        {
            var output = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (OriginalFormats.ContainsKey(Plan.Product.Id)) return BuildOriginals(token);
            if (CuraProducts.Contains(Plan.Product.Id)) return BuildCura(token);
            if (IniProducts.Contains(Plan.Product.Id)) return BuildIni(token);
            var notes = new StringBuilder("Import one ZIP in the same slicer using File > Import > Import Configs.\r\nStart with 01. Use 02 or a ZIP from 03 for a missing preset. Skip existing profiles when asked.\r\nAdd the matching printer and nozzle first. Original files are for recovery reference.\r\n");
            var presets = new List<Preset>();
            var original = new List<KeyValuePair<string, byte[]>>();

            long total = 0, recoveryBytes = 0;
            foreach (PlanItem item in UserFiles(Plan).GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            {
                byte[] bytes = Read(item, token, true);
                total += bytes.Length;
                if (total > TotalLimit || presets.Count >= 500) throw new IOException("Preset backup exceeded its safety limit.");
                string root = DataFolder(Plan, item.Path);
                string prefix = Namespaces[Plan.Product.Id].Length == 0 ? String.Join("/", Relative(root, Plan.Scope.RoamingData)) + "/" : "";
                string type, group = UserGroup(Relative(item.Path, root), out type);
                var preset = Parse(item.Path, prefix + group, type, bytes);
                presets.Add(preset);
                original.Add(Entry(prefix + String.Join("/", Relative(item.Path, root)), bytes));
            }

            var bases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parents = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase);
            int groupNumber = 0, fileNumber = 0;
            foreach (var group in presets.GroupBy(p => p.Group, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var factory = FactoryCandidates(DataFolder(Plan, group.First().Path));
                var resolved = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase);
                var primary = new List<KeyValuePair<string, byte[]>>();
                var rescue = new List<KeyValuePair<string, byte[]>>();
                var own = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase);
                string prefix = "Set-" + (++groupNumber).ToString("D3") + "/";
                notes.AppendLine().AppendLine(prefix + " source: " + group.Key);
                foreach (Preset preset in group)
                {
                    if (!Importable(preset)) { notes.AppendLine("Original only: " + Path.GetFileName(preset.Path)); continue; }
                    string key = Key(preset.Type, preset.Name);
                    if (own.ContainsKey(key)) throw new IOException("Duplicate preset name in one user collection: " + preset.Name);
                    own.Add(key, preset);
                }
                foreach (Preset preset in InImportOrder(own))
                {
                    token.ThrowIfCancellationRequested();
                    string entry = (++fileNumber).ToString("D4") + ".json";
                    primary.Add(Entry(entry, ForImport(preset, new Dictionary<string, object>(preset.Fields))));
                    byte[] recovered;
                    try
                    {
                        recovered = Recover(preset, own, factory, resolved, bases, token);
                    }
                    catch (IOException error) { notes.AppendLine(preset.Name + ": " + error.Message); continue; }
                    recoveryBytes += recovered.Length;
                    if (recoveryBytes > TotalLimit) throw new IOException("Resolved presets exceeded the safe backup limit.");
                    var recovery = Entry(entry, recovered);
                    rescue.Add(recovery);
                    output.Add(prefix + "03 - Individual/" + Path.GetFileNameWithoutExtension(preset.Path) + "-" + fileNumber + ".zip", Zip(new[] { recovery }));
                }
                if (primary.Count != own.Count) notes.AppendLine("Some presets have circular dependencies; their originals are retained.");
                if (primary.Count > 0) output.Add(prefix + "01 - My presets.zip", Zip(primary));
                if (rescue.Count > 0) output.Add(prefix + "02 - Rescue presets.zip", Zip(rescue));
                foreach (Preset parent in resolved.Values.Where(p => p != null && bases.Contains(p.Path))) parents[parent.Path] = parent;
            }
            foreach (Preset parent in parents.Values)
            {
                total += parent.Original.Length;
                if (total > TotalLimit) throw new IOException("Preset bases exceeded the safe backup limit.");
                original.Add(Entry("Factory bases/" + original.Count + "/" + parent.Type + "/" + Path.GetFileName(parent.Path), parent.Original));
            }
            output.Add("Originals.zip", Zip(original));
            output.Add("Read me.txt", Encoding.UTF8.GetBytes(notes.ToString()));
            return output;
        }

        internal static PresetArchive Prepare(CleanupPlan plan, string destination, CancellationToken token)
        {
            if (!Relevant(plan)) return null;
            token.ThrowIfCancellationRequested();
            plan.AssertItems();
            if (plan.Consumed || plan.Scope.ApplicationRunning()) throw new IOException("Close the slicer and create a fresh review before securing profiles.");
            var archive = new PresetArchive(plan);
            var contents = archive.Build(token);
            try
            {
                destination = PathRules.Normalize(destination);
                archive.Folder = Path.Combine(destination, "Slicer Cleaner - Profile backups",
                    plan.Product.Id + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                plan.Scope.AssertModelDestination(archive.Folder);
                if (plan.Roots.Any(r => PathRules.Within(archive.Folder, r.Path) || PathRules.Within(r.Path, archive.Folder)))
                    throw new IOException("Choose a folder outside all reviewed slicer locations.");
                plan.Scope.Storage.EnsureDirectory(archive.Folder);
                using (plan.Scope.Storage.Lease(archive.Folder))
                    foreach (var entry in contents)
                    {
                        token.ThrowIfCancellationRequested();
                        string path = Path.Combine(archive.Folder, entry.Key.Replace('/', '\\'));
                        plan.Scope.AssertPath(path);
                        if (!PathRules.Within(path, archive.Folder)) throw new IOException("Invalid preset backup path.");
                        plan.Scope.Storage.EnsureDirectory(Path.GetDirectoryName(path));
                        plan.Scope.Storage.WriteNewFile(path, entry.Value);
                        FileStamp stamp = plan.Scope.Storage.FingerprintForCopy(path, token);
                        if (stamp.Length != entry.Value.Length || stamp.Hash != Hash(entry.Value))
                            throw new IOException("Preset backup verification failed: " + Path.GetFileName(path));
                        archive.Copies.Add(path, stamp);
                    }
            }
            catch (IOException error) { throw new PresetDestinationException(error); }
            catch (UnauthorizedAccessException error) { throw new PresetDestinationException(error); }
            catch (ArgumentException error) { throw new PresetDestinationException(error); }
            catch (System.ComponentModel.Win32Exception error) { throw new PresetDestinationException(error); }
            return archive;
        }

        internal static IDisposable Guard(CleanupPlan plan, CancellationToken token)
        {
            if (!Relevant(plan)) return null;
            PresetArchive archive = plan.SavedPresets ?? Prepare(plan, plan.Scope.Desktop, token);
            plan.SavedPresets = archive;
            IDisposable lease = plan.Scope.Storage.HoldRead(archive.Copies.Keys);
            try
            {
                foreach (var file in archive.Copies.Concat(archive.Sources))
                {
                    FileStamp current = plan.Scope.Storage.FingerprintForCopy(file.Key, token);
                    if (!file.Value.SameFile(current) || file.Value.Hash != current.Hash)
                        throw new IOException("A preset or its backup changed; cleanup stopped: " + Path.GetFileName(file.Key));
                }
                return lease;
            }
            catch { lease.Dispose(); throw; }
        }
    }
}
