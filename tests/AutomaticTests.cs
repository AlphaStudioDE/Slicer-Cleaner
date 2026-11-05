using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SlicerCleaner;
internal static class AutomaticTests
{
    private static Simulation Empty(){Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();return s;}
    private static void Files(Simulation s,string path){
        s.Storage.AddFile(path+@"\settings.json","{\"seed\":1}");
        foreach(string file in new[]{@"Cache\old.tmp",@"Cache\embedded-project.json",@"IndexedDB\workspace.ldb",@"Sessions\state.db",@"Recovery\lost-project.tmp",@"icons\thumb.png"})s.Storage.AddFile(path+"\\"+file,"disposable owned bytes");
        foreach(string file in new[]{@"Cache\part.3mf",@"Cache\part.STL",@"Models\part.obj",@"Cache\part.3mf.tmp",@"Cache\part.stl.bak"})s.Storage.AddFile(path+"\\"+file,"protected bytes");
    }
    private static CleanupResult Execute(Simulation s,CleanupPlan plan){return Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\"+Guid.NewGuid().ToString("N")+".log",true,null);}
    private static CleanupPlan Plan(Simulation s,Installation i,bool applications=false){return PlanBuilder.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,applications);}
    private static Installation Installed(Simulation s,Product p){s.Add(p.Id,p.Name+" 4.2",p.Name);Discovery.MatchRegistrations(s.Inventory);return s.Inventory.Installations.Single();}
    private static byte[] Asar(string json){
        byte[] content=Encoding.UTF8.GetBytes(json);string header="{\"files\":{\"package.json\":{\"size\":"+content.Length+",\"offset\":\"0\"}}}";
        byte[] h=Encoding.UTF8.GetBytes(header);int headerSize=8+((h.Length+3)/4)*4;byte[] output=new byte[8+headerSize+content.Length];
        Array.Copy(BitConverter.GetBytes(4),0,output,0,4);Array.Copy(BitConverter.GetBytes(headerSize),0,output,4,4);Array.Copy(BitConverter.GetBytes(headerSize-4),0,output,8,4);Array.Copy(BitConverter.GetBytes(h.Length),0,output,12,4);Array.Copy(h,0,output,16,h.Length);Array.Copy(content,0,output,8+headerSize,content.Length);return output;
    }
    public static void Run(Action<string,Action> test,Action<bool,string> assert,Action<Action,string> throws)
    {
        Product[] newly=Catalog.All.Where(p=>p.CanClean&&p.Data.Length==0).ToArray();
        test("Automatic rule coverage is 73 desktop entries / 53 generic automatic policies",delegate{assert(newly.Length==53,"53 generic automatic policies");assert(Catalog.All.Count(p=>p.Automatic!=null)==73,"all desktop rules");assert(Catalog.All.Where(p=>!p.CanClean).All(p=>p.Automatic==null),"no fabricated web target");});
        foreach(Product value in newly){Product p=value;
            test("Automatic all-base cleanup, versions, models and application isolation: "+p.Id,delegate{
                Simulation s=Empty();Installation i=Installed(s,p);string relative=p.Automatic.Namespaces[0];
                foreach(string b in p.Automatic.Bases)Files(s,Path.Combine(s.Inventory.Bases[b],relative));
                string variant=Path.Combine(s.Inventory.Bases["Local"],relative+" 4.2.1");Files(s,variant);
                string unrelated=s.Inventory.Bases["Temp"]+@"\Unrelated\cache.bin";s.Storage.AddFile(unrelated,"other software");
                CleanupPlan plan=Plan(s,i);assert(plan.Roots.Count>=6,"five platform bases plus version; no folders chosen");assert(plan.Roots.All(r=>r.Kind!=RootKind.Installation),"data-only application isolation");assert(plan.Roots.All(r=>r.AutomaticProof.Count>0),"installed product proof bound to plan");
                CleanupResult result=Execute(s,plan);assert(result.Failures==0&&result.DeletedFiles>=42,"automatic cleanup completed");
                foreach(string b in p.Automatic.Bases){string path=Path.Combine(s.Inventory.Bases[b],relative);assert(!s.Storage.Contains(path+@"\settings.json")&&!s.Storage.Contains(path+@"\IndexedDB\workspace.ldb"),"settings and embedded database removed "+b);foreach(string model in new[]{@"Cache\part.3mf",@"Cache\part.STL",@"Models\part.obj",@"Cache\part.3mf.tmp",@"Cache\part.stl.bak"})assert(s.Storage.ReadText(path+"\\"+model)=="protected bytes","model bytes retained "+b+" "+model);}
                assert(s.Storage.Contains(unrelated),"general temp untouched");assert(s.Storage.Contains(i.InstallPath+"\\"+(p.Executables.FirstOrDefault()??"app.exe")),"app remains in data-only mode");assert(result.DeletedRegistrations==0,"registration remains");
            });
            test("Automatic orphan cache detection and removal without folder confirmation: "+p.Id,delegate{
                Simulation s=Empty();string path=Path.Combine(s.Inventory.Bases["Local"],p.Automatic.Namespaces[0]);Files(s,path);
                ResidueDiscoveryResult found=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);assert(found.Matches.Any(m=>PathRules.Same(m.Path,path)),"orphan found automatically");
                Installation i=new Installation{Product=p,DataOnly=true};s.Inventory.Installations.Add(i);CleanupPlan plan=Plan(s,i);
                assert(!plan.Roots.Any(r=>r.UserConfirmedData),"no manual folder authorization");CleanupResult result=Execute(s,plan);assert(result.Failures==0&&!s.Storage.Contains(path+@"\Cache\old.tmp"),"orphan cache removed");assert(s.Storage.ReadText(path+@"\Cache\part.3mf")=="protected bytes","orphan 3MF intact");
            });
        }
        test("Inventory discovers all 53 orphan products from synthetic platform bases",delegate{
            Simulation s=Empty();foreach(Product p in newly)Files(s,Path.Combine(s.Inventory.Bases["Local"],p.Automatic.Namespaces[0]));
            Discovery.DiscoverResidues(s.Inventory,p=>s.Scope,CancellationToken.None);
            foreach(Product p in newly)assert(s.Inventory.Installations.Any(i=>i.Product==p&&i.DataOnly),"automatically listed "+p.Id);assert(s.Storage.RemovedFiles==0,"inventory remains read-only");
        });
        test("Generic vendor roots and lookalike namespaces cannot be cleaned",delegate{
            Simulation s=Empty();Product p=Catalog.Get("netfabb");Installation i=Installed(s,p);Files(s,s.Inventory.Bases["Local"]+@"\Autodesk");Files(s,s.Inventory.Bases["Local"]+@"\NetfabbSharedPrograms");
            ResidueDiscoveryResult found=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);assert(found.Matches.Count==0,"no vendor or arbitrary prefix roots");assert(s.Storage.RemovedFiles==0,"no deletion");assert(i.Product==p,"test product");
        });
        test("Unqualified generic application folder does not authorize other software",delegate{
            Simulation s=Empty();Product p=Catalog.Get("asiga");Installed(s,p);Files(s,s.Inventory.Bases["Local"]+@"\Composer");s.Storage.AddFile(s.Inventory.Bases["Local"]+@"\Composer\Composer.ini","[Composer]\napplicationName=Composer");
            assert(!ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None).Matches.Any(m=>m.Path.EndsWith("\\Composer")),"generic Composer requires brand identity or vendor namespace");
        });
        test("Scoped registry path hints discover relocated cache inside platform bases",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);string path=s.Inventory.Bases["Local"]+@"\SpecialLayout\RaiseCache";Files(s,path);s.Storage.AddFile(path+@"\config.json","{\"applicationName\":\"ideaMaker\"}");s.Inventory.ResidueHints.Add(new ResidueHint{ProductId=p.Id,Path=path,Evidence="Synthetic registry hint"});
            CleanupPlan plan=Plan(s,i);assert(plan.Roots.Any(r=>PathRules.Same(r.Path,path)),"hint marker resolved");Execute(s,plan);assert(!s.Storage.Contains(path+@"\settings.json"),"relocated data removed");
        });
        test("Registry hints never expand cleanup into personal Documents",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installed(s,p);string path=s.Inventory.Bases["Profile"]+@"\Documents\ideaMaker";Files(s,path);s.Storage.AddFile(path+@"\ideaMaker.ini","[ideaMaker]");s.Inventory.ResidueHints.Add(new ResidueHint{ProductId=p.Id,Path=path});
            assert(!ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None).Matches.Any(m=>PathRules.Within(m.Path,path)),"personal hint excluded");
        });
        test("Changed ownership marker aborts before any cleanup mutation",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");string path=s.Inventory.Bases["Local"]+@"\ideaMaker";Files(s,path);s.Storage.AddFile(path+@"\ideaMaker.ini","[ideaMaker]");Installation i=new Installation{Product=p,DataOnly=true};s.Inventory.Installations.Add(i);CleanupPlan plan=Plan(s,i);s.Storage.ChangeBytesKeepingMetadata(path+@"\ideaMaker.ini",Encoding.UTF8.GetBytes("changed identity"));
            throws(()=>Execute(s,plan),"marker fingerprint changed");assert(s.Storage.RemovedFiles==0,"no deletion before proof check");
        });
        test("Changed executable identity aborts automatic data removal",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);Files(s,s.Inventory.Bases["Local"]+@"\ideaMaker");CleanupPlan plan=Plan(s,i);string main=i.InstallPath+"\\"+(p.Executables.FirstOrDefault()??"app.exe");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{ProductName="Other Product",CompanyName=p.Publishers[0],PortableExecutable=true});throws(()=>Execute(s,plan),"PE evidence changed");assert(s.Storage.RemovedFiles==0,"no deletion");
        });
        foreach(bool asar in new[]{false,true}){bool packed=asar;test("Electron "+(packed?"ASAR":"unpacked")+" metadata discovers runtime storage identifier",delegate{
            Simulation s=Empty();Product p=Catalog.Get("makerbot-print");Installation i=Installed(s,p);string package=i.InstallPath+(packed?@"\resources\app.asar":@"\resources\app\package.json");string json="{\"name\":\"mb-print-desktop-internal\",\"productName\":\"MakerBot Print\"}";s.Storage.AddBytes(package,packed?Asar(json):Encoding.UTF8.GetBytes(json));string path=s.Inventory.Bases["Roaming"]+@"\mb-print-desktop-internal";Files(s,path);
            CleanupPlan plan=Plan(s,i);assert(plan.Roots.Any(r=>PathRules.Same(r.Path,path)),"package-derived storage found");assert(plan.Roots.Single(r=>PathRules.Same(r.Path,path)).AutomaticProof.Any(e=>e.Path==package),"package proof sealed");Execute(s,plan);assert(!s.Storage.Contains(path+@"\settings.json"),"runtime-name data removed");assert(s.Storage.Contains(package),"metadata app file remains");
        });}
        test("Malformed ASAR and unrelated package identity cannot introduce roots",delegate{
            Simulation s=Empty();Product p=Catalog.Get("makerbot-print");Installation i=Installed(s,p);s.Storage.AddBytes(i.InstallPath+@"\resources\app.asar",new byte[16]);s.Storage.AddFile(i.InstallPath+@"\resources\app\package.json","{\"name\":\"personal-stuff\",\"productName\":\"Unrelated App\"}");Files(s,s.Inventory.Bases["Roaming"]+@"\personal-stuff");assert(!ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None).Matches.Any(),"invalid metadata ignored");
        });
        test("Internal portable cache and KISSlicer INI work without manual folders",delegate{
            Simulation s=Empty();Product p=Catalog.Get("kisslicer");Installation i=Installed(s,p);Files(s,i.InstallPath+@"\data_dir");s.Storage.AddFile(i.InstallPath+@"\config.ini","profile settings");s.Storage.AddFile(i.InstallPath+@"\model.3mf.ini","protected bytes");CleanupPlan plan=Plan(s,i);assert(plan.Roots.Any(r=>r.SingleFile&&r.Path.EndsWith("config.ini")),"automatic INI root");Execute(s,plan);assert(!s.Storage.Contains(i.InstallPath+@"\config.ini"),"portable INI removed");assert(s.Storage.ReadText(i.InstallPath+@"\model.3mf.ini")=="protected bytes","compound 3MF file protected");
        });
        test("Native scoped registry discovery is blocked before IO in test builds",delegate{throws(()=>RegistryResidueHints.Read(new InventorySnapshot(),CancellationToken.None),"native registry guard");});
        test("Automatic discovery honors cancellation",delegate{Simulation s=Empty();CancellationTokenSource c=new CancellationTokenSource();c.Cancel();throws(()=>ResidueDiscovery.Locate(s.Inventory,Catalog.Get("ideamaker"),s.Scope,c.Token),"cancelled discovery");assert(s.Storage.RemovedFiles==0,"read-only cancellation");});
        test("Automatic root links and hard-linked markers cannot authorize deletion",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");string path=s.Inventory.Bases["Local"]+@"\ideaMaker";Files(s,path);s.Storage.SetReparse(path);assert(ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None).Matches.Count==0,"junction root ignored");
            s=Empty();path=s.Inventory.Bases["Local"]+@"\SpecialLayout\custom";s.Storage.AddFile(path+@"\ideaMaker.ini","[ideaMaker]");s.Storage.SetLinks(path+@"\ideaMaker.ini",2);s.Inventory.ResidueHints.Add(new ResidueHint{ProductId=p.Id,Path=path});assert(ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None).Matches.Count==0,"linked marker ignored");assert(s.Storage.RemovedFiles==0,"no changes");
        });
        test("Numeric orphan version directories are automatically found",delegate{
            Simulation s=Empty();Product p=Catalog.Get("netfabb");string path=s.Inventory.Bases["Local"]+@"\Autodesk\Netfabb\2026";Files(s,path);ResidueDiscoveryResult found=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);assert(found.Matches.Any(m=>PathRules.Same(m.Path,path)),"numeric child ownership inherits product namespace");
        });
        test("Automatic root that contains other registered software is preserved",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);string path=s.Inventory.Bases["Local"]+@"\ideaMaker";Files(s,path);Registration other=s.Add("cura","UltiMaker Cura 5.10","UltiMaker Cura 5.10");other.InstallPath=path+@"\OtherSoftware";other.Product=Catalog.Get("cura");
            throws(()=>Plan(s,i),"overlapping residue excluded and empty plan refused");assert(s.Storage.RemovedFiles==0,"no deletion");
        });
        test("Automatic package proof mutation invalidates sealed plan",delegate{
            Simulation s=Empty();Product p=Catalog.Get("makerbot-print");Installation i=Installed(s,p);string package=i.InstallPath+@"\resources\app\package.json";s.Storage.AddFile(package,"{\"name\":\"mb-private-storage\",\"productName\":\"MakerBot Print\"}");Files(s,s.Inventory.Bases["Local"]+@"\mb-private-storage");CleanupPlan plan=Plan(s,i);s.Storage.ChangeBytesKeepingMetadata(package,Encoding.UTF8.GetBytes("{\"productName\":\"Other app\"}"));throws(()=>Execute(s,plan),"package fingerprint changed");assert(s.Storage.RemovedFiles==0,"no deletion");
        });
        test("Automatic ownership descriptor mutation cannot widen an existing plan",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);Files(s,s.Inventory.Bases["Local"]+@"\ideaMaker");CleanupPlan plan=Plan(s,i);RootTarget root=plan.Roots.First();root.AutomaticProof.Clear();throws(()=>Execute(s,plan),"proof list sealed");assert(s.Storage.RemovedFiles==0,"no deletion");
        });
        test("Application and nested automatic cache roots are deduplicated",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);Files(s,i.InstallPath+@"\data_dir");CleanupPlan plan=Plan(s,i,true);assert(plan.Roots.Count==1,"single installation root covers internal data");CleanupResult result=Execute(s,plan);assert(result.Failures==0&&result.DeletedRegistrations==1,"app and internal cache removed together");assert(s.Storage.Contains(i.InstallPath+@"\data_dir\Cache\part.3mf"),"nested project kept");
        });
        test("Opaque settings JSON does not prevent owned cache deletion",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);string path=s.Inventory.Bases["Local"]+@"\ideaMaker";Files(s,path);s.Storage.AddBytes(path+@"\settings.json",new byte[]{255,0,128,3,0});CleanupPlan plan=Plan(s,i);Execute(s,plan);assert(!s.Storage.Contains(path+@"\settings.json"),"binary JSON payload removed");assert(s.Storage.Contains(path+@"\Cache\part.3mf"),"3MF protected");
        });
        test("Wrong installed product identity is not relabeled as orphan ownership",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");Installation i=Installed(s,p);Files(s,s.Inventory.Bases["Local"]+@"\ideaMaker");s.Storage.SetExecutableIdentity(i.InstallPath+"\\"+(p.Executables.FirstOrDefault()??"app.exe"),new ExecutableIdentity{ProductName="Other App",CompanyName=p.Publishers[0],PortableExecutable=true});assert(ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None).Matches.Count==0,"mismatched app cannot fall back to orphan layout");
        });
    }
}
