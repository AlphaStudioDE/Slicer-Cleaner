using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
namespace SlicerCleaner
{
    public sealed class RegistrationWitness
    {
        public Microsoft.Win32.RegistryHive Hive;public Microsoft.Win32.RegistryView View;
        public string SubKey;public RegistrationState State;
        internal string Key{get{return ((int)Hive)+"|"+((int)View)+"|"+(SubKey??"").ToUpperInvariant();}}
        internal static RegistrationWitness Capture(Registration r){return new RegistrationWitness{Hive=r.Hive,View=r.View,SubKey=r.SubKey,State=r.State().Clone()};}
        internal RegistrationWitness Copy(){return new RegistrationWitness{Hive=Hive,View=View,SubKey=SubKey,State=State.Clone()};}
        internal string Binding(){RegistrationState s=State;return AuthorizationBindings.Json(new object[]{(int)Hive,(int)View,SubKey,s.DisplayName,s.InstallLocation,s.UninstallString,s.Publisher,s.DisplayIcon,s.DisplayVersion,s.BundleProviderKey,s.BundleCachePath,s.DremelComponents,s.Children,s.WindowsInstaller});}
        internal bool Matches(Registration r){return Binding()==Capture(r).Binding();}
    }
    internal static class SafetyChecks
    {
        internal static string ProductRegistrationsBinding(CleanupPlan plan){return AuthorizationBindings.Json(new object[]{plan.ProductRegistrationsCaptured,plan.ProductRegistrations.OrderBy(w=>w.Key,StringComparer.Ordinal).Select(w=>w.Binding()).ToArray()});}
        internal static void CaptureProductRegistrations(CleanupPlan plan,InventorySnapshot inventory){
            foreach(var group in inventory.Raw.Where(r=>r.Product!=null&&r.Product.Id==plan.Product.Id).Select(RegistrationWitness.Capture).GroupBy(w=>w.Key)){
                if(group.Select(w=>w.Binding()).Distinct(StringComparer.Ordinal).Count()!=1)throw new IOException("Ambiguous product registration inventory; refresh before reviewing.");plan.ProductRegistrations.Add(group.First());
            }
            plan.ProductRegistrationsCaptured=true;
        }
        internal static void CopyProductRegistrations(CleanupPlan from,CleanupPlan to){to.ProductRegistrationsCaptured=from.ProductRegistrationsCaptured;to.ProductRegistrations.AddRange(from.ProductRegistrations.Select(w=>w.Copy()));}
        internal static void RootIdentity(RootTarget root,ExecutionScope scope){
            bool exists=scope.Storage.Exists(root.Path,!root.SingleFile);
            if(!root.Existed){if(exists)throw new IOException("A previously absent reviewed location appeared. Review again: "+root.Path);return;}
            if(!exists||root.Identity==null||!root.Identity.SameIdentity(scope.Storage.SnapshotIdentity(root.Path,!root.SingleFile)))throw new IOException("A reviewed location disappeared or was replaced. Review again: "+root.Path);
        }
        internal static void RootsUnchanged(CleanupPlan before,CleanupPlan after){
            foreach(RootTarget root in before.Roots){RootTarget current=after.Roots.Single(x=>PathRules.Same(x.Path,root.Path));if(root.Existed!=current.Existed||root.Existed&&(root.Identity==null||!root.Identity.SameIdentity(current.Identity)))throw new IOException("A location changed while safeguarding files; Windows uninstall blocked.");}
        }
        internal static bool ManagedOverlap(RootTarget root,InventorySnapshot inventory){
            return inventory.Installations.Where(i=>i.Package!=null).Any(i=>i.Package.PayloadPaths.Concat(i.Package.ExtraModels).Any(path=>PathRules.Within(root.Path,path)||PathRules.Within(path,root.Path)))||inventory.Raw.Any(r=>r.ManagedPackage&&!String.IsNullOrEmpty(r.InstallPath)&&(PathRules.Within(root.Path,r.InstallPath)||PathRules.Within(r.InstallPath,root.Path)));
        }
        internal static void Ownership(CleanupPlan plan,InventorySnapshot current){
            if(!current.RegistrationsComplete)throw new IOException("Windows application ownership could not be fully read. Refresh inventory before cleaning.");
            bool packages=CleanupWorkflow.Active(plan).Length>0;
            if(plan.ProductRegistrationsCaptured){
                bool shared=packages||plan.Roots.Any(r=>r.Enabled&&(r.Kind==RootKind.Data||r.Kind==RootKind.Temporary));var known=plan.ProductRegistrations.ToDictionary(w=>w.Key,StringComparer.Ordinal);
                foreach(Registration currentProduct in current.Raw){
                    RegistrationWitness previous;bool wasKnown=known.TryGetValue(RegistrationWitness.Capture(currentProduct).Key,out previous);bool isProduct=currentProduct.Product!=null&&currentProduct.Product.Id==plan.Product.Id;if(!wasKnown&&!isProduct)continue;
                    bool overlap=!String.IsNullOrWhiteSpace(currentProduct.InstallPath)&&plan.Roots.Where(r=>r.Enabled||packages).Any(r=>PathRules.Within(r.Path,currentProduct.InstallPath)||PathRules.Within(currentProduct.InstallPath,r.Path));
                    if((shared||overlap)&&(!wasKnown||!previous.Matches(currentProduct)))throw new IOException("A slicer version was installed or changed after review. Refresh all versions before cleaning shared data.");
                }
            }
            foreach(RootTarget root in plan.Roots.Where(r=>r.Enabled||packages))foreach(Registration other in current.Raw.Where(r=>!String.IsNullOrWhiteSpace(r.InstallPath))){
                bool same=other.Product!=null&&other.Product.Id==plan.Product.Id;
                if(!same&&other.Product!=null&&(!root.UserConfirmedData||root.DataRule!=null)&&(root.Kind==RootKind.Data||root.Kind==RootKind.Temporary)&&ResidueDiscovery.SharedNamespace(plan.Product,other.Product,root.Path))throw new IOException("Another registered slicer uses a reviewed shared data namespace. Refresh inventory before cleaning.");
                if(root.Kind!=RootKind.ManagedPayload&&other.ManagedPackage&&(PathRules.Within(root.Path,other.InstallPath)||PathRules.Within(other.InstallPath,root.Path)))throw new IOException("Windows now owns this payload; direct cleanup blocked: "+other.DisplayName);
                if(!same&&(PathRules.Within(root.Path,other.InstallPath)||PathRules.Within(other.InstallPath,root.Path)))throw new IOException("Another registered application overlaps a reviewed location: "+other.DisplayName);
            }
            foreach(Registration old in plan.Registrations){Registration now=current.Raw.FirstOrDefault(r=>r.Hive==old.Hive&&r.View==old.View&&String.Equals(r.SubKey,old.SubKey,StringComparison.OrdinalIgnoreCase));if(now!=null&&!now.State().Matches(old))throw new IOException("A selected application registration changed. Review before deleting any files.");}
        }
    }
    internal sealed class NativeReadLease:IDisposable
    {
        private readonly List<IDisposable> Holds=new List<IDisposable>();
        internal NativeReadLease(IEnumerable<string> files){
            RuntimeIsolation.RequireProductionAccess();try{
                string[] paths=files.Select(PathRules.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();if(paths.Length>20000)throw new IOException("Too many protected copies to hold safely in one Windows transaction.");
                foreach(string parent in paths.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase))Holds.Add(new NativeFiles.DirectoryChainLease(parent));
                foreach(string path in paths){PathRules.AssertNoLinks(path);Holds.Add(new SafeFileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read));}
            }catch{Dispose();throw;}
        }
        public void Dispose(){for(int i=Holds.Count-1;i>=0;i--)Holds[i].Dispose();Holds.Clear();}
    }
}
