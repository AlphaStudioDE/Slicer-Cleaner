using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SlicerCleaner;
internal static class ExpansionTests
{
    public static void Run(Action<string,Action> test, Action<bool,string> assert, Action<Action,string> throws)
    {
        foreach(Product product in Catalog.All.Where(p=>p.CanClean))
        {
            Product p=product;
            test("Expanded application policy / wrong-product rejection / protected models: "+p.Id,delegate {
                Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();
                Registration r=s.Add(p.Id,p.Name+" 4.2",p.Name);Discovery.MatchRegistrations(s.Inventory);Installation i=s.Inventory.Installations.Single();
                CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{i},false,s.Scope,CancellationToken.None,null);
                assert(plan.Roots.Single().VerifiedApplications.Length>0,"positive executable proof");
                string outside=s.Inventory.Bases["Local"]+@"\OtherSlicer\personal.3mf";s.Storage.AddFile(outside,"untouched");
                CleanupResult result=Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\"+Guid.NewGuid().ToString("N")+".log",true,null);
                assert(result.DeletedRegistrations==1&&result.Failures==0,"selected app removed");
                assert(s.Storage.Contains(i.InstallPath+@"\resources\sample.STL"),"STL retained");assert(s.Storage.ReadText(i.InstallPath+@"\resources\sample.STL")=="protected shipped model","STL bytes unchanged");
                assert(!s.Storage.Contains(i.InstallPath+@"\resources\icon.png"),"owned application image removed");assert(s.Storage.Contains(outside),"outside product retained");
                if(p.RequireMetadataProof){
                    s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();r=s.Add(p.Id,p.Name+" 4.2",p.Name);Discovery.MatchRegistrations(s.Inventory);
                    string main=Path.Combine(r.InstallPath,p.Executables.FirstOrDefault()??"app.exe");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{ProductName="Unrelated Product",Description="Unrelated Product",CompanyName=p.Publishers[0],PortableExecutable=true});
                    Simulation wrong=s;throws(()=>PlanBuilder.Build(wrong.Inventory,wrong.Inventory.Installations,false,wrong.Scope,CancellationToken.None,null),"wrong PE identity must not authorize deletion");assert(s.Storage.RemovedFiles==0,"no changes on identity mismatch");
                }
            });
            test("Confirmed residue workflow / 3MF and CTP protection / unknown folder: "+p.Id,delegate {
                Simulation s=new Simulation();string path=VirtualStorage.Boundary+@"\Confirmed\"+p.FolderAliases[0];s.Storage.AddFile(path+@"\cache\old.tmp","temporary cache");s.Storage.AddFile(path+@"\cache\scene.3mf.tmp","3MF bytes");s.Storage.AddFile(path+@"\cache\scene.ctp.bak","CHITUBOX project bytes");s.Storage.AddFile(path+@"\my-personal-files\notes.json","unknown personal JSON");
                throws(()=>Discovery.AddConfirmedData(s.Inventory,p,path,s.Scope,false),"explicit confirmation required");
                Discovery.AddConfirmedData(s.Inventory,p,path,s.Scope,true);Installation entry=s.Inventory.Installations.Last();
                CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{entry},false,s.Scope,CancellationToken.None,null,false);
                assert(plan.Items.Single(x=>x.Path.EndsWith("old.tmp")).Eligible,"cache recognized");
                assert(!plan.Items.Single(x=>x.Path.EndsWith("scene.3mf.tmp")).Remove,"3MF protected");assert(!plan.Items.Single(x=>x.Path.EndsWith("scene.ctp.bak")).Remove,"CTP protected");
                assert(plan.Items.Single(x=>x.Path.EndsWith("notes.json")).Eligible,"non-model owned data eligible");
                CleanupResult result=Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\"+Guid.NewGuid().ToString("N")+".log",true,null);
                assert(result.DeletedFiles==2&&result.DeletedRegistrations==0,"confirmed non-model data removed");assert(s.Storage.Contains(path+@"\cache\scene.3mf.tmp"),"protected bytes remain");assert(s.Storage.ReadText(path+@"\cache\scene.3mf.tmp")=="3MF bytes"&&s.Storage.ReadText(path+@"\cache\scene.ctp.bak")=="CHITUBOX project bytes","3MF/CTP bytes unchanged");assert(!s.Storage.Contains(path+@"\my-personal-files\notes.json"),"non-model owned bytes removed");
            });
        }
        test("MSI application blocked; data-only plan never unregisters package",delegate{
            Simulation s=new Simulation();Installation entry=s.Inventory.Installations.First(i=>i.Product.Id=="super");
            throws(()=>PlanBuilder.Build(s.Inventory,new[]{entry},true,s.Scope,CancellationToken.None,null,true),"managed uninstall blocked");
            CleanupPlan p=PlanBuilder.Build(s.Inventory,new[]{entry},true,s.Scope,CancellationToken.None,null,false);assert(p.Roots.All(r=>r.Kind!=RootKind.Installation)&&p.Registrations.Count==0,"data-only scope");
            CleanupResult result=Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\msi-data.log",true,null);assert(result.DeletedRegistrations==0&&s.Registry.Read(entry.Registration)!=null,"MSI registration untouched");
        });
        test("Informational web/embedded entries never gain cleanup capability",delegate{assert(Catalog.All.Count(p=>!p.CanClean)==5,"five informational entries");foreach(Product p in Catalog.All.Where(p=>!p.CanClean)){Simulation s=new Simulation();throws(()=>Discovery.AddConfirmedData(s.Inventory,p,VirtualStorage.Boundary+@"\Confirmed\"+p.Name,s.Scope,true),"web/embedded immutable");}});
        test("Native metadata adapter cannot run in isolated build",delegate{throws(()=>WindowsExecutableIdentity.Read(@"C:\NeverAccess.exe"),"native metadata blocked before read");});
        test("Shared CHITUBOX namespace conflict cannot be bypassed by confirmed folder",delegate{
            Simulation s=new Simulation();Registration r=s.Add("chitubox","CHITUBOX 1.9","CHITUBOX");s.Inventory.Installations.Add(new Installation{Product=Catalog.Get("chitubox"),Registration=r,InstallPath=r.InstallPath});
            Installation basic=s.Inventory.Installations.First(i=>i.Product.Id=="chitubox-basic");throws(()=>PlanBuilder.Build(s.Inventory,new[]{basic},true,s.Scope,CancellationToken.None,null),"shared namespace blocked");
        });
        test("Data rule mutation invalidates sealed authorization",delegate{
            Simulation s=new Simulation();Installation entry=s.Inventory.Installations.First(i=>i.Product.Id=="lychee");CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{entry},true,s.Scope,CancellationToken.None,null);
            DataLocation rule=plan.Roots.First(r=>r.Kind==RootKind.Data).DataRule;string original=rule.Source;
            try{rule.Source="changed";throws(()=>Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\tampered.log",true,null),"rule fingerprint binding");assert(s.Storage.RemovedFiles==0,"no mutation");}finally{rule.Source=original;}
        });
        test("Embedded project databases, recovery and opaque binary cache are removed",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("lychee");string root=s.Inventory.Bases["Roaming"]+@"\LycheeSlicer";
            s.Storage.AddBytes(root+@"\cache\opaque.tmp",new byte[]{0,1,2,3,255,128,0});s.Storage.AddFile(root+@"\cache\workspace.json","{\"workspace\":{\"payload\":\"opaque\"}}");
            s.Storage.AddBytes(root+@"\IndexedDB\project.ldb",new byte[]{0,1,2,3});s.Storage.AddFile(root+@"\recovery\autosave.tmp","unknown project payload");s.Storage.AddBytes(root+@"\cache\invalid-utf8.tmp",new byte[]{65,66,67,0xc3});
            Installation i=s.Inventory.Installations.First(x=>x.Product==p);CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null);
            foreach(string tail in new[]{"opaque.tmp","workspace.json","invalid-utf8.tmp"})assert(plan.Items.Single(x=>x.Path.EndsWith(tail)).Eligible,"opaque payload eligible "+tail);
            assert(plan.Items.Single(x=>x.Path.EndsWith("project.ldb")).Eligible,"database eligible");assert(plan.Items.Single(x=>x.Path.EndsWith("autosave.tmp")).Eligible,"recovery eligible");
            Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\opaque.log",true,null);assert(!s.Storage.Contains(root+@"\IndexedDB\project.ldb"),"database bytes removed");assert(!s.Storage.Contains(root+@"\cache\workspace.json"),"embedded workspace removed");
        });
        test("Changed binary cache still fails full fingerprint revalidation",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("lychee");Installation entry=s.Inventory.Installations.First(i=>i.Product==p);CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{entry},true,s.Scope,CancellationToken.None,null);PlanItem item=plan.Items.First(i=>i.Path.EndsWith("old.tmp"));
            s.Storage.BeforeDelete=delegate(PlanItem i){if(i.Path==item.Path)s.Storage.ChangeBytesKeepingMetadata(item.Path,new byte[]{0,1,2,3});};CleanupResult r=Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\opaque-race.log",true,null);assert(r.Failures>0&&s.Storage.Contains(item.Path),"changed bytes rejected");
        });
        test("Cache archives/images/unknown files are removed; explicit model names and backups survive",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("lychee");string root=s.Inventory.Bases["Roaming"]+@"\LycheeSlicer";
            foreach(string name in new[]{"download.zip","image.png","opaque.weird","session.db","archive.7z","lost-project.json","database.sqlite"})s.Storage.AddFile(root+@"\cache\"+name,"embedded or unknown payload");
            foreach(string name in new[]{"part.3mf","part.STL","project.ctp","part.3mf.tmp","part.stl.bak","part.\u202e3mf"})s.Storage.AddFile(root+@"\cache\"+name,"protected model bytes");
            Installation entry=s.Inventory.Installations.First(i=>i.Product==p);CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{entry},true,s.Scope,CancellationToken.None,null);
            Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\cache-policy.log",true,null);
            foreach(string name in new[]{"download.zip","image.png","opaque.weird","session.db","archive.7z","lost-project.json","database.sqlite"})assert(!s.Storage.Contains(root+@"\cache\"+name),"cache removed "+name);
            foreach(string name in new[]{"part.3mf","part.STL","project.ctp","part.3mf.tmp","part.stl.bak","part.\u202e3mf"})assert(s.Storage.Contains(root+@"\cache\"+name),"known model survives "+name);
        });
        test("Filename-only policy remains bounded by selected product and full snapshots",delegate{
            assert(!ProductIdentity.PublisherMatches(Catalog.Get("eosprint"),"NotEOSMalware"),"publisher token boundary");
            assert(!Discovery.DedicatedLeaf(Catalog.Get("orca"),VirtualStorage.Boundary+@"\OrcaSlicer 2.0 Shared Programs"),"shared-looking install leaf rejected");
        });
        test("A newly detected slicer with strong local identity can remove its app",delegate{
            Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();Product p=Discovery.Unknown("Future Slicer 2.0","Future Vendor");string root=VirtualStorage.Boundary+@"\Programs\Future Slicer";s.Storage.AddFile(root+@"\future.exe","MZ synthetic executable");s.Storage.SetExecutableIdentity(root+@"\future.exe",new ExecutableIdentity{ProductName="Future Slicer",Description="Future Slicer",CompanyName="Future Vendor",PortableExecutable=true});
            Registration r=new Registration{DisplayName="Future Slicer 2.0",Publisher="Future Vendor",InstallPath=root,OriginalLocation=root,OriginalUninstall="",DisplayIcon=root+@"\future.exe",Hive=Microsoft.Win32.RegistryHive.CurrentUser,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+@"\future",Store=s.Registry,Product=p};s.Registry.Put(r);s.Inventory.Raw.Add(r);Discovery.MatchRegistrations(s.Inventory);
            CleanupPlan plan=PlanBuilder.Build(s.Inventory,s.Inventory.Installations,false,s.Scope,CancellationToken.None,null);CleanupResult result=Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\future.log",true,null);assert(result.DeletedFiles==1&&result.DeletedRegistrations==1,"new slicer is usable, not detection-only");
        });
        test("Missing local publisher and wrong PE identity never authorize an unknown root",delegate{assert(!Discovery.Unknown("Future Slicer").CanClean,"missing publisher");Product p=Discovery.Unknown("Future Slicer","Future Vendor");assert(!ProductIdentity.Matches(p,new ExecutableIdentity{ProductName="Other Product",CompanyName="Future Vendor",PortableExecutable=true}),"wrong product");});
        test("Fingerprint-only mode still rejects incomplete reads",delegate{string reason=null;throws(()=>NativeFiles.InspectContent(delegate(byte[] b){return 0;},new FileStamp{Length=3},CancellationToken.None,out reason,false,true),"full bytes required");});
        test("Managed WindowsApps/installer payload cannot be added as portable cleanup",delegate{Simulation s=new Simulation();foreach(string parent in new[]{"WindowsApps","Package Cache"}){string path=VirtualStorage.Boundary+"\\"+parent+@"\Lychee Slicer";s.Storage.AddFile(path+@"\app.exe","MZ");throws(()=>Discovery.AddPortable(s.Inventory,Catalog.Get("lychee"),path,s.Scope),"managed payload blocked");}assert(s.Storage.RemovedFiles==0,"no changes");});
        test("Managed/blocked app payload does not block independent user-data cleanup",delegate{
            Simulation s=new Simulation();Installation entry=s.Inventory.Installations.First(i=>i.Product.Id=="super");entry.InstallPath=VirtualStorage.Boundary+@"\WindowsApps\SuperSlicer";
            CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{entry},true,s.Scope,CancellationToken.None,null,false);assert(plan.Roots.All(r=>r.Kind==RootKind.Data),"only user data targeted");assert(plan.Registrations.Count==0,"managed registry excluded");
        });
        test("No invented automatic data namespaces for unverified proprietary layouts",delegate{foreach(Product p in Catalog.All.Where(p=>p.CanClean)){foreach(DataLocation d in p.Data)assert(!String.IsNullOrWhiteSpace(d.Source),"data source required");}assert(Catalog.Get("netfabb").Data.Length==0,"Autodesk vendor root not guessed");assert(Catalog.Get("anycubic-next").Data.Length==0,"Orca data not attributed to Anycubic");});
    }
}
