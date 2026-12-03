using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using SlicerCleaner;
internal static class DeferredTests
{
    private static readonly string Safe=VirtualStorage.Boundary+@"\SavedAfterRestart";
    private static string Data(Simulation s){return s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";}
    private static CleanupPlan Plan(Simulation s){return PlanBuilder.Build(s.Inventory,new[]{s.Inventory.Installations.First(i=>i.Product.Id=="orca")},true,s.Scope,CancellationToken.None,null);}
    private static MemoryDeferredRuntime Runtime(Simulation s){return new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};}
    private static DeferredJob Queue(Simulation s,CleanupPlan p,MemoryDeferredRuntime runtime,bool secure=true){DeferredJob job=DeferredCleanup.Capture(p,secure,secure?Safe:null);DeferredCleanup.Schedule(job,runtime,true);runtime.Boot="boot-2";return job;}
    private static CleanupResult Resume(Simulation s,DeferredJob job,MemoryDeferredRuntime runtime){return DeferredCleanup.Resume(job.Id,runtime,s.Scope,new MemoryRegistrationStore(s.Scope),null,CancellationToken.None);}
    internal static void Run(Action<string,Action> test,Action<bool,string> assert,Action<Action,string> throws){
        test("All new native elevation/privilege/queue/reboot entry points are blocked before IO",delegate{
            throws(()=>WindowsStartup.AssertAdministrator(),"session/UAC guard");throws(()=>new WindowsPrivilege("SeRestorePrivilege"),"token guard");throws(()=>new WindowsDeferredRuntime(),"scheduler/reboot constructor guard");throws(()=>WindowsDeferredRuntime.Run("invalid"),"runner guard");throws(()=>WindowsWorkerImage.Capture(),"native binary capture guard");throws(()=>NativeFiles.Enumerate(@"C:\NeverAccess"),"native enumeration guard");throws(()=>NativeFiles.Attributes(@"C:\NeverAccess"),"native attributes guard");throws(()=>NativeFiles.SnapshotIdentity(@"C:\NeverAccess",true),"metadata identity guard");throws(()=>NativeFiles.OpenStream(@"C:\NeverAccess",FileMode.Open,FileAccess.Read,FileShare.Read),"backup stream guard");
        });
        test("Task policy denies a principal-write ACE and binds only same-user logon",delegate{
            assert(DeferredTaskPolicy.CreationFlags==18,"create-only + do-not-add-principal-ACE");string sid="S-1-5-21-100-200-300-1001",id=Guid.NewGuid().ToString("N");string xml=DeferredTaskPolicy.Xml(sid,VirtualStorage.Boundary+@"\ProgramData\SlicerCleaner\Pending\"+id,id);System.Xml.XmlDocument doc=new System.Xml.XmlDocument();doc.LoadXml(xml);System.Xml.XmlNamespaceManager ns=new System.Xml.XmlNamespaceManager(doc.NameTable);ns.AddNamespace("t","http://schemas.microsoft.com/windows/2004/02/mit/task");
            assert(doc.SelectSingleNode("//t:Principal/t:UserId",ns).InnerText==sid&&doc.SelectSingleNode("//t:LogonTrigger/t:UserId",ns).InnerText==sid,"exact user principal and trigger");assert(doc.SelectSingleNode("//t:LogonType",ns).InnerText=="InteractiveToken"&&doc.SelectSingleNode("//t:RunLevel",ns).InnerText=="HighestAvailable","interactive elevated token, no password/SYSTEM");assert(doc.SelectSingleNode("//t:Delay",ns).InnerText=="PT30S"&&doc.SelectSingleNode("//t:AllowHardTerminate",ns).InnerText=="false","delayed and no forced uninstall termination");assert(doc.SelectNodes("//t:BootTrigger|//t:RegistrationTrigger|//t:Repetition",ns).Count==0&&doc.SelectSingleNode("//t:Arguments",ns).InnerText=="--resume-cleanup "+id,"only fixed one-shot continuation action");
        });
        test("Force removes readonly/hidden/system and ACL-denied garbage without touching models",delegate{
            Simulation s=new Simulation();string trash=Data(s)+@"\cache\protected.tmp",model=Data(s)+@"\projects\part.3mf";s.Storage.AddFile(trash,"garbage");s.Storage.SetAttributes(trash,FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReadOnly);s.Storage.SetDenied(trash,true);s.Storage.ForceAccess=true;CleanupPlan p=Plan(s);CleanupResult r=Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\forced.log",true,null);assert(!s.Storage.Contains(trash)&&r.Failures==0,"force cleans authorized RAM object");assert(s.Storage.ReadText(model)=="project bytes","recognized 3MF protected");assert(s.Storage.Contains(VirtualStorage.Boundary+@"\Personal\Do not touch.3mf"),"outside roots unchanged");
        });
        test("An open file remains blocked even with force privilege",delegate{
            Simulation s=new Simulation();s.Storage.ForceAccess=true;string path=Data(s)+@"\cache\old.tmp";s.Storage.SetLocked(path,true);CleanupPlan p=Plan(s);assert(DeferredCleanup.HasPending(p),"incomplete busy root eligible for explicit restart consent");assert(p.Items.Where(i=>i.Root.Path==Data(s)).All(i=>!i.Eligible),"no premature root deletion");
        });
        test("An exclusively locked root can retain a metadata identity for restart consent",delegate{
            Simulation s=new Simulation();string data=Data(s);s.Storage.SetLocked(data,true);CleanupPlan p=Plan(s);RootTarget root=p.Roots.Single(r=>PathRules.Same(r.Path,data));assert(!root.Complete&&root.Identity!=null&&DeferredCleanup.HasPending(p),"metadata-only ID without reading locked contents");MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime);s.Storage.SetLocked(data,false);CleanupResult result=Resume(s,job,runtime);assert(result.Failures==0&&result.SavedModelFiles>0&&!s.Storage.Contains(data+@"\cache\old.tmp"),"normal protected cleanup after unlock/reboot");
        });
        test("Declined restart creates no job/task or restart request",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=DeferredCleanup.Capture(Plan(s),true,Safe);assert(DeferredCleanup.Schedule(job,runtime,false)==null,"declined");assert(runtime.Stages==0&&runtime.Restarts==0&&runtime.Claims==0,"zero runtime actions");
        });
        test("Protected queue failure prevents restart",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);runtime.FailStage=true;throws(()=>DeferredCleanup.Schedule(DeferredCleanup.Capture(Plan(s),false,null),runtime,true),"queue failure");assert(runtime.Restarts==0,"no reboot without durable queue");
        });
        test("Restart refusal leaves a cancellable durable job",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);runtime.FailRestart=true;DeferredJob job=DeferredCleanup.Capture(Plan(s),false,null);throws(()=>DeferredCleanup.Schedule(job,runtime,true),"restart failure");assert(runtime.Stages==1&&runtime.Restarts==0,"queue exists but no reboot");runtime.Cancel(job.Id);runtime.Boot="boot-2";throws(()=>Resume(s,job,runtime),"cancelled job cannot run");assert(s.Storage.RemovedFiles==0,"nothing cleaned");
        });
        test("Signing out and in without a reboot cannot consume or execute the job",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=DeferredCleanup.Capture(Plan(s),false,null);DeferredCleanup.Schedule(job,runtime,true);CleanupResult r=Resume(s,job,runtime);assert(runtime.Claims==0&&s.Storage.RemovedFiles==0&&r.Messages[0].Contains("Waiting"),"same-boot guard");
        });
        test("After a reboot the same-user worker safeguards models then cleans once",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,Plan(s),runtime);CleanupResult r=Resume(s,job,runtime);assert(r.DeletedFiles>0&&r.SavedModelFiles>0&&r.Failures==0,"complete resumed workflow");assert(runtime.Claims==1&&runtime.Finishes==1,"one-shot terminal report");assert(s.Storage.Contains(r.ModelFolder+@"\completed.json"),"durable safe model archive");assert(!s.Storage.Contains(Data(s)+@"\cache\old.tmp"),"cache gone");throws(()=>Resume(s,job,runtime),"cannot replay");assert(runtime.Claims==1,"only one claim");
        });
        test("An incomplete busy root is rescanned after reboot and includes all non-model garbage",delegate{
            Simulation s=new Simulation();string trash=Data(s)+@"\cache\old.tmp";s.Storage.SetLocked(trash,true);CleanupPlan p=Plan(s);MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime);s.Storage.SetLocked(trash,false);s.Storage.AddFile(Data(s)+@"\cache\opaque.new-format","disposable");CleanupResult r=Resume(s,job,runtime);assert(r.Failures==0&&!s.Storage.Contains(trash)&&!s.Storage.Contains(Data(s)+@"\cache\opaque.new-format"),"authorized incomplete-root scan cleans all garbage");assert(r.SavedModelFiles>0,"3MF secured before deletion");
        });
        test("Wrong account, expired authorization and future clock block continuation",delegate{
            foreach(int mode in new[]{0,1,2}){Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,Plan(s),runtime);if(mode==0)runtime.Sid="S-1-5-21-different";if(mode==1)runtime.Time=runtime.Time.AddDays(8);if(mode==2)runtime.Time=runtime.Time.AddHours(-1);throws(()=>Resume(s,job,runtime),"account/time guard "+mode);assert(runtime.Claims==0&&s.Storage.RemovedFiles==0,"no claim or deletion "+mode);}
        });
        test("Replaced root and changed reviewed files survive restart",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,Plan(s),runtime,false);string root=Data(s);s.Storage.SimulateInstallerRemoval(root);s.Storage.AddFile(root+@"\settings.json","replacement unrelated data");throws(()=>Resume(s,job,runtime),"root ID changed");assert(s.Storage.ReadText(root+@"\settings.json")=="replacement unrelated data","substituted folder intact");
            s=new Simulation();runtime=Runtime(s);job=Queue(s,Plan(s),runtime,false);string file=Data(s)+@"\cache\old.tmp";s.Storage.AddFile(file,"new unrelated file");s.Storage.AddFile(Data(s)+@"\cache\new.json","new after complete review");Resume(s,job,runtime);assert(s.Storage.ReadText(file)=="new unrelated file"&&s.Storage.Contains(Data(s)+@"\cache\new.json"),"changed and new files need fresh review");
        });
        test("Deselected roots and explicit Keep choices persist across restart",delegate{
            Simulation s=new Simulation();CleanupPlan p=Plan(s);p.Roots.Single(r=>PathRules.Same(r.Path,Data(s))).Enabled=false;PlanItem keep=p.Items.First(i=>i.Eligible);keep.Remove=false;keep.Reason="Kept by user";MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime,false);Resume(s,job,runtime);assert(s.Storage.Contains(Data(s)+@"\cache\old.tmp"),"excluded data root");assert(s.Storage.Contains(keep.Path),"explicitly kept file");
        });
        test("Models added after review are secured before automatic cleanup",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,Plan(s),runtime);
            string original=Data(s)+@"\cache\late.STL";
            s.Storage.AddFile(original,"late model bytes");
            CleanupResult r=Resume(s,job,runtime);
            var manifest=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(s.Storage.ReadText(r.ModelFolder+@"\completed.json"));
            var record=((object[])manifest["files"]).Cast<Dictionary<string,object>>().Single(file=>PathRules.Same((string)file["original"],original));
            assert(r.Failures==0&&!s.Storage.Contains(original)&&s.Storage.ReadText((string)record["saved"])=="late model bytes","new model safe copy");
        });
        test("Still-busy model, running slicer and failed backup stop without a retry loop",delegate{
            foreach(int mode in new[]{0,1,2}){Simulation s=new Simulation();MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,Plan(s),runtime);if(mode==0)s.Storage.SetLocked(Data(s)+@"\projects\part.3mf",true);if(mode==1)s.Scope.SimulateRunning=true;if(mode==2)s.Storage.BeforeCopy=(a,b)=>{throw new IOException("full destination");};throws(()=>Resume(s,job,runtime),"blocked mode "+mode);assert(s.Storage.RemovedFiles==0&&runtime.Finishes==1&&runtime.Restarts==1,"no deletion/restart loop "+mode);assert(s.Storage.Contains(Data(s)+@"\projects\part.3mf"),"source model intact");throws(()=>Resume(s,job,runtime),"consumed failure does not replay");}
        });
        test("Changed previous safe copy prevents automatic deletion",delegate{
            Simulation s=new Simulation();CleanupPlan p=Plan(s);DeferredJob job=DeferredCleanup.Capture(p,true,Safe);ModelArchive.Prepare(p,Safe,null,CancellationToken.None);DeferredCleanup.AddSavedCopies(job,p);string saved=p.SavedModels.Files[0].Saved;MemoryDeferredRuntime runtime=Runtime(s);DeferredCleanup.Schedule(job,runtime,true);runtime.Boot="boot-2";s.Storage.AddFile(saved,"tampered model archive");throws(()=>Resume(s,job,runtime),"prior archive identity/hash changed");assert(s.Storage.RemovedFiles==0,"garbage not deleted");
        });
        foreach(PackageKind kind in new[]{PackageKind.Msi,PackageKind.Msix})test(kind+" automatic continuation uses exact package identity and protected model workflow",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==kind);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime);CleanupResult r=Resume(s,job,runtime);assert(r.RemovedPackages==1&&r.Failures==0&&r.SavedModelFiles>0,"managed package removed after safe copy");assert(s.Scope.PackageBackend.Calls==1,"one exact Windows-service call");
        });
        test("Mandatory package Recovery copies remain bound when optional model relocation is off",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==PackageKind.Msi);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);DeferredJob job=DeferredCleanup.Capture(p,false,null);s.Scope.PackageBackend.OutcomeCode=3010;CleanupResult first=CleanupWorkflow.Execute(p,VirtualStorage.Boundary+@"\Reports\reboot-package.log",true,null,CancellationToken.None);DeferredCleanup.AddSavedCopies(job,p);assert(first.RebootRequired&&job.Saved.Count>0,"mandatory verified Recovery is bound independently of optional archive");MemoryDeferredRuntime runtime=Runtime(s);DeferredCleanup.Schedule(job,runtime,true);runtime.Boot="boot-2";s.Storage.AddFile(job.Saved[0].Path,"tampered mandatory Recovery");throws(()=>Resume(s,job,runtime),"changed mandatory copy blocks automatic continuation");assert(s.Scope.PackageBackend.Calls==1&&s.Storage.RemovedFiles==0,"no second uninstall or residual erase");
        });
        test("A package updated after restart is preserved",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime);i.Package.Version="9.9.9";throws(()=>Resume(s,job,runtime),"changed package binding");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.RemovedFiles==0,"updated app untouched");
        });
        test("New overlapping package and new registered app block automatic cleanup",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==PackageKind.Msix);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime);ManagedPackage updated=DeferredCleanup.Json.Deserialize<ManagedPackage>(DeferredCleanup.Json.Serialize(i.Package));updated.Id=updated.Id.Replace("4.2.0.0","9.9.0.0");if(updated.Id==i.Package.Id)updated.Id+="new";updated.Version="9.9.0.0";s.Scope.PackageBackend.Records.Remove(i.Package);s.Scope.PackageBackend.Records.Add(updated);throws(()=>Resume(s,job,runtime),"new same-family version blocked");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.RemovedFiles==0,"new package untouched");
            s=new Simulation();runtime=Runtime(s);job=Queue(s,Plan(s),runtime,false);s.Scope.DeferredOwnershipCheck=j=>{throw new IOException("Other registered software now owns this root");};Simulation changed=s;MemoryDeferredRuntime rt=runtime;DeferredJob pending=job;throws(()=>Resume(changed,pending,rt),"new registered overlap");assert(s.Storage.RemovedFiles==0,"nothing deleted under new owner");
        });
        test("Previously removed managed package still allows its reviewed user residue cleanup",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==PackageKind.Msix);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);MemoryDeferredRuntime runtime=Runtime(s);DeferredJob job=Queue(s,p,runtime,false);s.Scope.PackageBackend.Records.Remove(i.Package);CleanupResult r=Resume(s,job,runtime);assert(s.Scope.PackageBackend.Calls==0&&r.DeletedFiles>0,"orphan cache cleanup without another uninstall");assert(s.Storage.Contains(i.Package.PayloadPaths[0]+@"\samples\part.STL"),"WindowsApps is never raw-deleted");
        });
    }
}
