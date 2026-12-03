using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;
namespace SlicerCleaner
{
    public static class RuntimeIsolation
    {
        public static void RequireProductionAccess()
        {
#if ISOLATED_TESTS || TESTER_BUILD
            throw new InvalidOperationException("This build cannot access real installations, native files, registry, processes, privileges, scheduled tasks or Windows restarts.");
#endif
        }
    }
    public abstract class ExecutionScope
    {
        internal SharedAliasLedger Aliases;
        internal bool DeletionStampMatches(FileStamp expected,FileStamp current){return Aliases==null?expected.SameFile(current):Aliases.Matches(expected,current);}
        public abstract IStorage Storage { get; }
        public abstract IPackageRuntime Packages {get;}
        public abstract string LocalData {get;}
        internal abstract string RoamingData {get;}
        internal abstract string Desktop {get;}
        protected abstract IEnumerable<string> CleanerLocations {get;}
        public void AssertCleanupIsolation(string path){
            foreach(string own in CleanerLocations)if(PathRules.Within(path,own)||PathRules.Within(own,path))throw new IOException("Slicer Cleaner application, logs and recovery storage cannot be cleanup targets.");
        }
        public virtual void AssertModelDestination(string path){AssertPath(path);PathRules.AssertNotManagedApplicationPayload(path);}
        public abstract bool IsFixture { get; }
        public abstract void AssertPath(string path);
        public abstract void AssertTarget(string path);
        public abstract bool ApplicationRunning();
        public virtual void AssertDeferredOwnership(DeferredJob job,System.Threading.CancellationToken token){}
        public virtual void AssertCurrentOwnership(CleanupPlan plan,System.Threading.CancellationToken token){}
        public virtual void TrackExecutable(string name) { }
        public abstract void AssertStore(IRegistrationStore store);
        public virtual TextWriter OpenAudit(string path) { AssertPath(path); return Storage.OpenText(path); }
    }
    public sealed class WindowsExecutionScope : ExecutionScope
    {
        private readonly IStorage Backend;
        private readonly Product Product;
        private readonly HashSet<string> ProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public override void TrackExecutable(string name) { RuntimeIsolation.RequireProductionAccess(); ProcessNames.Add(Path.GetFileNameWithoutExtension(name)); }
        public WindowsExecutionScope(Product product) { RuntimeIsolation.RequireProductionAccess(); Product = product; Backend = new WindowsStorage(); }
        public override IStorage Storage { get { return Backend; } }
        private IPackageRuntime PackageBackend;
        public override IPackageRuntime Packages {get {RuntimeIsolation.RequireProductionAccess();return PackageBackend??(PackageBackend=new WindowsPackageRuntime());}}
        public override string LocalData {get {RuntimeIsolation.RequireProductionAccess();return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);}}
        internal override string RoamingData {get {RuntimeIsolation.RequireProductionAccess();return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);}}
        internal override string Desktop {get {RuntimeIsolation.RequireProductionAccess();return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);}}
        protected override IEnumerable<string> CleanerLocations {get {RuntimeIsolation.RequireProductionAccess();return new[]{Path.GetDirectoryName(typeof(WindowsExecutionScope).Assembly.Location),Path.Combine(LocalData,"SlicerCleaner"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"SlicerCleaner")};}}
        public override void AssertModelDestination(string path){
            RuntimeIsolation.RequireProductionAccess();base.AssertModelDestination(path);
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows),temporary=Path.GetTempPath();
            if(PathRules.Within(path,windows)||PathRules.Within(path,temporary)||PathRules.Normalize(path).Split('\\').Any(c=>c.Equals("$Recycle.Bin",StringComparison.OrdinalIgnoreCase)))throw new IOException("Choose a permanent personal model folder outside Windows, Temp and Recycle Bin.");
        }
        public override bool IsFixture { get { return false; } }
        public override void AssertPath(string path) { RuntimeIsolation.RequireProductionAccess(); PathRules.Normalize(path); PathRules.AssertNoLinks(path); }
        public override void AssertTarget(string path) { AssertPath(path); AssertCleanupIsolation(path); PathRules.AssertRoot(path); }
        public override bool ApplicationRunning()
        {
            RuntimeIsolation.RequireProductionAccess();
            foreach (string name in Product.Executables.Select(Path.GetFileNameWithoutExtension).Concat(ProcessNames).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (Process process in Process.GetProcessesByName(name)) using (process) { if (!process.HasExited) return true; }
            return false;
        }
        public override void AssertDeferredOwnership(DeferredJob job,System.Threading.CancellationToken token){
            RuntimeIsolation.RequireProductionAccess();InventorySnapshot current=Discovery.ReadRegistrationInventory(token);
            if(!current.RegistrationsComplete)throw new IOException("Windows application ownership inventory is incomplete; automatic continuation blocked.");
            foreach(Registration entry in current.Raw){
                if(String.IsNullOrWhiteSpace(entry.InstallPath))continue;
                foreach(DeferredRoot root in job.Roots.Where(r=>r.Enabled)){
                    if(entry.Product!=null&&entry.Product.Id!=Product.Id&&(!root.UserConfirmedData||root.DataRule!=null)&&(root.Kind==RootKind.Data||root.Kind==RootKind.Temporary)&&ResidueDiscovery.SharedNamespace(Product,entry.Product,root.Path))throw new IOException("Another registered slicer now uses a reviewed shared data namespace; automatic cleanup blocked.");
                    bool overlap;try{overlap=PathRules.Within(entry.InstallPath,root.Path)||PathRules.Within(root.Path,entry.InstallPath);}catch(IOException){continue;}
                    if(overlap&&(entry.Product==null||entry.Product.Id!=Product.Id))throw new IOException("Another registered application now overlaps a reviewed cleanup root: "+entry.DisplayName);
                }
                DeferredRegistration previous=job.Registrations.FirstOrDefault(x=>x.Hive==entry.Hive&&x.View==entry.View&&String.Equals(x.SubKey,entry.SubKey,StringComparison.OrdinalIgnoreCase));
                if(previous!=null&&!entry.State().Matches(previous.Restore(Product,new WindowsRegistrationStore())))throw new IOException("A selected slicer registration changed after review. Automatic cleanup blocked.");
            }
        }
        public override void AssertCurrentOwnership(CleanupPlan plan,System.Threading.CancellationToken token){RuntimeIsolation.RequireProductionAccess();foreach(Registration entry in plan.Registrations){token.ThrowIfCancellationRequested();WindowsRegistrationStore.VerifyUnlinked(entry);}SafetyChecks.Ownership(plan,Discovery.ReadRegistrationInventory(token));}
        public override void AssertStore(IRegistrationStore store) { RuntimeIsolation.RequireProductionAccess(); if (!(store is WindowsRegistrationStore)) throw new IOException("Unexpected registry provider."); }
    }
    public sealed class VirtualExecutionScope : ExecutionScope
    {
        public readonly VirtualStorage Memory;
        public bool SimulateRunning;
        public Action<DeferredJob> DeferredOwnershipCheck;
        internal InventorySnapshot CurrentInventory;
        public override void AssertCurrentOwnership(CleanupPlan plan,System.Threading.CancellationToken token){
            token.ThrowIfCancellationRequested();if(CurrentInventory!=null)SafetyChecks.Ownership(plan,CurrentInventory);
            foreach(Registration entry in plan.Registrations){
                MemoryRegistrationStore registry=entry.Store as MemoryRegistrationStore;
                if(registry==null||registry.Scope!=this)throw new IOException("Unexpected simulation registry provider.");
                RegistrationState current=registry.Read(entry);
                if(current!=null&&!current.Matches(entry))throw new IOException("A selected application registration changed. Review before deleting any files.");
            }
        }
        public override void AssertDeferredOwnership(DeferredJob job,System.Threading.CancellationToken token){if(DeferredOwnershipCheck!=null)DeferredOwnershipCheck(job);}
        public VirtualExecutionScope(VirtualStorage storage) { Memory = storage; PackageBackend=new MemoryPackageRuntime(storage); }
        public readonly MemoryPackageRuntime PackageBackend;
        public override IPackageRuntime Packages {get{return PackageBackend;}}
        public override string LocalData {get{return VirtualStorage.Boundary+@"\AppData\Local";}}
        internal override string RoamingData {get{return VirtualStorage.Boundary+@"\AppData\Roaming";}}
        internal override string Desktop {get{return VirtualStorage.Boundary+@"\Desktop";}}
        protected override IEnumerable<string> CleanerLocations {get{return new[]{VirtualStorage.Boundary+@"\Programs\Slicer Cleaner",Path.Combine(LocalData,"SlicerCleaner"),VirtualStorage.Boundary+@"\ProgramData\SlicerCleaner"};}}
        public override IStorage Storage { get { return Memory; } }
        public override bool IsFixture { get { return true; } }
        public override void AssertPath(string path) { if (!PathRules.Within(path, VirtualStorage.Boundary)) throw new IOException("Simulator path outside memory boundary."); Memory.AssertNoLinks(path); }
        public override void AssertTarget(string path) { AssertPath(path); AssertCleanupIsolation(path); PathRules.AssertNotManagedApplicationPayload(path); if (PathRules.Same(path, VirtualStorage.Boundary)) throw new IOException("Simulator anchor is protected."); }
        public override bool ApplicationRunning() { return SimulateRunning; }
        public override void AssertStore(IRegistrationStore store) { MemoryRegistrationStore memory = store as MemoryRegistrationStore; if (memory == null || memory.Scope != this) throw new IOException("Only the matching in-memory registry is accepted."); }
    }
    public sealed class RegistrationState
    {
        public string DisplayName, InstallLocation, UninstallString, Publisher, DisplayIcon;
        public string DisplayVersion, BundleProviderKey, BundleCachePath, DremelComponents;
        public int Children, WindowsInstaller;
        public RegistrationState Clone() { return (RegistrationState)MemberwiseClone(); }
        public bool Matches(Registration entry) { return DisplayName == entry.DisplayName && InstallLocation == entry.OriginalLocation && UninstallString == entry.OriginalUninstall && Publisher == entry.Publisher && DisplayIcon == entry.DisplayIcon && WindowsInstaller == entry.WindowsInstaller && DisplayVersion==entry.DisplayVersion && BundleProviderKey==entry.BundleProviderKey && BundleCachePath==entry.BundleCachePath && Children == entry.ChildKeys && (Children==0||entry.Product!=null&&DremelComponentPolicy.Supports(entry.Product.Id)&&!String.IsNullOrEmpty(DremelComponents)&&DremelComponents==entry.DremelComponents); }
    }
    public interface IRegistrationStore { bool RemoveIfUnchanged(Registration entry); }
    public sealed class MemoryRegistrationStore : IRegistrationStore
    {
        public readonly VirtualExecutionScope Scope;
        private readonly Dictionary<string, RegistrationState> Entries = new Dictionary<string, RegistrationState>(StringComparer.OrdinalIgnoreCase);
        public MemoryRegistrationStore(VirtualExecutionScope scope) { Scope = scope; }
        public void Put(Registration entry) { Scope.AssertTarget(entry.InstallPath); Entries[entry.Location] = entry.State(); }
        public RegistrationState Read(Registration entry) { RegistrationState value; return Entries.TryGetValue(entry.Location, out value) ? value.Clone() : null; }
        public void Change(Registration entry, RegistrationState state) { Entries[entry.Location] = state.Clone(); }
        public bool RemoveIfUnchanged(Registration entry)
        {
            Scope.AssertTarget(entry.InstallPath); RegistrationState state;
            if (!Entries.TryGetValue(entry.Location, out state)) return false;
            if (!state.Matches(entry)) throw new IOException("Registration changed; preserved.");
            Entries.Remove(entry.Location); return true;
        }
    }
    public sealed class WindowsRegistrationStore : IRegistrationStore
    {
        [DllImport("ntdll.dll")] private static extern int NtDeleteKey(SafeRegistryHandle key);
        internal static void DeleteOpen(RegistryKey key){RuntimeIsolation.RequireProductionAccess();int status=NtDeleteKey(key.Handle);if(status<0)throw new IOException("Windows refused registration removal (NTSTATUS 0x"+status.ToString("X8")+").");}
        internal static void VerifyUnlinked(Registration entry){
            RuntimeIsolation.RequireProductionAccess();using(var lease=new RegistryKeyLease(entry,false))if(lease.Root!=null&&!Discovery.ReadState(lease.Root).Matches(entry))throw new IOException("A selected application registration changed; refresh review before cleaning.");
        }
        public bool RemoveIfUnchanged(Registration entry)
        {
            RuntimeIsolation.RequireProductionAccess();
            using(var lease=new RegistryKeyLease(entry,true))
            {
                RegistryKey current=lease.Root;if (current == null) return false;
                if (!Discovery.ReadState(current).Matches(entry)) throw new IOException("Registration changed or has child keys; preserved.");
                if(current.SubKeyCount>0)WindowsDremelComponents.Remove(current,entry);

                DeleteOpen(current);
                return true;
            }
        }
    }
}
