using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
namespace SlicerCleaner
{
    public static class CleanupWorkflow
    {
        private static IEnumerable<string> ProtectionPaths(ManagedPackage package){
            return package.PayloadPaths.Concat(package.ExtraModels.Where(extra=>!package.PayloadPaths.Any(payload=>PathRules.Within(extra,payload)))).Distinct(StringComparer.OrdinalIgnoreCase);
        }
        public static CleanupPlan Build(InventorySnapshot inventory,IEnumerable<Installation> selection,bool shared,ExecutionScope scope,CancellationToken token,Action<string> progress,bool applications=true){
            Installation[] selected=selection.Distinct().ToArray();
            if(!applications||!selected.Any(i=>i.Package!=null))return PlanBuilder.Build(inventory,selected,shared,scope,token,progress,applications);
            if(selected.Length==0||selected.Any(i=>!inventory.Installations.Contains(i)||i.Product!=selected[0].Product))throw new IOException("Select detected installations of one product.");
            Product p=selected[0].Product;
            if(shared&&inventory.Installations.Any(i=>i.Product==p&&!i.DataOnly&&!selected.Contains(i)))throw new IOException("Shared data requires all detected versions to be selected.");

            CleanupPlan plan=PlanBuilder.Build(inventory,inventory.Installations.Where(i=>i.Product==p),true,scope,token,progress,false,true);
            plan.Notes.RemoveAll(n=>n.StartsWith("Application/installer registration excluded.",StringComparison.Ordinal));
            for(int n=0;n<plan.Notes.Count;n++)plan.Notes[n]=plan.Notes[n].Replace("No third-party uninstaller is executed.","Direct file cleanup does not execute arbitrary uninstall commands; managed removal uses Windows Installer/Appx.");
            foreach(RootTarget root in plan.Roots)root.Enabled=shared;
            foreach(Installation i in selected.Where(i=>i.Package!=null)){
                ManagedPackage package=i.Package;ManagedIdentity.Validate(package,p,scope);
                foreach(string executable in package.ExecutableNames)if(Path.GetExtension(executable).Equals(".exe",StringComparison.OrdinalIgnoreCase))scope.TrackExecutable(Path.GetFileName(executable));
                if(!package.ProtectionComplete)throw new IOException("Package model inventory incomplete: "+package.ProtectionError);
                if(!plan.ManagedPackages.Any(x=>x.Key==package.Key))plan.ManagedPackages.Add(package);
                foreach(Registration related in i.RelatedRegistrations){
                    if(related.BootstrapPackage!=package||!BootstrapRegistrations.Matches(related,package)||!package.PayloadPaths.Any(path=>PathRules.Same(path,related.InstallPath)))throw new IOException("MSI bootstrap relation changed; refresh inventory.");
                    if(!plan.Registrations.Contains(related))plan.Registrations.Add(related);
                }

                foreach(string path in ProtectionPaths(package)){
                    if(plan.Roots.Any(r=>PathRules.Same(r.Path,path)&&r.Kind==RootKind.ManagedPayload))continue;
                    RootTarget root=new RootTarget{Product=p,Package=package,Path=PathRules.Normalize(path),Kind=RootKind.ManagedPayload,SingleFile=package.ExtraModels.Any(x=>PathRules.Same(x,path)),Evidence=package.Kind+" payload: removed by Windows; protected/kept files staged to Recovery first"};
                    if(i.RelatedRegistrations.Any(r=>PathRules.Same(r.InstallPath,path))){
                        root.VerifiedApplications=ProductIdentity.FindMainFiles(p,path,scope);
                        if(!root.VerifiedApplications.Any(file=>ProductIdentity.Matches(p,scope.Storage.ReadExecutableIdentity(file))))throw new IOException("MSI bootstrap linkage requires independent main executable product/publisher evidence.");
                    }
                    plan.Roots.Add(root);Scanner.Scan(root,plan,token,progress);
                }
            }
            Installation[] ordinary=selected.Where(i=>!i.DataOnly&&i.Package==null).ToArray();
            if(ordinary.Length>0){CleanupPlan app=PlanBuilder.Build(inventory,ordinary,false,scope,token,progress,true);plan.Roots.AddRange(app.Roots);plan.Items.AddRange(app.Items);plan.Registrations.AddRange(app.Registrations);plan.Notes.AddRange(app.Notes);}
            plan.Notes.Add("Windows Installer/Appx removes selected packages; direct deletion of WindowsApps or MSI installer cache is forbidden. MSI custom actions belong to the vendor. Current-user MSIX registration only; shared dependencies, other users and provisioning are not removed.");
            plan.Notes.Add("Every recognized model and explicitly kept/excluded file in the discovered scopes must have a verified durable Recovery copy before package removal. Copies are never automatically deleted. Read-only MSIX payload models, conflicts and reboot cases remain in Recovery with a path/hash manifest.");
            plan.Seal();return plan;
        }
        public static ManagedPackage[] Active(CleanupPlan plan){return plan.ManagedPackages.Where(p=>ProtectionPaths(p).All(path=>plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload&&r.Package!=null&&r.Package.Key==p.Key&&r.Enabled&&PathRules.Same(r.Path,path)))&&plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload&&r.Package!=null&&r.Package.Key==p.Key)&&plan.Roots.Where(r=>r.Kind==RootKind.ManagedPayload&&r.Package!=null&&r.Package.Key==p.Key).All(r=>r.Enabled)).ToArray();}
        public static CleanupResult Execute(CleanupPlan plan,string path,bool registrations,Action<string> progress,CancellationToken token){if(plan.SavedModels!=null)plan.SavedModels.Validate(token);return plan.ManagedPackages.Count>0?ManagedExecutor.Execute(plan,path,progress,token,registrations):Executor.Execute(plan,path,registrations,progress,token);}
    }
    public sealed class ProtectedCopy
    {
        public string Original,Copy,Hash;
        public long Bytes;
        public FileStamp Stamp;
        public bool ReadOnlyPayload;
        public string Status;
    }
    public static class ManagedExecutor
    {
        private static CleanupPlan Fresh(CleanupPlan plan,CancellationToken token){
            CleanupPlan fresh=new CleanupPlan{Product=plan.Product,Scope=plan.Scope};
            foreach(RootTarget original in plan.Roots){
                RootTarget root=original.FreshScanTarget();fresh.Roots.Add(root);Scanner.Scan(root,fresh,token,null);
                if(!root.Complete){if(root.RetryAfterRestart)throw new RestartEligibleException("Protection scan is busy/unreadable: "+root.Path);throw new IOException("Protection scan is incomplete: "+root.Path);}
                if(fresh.Items.Any(i=>i.Root==root&&i.IsDirectory&&!String.IsNullOrEmpty(i.Reason)))throw new IOException("Linked or unreadable protection subtree; package removal blocked: "+root.Path);
            }
            return fresh;
        }
        private static PlanItem[] MustProtect(CleanupPlan plan,List<PlanItem> items){
            var kept=new HashSet<string>(plan.Items.Where(plan.ExplicitlyKept).Select(i=>PathRules.Normalize(i.Path)),StringComparer.OrdinalIgnoreCase);
            return items.Where(i=>!i.IsDirectory&&(OwnedCleanupPolicy.KeepReason(i.Path,i.Root,false)!=null||!i.Root.Enabled||kept.Contains(PathRules.Normalize(i.Path)))).GroupBy(i=>PathRules.Normalize(i.Path),StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToArray();
        }
        private static FileStamp Fingerprint(CleanupPlan plan,string path,CancellationToken token){
            plan.Scope.AssertPath(path);FileStamp stamp=plan.Scope.Storage.FingerprintForCopy(path,token);if(String.IsNullOrEmpty(stamp.Hash))throw new IOException("Protected file cannot be verified: "+path);return stamp;
        }
        private static void Journal(CleanupPlan plan,string path,object value){plan.Scope.AssertPath(path);plan.Scope.Storage.WriteNewFile(path,Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(value)));}
        private static void Restore(CleanupPlan plan,List<ProtectedCopy> copies,bool reboot,CleanupResult result){
            foreach(ProtectedCopy copy in copies){
                try{
                    FileStamp backup=Fingerprint(plan,copy.Copy,CancellationToken.None);if(backup.Hash!=copy.Hash||backup.Length!=copy.Bytes)throw new IOException("Recovery copy changed; manual recovery required.");
                    if(plan.SavedModels!=null&&plan.SavedModels.ContainsVerified(copy.Original,copy.Hash,CancellationToken.None)){copy.Status="Secured in the user-selected model folder; original is not restored";continue;}
                    if(plan.Scope.Storage.Exists(copy.Original,false)){
                        FileStamp current=Fingerprint(plan,copy.Original,CancellationToken.None);copy.Status=current.Hash==copy.Hash?"Original bytes intact":"Original differs; both versions retained, protected version is in Recovery";
                    }else if(copy.ReadOnlyPayload||reboot){copy.Status=reboot?"Recovery retained for restoration after Windows restart":"Immutable/package payload model retained in Recovery";}
                    else {plan.Scope.AssertCurrentOwnership(plan,CancellationToken.None);string parent=Path.GetDirectoryName(copy.Original);plan.Scope.AssertPath(parent);plan.Scope.Storage.EnsureDirectory(parent);plan.Scope.Storage.CopyVerified(copy.Copy,copy.Original,backup,CancellationToken.None);result.RestoredFiles++;copy.Status="Restored to original data path";}
                }catch(Exception ex){result.Failures++;copy.Status="Recovery retained; original restoration unavailable: "+ex.Message;}
            }
        }
        public static CleanupResult Execute(CleanupPlan plan,string logPath,Action<string> progress,CancellationToken token,bool registrations=true){
            if(plan==null||plan.Scope==null||plan.ManagedPackages.Count==0)throw new IOException("A managed review plan is required.");
            if(plan.Consumed||DateTime.UtcNow-plan.CreatedUtc>TimeSpan.FromMinutes(20)||plan.CreatedUtc>DateTime.UtcNow.AddMinutes(1))throw new IOException("Review is consumed or expired.");
            plan.AssertManaged();plan.AssertItems();plan.Scope.AssertCurrentOwnership(plan,token);token.ThrowIfCancellationRequested();if(plan.Scope.ApplicationRunning())throw new RestartEligibleException("Close the selected slicer before package removal.");
            foreach(RootTarget root in plan.Roots){plan.AssertAuthorized(root);SafetyChecks.RootIdentity(root,plan.Scope);if(root.Kind==RootKind.ManagedPayload)ManagedIdentity.AssertPayload(root,plan.Scope);else {plan.Scope.AssertTarget(root.Path);ResidueDiscovery.ValidateProof(root,plan.Scope,token);}if(!root.Complete){if(root.RetryAfterRestart)throw new RestartEligibleException("Incomplete busy review root; package removal blocked.");throw new IOException("Incomplete review root; package removal blocked.");}}
            foreach(PlanItem item in plan.Items)if(!plan.Roots.Contains(item.Root)||!PathRules.Within(item.Path,item.Root.Path))throw new IOException("Invalid managed plan item.");
            string log=PathRules.Normalize(logPath),recovery=Path.Combine(plan.Scope.LocalData,@"SlicerCleaner\Recovery\"+Guid.NewGuid().ToString("N"));
            foreach(RootTarget root in plan.Roots)if(PathRules.Within(log,root.Path)||PathRules.Within(recovery,root.Path)||PathRules.Within(root.Path,recovery))throw new IOException("Audit/recovery storage overlaps a cleanup scope.");
            plan.Scope.AssertPath(log);plan.Scope.AssertPath(recovery);plan.Scope.Storage.EnsureDirectory(Path.GetDirectoryName(log));
            CleanupResult result=new CleanupResult{LogPath=log,RecoveryPath=recovery};ManagedPackage[] active=CleanupWorkflow.Active(plan);
            using(IDisposable auditLease=plan.Scope.Storage.Lease(Path.GetDirectoryName(log)))using(TextWriter writer=plan.Scope.OpenAudit(log)){
                Action<string> write=delegate(string text){try{writer.WriteLine(DateTime.UtcNow.ToString("o")+" "+text);writer.Flush();}catch(Exception ex){throw new AuditWriteException(ex);}if(result.Messages.Count<5000||text.StartsWith("FINISHED",StringComparison.Ordinal))result.Messages.Add(text);if(progress!=null)progress(text);};
                plan.Consumed=true;write("Slicer Cleaner 2.6.2 RC2 | protected Windows package workflow | Recovery: "+recovery);
                bool complete=true;int phase=0;
                foreach(ManagedPackage package in active){
                    token.ThrowIfCancellationRequested();ManagedIdentity.Validate(package,plan.Product,plan.Scope);
                    ManagedPackage current=plan.Scope.Packages.Lookup(package,token);
                    if(current!=null&&current.Binding()!=package.Binding())throw new IOException("Package identity/version/context changed; review again.");
                    if(current==null){write("PACKAGE ALREADY ABSENT "+package.Id+"; cleanup can process reviewed residues");continue;}
                    plan.Scope.Storage.EnsureDirectory(recovery);List<ProtectedCopy> copies=new List<ProtectedCopy>();phase++;
                    CleanupPlan staging=Fresh(plan,token);
                    if(phase==1)SafetyChecks.RootsUnchanged(plan,staging);
                    foreach(PlanItem item in MustProtect(plan,staging.Items)){
                        FileStamp stamp=Fingerprint(plan,item.Path,token);string directory=Path.Combine(recovery,"files",phase.ToString("D3"),copies.Count.ToString("D6"));plan.Scope.Storage.EnsureDirectory(directory);
                        string target=Path.Combine(directory,Path.GetFileName(item.Path));plan.Scope.Storage.CopyVerified(item.Path,target,stamp,token);
                        copies.Add(new ProtectedCopy{Original=item.Path,Copy=target,Hash=stamp.Hash,Bytes=stamp.Length,Stamp=stamp,ReadOnlyPayload=plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload&&PathRules.Within(item.Path,r.Path)&&(r.Package.Kind==PackageKind.Msix||r.SingleFile&&!r.Package.PayloadPaths.Any(p=>PathRules.Within(item.Path,p))))});
                    }

                    using(IDisposable protectedLease=plan.Scope.Storage.HoldRead(copies.Select(c=>c.Copy))){
                    CleanupPlan verified=Fresh(plan,token);SafetyChecks.RootsUnchanged(staging,verified);
                    PlanItem[] check=MustProtect(plan,verified.Items);
                    var checkedPaths=new HashSet<string>(check.Select(i=>PathRules.Normalize(i.Path)),StringComparer.OrdinalIgnoreCase);
                    if(check.Length!=copies.Count)throw new IOException("Protected file set changed during staging; review again. Recovery copies retained.");
                    foreach(ProtectedCopy copy in copies){FileStamp now=Fingerprint(plan,copy.Original,token);if(!copy.Stamp.SameFile(now)||now.Hash!=copy.Hash||!checkedPaths.Contains(PathRules.Normalize(copy.Original)))throw new IOException("Protected model changed during staging; uninstall blocked.");if(Fingerprint(plan,copy.Copy,token).Hash!=copy.Hash)throw new IOException("Protection copy changed before uninstall.");}
                    Journal(plan,Path.Combine(recovery,"prepared-"+phase.ToString("D3")+".json"),new{package=package,copies=copies,state="Prepared; verified byte copies durable before Windows uninstall"});
                    foreach(ProtectedCopy copy in copies)plan.SavedRecovery.Add(new DeferredSaved{Path=copy.Copy,Hash=copy.Hash,Bytes=copy.Bytes,Stamp=plan.Scope.Storage.Snapshot(copy.Copy,false)});
                    result.ProtectedFiles+=copies.Count;PackageOutcome outcome=null;
                    try{
                        token.ThrowIfCancellationRequested();if(plan.Scope.ApplicationRunning())throw new IOException("Slicer started during protection; package removal blocked.");
                        current=plan.Scope.Packages.Lookup(package,token);if(current!=null&&current.Binding()!=package.Binding()){
#if ISOLATED_TESTS || TESTER_BUILD
                            Console.WriteLine("PACKAGE_BINDING_DIAGNOSTIC expected="+package.Binding()+" current="+current.Binding());
#endif
                            throw new IOException("Package changed after protection; uninstall blocked.");
                        }
                        if(plan.SavedModels!=null)plan.SavedModels.Validate(token);
                        plan.Scope.AssertCurrentOwnership(plan,token);
                        write("PACKAGE BEGIN "+package.Kind+" "+package.Id+" | "+copies.Count+" verified protected copies; cancellation waits for Windows transaction and restoration");
                        outcome=current==null?new PackageOutcome{Removed=true,Message="Already absent"}:plan.Scope.Packages.Remove(package);
                    }finally{
                        Restore(plan,copies,outcome!=null&&outcome.RebootRequired,result);
                        Journal(plan,Path.Combine(recovery,"finished-"+phase.ToString("D3")+".json"),new{package=package,outcome=outcome,copies=copies,state="Recovery copies retained; inspect per-file status"});
                    }
                    if(outcome==null)throw new IOException("Windows did not return a package removal result; residue cleanup blocked.");
                    bool absent=plan.Scope.Packages.Lookup(package,CancellationToken.None)==null;
                    result.RebootRequired|=outcome.RebootRequired;write("PACKAGE END "+package.Id+" | code="+outcome.Code+" absent="+absent+" | "+outcome.Message);
                    if(outcome.Removed&&absent)result.RemovedPackages++;
                    foreach(ProtectedCopy copy in copies)write("PROTECTED "+copy.Original+" | "+copy.Status+" | Recovery: "+copy.Copy);
                    if(result.Failures>0){complete=false;write("Model restoration failed. Later package removal and residue cleanup blocked; Recovery retained.");break;}
                    if(!outcome.Removed||!absent){result.Failures++;if(outcome.Code==1618)result.RetryableFailures++;complete=false;write("Package removal not confirmed. Residue deletion deferred; Recovery retained.");break;}
                    if(token.IsCancellationRequested){result.Cancelled=true;complete=false;write("Cancellation honored after Windows transaction and protection restore");break;}
                    if(result.RebootRequired){complete=false;write("Windows restart required. Residues can be found automatically on the next run; protected copies remain in Recovery.");break;}
                    }
                }
                if(complete&&!token.IsCancellationRequested){
                    CleanupPlan residual=new CleanupPlan{Scope=plan.Scope,Product=plan.Product};
                    SafetyChecks.CopyProductRegistrations(plan,residual);
                    foreach(RootTarget root in plan.Roots.Where(r=>r.Enabled)){
                        if(root.Kind==RootKind.ManagedPayload&&(root.Package.Kind==PackageKind.Msix||root.SingleFile))continue;
                        RootKind kind=root.Kind==RootKind.ManagedPayload?RootKind.Installation:root.Kind;
                        if(root.Kind==RootKind.ManagedPayload&&(!active.Any(p=>p.Key==root.Package.Key)||!Discovery.DedicatedLeaf(plan.Product,root.Path)))continue;
                        if(residual.Roots.Any(r=>PathRules.Within(root.Path,r.Path)))continue;
                        residual.Roots.RemoveAll(r=>PathRules.Within(r.Path,root.Path));
                        residual.Roots.Add(new RootTarget{Product=plan.Product,Path=root.Path,Kind=kind,SingleFile=root.SingleFile,Evidence="Reviewed root after verified Windows uninstall; unchanged reviewed files only",VerifiedApplications=root.VerifiedApplications});
                    }
                    foreach(RootTarget root in residual.Roots)Scanner.Scan(root,residual,token,null);
                    var reviewed=plan.Items.Where(i=>i.Eligible).GroupBy(i=>PathRules.Normalize(i.Path),StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
                    var kept=new HashSet<string>(plan.Items.Where(i=>!i.Remove).Select(i=>PathRules.Normalize(i.Path)),StringComparer.OrdinalIgnoreCase);
                    foreach(RootTarget root in residual.Roots){RootTarget oldRoot=plan.Roots.First(r=>PathRules.Same(r.Path,root.Path));var dirs=oldRoot.Directories.ToDictionary(d=>PathRules.Normalize(d.Path),d=>d.Identity,StringComparer.OrdinalIgnoreCase);root.Directories.RemoveAll(d=>!dirs.ContainsKey(PathRules.Normalize(d.Path))||!dirs[PathRules.Normalize(d.Path)].SameIdentity(d.Identity));}
                    foreach(PlanItem item in residual.Items.Where(i=>i.Remove)){
                        PlanItem old;reviewed.TryGetValue(PathRules.Normalize(item.Path),out old);
                        if(old==null||old.Stamp==null||item.Stamp==null||!old.Stamp.SameFile(item.Stamp)||old.Stamp.Hash!=item.Stamp.Hash||plan.Roots.Any(r=>!r.Enabled&&PathRules.Within(item.Path,r.Path))||kept.Contains(PathRules.Normalize(item.Path))) {item.Remove=false;item.Reason="Kept/excluded or created/changed after review; a fresh residue review can include it";}
                    }
                    if(registrations)residual.Registrations.AddRange(plan.Registrations.Where(r=>r.BootstrapPackage==null||active.Any(p=>p.Key==r.BootstrapPackage.Key)));residual.Seal();string residualLog=Path.Combine(Path.GetDirectoryName(log),Path.GetFileNameWithoutExtension(log)+"-residues.log");
                    CleanupResult cleaned=Executor.Execute(residual,residualLog,true,progress,token);result.DeletedFiles+=cleaned.DeletedFiles;result.DeletedFolders+=cleaned.DeletedFolders;result.DeletedRegistrations+=cleaned.DeletedRegistrations;result.Failures+=cleaned.Failures;result.RetryableFailures+=cleaned.RetryableFailures;result.Cancelled|=cleaned.Cancelled;write("RESIDUE AUDIT "+residualLog);
                }
                write("FINISHED packages="+result.RemovedPackages+" protected="+result.ProtectedFiles+" restored="+result.RestoredFiles+" failures="+result.Failures+" reboot="+result.RebootRequired+" Recovery="+recovery);
            }
            return result;
        }
    }
}
