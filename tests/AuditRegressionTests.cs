using System;
using System.IO;
using System.Linq;
using System.Threading;
using SlicerCleaner;
internal static class AuditRegressionTests
{
    private static CleanupPlan Managed(Simulation s,Installation i){return CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);}
    private static CleanupPlan Orca(Simulation s){return PlanBuilder.Build(s.Inventory,new[]{s.Inventory.Installations.First(i=>i.Product.Id=="orca")},true,s.Scope,CancellationToken.None,null);}
    private static DeferredJob Queue(Simulation s,CleanupPlan p,MemoryDeferredRuntime runtime){DeferredJob job=DeferredCleanup.Capture(p,false,null);DeferredCleanup.Schedule(job,runtime,true);runtime.Boot="boot-2";return job;}
    private static CleanupResult Resume(Simulation s,DeferredJob job,MemoryDeferredRuntime runtime){return DeferredCleanup.Resume(job.Id,runtime,s.Scope,new MemoryRegistrationStore(s.Scope),null,CancellationToken.None);}
    internal static void Baseline(Action<string,Action> test,Action<bool,string> assert,Action<Action,string> throws){
        test("Slicer utilities are excluded while genuine unknown slicers remain candidates",delegate{
            foreach(string name in new[]{"Slicer Cleaner","SlicerCleaner 2.6.2","Slicer Cleaner Simulator","Slicer Cleanup","Slicer clean-up utility","OrcaSlicer Uninstaller"})assert(!Discovery.UnknownCandidate(name),"utility excluded: "+name);
            assert(Discovery.UnknownCandidate("Rainbow16 Orca Slicer")&&Discovery.UnknownCandidate("Future Slicer Pro"),"genuine locally detected slicers remain eligible for identity verification");
        });
        test("Cleaner registration remains a foreign ownership witness without becoming a slicer",delegate{
            InventorySnapshot inventory=new InventorySnapshot();Registration own=new Registration{DisplayName="Slicer Cleaner",Publisher="Damian Brokowski (AlphaStudioDE)",InstallPath=VirtualStorage.Boundary+@"\Programs\Slicer Cleaner"};Registration other=new Registration{DisplayName="Rainbow16 Orca Slicer",Publisher="Example Publisher",InstallPath=VirtualStorage.Boundary+@"\Programs\Rainbow16 Orca Slicer"};inventory.Raw.Add(own);inventory.Raw.Add(other);Discovery.MatchRegistrations(inventory);
            assert(inventory.Raw.Contains(own)&&own.Product==null,"own registration preserved as a foreign ownership witness");assert(inventory.Installations.Count==1&&inventory.Installations[0].Registration==other,"only the genuine slicer is listed");
        });
        foreach(string relative in new[]{@"\Programs\Slicer Cleaner",@"\AppData\Local\SlicerCleaner",@"\ProgramData\SlicerCleaner"}){string protectedRoot=VirtualStorage.Boundary+relative;test("Cleaner roots and their ancestors/children cannot be selected: "+relative,delegate{
            Simulation s=new Simulation();foreach(string path in new[]{protectedRoot,protectedRoot+@"\Recovery\part.3mf",Path.GetDirectoryName(protectedRoot)})throws(()=>s.Scope.AssertTarget(path),"cleanup overlapping Cleaner storage is blocked");
            s.Scope.AssertTarget(protectedRoot+" Neighbor");s.Scope.AssertPath(protectedRoot+@"\Recovery\part.3mf");assert(s.Storage.RemovedFiles==0,"no files deleted; non-cleanup access remains available for safeguarding");
        });}
        foreach(PackageKind kind in new[]{PackageKind.Msi,PackageKind.Msix})foreach(bool payload in new[]{false,true}){PackageKind selectedKind=kind;bool payloadRoot=payload;test("Managed package cannot cover Cleaner recovery / "+kind+" / payload="+payload,delegate{
            Simulation s=new Simulation(true);Installation item=s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==selectedKind);string protectedPath=Path.Combine(s.Scope.LocalData,@"SlicerCleaner\Recovery\saved.3mf");s.Storage.AddFile(protectedPath,"verified recovery bytes");if(payloadRoot)item.Package.PayloadPaths=new[]{Path.GetDirectoryName(protectedPath)};else item.Package.ExtraModels=new[]{protectedPath};
            throws(()=>Managed(s,item),"managed scope overlapping Cleaner storage rejected before removal");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.RemovedFiles==0&&s.Storage.ReadText(protectedPath)=="verified recovery bytes","no package operation or model loss");
        });}
        test("Data-only cleanup tolerates unchanged unreviewed uninstall child records",delegate{
            Simulation s=new Simulation();Installation selected=s.Inventory.Installations.First(i=>i.Product.Id=="orca");selected.Registration.ChildKeys=2;s.Registry.Put(selected.Registration);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{selected},true,s.Scope,CancellationToken.None,null,false);
            CleanupResult result=Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\child-data-only.log",false,null,CancellationToken.None);assert(result.Failures==0&&result.DeletedFiles>0,"data cleanup is independent of registry child removal schema");assert(s.Storage.Contains(selected.InstallPath+@"\orca-slicer.exe")&&s.Registry.Read(selected.Registration)!=null,"application and registration retained");
        });
        test("Registry witness ignores derived installation paths when raw registration metadata is unchanged",delegate{
            Product p=Catalog.Get("orca");Registration effective=new Registration{Product=p,Hive=Microsoft.Win32.RegistryHive.CurrentUser,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+@"\same-raw-entry",DisplayName=p.Name,Publisher=p.Publishers[0],InstallPath=VirtualStorage.Boundary+@"\Programs\OrcaSlicer"};Registration raw=new Registration{Product=p,Hive=effective.Hive,View=effective.View,SubKey=effective.SubKey,DisplayName=effective.DisplayName,Publisher=effective.Publisher};assert(RegistrationWitness.Capture(effective).Matches(raw),"derived bootstrap path is not mistaken for a changed Windows value");
        });
        test("A separate new version does not block application-only cleanup without shared data",delegate{
            Simulation s=new Simulation();Installation old=s.Inventory.Installations.First(i=>i.Product.Id=="orca");CleanupPlan p=PlanBuilder.Build(s.Inventory,new[]{old},false,s.Scope,CancellationToken.None,null);s.Inventory.Raw.Add(new Registration{Product=old.Product,DisplayName="OrcaSlicer 9.9",InstallPath=VirtualStorage.Boundary+@"\Programs\OrcaSlicer 9.9",SubKey=Discovery.UninstallKey+@"\new-app-only-version"});CleanupResult result=Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\app-only-version.log",true,null,CancellationToken.None);assert(result.DeletedFiles>0&&result.Failures==0,"only the selected application is removed");assert(s.Storage.Contains(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\cache\old.tmp"),"shared data remains excluded");
        });
        test("Reviewed version ownership witnesses are sealed and copied into restart jobs",delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);DeferredJob job=DeferredCleanup.Capture(p,false,null);string before=job.ProductRegistrations[0].State.DisplayVersion;p.ProductRegistrations[0].State.DisplayVersion="forged";assert(job.ProductRegistrations[0].State.DisplayVersion==before,"restart DTO has no mutable alias to the review");throws(()=>Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\witness-tamper.log",true,null,CancellationToken.None),"version witness mutation invalidates authorization");assert(s.Storage.RemovedFiles==0,"tampered snapshot cannot clean");
        });
        foreach(bool deferred in new[]{false,true}){bool resume=deferred;test("A newly registered version cannot silently join reviewed shared-data cleanup / restart="+resume,delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);MemoryDeferredRuntime runtime=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredJob job=resume?Queue(s,p,runtime):null;
            string install=VirtualStorage.Boundary+@"\Programs\OrcaSlicer 9.9";Registration fresh=new Registration{Product=Catalog.Get("orca"),Hive=Microsoft.Win32.RegistryHive.CurrentUser,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+@"\new-orca-version",DisplayName="OrcaSlicer 9.9",InstallPath=install,OriginalLocation=install,Publisher=Catalog.Get("orca").Publishers[0],Store=s.Registry};s.Inventory.Raw.Add(fresh);s.Registry.Put(fresh);
            throws(()=>{if(resume)DeferredCleanup.Resume(job.Id,runtime,s.Scope,s.Registry,null,CancellationToken.None);else Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\new-version.log",true,null,CancellationToken.None);},"new product version requires fresh shared-data review");assert(s.Storage.RemovedFiles==0&&s.Storage.ReadText(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\projects\part.3mf")=="project bytes","no reviewed files or original models changed");
        });}
        test("Data-only review binds the registered version even without an uninstall entry in the plan",delegate{
            Simulation s=new Simulation();Installation selected=s.Inventory.Installations.First(i=>i.Product.Id=="orca");CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{selected},true,s.Scope,CancellationToken.None,null,false);assert(p.Registrations.Count==0,"no uninstall authorized");
            selected.Registration.DisplayVersion="9.9";RegistrationState changed=selected.Registration.State();s.Registry.Change(selected.Registration,changed);
            throws(()=>Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\changed-data-version.log",false,null,CancellationToken.None),"upgraded shared owner requires a fresh review");assert(s.Storage.RemovedFiles==0,"data-only version change blocks deletion");
        });
        foreach(bool deferred in new[]{false,true}){bool restart=deferred;test("A known shared-data owner cannot escape review by changing product identity / restart="+restart,delegate{
            Simulation s=new Simulation();Installation selected=s.Inventory.Installations.First(i=>i.Product.Id=="orca");CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{selected},true,s.Scope,CancellationToken.None,null,false);MemoryDeferredRuntime runtime=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredJob job=restart?Queue(s,p,runtime):null;
            selected.Registration.DisplayName="Unrelated Tool";selected.Registration.Product=null;s.Registry.Change(selected.Registration,selected.Registration.State());
            throws(()=>{if(restart)DeferredCleanup.Resume(job.Id,runtime,s.Scope,s.Registry,null,CancellationToken.None);else Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\renamed-owner.log",false,null,CancellationToken.None);},"a known registry key remains bound when its new name is outside the catalog");assert(s.Storage.RemovedFiles==0&&s.Storage.ReadText(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\projects\part.3mf")=="project bytes","changed ownership preserves all original files");
        });}
        foreach(bool expire in new[]{false,true}){bool expired=expire;test("Safeguard rechecks review and ownership after copying / expired="+expired,delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);string[] models=p.Items.Where(ModelArchive.IsModel).Select(i=>i.Path).ToArray();bool injected=false;
            s.Storage.BeforeCopy=(source,target)=>{if(injected)return;injected=true;if(expired)p.CreatedUtc=DateTime.UtcNow.AddMinutes(-21);else s.Inventory.Raw.Add(new Registration{DisplayName="New foreign application",InstallPath=p.Roots.First(r=>r.Kind==RootKind.Installation).Path+@"\OtherTool"});};
            throws(()=>ModelArchive.Prepare(p,VirtualStorage.Boundary+@"\SafeAfterReview",null,CancellationToken.None),"late review/ownership change blocks relocation");
            foreach(string model in models)assert(s.Storage.Contains(model),"all original models remain after a late authorization change");assert(s.Storage.RemovedFiles==0&&s.Scope.PackageBackend.Calls==0,"no garbage/package removal");
        });}
        test("Late foreign ownership during Recovery staging blocks package transaction",delegate{
            Simulation s=new Simulation(true);Installation item=s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==PackageKind.Msi);CleanupPlan p=Managed(s,item);bool injected=false;
            s.Storage.BeforeCopy=(source,target)=>{if(injected)return;injected=true;s.Inventory.Raw.Add(new Registration{DisplayName="New foreign application",InstallPath=item.InstallPath+@"\OtherTool"});};
            throws(()=>CleanupWorkflow.Execute(p,VirtualStorage.Boundary+@"\Reports\late-owner.log",true,null,CancellationToken.None),"late foreign registration blocks uninstall");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.Contains(item.InstallPath+@"\resources\sample.STL"),"no Windows transaction and original model intact");
        });
        test("Recovery never restores files into a newly registered foreign application",delegate{
            Simulation s=new Simulation(true);Installation item=s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==PackageKind.Msi);CleanupPlan p=Managed(s,item);
            s.Scope.PackageBackend.OnRemove=package=>s.Inventory.Raw.Add(new Registration{DisplayName="New foreign application",InstallPath=item.InstallPath+@"\resources"});
            CleanupResult result=null;try{result=CleanupWorkflow.Execute(p,VirtualStorage.Boundary+@"\Reports\restore-owner.log",true,null,CancellationToken.None);}catch(IOException){}
            assert(s.Scope.PackageBackend.Calls==1,"one simulated Windows transaction");assert(!s.Storage.Contains(item.InstallPath+@"\resources\sample.STL"),"foreign application's path is not recreated by recovery");assert(result!=null&&result.Failures>0,"post-transaction ownership change is reported in the result");
            assert(p.SavedRecovery.Count>0&&p.SavedRecovery.All(copy=>s.Storage.Contains(copy.Path)),"verified Recovery copies remain available");
            assert(result.RemovedPackages==1,"confirmed package removal is counted even when restoration is blocked");
        });
        test("Package simulation removes external manifest aliases and updates remaining hard links",delegate{
            Simulation s=new Simulation(true);Installation item=s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==PackageKind.Msi);string external=VirtualStorage.Boundary+@"\ExternalManifest\part.3mf",personal=VirtualStorage.Boundary+@"\Personal\shared.3mf";s.Storage.AddFile(external,"shared model bytes");s.Storage.AddHardLink(external,personal);item.Package.ExtraModels=new[]{external};
            s.Scope.PackageBackend.Remove(item.Package);assert(!s.Storage.Contains(external),"fake Windows service removes manifest-owned external alias");assert(s.Storage.ReadText(personal)=="shared model bytes"&&s.Storage.Snapshot(personal,false).Links==1,"unselected alias bytes and updated link count retained");
        });
        test("Replacing one RAM file alias keeps other aliases and their link counts consistent",delegate{
            VirtualStorage storage=new VirtualStorage();string first=VirtualStorage.Boundary+@"\alias-a.3mf",second=VirtualStorage.Boundary+@"\alias-b.3mf";storage.AddFile(first,"original bytes");storage.AddHardLink(first,second);storage.AddFile(first,"replacement bytes");assert(storage.ReadText(second)=="original bytes"&&storage.Snapshot(second,false).Links==1,"replacement unlinks exactly the replaced name");assert(storage.ReadText(first)=="replacement bytes"&&storage.Snapshot(first,false).Links==1,"replacement has its own file identity");
        });
        foreach(bool safeguard in new[]{false,true}){bool archive=safeguard;test("Hard-linked external MSI model is secured before Windows removal / archive="+archive,delegate{
            Simulation s=new Simulation(true);Installation item=s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==PackageKind.Msi);string external=VirtualStorage.Boundary+@"\ExternalManifest\part.3mf",personal=VirtualStorage.Boundary+@"\Personal\shared.3mf";s.Storage.AddFile(external,"shared model bytes");s.Storage.AddHardLink(external,personal);item.Package.ExtraModels=new[]{external};CleanupPlan p=Managed(s,item);
            assert(p.Roots.Single(root=>PathRules.Same(root.Path,external)).Complete,"manifest-owned hard-linked model is a complete protection scope");
            CleanupResult result=ModelArchive.Execute(p,VirtualStorage.Boundary+@"\Reports\external-link-"+archive+".log",archive,VirtualStorage.Boundary+@"\ChosenLinkedModels",true,null,CancellationToken.None);
            assert(result.RemovedPackages==1&&result.Failures==0,"one Windows removal with verified model protection");assert(!s.Storage.Contains(external)&&s.Storage.ReadText(personal)=="shared model bytes"&&s.Storage.Snapshot(personal,false).Links==1,"selected alias removed and personal alias unchanged");
            assert(p.SavedRecovery.Count>0&&p.SavedRecovery.All(copy=>ModelArchive.Fingerprint(s.Scope,copy.Path,CancellationToken.None).Hash==copy.Hash),"mandatory Recovery copies remain verified");
            if(archive){ModelArchiveEntry saved=p.SavedModels.Files.Single(copy=>PathRules.Same(copy.Original,external));assert(s.Storage.ReadText(saved.Saved)=="shared model bytes","user-selected safe model copy is intact");}
        });}
        test("Version-only residue ancestry has a bounded iterative qualification",delegate{
            string root=VirtualStorage.Boundary+@"\AppData\Local\OrcaSlicer",path=root;Product product=Catalog.Get("orca");
            for(int i=0;i<80;i++)path=Path.Combine(path,"1");assert(ResidueDiscovery.Qualified(product,path),"ordinary bounded version ancestry identifies product");
            path=Path.Combine(path,"1");assert(!ResidueDiscovery.Qualified(product,path),"over-depth version ancestry rejected");
            for(int i=0;i<1500;i++)path=Path.Combine(path,"1");assert(!ResidueDiscovery.Qualified(product,path),"deep supplied path returns without recursive stack growth");
        });
        test("Destination creation creates one checked child at a time",delegate{
            VirtualStorage storage=new VirtualStorage();string target=VirtualStorage.Boundary+@"\Safe\Nested\Models";var created=new System.Collections.Generic.List<string>();
            DirectoryCreation.Ensure(storage,target,VirtualStorage.Boundary,path=>{assert(storage.Exists(Path.GetDirectoryName(path),true),"parent exists before single-child creation");created.Add(path);storage.AddDirectory(path);});
            assert(created.Count==3&&storage.Exists(target,true),"all three checked components created");int count=storage.Count;storage.EnsureDirectory(target);assert(storage.Count==count,"existing destination does not create duplicate nodes");
        });
        test("Destination creation refuses an existing link before creating descendants",delegate{
            VirtualStorage storage=new VirtualStorage();string parent=VirtualStorage.Boundary+@"\Safe";storage.AddDirectory(parent);storage.SetReparse(parent);int count=storage.Count;
            throws(()=>storage.EnsureDirectory(parent+@"\Nested\Models"),"linked ancestor rejected");assert(storage.Count==count&&!storage.Contains(parent+@"\Nested"),"no descendants created through link");
        });
        test("A destination child substituted during creation cannot receive further writes",delegate{
            VirtualStorage storage=new VirtualStorage();string parent=VirtualStorage.Boundary+@"\Safe";storage.AddDirectory(parent);int calls=0;storage.BeforeDirectoryCreate=path=>{calls++;storage.AddDirectory(path);storage.SetReparse(path);};
            throws(()=>storage.EnsureDirectory(parent+@"\Nested\Models"),"new child substitution rejected");assert(calls==1&&!storage.Contains(parent+@"\Nested\Models"),"stopped before creating any descendant");
        });
        test("Archive destination substitution leaves originals and garbage intact",delegate{
            Simulation s=new Simulation();CleanupPlan plan=Orca(s);string safe=VirtualStorage.Boundary+@"\ChosenModels",model=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\projects\part.3mf";s.Storage.AddDirectory(safe);s.Storage.BeforeDirectoryCreate=path=>{if(PathRules.Same(Path.GetDirectoryName(path),safe)){s.Storage.AddDirectory(path);s.Storage.SetReparse(path);}};
            throws(()=>ModelArchive.Execute(plan,VirtualStorage.Boundary+@"\Reports\substitution.log",true,safe,true,null,CancellationToken.None),"archive substitution stops cleanup");assert(s.Storage.ReadText(model)=="project bytes"&&s.Storage.RemovedFiles==0&&s.Scope.PackageBackend.Calls==0,"no original move or garbage/package removal");
        });
        test("Recovery destination substitution blocks Windows package removal",delegate{
            Simulation s=new Simulation(true);Installation item=s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==PackageKind.Msi);CleanupPlan plan=Managed(s,item);string recovery=Path.Combine(s.Scope.LocalData,@"SlicerCleaner\Recovery");s.Storage.BeforeDirectoryCreate=path=>{if(PathRules.Same(path,recovery)){s.Storage.AddDirectory(path);s.Storage.SetReparse(path);}};
            throws(()=>CleanupWorkflow.Execute(plan,VirtualStorage.Boundary+@"\Reports\recovery-substitution.log",true,null,CancellationToken.None),"recovery substitution blocks transaction");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.RemovedFiles==0&&s.Storage.Contains(item.InstallPath+@"\resources\sample.STL"),"package and shipped STL intact");
        });
        test("Directory destination boundary and file collisions fail without mutation",delegate{
            VirtualStorage storage=new VirtualStorage();string file=VirtualStorage.Boundary+@"\file";storage.AddFile(file,"must remain");int count=storage.Count;
            throws(()=>storage.EnsureDirectory(file+@"\child"),"file cannot be a directory parent");throws(()=>storage.EnsureDirectory(@"C:\Outside\child"),"outside boundary rejected");assert(storage.Count==count&&storage.ReadText(file)=="must remain","no file replacement or outside node");
        });
        test("Partially deselected MSI payload cannot become ordinary residue after restart",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==PackageKind.Msi);string second=VirtualStorage.Boundary+@"\Programs\SuperSlicer 2.8";s.Storage.AddFile(second+@"\library.dll","installed package bytes");i.Package.PayloadPaths=i.Package.PayloadPaths.Concat(new[]{second}).ToArray();CleanupPlan p=Managed(s,i);p.Roots.First(r=>r.Kind==RootKind.ManagedPayload).Enabled=false;assert(CleanupWorkflow.Active(p).Length==0,"package uninstall excluded");MemoryDeferredRuntime rt=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredJob job=Queue(s,p,rt);Resume(s,job,rt);assert(s.Scope.PackageBackend.Calls==0&&s.Storage.Contains(second+@"\library.dll"),"unselected installed payload must never be directly removed");
        });
        test("Replaced reviewed data root blocks a Windows uninstall before any transaction",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==PackageKind.Msi);CleanupPlan p=Managed(s,i);RootTarget data=p.Roots.First(r=>r.Kind==RootKind.Data);s.Storage.SimulateInstallerRemoval(data.Path);s.Storage.AddFile(data.Path+@"\replacement.json","unrelated replacement bytes");s.Scope.PackageBackend.OnRemove=x=>s.Storage.SimulateInstallerRemoval(data.Path);throws(()=>CleanupWorkflow.Execute(p,VirtualStorage.Boundary+@"\Reports\root-change.log",true,null,CancellationToken.None),"replaced root rejected");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.ReadText(data.Path+@"\replacement.json")=="unrelated replacement bytes","no Windows action against substituted tree");
        });
        test("Exact documented data namespace cannot contain other registered software",delegate{
            Simulation s=new Simulation();string path=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\OtherTool";s.Storage.AddFile(path+@"\app.exe","other program");s.Inventory.Raw.Add(new Registration{DisplayName="Other Tool",Product=Catalog.Get("cura"),InstallPath=path});throws(()=>Orca(s),"exact root overlap rejected");assert(s.Storage.Contains(path+@"\app.exe"),"other application unchanged");
        });
        test("New empty directory after a complete review needs a fresh review",delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);MemoryDeferredRuntime rt=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredJob job=Queue(s,p,rt);string dir=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\new-empty-folder";s.Storage.AddDirectory(dir);Resume(s,job,rt);assert(s.Storage.Contains(dir),"unreviewed empty folder retained");
        });
        test("MSIX payload reordering does not change package identity",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("qidi-print");string family="Fixture.QIDIPrint_abcdefghijklm";var a=new WindowsPackageRuntime.MsixRow{FullName="Fixture.QIDIPrint_4.2.0.0_x64__abcdefghijklm",Family=family,Name=p.Name,Publisher=p.Publishers[0],Version="4.2.0.0",Location=VirtualStorage.Boundary+@"\WindowsApps\z-payload",ManifestRead=true,Executables=new[]{"app.exe"}};var b=new WindowsPackageRuntime.MsixRow{FullName="Fixture.QIDIPrint_4.2.0.0_x86__abcdefghijklm",Family=family,Name=p.Name,Publisher=p.Publishers[0],Version="4.2.0.0",Location=VirtualStorage.Boundary+@"\WindowsApps\a-payload",ManifestRead=true,Executables=new[]{"app.exe"}};var json=DeferredCleanup.Json;ManagedPackage first=WindowsPackageRuntime.ParseMsix(json.Serialize(new[]{a,b}),s.Scope.Packages.CurrentUser,s.Scope.LocalData).Single(),second=WindowsPackageRuntime.ParseMsix(json.Serialize(new[]{b,a}),s.Scope.Packages.CurrentUser,s.Scope.LocalData).Single();assert(first.Binding()==second.Binding(),"same Windows package has order-independent payload metadata");
        });
        test("A package without authorized payload roots is never active",delegate{Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null);CleanupPlan p=Managed(s,i);p.Roots.RemoveAll(r=>r.Kind==RootKind.ManagedPayload);assert(CleanupWorkflow.Active(p).Length==0,"empty All cannot authorize uninstall");});
    }
}
internal static class AuditProbe
{
    private static int Cases,Failures,Assertions;
    private static void Assert(bool b,string m){Assertions++;if(!b)throw new Exception(m);}
    private static void Throws(Action a,string m){bool threw=false;try{a();}catch{threw=true;}Assert(threw,m);}
    private static void Case(string name,Action run){Cases++;try{run();Console.WriteLine("PASS "+name);}catch(Exception e){Failures++;Console.WriteLine("FAIL "+name+" | "+e.Message);}}
    private static int Main(){try{RuntimeIsolation.RequireProductionAccess();throw new Exception("Missing native guard");}catch(InvalidOperationException){}AuditRegressionTests.Baseline(Case,Assert,Throws);Console.WriteLine("AUDIT_PROBE cases="+Cases+" assertions="+Assertions+" failures="+Failures+" RAM-only native-IO=blocked");return Failures==0?0:1;}
}
