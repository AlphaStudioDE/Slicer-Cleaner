using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
namespace SlicerCleaner
{
    public sealed class DeferredRoot
    {
        public string Path,Evidence,ShortcutProofHash; public RootKind Kind;public bool SingleFile,Enabled,Complete,Existed;
        public FileStamp Identity;public DataLocation DataRule;public string[] VerifiedApplications;
        public ManagedPackage Package;
        public List<DeferredFile> Files=new List<DeferredFile>(); public List<DirectoryStamp> Directories=new List<DirectoryStamp>();
        public List<EvidenceFile> AutomaticProof=new List<EvidenceFile>();public bool UserConfirmedData;
    }
    public sealed class DeferredFile {public string Path;public FileStamp Stamp;public bool Keep;}
    public sealed class DeferredSaved {public string Path,Hash;public long Bytes;public FileStamp Stamp;}
    public sealed class DeferredRegistration
    {
        public RegistryHive Hive;public RegistryView View;public string SubKey,DisplayName,InstallPath,OriginalLocation,OriginalUninstall,Publisher,DisplayIcon,DisplayVersion,BundleProviderKey,BundleCachePath,DremelComponents;public int WindowsInstaller,ChildKeys;public ManagedPackage BootstrapPackage;
        internal Registration Restore(Product p,IRegistrationStore store){return new Registration{Product=p,Store=store,Hive=Hive,View=View,SubKey=SubKey,DisplayName=DisplayName,InstallPath=InstallPath,OriginalLocation=OriginalLocation,OriginalUninstall=OriginalUninstall,Publisher=Publisher,DisplayIcon=DisplayIcon,WindowsInstaller=WindowsInstaller,ChildKeys=ChildKeys,DremelComponents=DremelComponents,DisplayVersion=DisplayVersion,BundleProviderKey=BundleProviderKey,BundleCachePath=BundleCachePath,BootstrapPackage=BootstrapPackage};}
    }
    public sealed class DeferredJob
    {
        public string Version="2.6",Id=Guid.NewGuid().ToString("N"),ProductId,UserSid,BootId,WorkerHash,ConfigHash,ModelDestination;
        public DateTime CreatedUtc,ExpiresUtc;public bool SecureModels,RestartConsent;
        public List<DeferredRoot> Roots=new List<DeferredRoot>();
        public List<ManagedPackage> Packages=new List<ManagedPackage>();
        public List<DeferredSaved> Saved=new List<DeferredSaved>();
        public List<DeferredRegistration> Registrations=new List<DeferredRegistration>();
        public List<RegistrationWitness> ProductRegistrations=new List<RegistrationWitness>();public bool ProductRegistrationsCaptured;
    }
    public interface IDeferredRuntime
    {
        string UserSid{get;} string BootId{get;} DateTime UtcNow{get;}
        void Stage(DeferredJob job); DeferredJob Load(string id); bool Claim(string id);
        void Finish(string id,string report);void Restart();void Cancel(string id);
    }
    public sealed class MemoryDeferredRuntime:IDeferredRuntime
    {
        public string Sid="S-1-5-21-virtual-user",Boot="boot-1";public DateTime Time=DateTime.UtcNow;
        public bool FailStage,FailRestart;public int Stages,Restarts,Claims,Finishes,Cancels;
        public string Report;private readonly Dictionary<string,string> Jobs=new Dictionary<string,string>();private readonly HashSet<string> Claimed=new HashSet<string>();private readonly HashSet<string> Finished=new HashSet<string>();
        public string UserSid{get{return Sid;}}public string BootId{get{return Boot;}}public DateTime UtcNow{get{return Time;}}
        public void Stage(DeferredJob job){if(FailStage)throw new IOException("Simulated protected queue/task failure");Jobs.Add(job.Id,DeferredCleanup.Json.Serialize(job));Stages++;}
        public DeferredJob Load(string id){string json;if(!Jobs.TryGetValue(id,out json))throw new IOException("No authorized pending job");return DeferredCleanup.Json.Deserialize<DeferredJob>(json);}
        public bool Claim(string id){if(!Jobs.ContainsKey(id))throw new IOException("Missing job");bool claimed=Claimed.Add(id);if(claimed)Claims++;return claimed;}
        public void Finish(string id,string report){Report=report;if(Finished.Add(id))Finishes++;}
        public void Restart(){if(FailRestart)throw new IOException("Simulated restart refused");Restarts++;}
        public void Cancel(string id){if(!Jobs.ContainsKey(id))throw new IOException("Missing job");Claimed.Add(id);Cancels++;}
    }
    public sealed class RestartEligibleException:IOException {public RestartEligibleException(string text):base(text){}}
    public static class DeferredCleanup
    {
        internal static JavaScriptSerializer Json{get{return new JavaScriptSerializer{MaxJsonLength=64*1024*1024,RecursionLimit=100};}}
        private static T Clone<T>(T value){return Json.Deserialize<T>(Json.Serialize(value));}
        public static bool IsRetryable(Exception ex){
            if(ex is RestartEligibleException||ex is UnauthorizedAccessException)return true;
            var win=ex as System.ComponentModel.Win32Exception;int code=win!=null?win.NativeErrorCode:ex.HResult&65535;
            return code==5||code==32||code==33||ex.Message=="Virtual file locked."||ex.Message=="Simulated access denied.";
        }
        public static bool HasPending(CleanupPlan plan){return plan!=null&&plan.Roots.Any(r=>r.Enabled&&r.Existed&&!r.Complete&&r.Identity!=null&&r.RetryAfterRestart);}
        public static DeferredJob Capture(CleanupPlan plan,bool secure,string destination){
            if(plan==null||plan.Scope==null||plan.Consumed||DateTime.UtcNow-plan.CreatedUtc>TimeSpan.FromMinutes(20)||plan.CreatedUtc>DateTime.UtcNow.AddMinutes(1))throw new IOException("A current unused review is required for restart authorization.");
            plan.AssertManaged();plan.AssertItems();DeferredJob job=new DeferredJob{ProductId=plan.Product.Id,SecureModels=secure,ModelDestination=destination};
            job.ProductRegistrationsCaptured=plan.ProductRegistrationsCaptured;job.ProductRegistrations.AddRange(plan.ProductRegistrations.Select(w=>w.Copy()));
            if(!Catalog.All.Any(p=>p==plan.Product&&p.CanClean))throw new IOException("Automatic restart continuation requires a catalog product.");
            if(secure){plan.Scope.AssertModelDestination(destination);if(plan.Roots.Any(r=>PathRules.Within(destination,r.Path)))throw new IOException("The model destination overlaps a reviewed root.");}
            foreach(RootTarget r in plan.Roots){
                plan.AssertAuthorized(r);if(r.Kind==RootKind.ManagedPayload)ManagedIdentity.AssertPayload(r,plan.Scope);else plan.Scope.AssertTarget(r.Path);
                if(r.Existed&&r.Identity==null)throw new IOException("A root without a stable identity cannot be scheduled; unlock it and review again.");
                DeferredRoot root=new DeferredRoot{Path=r.Path,Evidence=r.Evidence,Kind=r.Kind,Enabled=r.Enabled,Complete=r.Complete,Existed=r.Existed,Identity=r.Identity,SingleFile=r.SingleFile,DataRule=r.DataRule,VerifiedApplications=r.VerifiedApplications,Package=r.Package,ShortcutProofHash=r.ShortcutProofHash};
                root.Directories.AddRange(r.Directories);
                root.AutomaticProof.AddRange(r.AutomaticProof);root.UserConfirmedData=r.UserConfirmedData;
                foreach(PlanItem i in plan.Items.Where(i=>i.Root==r&&!i.IsDirectory))root.Files.Add(new DeferredFile{Path=i.Path,Stamp=i.Stamp,Keep=plan.ExplicitlyKept(i)||i.Reason=="Kept by user"});job.Roots.Add(root);
            }
            job.Packages.AddRange(CleanupWorkflow.Active(plan));
            foreach(Registration r in plan.Registrations)job.Registrations.Add(new DeferredRegistration{Hive=r.Hive,View=r.View,SubKey=r.SubKey,DisplayName=r.DisplayName,InstallPath=r.InstallPath,OriginalLocation=r.OriginalLocation,OriginalUninstall=r.OriginalUninstall,Publisher=r.Publisher,DisplayIcon=r.DisplayIcon,WindowsInstaller=r.WindowsInstaller,ChildKeys=r.ChildKeys,DremelComponents=r.DremelComponents,DisplayVersion=r.DisplayVersion,BundleProviderKey=r.BundleProviderKey,BundleCachePath=r.BundleCachePath,BootstrapPackage=r.BootstrapPackage});
            return Clone(job);
        }
        public static void AddSavedCopies(DeferredJob job,CleanupPlan plan){
            if(plan.SavedModels!=null){plan.SavedModels.Validate(CancellationToken.None);foreach(ModelArchiveEntry e in plan.SavedModels.Files)job.Saved.Add(new DeferredSaved{Path=e.Saved,Hash=e.Hash,Bytes=e.Bytes,Stamp=plan.Scope.Storage.Snapshot(e.Saved,false)});}
            foreach(DeferredSaved copy in plan.SavedRecovery){FileStamp now=ModelArchive.Fingerprint(plan.Scope,copy.Path,CancellationToken.None);if(!copy.Stamp.SameIdentity(now)||copy.Hash!=now.Hash||copy.Bytes!=now.Length)throw new IOException("A mandatory package Recovery copy changed; restart continuation blocked.");job.Saved.Add(Clone(copy));}
        }
        public static string Schedule(DeferredJob job,IDeferredRuntime runtime,bool consent,CancellationToken token=default(CancellationToken)){
            if(!consent)return null;
            token.ThrowIfCancellationRequested();
            if(job==null||job.Roots==null||job.Roots.Count==0||job.RestartConsent)throw new IOException("No fresh restart authorization.");
            job.UserSid=runtime.UserSid;job.BootId=runtime.BootId;job.CreatedUtc=runtime.UtcNow;job.ExpiresUtc=job.CreatedUtc.AddDays(7);job.RestartConsent=true;
            Check(job,job.Id,runtime);
            runtime.Stage(Clone(job));
            if(token.IsCancellationRequested){runtime.Cancel(job.Id);token.ThrowIfCancellationRequested();}
            runtime.Restart();return job.Id;
        }
        private static void Check(DeferredJob job,string id,IDeferredRuntime runtime){
            Guid parsed;if(!Guid.TryParseExact(id,"N",out parsed)||job==null||job.Id!=id||job.Version!="2.6"||!job.RestartConsent)throw new IOException("Invalid continuation authorization.");
            if(job.UserSid!=runtime.UserSid)throw new IOException("The continuation belongs to a different Windows user.");
            if(String.IsNullOrWhiteSpace(job.BootId)||String.IsNullOrWhiteSpace(job.UserSid)||job.CreatedUtc<=DateTime.MinValue.AddDays(1)||job.CreatedUtc>DateTime.MaxValue.AddDays(-8)||runtime.UtcNow<job.CreatedUtc.AddMinutes(-1)||runtime.UtcNow>job.ExpiresUtc||job.ExpiresUtc<=job.CreatedUtc||job.ExpiresUtc>job.CreatedUtc.AddDays(7))throw new IOException("Restart authorization expired or invalid; create a fresh review.");
            if(job.Roots==null||job.Packages==null||job.Saved==null||job.Registrations==null||job.Roots.Count==0||job.Roots.Count>1000||job.Packages.Count>1000||job.Saved.Count>200000||job.Registrations.Count>1000||job.Roots.Any(r=>r==null||r.Files==null||r.Directories==null||r.AutomaticProof==null||r.Files.Count>200000||r.Directories.Count>200000||r.AutomaticProof.Count>2000)||job.Roots.Sum(r=>(long)r.Files.Count)>200000)throw new IOException("Invalid continuation scope.");
            if(!Catalog.All.Any(p=>p.Id==job.ProductId&&p.CanClean)||job.Roots.Select(r=>PathRules.Normalize(r.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=job.Roots.Count)throw new IOException("Invalid continuation product/locations.");
            foreach(DeferredRoot root in job.Roots){
                PathRules.Normalize(root.Path);if(!Enum.IsDefined(typeof(RootKind),root.Kind)||root.Existed&&(root.Identity==null||root.Identity.Directory==root.SingleFile)||root.Kind==RootKind.ManagedPayload&&root.Package==null)throw new IOException("Invalid continuation root binding.");
                if(root.Files.Any(f=>f==null||!PathRules.Within(f.Path,root.Path))||root.Directories.Any(d=>d==null||d.Identity==null||!d.Identity.Directory||!PathRules.Within(d.Path,root.Path)))throw new IOException("Invalid continuation child binding.");
                if(root.AutomaticProof.Any(e=>e==null||e.Stamp==null||String.IsNullOrWhiteSpace(e.Path)))throw new IOException("Invalid automatic ownership proof.");
                if(root.Files.Select(f=>PathRules.Normalize(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=root.Files.Count||root.Directories.Select(d=>PathRules.Normalize(d.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=root.Directories.Count)throw new IOException("Duplicate continuation children.");
            }
            if(job.Packages.Any(p=>p==null)||job.Saved.Any(s=>s==null||s.Stamp==null||s.Bytes<0||String.IsNullOrEmpty(s.Hash))||job.Registrations.Any(r=>r==null))throw new IOException("Invalid continuation metadata.");
            if(job.ProductRegistrations==null||job.ProductRegistrations.Count>20000||job.ProductRegistrations.Any(w=>w==null||w.State==null)||job.ProductRegistrations.Select(w=>w.Key).Distinct(StringComparer.Ordinal).Count()!=job.ProductRegistrations.Count)throw new IOException("Invalid reviewed product-version ownership.");
            if(job.SecureModels){PathRules.Normalize(job.ModelDestination);if(job.Roots.Any(r=>PathRules.Within(job.ModelDestination,r.Path)))throw new IOException("Model destination overlaps cleanup scope.");}
        }
        private static CleanupPlan Rebuild(DeferredJob job,ExecutionScope scope,IRegistrationStore registrations,CancellationToken token){
            Product p=Catalog.Get(job.ProductId);if(!p.CanClean)throw new IOException("Unsupported continuation product.");
            scope.AssertDeferredOwnership(job,token);
            if(job.Roots.Any(r=>r.Kind==RootKind.ManagedPayload)){
                foreach(ManagedPackage current in scope.Packages.Inventory(token)){
                    if(job.Packages.Any(old=>old.Key==current.Key)||job.Roots.Any(r=>r.Package!=null&&r.Package.Key==current.Key&&r.Package.Binding()==current.Binding()))continue;
                    if(job.Packages.Any(old=>old.Kind==current.Kind&&(old.Kind==PackageKind.Msix&&old.Family==current.Family||old.Kind==PackageKind.Msi&&old.Id==current.Id))||current.PayloadPaths.Concat(new[]{current.DataPath}).Where(x=>!String.IsNullOrWhiteSpace(x)).Any(path=>job.Roots.Any(r=>r.Enabled&&(PathRules.Within(path,r.Path)||PathRules.Within(r.Path,path)))))throw new IOException("An unselected/new Windows package now overlaps the approved scopes; review again.");
                }
            }
            CleanupPlan plan=new CleanupPlan{Product=p,Scope=scope};
            plan.ProductRegistrationsCaptured=job.ProductRegistrationsCaptured;plan.ProductRegistrations.AddRange(job.ProductRegistrations.Select(w=>w.Copy()));
            foreach(ManagedPackage package in job.Packages){
                ManagedIdentity.Validate(package,p,scope);ManagedPackage now=scope.Packages.Lookup(package,token);
                if(now!=null&&now.Binding()!=package.Binding())throw new IOException("A selected Windows package changed after restart; nothing will be removed.");
                if(now!=null){plan.ManagedPackages.Add(package);foreach(string name in package.ExecutableNames)scope.TrackExecutable(name);}
            }
            foreach(DeferredSaved saved in job.Saved){scope.AssertModelDestination(saved.Path);if(job.Roots.Any(r=>PathRules.Within(saved.Path,r.Path)))throw new IOException("Saved model overlaps cleanup scope.");FileStamp current=ModelArchive.Fingerprint(scope,saved.Path,token);if(saved.Stamp==null||!saved.Stamp.SameIdentity(current)||current.Hash!=saved.Hash||current.Length!=saved.Bytes)throw new IOException("A previously secured model copy changed; automatic cleanup blocked.");}
            foreach(DeferredRoot saved in job.Roots){
                token.ThrowIfCancellationRequested();RootKind kind=saved.Kind;
                if(kind==RootKind.ManagedPayload&&!plan.ManagedPackages.Any(x=>x.Key==saved.Package.Key)){

                    if(!job.Packages.Any(x=>x.Key==saved.Package.Key)||scope.Packages.Lookup(saved.Package,token)!=null)continue;

                    if(saved.Package.Kind==PackageKind.Msix||saved.SingleFile||!Discovery.DedicatedLeaf(p,saved.Path))continue;kind=RootKind.Installation;
                }
                RootTarget root=new RootTarget{Product=p,Path=PathRules.Normalize(saved.Path),Kind=kind,Package=kind==RootKind.ManagedPayload?saved.Package:null,SingleFile=saved.SingleFile,Enabled=saved.Enabled,DataRule=saved.DataRule,VerifiedApplications=saved.VerifiedApplications??new string[0],ShortcutProofHash=saved.ShortcutProofHash,Evidence="Explicit restart consent; original reviewed root identity revalidated"};
                root.UserConfirmedData=saved.UserConfirmedData;
                foreach(EvidenceFile evidence in saved.AutomaticProof){
                    scope.AssertPath(evidence.Path);
                    bool removedWitness=!scope.Storage.Exists(evidence.Path,false)&&job.Roots.Any(r=>r.Enabled&&r.Kind==RootKind.Installation&&r.Files.Any(f=>!f.Keep&&f.Stamp!=null&&PathRules.Same(f.Path,evidence.Path)&&evidence.Stamp.SameFile(f.Stamp)));
                    if(!removedWitness)root.AutomaticProof.Add(evidence);
                }
                if(kind==RootKind.ManagedPayload)ManagedIdentity.AssertPayload(root,scope);else scope.AssertTarget(root.Path);
                if(!saved.Existed){if(scope.Storage.Exists(root.Path,!root.SingleFile))throw new IOException("A previously absent root appeared; automatic cleanup blocked.");continue;}
                if(!scope.Storage.Exists(root.Path,!root.SingleFile)){if(kind==RootKind.Installation&&saved.Kind==RootKind.ManagedPayload){plan.Roots.Add(root);Scanner.Scan(root,plan,token,null);}continue;}
                if(saved.Identity==null||!saved.Identity.SameIdentity(scope.Storage.Snapshot(root.Path,!root.SingleFile)))throw new IOException("A reviewed directory/file was replaced; automatic cleanup blocked.");
                if(root.SingleFile&&saved.Identity.Hash!=null){string reason;FileStamp now=scope.Storage.SnapshotContent(root.Path,token,out reason,false,true);if(reason!=null||!saved.Identity.SameFile(now)||saved.Identity.Hash!=now.Hash)throw new IOException("A reviewed single file changed.");}
                plan.Roots.Add(root);Scanner.Scan(root,plan,token,null);if(!root.Complete)throw new IOException("A scoped folder is still busy or unreadable. Automatic continuation stopped: "+root.Path);
                if(saved.Complete){var dirs=saved.Directories.ToDictionary(d=>PathRules.Normalize(d.Path),d=>d.Identity,StringComparer.OrdinalIgnoreCase);root.Directories.RemoveAll(d=>!dirs.ContainsKey(PathRules.Normalize(d.Path))||!dirs[PathRules.Normalize(d.Path)].SameIdentity(d.Identity));}
            }

            foreach(ManagedPackage package in plan.ManagedPackages)if(!plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload&&r.Package.Key==package.Key))throw new IOException("Installed package payload is unavailable; a fresh review is required.");
            foreach(DeferredRegistration row in job.Registrations){if(row.BootstrapPackage!=null&&!job.Packages.Any(package=>package.Binding()==row.BootstrapPackage.Binding()))throw new IOException("Bootstrap continuation is not bound to the approved MSI package.");if(plan.Roots.Any(r=>r.Enabled&&PathRules.Same(r.Path,row.InstallPath)&&(r.Kind==RootKind.Installation||row.BootstrapPackage!=null&&r.Kind==RootKind.ManagedPayload&&r.Package.Binding()==row.BootstrapPackage.Binding())))plan.Registrations.Add(row.Restore(p,registrations));}
            plan.Seal();
            var reviewed=job.Roots.ToDictionary(r=>PathRules.Normalize(r.Path),r=>new{Root=r,Files=r.Files.ToDictionary(f=>PathRules.Normalize(f.Path),f=>f,StringComparer.OrdinalIgnoreCase)},StringComparer.OrdinalIgnoreCase);
            foreach(PlanItem item in plan.Items){
                var review=reviewed[PathRules.Normalize(item.Root.Path)];DeferredRoot original=review.Root;DeferredFile old;review.Files.TryGetValue(PathRules.Normalize(item.Path),out old);
                if(old!=null&&old.Keep){item.Remove=false;item.Reason="Kept by user";}
                else if(original.Complete&&item.Remove&&(old==null||old.Stamp==null||item.Stamp==null||!old.Stamp.SameFile(item.Stamp)||old.Stamp.Hash!=item.Stamp.Hash)){item.Remove=false;item.Reason="Created/replaced/changed after review; fresh review required";}
            }
            return plan;
        }
        public static CleanupResult Resume(string id,IDeferredRuntime runtime,ExecutionScope scope,IRegistrationStore registrations,Action<string> progress,CancellationToken token){
            DeferredJob job=runtime.Load(id);Check(job,id,runtime);if(runtime.UserSid!=scope.Packages.CurrentUser)throw new IOException("Execution scope belongs to a different Windows account.");
            if(job.BootId==runtime.BootId)return new CleanupResult{Messages={"Waiting for a Windows restart; signing out alone does not authorize execution."}};
            if(!runtime.Claim(id)){runtime.Finish(id,"This restart job was already claimed/cancelled. No replay or automatic retry is permitted.");throw new IOException("This restart job was already claimed or cancelled. It cannot run twice.");}
            string report="Continuation stopped before cleanup.";
            try {
                foreach(DeferredSaved saved in job.Saved)scope.AssertModelDestination(saved.Path);
                using(IDisposable savedLease=scope.Storage.HoldRead(job.Saved.Select(s=>s.Path))){
                if(scope.ApplicationRunning())throw new IOException("The selected slicer is still running after restart. Close it and create a fresh review; no processes are killed.");
                CleanupPlan plan=Rebuild(job,scope,registrations,token);
                string log=Path.Combine(scope.LocalData,@"SlicerCleaner\Logs\resume-"+id+".log");
                CleanupResult result=ModelArchive.Execute(plan,log,job.SecureModels,job.ModelDestination,true,progress,token);
                report="Automatic continuation finished. Files="+result.DeletedFiles+", packages="+result.RemovedPackages+", failures="+result.Failures+", another restart required="+result.RebootRequired+". Audit: "+result.LogPath+". Secured models: "+result.ModelFolder+". Recovery: "+result.RecoveryPath;
                result.Messages.Add(report);return result;}
            }catch(Exception ex){report="Automatic continuation stopped: "+ex.Message+". No automatic retry or restart loop. Create a fresh review. Previously secured copies are retained.";throw;}
            finally{runtime.Finish(id,report);}
        }
    }
}
