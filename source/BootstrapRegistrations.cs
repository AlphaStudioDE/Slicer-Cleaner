using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace SlicerCleaner {
    internal static class BootstrapRegistrations {
        private static bool DependencyMatches(Registration r,ManagedPackage package){
            Guid provider;
            return package.Context==4&&r.Hive==Microsoft.Win32.RegistryHive.LocalMachine&&Guid.TryParseExact(r.BundleProviderKey,"B",out provider)&&
                package.BundleDependents!=null&&package.BundleDependents.Any(v=>String.Equals(v,provider.ToString("B"),StringComparison.OrdinalIgnoreCase));
        }

        private static bool SparseDependencyMatches(Registration r,ManagedPackage package){
            if(r==null||package==null||package.Kind!=PackageKind.Msi||package.Context!=4||r.Hive!=Microsoft.Win32.RegistryHive.LocalMachine||
                r.ManagedPackage||r.WindowsInstaller!=0||r.ChildKeys!=0||r.Product==null||r.Product.Id!=package.ProductId||!r.Product.Matches(r.DisplayName)||
                !RegistryKeyLease.ValidEntry(r)||!ProductIdentity.PublisherMatches(r.Product,package.Publisher)||
                package.PayloadPaths==null||package.PayloadPaths.Length!=1||!Discovery.DedicatedLeaf(r.Product,package.PayloadPaths[0])||
                !String.IsNullOrEmpty(r.Publisher)||!String.IsNullOrEmpty(r.DisplayVersion)||!String.IsNullOrEmpty(r.BundleProviderKey)||
                !String.IsNullOrEmpty(r.BundleCachePath)||!String.IsNullOrEmpty(r.OriginalUninstall)||!String.IsNullOrEmpty(r.OriginalLocation)||
                !String.IsNullOrEmpty(r.DisplayIcon)||!String.IsNullOrEmpty(r.DremelComponents))return false;
            Guid provider;
            if(!Guid.TryParseExact(Path.GetFileName(r.SubKey),"B",out provider)||package.BundleDependents==null||
                !package.BundleDependents.Any(v=>String.Equals(v,provider.ToString("B"),StringComparison.OrdinalIgnoreCase)))return false;
            return r.InstallPath==null||PathRules.Same(r.InstallPath,package.PayloadPaths[0]);
        }
        internal static bool Matches(Registration r,ManagedPackage package){
            try{
                Guid provider;
                if(SparseDependencyMatches(r,package))return true;
                if(r==null||package==null||package.Kind!=PackageKind.Msi||r.ManagedPackage||r.Product==null||r.Product.Id!=package.ProductId||
                    !r.Product.Matches(r.DisplayName)||!ProductIdentity.PublisherMatches(r.Product,r.Publisher)||
                    String.IsNullOrEmpty(r.DisplayVersion)||(r.DisplayVersion!=package.Version&&!DependencyMatches(r,package))||
                    !Guid.TryParseExact(r.BundleProviderKey,"B",out provider)||
                    !String.Equals(Path.GetFileName(r.SubKey),r.BundleProviderKey,StringComparison.OrdinalIgnoreCase)||
                    String.IsNullOrWhiteSpace(r.BundleCachePath))return false;
                string cache=PathRules.Normalize(r.BundleCachePath),parent=Path.GetDirectoryName(cache);
                if(!String.Equals(Path.GetFileName(parent),r.BundleProviderKey,StringComparison.OrdinalIgnoreCase)||
                    !String.Equals(Path.GetFileName(Path.GetDirectoryName(parent)),"Package Cache",StringComparison.OrdinalIgnoreCase)||
                    !Path.GetExtension(cache).Equals(".exe",StringComparison.OrdinalIgnoreCase))return false;
                string command="^\""+Regex.Escape(cache)+"\"\\s+/(?:uninstall|modify)(?:\\s+/(?:quiet|norestart))*$";
                return !String.IsNullOrEmpty(r.OriginalUninstall)&&!r.OriginalUninstall.Any(Char.IsControl)&&Regex.IsMatch(r.OriginalUninstall.Trim(),command,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            }catch(IOException){return false;}catch(ArgumentException){return false;}
        }
        internal static void Attach(InventorySnapshot inventory){
            foreach(Installation wrapper in inventory.Installations.Where(i=>i.Package==null&&i.Registration!=null).ToArray()){
                Registration r=wrapper.Registration;
                Installation[] owners=inventory.Installations.Where(i=>i.Package!=null&&i.Package.ProtectionComplete&&i.Package.PayloadPaths.Length==1&&i.Product==wrapper.Product&&Matches(r,i.Package))
                    .GroupBy(i=>i.Package.Key).Select(g=>g.First()).ToArray();
                if(owners.Length!=1)continue;
                if(!SparseDependencyMatches(r,owners[0].Package)){
                    string cache;
                    try{cache=PathRules.Normalize(r.BundleCachePath);}catch(IOException){continue;}
                    if(!inventory.Bases.Where(b=>b.Key=="ProgramData"||b.Key=="Local").Any(b=>PathRules.Within(cache,Path.Combine(b.Value,"Package Cache",r.BundleProviderKey))))continue;
                }
                Installation owner=owners[0];string path=owner.Package.PayloadPaths[0];
                if(!Discovery.DedicatedLeaf(owner.Product,path)||r.InstallPath!=null&&!PathRules.Same(r.InstallPath,path))continue;
                r.InstallPath=path;r.BootstrapPackage=owner.Package;owner.RelatedRegistrations.Add(r);
                inventory.Installations.Remove(wrapper);
                inventory.Notes.Add("The "+wrapper.Product.Name+" installer bootstrap registration is linked to its verified MSI version or Windows Installer dependency provider. It is removed only after confirmed Windows uninstall; shared prerequisites and Windows installer caches remain Windows-managed.");
            }
        }
    }
}
