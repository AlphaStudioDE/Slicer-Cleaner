using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
namespace SlicerCleaner
{
    public sealed class DataLocation {
        public string Base { get; set; } public string Relative { get; set; }
        public string Evidence { get; set; } public string Source { get; set; }
        public string[] Areas { get; set; } public string[] Files { get; set; }
        public string[] Conflicts { get; set; }
    }
    public sealed class AutomaticRule {
        public string[] Namespaces { get; set; } public string[] VendorContainers { get; set; }
        public string[] IdentityKeys { get; set; } public string[] MarkerFiles { get; set; }
        public string[] RegistryKeys { get; set; } public string[] Bases { get; set; }
        public string[] ProfileNamespaces { get; set; }
        public bool VersionChildren { get; set; } public bool InstallIniFiles { get; set; }
        public string Reference { get; set; } public string Evidence { get; set; }
    }
    public sealed class Product
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string[] Aliases { get; set; }
        public string Family { get; set; }
        public string[] Executables { get; set; }
        public DataLocation[] Data { get; set; }
        public string[] Publishers { get; set; }
        public string Source { get; set; }
        public string Coverage { get; set; }
        public string Notes { get; set; }
        public AutomaticRule Automatic { get; set; }
        public bool RequireMetadataProof { get; set; }
        public bool AllowMissingRegistrationPublisher { get; set; }
        public string[] FolderAliases { get; set; }
        public string[] UninstallIconNames { get; set; }
        public string[] UnregisteredExecutableHashes { get; set; }
        public string[] RegistrationExecutableHashes { get; set; }
        public string[] RegistrationPublisherExceptions { get; set; }
        public bool CanClean { get { return Family == "Orca" || Family == "Prusa" || Family == "Cura" || Family == "Win32"; } }
        public bool Matches(string display)
        {
            if (String.IsNullOrWhiteSpace(display) || display.Any(c => Char.IsControl(c))) return false;
            return Aliases.Any(alias => Regex.IsMatch(display.Trim(), "^" + Regex.Escape(alias) + @"(?:\s+(?:(?:version\s+|[-–]\s+)?v?\d+(?:\.\d+)*(?:[-+._][a-z0-9.-]+)?(?:\s+(?:alpha|beta|rc|nightly|dev|x64|x86|64-bit|32-bit)(?:[ ._-]?\d+)?)?(?:\s*\((?:x64|x86|64-bit|32-bit)\))?|(?:alpha|beta|rc|nightly)(?:[ ._-]?\d+(?:\.\d+)*)?))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }
        public override string ToString() { return Name + " - " + Coverage; }
    }
    public sealed class CatalogDocument { public int Schema { get; set; } public string ReviewedOn { get; set; } public string Scope { get; set; } public Product[] Products { get; set; } }
    public static class Catalog
    {
        private static readonly CatalogDocument Data = Load();
        public static IEnumerable<Product> All { get { return Data.Products; } }
        public static string ReviewedOn { get { return Data.ReviewedOn; } }
        public static Product Get(string id) { return All.Single(x => x.Id == id); }
        public static Product Match(string display)
        {
            Product[] matches = All.Where(x => x.Category != "Web / embedded" && x.Matches(display)).ToArray();

            Product[] exact = matches.Where(x => x.Aliases.Any(a => String.Equals(a, display == null ? null : display.Trim(), StringComparison.OrdinalIgnoreCase))).ToArray();
            if (exact.Length == 1) return exact[0];
            return matches.Length == 1 ? matches[0] : null;
        }
        private static CatalogDocument Load()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SlicerCleaner.Catalog.json"))
            using (StreamReader reader = new StreamReader(stream))
            {
                CatalogDocument doc = new JavaScriptSerializer().Deserialize<CatalogDocument>(reader.ReadToEnd());
                if (doc.Schema != 3 || doc.Products == null || doc.Products.Length < 20) throw new IOException("Invalid embedded catalog.");
                HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Product p in doc.Products)
                {
                    Uri uri;
                    if (!ids.Add(p.Id) || !Regex.IsMatch(p.Id, "^[a-z0-9-]+$") || p.Aliases == null || p.Aliases.Length == 0 || !Uri.TryCreate(p.Source, UriKind.Absolute, out uri) || uri.Scheme != "https") throw new IOException("Invalid product identity/source.");
                    if (p.CanClean && ((p.Executables.Length == 0 && !p.RequireMetadataProof) || p.Publishers.Length == 0)) throw new IOException("Missing cleanup identity evidence.");
                    foreach(string name in p.UninstallIconNames??new string[0])if(Path.GetFileName(name)!=name||!name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid uninstall icon hint.");
                    foreach(string proof in (p.UnregisteredExecutableHashes??new string[0]).Concat(p.RegistrationExecutableHashes??new string[0])){string[] fields=proof.Split('|');if(fields.Length!=2||!p.Executables.Contains(fields[0],StringComparer.OrdinalIgnoreCase)||!Regex.IsMatch(fields[1],"^[A-F0-9]{64}$"))throw new IOException("Invalid reviewed executable proof.");}
                    if(p.AllowMissingRegistrationPublisher&&(!p.CanClean||p.Executables.Length==0||!p.RequireMetadataProof&&(p.RegistrationExecutableHashes??new string[0]).Length==0))throw new IOException("Missing-publisher policy requires exact executable metadata or reviewed bytes.");
                    if((p.RegistrationPublisherExceptions??new string[0]).Any(v=>String.IsNullOrWhiteSpace(v)||v.Length>200||v.Any(Char.IsControl))||((p.RegistrationPublisherExceptions??new string[0]).Length>0&&(!p.RequireMetadataProof||p.Executables.Length==0)))throw new IOException("Placeholder publisher policy requires independent exact main PE metadata.");
                    if (p.CanClean && p.Automatic == null) throw new IOException("Missing automatic discovery rule.");
                    if (p.Automatic != null) {
                        if(p.Automatic.Bases.Any(b=>!new[]{"Roaming","Local","LocalLow","ProgramData","Temp","Programs64","Programs32","UserPrograms"}.Contains(b)))throw new IOException("Invalid automatic data base.");
                        foreach(string key in p.Automatic.RegistryKeys)if(!key.StartsWith(@"Software\",StringComparison.OrdinalIgnoreCase)||key.Split('\\').Any(c=>c.Length==0||c==".."||c=="."||c.IndexOfAny(new[]{':','/','*','?'})>=0))throw new IOException("Invalid scoped registry probe.");
                        foreach(string marker in p.Automatic.MarkerFiles)if(Path.GetFileName(marker)!=marker)throw new IOException("Invalid automatic marker.");
                        foreach (string relative in p.Automatic.Namespaces.Concat(p.Automatic.ProfileNamespaces)) {
                            if (Path.IsPathRooted(relative) || relative.Split('\\').Any(c => c == ".." || c.Length == 0 || c.IndexOfAny(new[]{':','/','*','?'}) >= 0)) throw new IOException("Unsafe automatic probe.");
                            PathRules.Normalize(@"C:\Validation\" + relative);
                        }
                    }
                    foreach (string executable in p.Executables) if (Path.GetFileName(executable) != executable || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid executable identity.");
                    foreach (DataLocation d in p.Data) {
                        if (!new[] { "Roaming", "Local", "Temp", "ProgramData" }.Contains(d.Base) || String.IsNullOrWhiteSpace(d.Relative) || Path.IsPathRooted(d.Relative) || d.Relative.Split('\\').Any(c => c.Length < 2 || c == ".." || c == "." || c.IndexOfAny(new[]{':','/','*','?'}) >= 0) || String.IsNullOrWhiteSpace(d.Source)) throw new IOException("Invalid or unsourced data namespace.");
                        PathRules.Normalize(@"C:\Validation\" + d.Relative);
                    }
                }
                return doc;
            }
        }
    }
}
