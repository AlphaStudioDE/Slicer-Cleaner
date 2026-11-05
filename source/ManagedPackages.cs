using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
namespace SlicerCleaner
{
    public enum PackageKind { Msi, Msix }
    public sealed class ManagedPackage
    {
        public PackageKind Kind;
        public string Id, Name, Publisher, Version, UserSid, Family, ProductId, ManifestHash;
        public int Context;
        public string[] PayloadPaths=new string[0], ExtraModels=new string[0];
        public string[] ExecutableNames=new string[0], BundleDependents=new string[0];
        public string DataPath;
        public bool Framework, Resource, NonRemovable, Bundle, ProtectionComplete=true;
        public string ProtectionError;
        public string Key { get { return Kind+"|"+Id+"|"+Context+"|"+UserSid; } }

        public string Binding(){return new JavaScriptSerializer().Serialize(new object[]{(int)Kind,Id,Name,Publisher,Version,UserSid,Family,ProductId,ManifestHash,Context,Ordered(PayloadPaths),Ordered(ExtraModels),Ordered(ExecutableNames),Ordered(BundleDependents),DataPath,Framework,Resource,NonRemovable,Bundle,ProtectionComplete,ProtectionError});}
        private static string[] Ordered(string[] values){return values==null?null:values.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x,StringComparer.Ordinal).ToArray();}
    }
    public sealed class PackageOutcome { public bool Removed, RebootRequired; public int Code; public string Message; }
    public interface IPackageRuntime
    {
        string CurrentUser {get;}
        bool Virtual {get;}
        ManagedPackage[] Inventory(CancellationToken token);
        ManagedPackage Lookup(ManagedPackage expected,CancellationToken token);
        PackageOutcome Remove(ManagedPackage expected);
    }
    public sealed class MemoryPackageRuntime : IPackageRuntime
    {
        private readonly VirtualStorage Storage;
        public readonly List<ManagedPackage> Records=new List<ManagedPackage>();
        public Action<ManagedPackage> OnRemove,AfterRemoval;
        public int Calls, OutcomeCode;
        public bool RemainInstalled;
        public string CurrentUser {get{return "S-1-5-21-100-200-300-1001";}}
        public bool Virtual {get{return true;}}
        public MemoryPackageRuntime(VirtualStorage storage){Storage=storage;}
        private static ManagedPackage Clone(ManagedPackage p){return new JavaScriptSerializer().Deserialize<ManagedPackage>(new JavaScriptSerializer().Serialize(p));}
        public ManagedPackage[] Inventory(CancellationToken token){token.ThrowIfCancellationRequested();return Records.Select(Clone).ToArray();}
        public ManagedPackage Lookup(ManagedPackage p,CancellationToken token){token.ThrowIfCancellationRequested();ManagedPackage found=Records.SingleOrDefault(x=>x.Key==p.Key);return found==null?null:Clone(found);}
        public PackageOutcome Remove(ManagedPackage p){
            Calls++;if(OnRemove!=null)OnRemove(p);
            if(OutcomeCode==0||OutcomeCode==3010){foreach(string path in p.PayloadPaths.Concat(p.ExtraModels).Concat(new[]{p.DataPath}).Where(x=>x!=null).Distinct(StringComparer.OrdinalIgnoreCase))Storage.SimulateInstallerRemoval(path);if(!RemainInstalled){Records.RemoveAll(x=>x.Key==p.Key);if(AfterRemoval!=null)AfterRemoval(p);}}
            return new PackageOutcome{Removed=OutcomeCode==0||OutcomeCode==3010,RebootRequired=OutcomeCode==3010,Code=OutcomeCode,Message="Simulated Windows package operation"};
        }
    }
    public static class ManagedIdentity
    {
        public static bool FamilyName(string name){return name!=null&&Regex.IsMatch(name,@"^[A-Za-z0-9][A-Za-z0-9.-]{2,100}_[a-z0-9]{13}$",RegexOptions.CultureInvariant);}
        public static Product FamilyProduct(string family){
            if(!FamilyName(family))return null;string name=family.Substring(0,family.LastIndexOf('_'));
            Product[] matches=Catalog.All.Where(p=>p.CanClean&&name.Split('.').Concat(new[]{name}).Any(n=>ResidueDiscovery.IdentityValue(p,n))).ToArray();
            return matches.Length==1?matches[0]:null;
        }
        public static Product Product(ManagedPackage p){
            Product direct=Catalog.Match(p.Name);if(direct==null&&p.Kind==PackageKind.Msix)direct=FamilyProduct(p.Family);
            return direct!=null&&direct.CanClean&&ProductIdentity.PublisherMatches(direct,p.Publisher)?direct:null;
        }
        public static void Validate(ManagedPackage p,Product product,ExecutionScope scope){
            if(p==null||p.PayloadPaths==null||p.ExtraModels==null||p.ExecutableNames==null||p.BundleDependents==null||!Enum.IsDefined(typeof(PackageKind),p.Kind)||scope.Packages.Virtual!=scope.IsFixture||p.ProductId!=product.Id||Product(p)!=product||p.Framework||p.Resource||p.NonRemovable)throw new IOException("Unapproved package/product identity.");
            if(p.UserSid!=scope.Packages.CurrentUser)throw new IOException("Package belongs to a different Windows user.");
            if(p.Kind==PackageKind.Msi){Guid guid;if(!Guid.TryParseExact(p.Id,"B",out guid)||!new[]{1,2,4}.Contains(p.Context))throw new IOException("Invalid MSI product/context.");}
            else {
                if(!FamilyName(p.Family)||!Regex.IsMatch(p.Id??"",@"^[A-Za-z0-9.-]+_\d+\.\d+\.\d+\.\d+_(?:x64|x86|arm64|arm|neutral)_[A-Za-z0-9.~\-]*_[a-z0-9]{13}$"))throw new IOException("Invalid MSIX full identity.");
                string[] parts=p.Id.Split('_');if(parts[0]+"_"+parts[parts.Length-1]!=p.Family)throw new IOException("MSIX family mismatch.");
                if(parts[1]!=p.Version||p.Bundle!=(parts[3]=="~"))throw new IOException("MSIX version/bundle mismatch.");
                string expected=Path.Combine(scope.LocalData,@"Packages\"+p.Family);if(p.DataPath==null||!PathRules.Same(expected,p.DataPath))throw new IOException("MSIX data path mismatch.");
            }
            if(p.PayloadPaths.Length==0||p.PayloadPaths.Any(String.IsNullOrWhiteSpace))throw new IOException("Package payload location unavailable; model protection cannot be completed.");
            foreach(string path in p.PayloadPaths.Concat(p.ExtraModels))scope.AssertCleanupIsolation(path);
            foreach(string path in p.PayloadPaths){scope.AssertPath(path);if(p.Kind==PackageKind.Msi)scope.AssertTarget(path);if(path.Length<=3)throw new IOException("Invalid package payload root.");}
        }
        public static void AssertPayload(RootTarget root,ExecutionScope scope){
            Validate(root.Package,root.Product,scope);
            if(!root.Package.PayloadPaths.Concat(root.Package.ExtraModels).Any(p=>PathRules.Same(p,root.Path)))throw new IOException("Protection root is not bound to the selected package.");
            scope.AssertPath(root.Path);
            scope.AssertCleanupIsolation(root.Path);
        }
        private static bool MsiRegistrationKeyMatches(Registration r,ManagedPackage package,Product product){
            string prefix=Discovery.UninstallKey+"\\";
            if(String.IsNullOrEmpty(r.SubKey)||!r.SubKey.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
            string leaf=r.SubKey.Substring(prefix.Length);
            if(leaf.Length==0||leaf.Contains('\\'))return false;
            if(String.Equals(leaf,package.Id,StringComparison.OrdinalIgnoreCase))return true;
            if(r.WindowsInstaller!=0||r.ChildKeys!=0||!product.Matches(leaf)||String.IsNullOrEmpty(r.OriginalUninstall)||r.OriginalUninstall.Any(Char.IsControl))return false;
            return Regex.IsMatch(r.OriginalUninstall.Trim(),@"^msiexec(?:\.exe)?\s+/(?:i|x)\s*"+Regex.Escape(package.Id)+@"(?:\s+AI_UNINSTALLER_CTP=1)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        private static bool MsiRegistrationMatches(Installation item,ManagedPackage package,Product product){
            Registration r=item.Registration;
            if(item.Package!=null||r==null||!r.ManagedPackage||item.Product!=product||r.Product!=product||
                !product.Matches(r.DisplayName)||!String.Equals(r.Publisher,package.Publisher,StringComparison.OrdinalIgnoreCase)||
                String.IsNullOrEmpty(r.DisplayVersion)||r.DisplayVersion!=package.Version||
                (package.Context==4?r.Hive!=Microsoft.Win32.RegistryHive.LocalMachine:r.Hive!=Microsoft.Win32.RegistryHive.CurrentUser)||
                !MsiRegistrationKeyMatches(r,package,product))return false;
            try{
                return r.InstallPath==null?String.IsNullOrWhiteSpace(r.OriginalLocation):package.PayloadPaths.Any(path=>PathRules.Same(r.InstallPath,path));
            }catch(IOException){return false;}catch(ArgumentException){return false;}
        }
        public static void Attach(InventorySnapshot inventory,IPackageRuntime runtime,CancellationToken token){
            ManagedPackage[] packages=runtime.Inventory(token);
            WindowsPackageRuntime native=runtime as WindowsPackageRuntime;if(native!=null)inventory.Notes.AddRange(native.Warnings);
            foreach(ManagedPackage package in packages){
                token.ThrowIfCancellationRequested();Product product=Product(package);if(product==null)continue;package.ProductId=product.Id;
                Installation[] registrations=package.Kind==PackageKind.Msi?inventory.Installations.Where(i=>MsiRegistrationMatches(i,package,product)).ToArray():new Installation[0];
                Installation existing=inventory.Installations.FirstOrDefault(i=>i.Package!=null&&i.Product==product&&i.Package.Key==package.Key)??registrations.FirstOrDefault();
                if(existing!=null){
                    existing.Package=package;existing.InstallPath=package.PayloadPaths.FirstOrDefault();existing.Description=package.Kind+": Windows uninstall + automatic residue cleanup; protected-file recovery before removal";
                    foreach(Installation duplicate in registrations.Where(i=>i!=existing))inventory.Installations.Remove(duplicate);
                }else inventory.Installations.Add(new Installation{Product=product,Package=package,InstallPath=package.PayloadPaths.FirstOrDefault(),Description=package.Kind+": Windows uninstall + automatic residue cleanup; "+(package.Context==4?"machine installation":"current Windows user")});
            }
            BootstrapRegistrations.Attach(inventory);
        }
        public static void FindOrphans(InventorySnapshot inventory,ExecutionScope scope,CancellationToken token){
            string parent=Path.Combine(inventory.Bases["Local"],"Packages");if(!scope.Storage.Exists(parent,true))return;scope.AssertPath(parent);
            string[] entries=scope.Storage.Entries(parent).Take(10001).ToArray();if(entries.Length>10000)throw new IOException("Package-family discovery limit reached.");
            foreach(string path in entries){
                token.ThrowIfCancellationRequested();Product p=FamilyProduct(Path.GetFileName(path));if(p==null||inventory.Installations.Any(i=>i.Package!=null&&i.Package.Family==Path.GetFileName(path)))continue;
                try{scope.AssertTarget(path);if(!scope.Storage.Exists(path,true))continue;
                    if(!new[]{"LocalState","LocalCache","TempState","RoamingState","Settings","SystemAppData"}.Any(n=>scope.Storage.Exists(Path.Combine(path,n),true)))continue;
                    if(inventory.Installations.Any(i=>i.Product==p&&i.OrphanFamilyPath!=null&&PathRules.Same(i.OrphanFamilyPath,path)))continue;
                    inventory.Installations.Add(new Installation{Product=p,DataOnly=true,OrphanFamilyPath=path,Description="Orphan MSIX family data; no package removal needed"});
                }catch(Exception ex){inventory.Notes.Add("Package-family residue preserved: "+path+" | "+ex.Message);}
            }
        }
    }
}
