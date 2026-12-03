using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
namespace SlicerCleaner
{
    public sealed class ModelArchiveEntry
    {
        public string Original {get;internal set;} public string Saved {get;internal set;} public string Hash {get;internal set;}
        public long Bytes {get;internal set;} public string Status {get;internal set;}
        public bool KeepOriginal {get;internal set;}
        internal RootTarget Root; internal FileStamp SourceStamp; internal bool InstallerOwned; internal ModelGroup Group;
    }
    public sealed class ModelArchiveReceipt
    {
        internal CleanupPlan Plan;
        internal readonly List<ModelArchiveEntry> Records=new List<ModelArchiveEntry>();
        private readonly Dictionary<string,ModelArchiveEntry> Index=new Dictionary<string,ModelArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        internal void IndexRecords(){Index.Clear();foreach(ModelArchiveEntry entry in Records)Index.Add(PathRules.Normalize(entry.Original),entry);}
        internal FileStamp DirectoryIdentity; internal IDisposable ReadLease;
        public string Folder {get;internal set;}
        public ReadOnlyCollection<ModelArchiveEntry> Files {get{return Records.AsReadOnly();}}
        internal void ValidateEntry(ModelArchiveEntry entry,ExecutionScope scope,CancellationToken token){
            ModelArchiveEntry known;if(Plan==null||Plan.Scope!=scope||Index.Count!=Records.Count||!Index.TryGetValue(PathRules.Normalize(entry.Original),out known)||known!=entry||!PathRules.Within(entry.Saved,Folder))throw new IOException("Invalid model archive authorization.");
            Plan.AssertAuthorized(entry.Root);scope.AssertPath(Folder);
            if(!DirectoryIdentity.SameIdentity(scope.Storage.Snapshot(Folder,true)))throw new IOException("The safe model folder was replaced.");
            FileStamp saved=ModelArchive.Fingerprint(scope,entry.Saved,token);
            if(saved.Hash!=entry.Hash||saved.Length!=entry.Bytes)throw new IOException("A secured model copy changed; cleanup blocked: "+entry.Saved);
        }
        public void Validate(CancellationToken token){foreach(ModelArchiveEntry entry in Records)ValidateEntry(entry,Plan.Scope,token);}
        internal bool ContainsVerified(string original,string hash,CancellationToken token){
            ModelArchiveEntry entry;if(!Index.TryGetValue(PathRules.Normalize(original),out entry)||entry.Hash!=hash||entry.KeepOriginal)return false;ValidateEntry(entry,Plan.Scope,token);return true;
        }
    }
    public static class ModelArchive
    {
        internal static FileStamp Fingerprint(ExecutionScope scope,string path,CancellationToken token){
            scope.AssertPath(path);FileStamp stamp=scope.Storage.FingerprintForCopy(path,token);
            if(String.IsNullOrEmpty(stamp.Hash))throw new IOException("Model/backup cannot be secured: "+path);return stamp;
        }
        public static bool IsModel(PlanItem item){return !item.IsDirectory&&item.Root.Kind!=RootKind.Shortcut&&OwnedCleanupPolicy.KeepReason(item.Path,item.Root,false)!=null;}
        public static int Count(CleanupPlan plan){return plan.Items.Where(i=>i.Root.Enabled&&IsModel(i)).Select(i=>PathRules.Normalize(i.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count();}
        private static List<PlanItem> Collect(CleanupPlan plan,CancellationToken token){
            CleanupPlan current=new CleanupPlan{Product=plan.Product,Scope=plan.Scope};
            foreach(RootTarget source in plan.Roots.Where(r=>r.Enabled)){
                plan.AssertAuthorized(source);
                RootTarget copy=source.FreshScanTarget();Scanner.Scan(copy,current,token,null);
                if(!copy.Complete&&copy.RetryAfterRestart)throw new RestartEligibleException("Model safeguard must rescan a busy/unreadable root after restart: "+source.Path);
                if(!copy.Complete||current.Items.Any(i=>i.Root==copy&&i.IsDirectory&&!String.IsNullOrEmpty(i.Reason)))throw new IOException("Model safeguard needs a complete, link-free scan: "+source.Path);
            }
            return current.Items.Where(IsModel).GroupBy(i=>PathRules.Normalize(i.Path),StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
        }
        private static void Check(CleanupPlan plan,CancellationToken token){
            if(plan==null||plan.Scope==null||plan.Consumed||DateTime.UtcNow-plan.CreatedUtc>TimeSpan.FromMinutes(20)||plan.CreatedUtc>DateTime.UtcNow.AddMinutes(1))throw new IOException("Review is missing, expired or consumed.");
            plan.AssertManaged();plan.AssertItems();plan.Scope.AssertCurrentOwnership(plan,token);token.ThrowIfCancellationRequested();if(plan.Scope.ApplicationRunning())throw new RestartEligibleException("Close the selected slicer before securing models.");
            foreach(RootTarget root in plan.Roots){plan.AssertAuthorized(root);if(root.Enabled)SafetyChecks.RootIdentity(root,plan.Scope);if(root.Kind==RootKind.ManagedPayload)ManagedIdentity.AssertPayload(root,plan.Scope);else {plan.Scope.AssertTarget(root.Path);if(root.Enabled)ResidueDiscovery.ValidateProof(root,plan.Scope,token);}}
            foreach(ManagedPackage package in CleanupWorkflow.Active(plan)){ManagedPackage current=plan.Scope.Packages.Lookup(package,token);if(current!=null&&current.Binding()!=package.Binding())throw new IOException("Windows package identity changed; review again.");}
        }
        private static object Manifest(ModelArchiveReceipt receipt,string state){return new{version="2.6",state=state,product=receipt.Plan.Product.Id,createdUtc=DateTime.UtcNow,files=receipt.Records.Select(x=>new{original=x.Original,saved=x.Saved,sha256Base64=x.Hash,bytes=x.Bytes,category=ModelSorting.Label(x.Group),status=x.Status,installerOwned=x.InstallerOwned,keepOriginal=x.KeepOriginal}).ToArray()};}
        private static void Journal(ModelArchiveReceipt receipt,string name,string state){receipt.Plan.Scope.Storage.WriteNewFile(Path.Combine(receipt.Folder,name),Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(Manifest(receipt,state))));}
        public static ModelArchiveReceipt Prepare(CleanupPlan plan,string destination,Action<string> progress,CancellationToken token){return Prepare(plan,destination,progress,token,false);}
        private static ModelArchiveReceipt Prepare(CleanupPlan plan,string destination,Action<string> progress,CancellationToken token,bool holdCopies){
            Check(plan,token);if(plan.SavedModels!=null)throw new IOException("This review already secured models. Generate a new review.");
            if(String.IsNullOrWhiteSpace(destination))throw new IOException("Choose a safe destination folder before cleanup.");
            destination=PathRules.Normalize(destination);plan.Scope.AssertModelDestination(destination);
            foreach(RootTarget root in plan.Roots)if(PathRules.Within(destination,root.Path))throw new IOException("Choose a model destination outside ALL reviewed slicer folders.");
            ModelArchiveReceipt receipt=new ModelArchiveReceipt{Plan=plan,Folder=Path.Combine(destination,"SlicerCleaner-Models-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"))};
            if(progress!=null)progress("Safe model folder: "+receipt.Folder);
            try{
                List<PlanItem> models=Collect(plan,token);
                plan.Scope.AssertPath(receipt.Folder);if(plan.Scope.Storage.Exists(receipt.Folder,true))throw new IOException("Archive destination already exists.");
                plan.Scope.Storage.EnsureDirectory(receipt.Folder);plan.Scope.AssertPath(receipt.Folder);receipt.DirectoryIdentity=plan.Scope.Storage.Snapshot(receipt.Folder,true);
                using(IDisposable archiveLease=plan.Scope.Storage.Lease(receipt.Folder)){
                    var explicitlyKept=new HashSet<string>(plan.Items.Where(i=>i.Reason=="Kept by user").Select(i=>PathRules.Normalize(i.Path)),StringComparer.OrdinalIgnoreCase);
                    foreach(PlanItem model in models){
                        token.ThrowIfCancellationRequested();RootTarget root=plan.Roots.First(r=>r.Enabled&&PathRules.Same(r.Path,model.Root.Path));
                        FileStamp stamp=Fingerprint(plan.Scope,model.Path,token);int index=plan.Roots.IndexOf(root);
                        string relative=root.SingleFile?Path.GetFileName(model.Path):model.Path.Substring(root.Path.Length).TrimStart('\\');
                        ModelGroup group=ModelSorting.ForArchive(model,stamp);
                        string saved=Path.Combine(receipt.Folder,ModelSorting.Label(group),plan.Product.Id,"Source-"+(index+1).ToString("D3"),relative);
                        if(!PathRules.Within(saved,receipt.Folder))throw new IOException("Model relative path escaped the destination.");
                        plan.Scope.Storage.EnsureDirectory(Path.GetDirectoryName(saved));plan.Scope.Storage.CopyVerified(model.Path,saved,stamp,token);
                        bool installerOwned=plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload&&PathRules.Within(model.Path,r.Path));
                        receipt.Records.Add(new ModelArchiveEntry{Original=model.Path,Saved=saved,Hash=stamp.Hash,Bytes=stamp.Length,SourceStamp=stamp,Root=root,Group=group,InstallerOwned=installerOwned,KeepOriginal=explicitlyKept.Contains(PathRules.Normalize(model.Path))||!installerOwned&&stamp.Links>1,Status=installerOwned?"Verified copy; Windows owns the original":"Verified copy; original ready for relocation"});
                        if(progress!=null)progress("FILE SECURED ["+ModelSorting.Label(group)+"] "+model.Path+" -> "+saved);
                    }
                    receipt.IndexRecords();receipt.ReadLease=plan.Scope.Storage.HoldRead(receipt.Records.Select(e=>e.Saved));
                    receipt.Validate(token);List<PlanItem> check=Collect(plan,token);
                    var originals=new HashSet<string>(receipt.Records.Select(e=>PathRules.Normalize(e.Original)),StringComparer.OrdinalIgnoreCase);
                    if(check.Count!=receipt.Records.Count||check.Any(x=>!originals.Contains(PathRules.Normalize(x.Path))))throw new IOException("Model set changed while securing files; no cleanup will run.");
                    foreach(ModelArchiveEntry entry in receipt.Records){FileStamp now=Fingerprint(plan.Scope,entry.Original,token);if(!entry.SourceStamp.SameFile(now)||now.Hash!=entry.Hash)throw new IOException("A model changed during safeguarding; cleanup blocked.");}
                    Check(plan,token);
                    Journal(receipt,"prepared.json","All copies and hashes verified. No originals removed before this durable manifest.");
                    plan.SavedModels=receipt;
                    int completed=0;
                    foreach(ModelArchiveEntry entry in receipt.Records){
                        token.ThrowIfCancellationRequested();if(plan.Scope.ApplicationRunning())throw new IOException("The slicer started during model relocation; cleanup stopped.");
                        receipt.ValidateEntry(entry,plan.Scope,token);
                        if(entry.KeepOriginal)entry.Status=entry.SourceStamp.Links>1?"Verified safe copy; shared hard-linked original kept":"Verified safe copy; original explicitly kept by user";
                        else if(!entry.InstallerOwned){plan.Scope.Storage.RemoveRelocatedModel(receipt,entry,plan.Scope,token);entry.Status="Moved to safe folder";if(entry.Root.SingleFile)entry.Root.Existed=false;}
                        plan.Scope.Storage.WriteNewFile(Path.Combine(receipt.Folder,"saved-"+(completed++).ToString("D6")+".json"),Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new{original=entry.Original,saved=entry.Saved,sha256Base64=entry.Hash,bytes=entry.Bytes,category=ModelSorting.Label(entry.Group),status=entry.Status})));
                    }
                    Journal(receipt,"completed.json","Models secured. Originals moved where directly writable; installer-owned originals are handled by Windows.");
                }
                if(!holdCopies&&receipt.ReadLease!=null){receipt.ReadLease.Dispose();receipt.ReadLease=null;}
                return receipt;
            }catch{if(receipt.ReadLease!=null){receipt.ReadLease.Dispose();receipt.ReadLease=null;}plan.Consumed=true;throw;}
        }
        public static CleanupResult Execute(CleanupPlan plan,string log,bool enabled,string destination,bool registrations,Action<string> progress,CancellationToken token){
            using(IDisposable presets=PresetArchive.Guard(plan,token)){
            ModelArchiveReceipt receipt=enabled?Prepare(plan,destination,progress,token,true):null;
            try{
                CleanupResult result=CleanupWorkflow.Execute(plan,log,registrations,progress,token);
                if(receipt!=null){result.ModelFolder=receipt.Folder;result.SavedModelFiles=receipt.Files.Count;result.MovedModelFiles=receipt.Files.Count(x=>x.Status=="Moved to safe folder");result.SavedBundledFiles=receipt.Files.Count(x=>x.Group==ModelGroup.BundledResource);result.SavedRecoveryFiles=receipt.Files.Count(x=>x.Group==ModelGroup.PossibleRecovery);result.Messages.Add("FILES SECURED "+receipt.Files.Count+" | "+receipt.Folder);}
                return result;
            }finally{if(receipt!=null&&receipt.ReadLease!=null){receipt.ReadLease.Dispose();receipt.ReadLease=null;}}
            }
        }
    }
}
