#if !ISOLATED_TESTS && !TESTER_BUILD
#error Hardening tests require native IO to be blocked.
#endif
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using SlicerCleaner;
internal static class HardeningTests
{
    private static string Data(Simulation s){return s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";}
    private static CleanupPlan Orca(Simulation s){return CleanupWorkflow.Build(s.Inventory,new[]{s.Inventory.Installations.First(i=>i.Product.Id=="orca")},true,s.Scope,CancellationToken.None,null);}
    private static CleanupPlan Managed(Simulation s){return CleanupWorkflow.Build(s.Inventory,new[]{s.Inventory.Installations.First(i=>i.Package!=null&&i.Package.Kind==PackageKind.Msi)},true,s.Scope,CancellationToken.None,null);}
    private static CleanupResult Run(Simulation s,CleanupPlan p,bool archive=false){return ModelArchive.Execute(p,VirtualStorage.Boundary+@"\Reports\"+Guid.NewGuid().ToString("N")+".log",archive,VirtualStorage.Boundary+@"\ChosenArchive",true,null,CancellationToken.None);}

    private static T Field<T>(MainForm f,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    private sealed class Dialogs:ICleanupDialogs{public string ChooseModelFolder(IWin32Window owner,bool simulation){return VirtualStorage.Boundary+@"\ChosenArchive";}public string ChoosePresetFolder(IWin32Window owner,bool simulation,string error){return ChooseModelFolder(owner,simulation);}public bool Confirm(IWin32Window owner,string message,string title){return false;}}
    private sealed class Context:SynchronizationContext{private readonly Control Anchor;internal Context(Control control){Anchor=control;}public override SynchronizationContext CreateCopy(){return this;}public override void Post(SendOrPostCallback action,object state){Anchor.BeginInvoke(new Action(delegate{SetSynchronizationContext(this);action(state);}));}}
    private static void Invoke(MainForm form,string method){SynchronizationContext.SetSynchronizationContext(new Context(form));typeof(MainForm).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[0]);var timer=System.Diagnostics.Stopwatch.StartNew();do{Application.DoEvents();Thread.Sleep(2);}while(Field<bool>(form,"Busy")&&timer.ElapsedMilliseconds<20000);if(Field<bool>(form,"Busy"))throw new Exception("Hidden RAM UI timed out.");}
    private static string PublishedHex(string text){using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");}
    internal static void Run(Action<string,Action> test,Action<bool,string> assert,Action<Action,string> throws){
        foreach(string productId in new[]{"chitubox","chitubox-basic"}){string id=productId;test("Shared orphan identity cannot reclassify an unverified peer executable / "+id,delegate{
            Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();Product p=Catalog.Get(id);string root=s.Inventory.Bases["Programs64"]+@"\ChiTuBox";
            s.Storage.AddFile(root+@"\CHITUBOX.exe","MZ unreviewed bytes");s.Storage.SetExecutableIdentity(root+@"\CHITUBOX.exe",new ExecutableIdentity{PortableExecutable=true});s.Storage.AddFile(root+@"\ChiTuBox.ini","[CHITUBOX]");s.Storage.AddFile(root+@"\cache\old.json","cache");
            var result=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);assert(!result.Matches.Any(m=>PathRules.Same(m.Path,root)),"whole application folder preserved for either shared identity");assert(s.Storage.Contains(root+@"\CHITUBOX.exe"),"no unverified executable removed");
        });test("New peer registration blocks a reviewed shared orphan before any model move / "+id,delegate{
            Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();Product p=Catalog.Get(id),other=Catalog.Get(id=="chitubox"?"chitubox-basic":"chitubox");string root=s.Inventory.Bases["Roaming"]+@"\ChiTuBox",cache=root+@"\cache\old.json",model=root+@"\part.3mf";
            s.Storage.AddFile(root+@"\ChiTuBox.ini","[CHITUBOX]");s.Storage.AddFile(cache,"cache");s.Storage.AddFile(model,"3mf unchanged");Installation target=new Installation{Product=p,DataOnly=true};s.Inventory.Installations.Add(target);s.Inventory.Installations.Add(new Installation{Product=other,DataOnly=true});
            var plan=CleanupWorkflow.Build(s.Inventory,new[]{target},true,s.Scope,CancellationToken.None,null,false);
            s.Inventory.Raw.Add(new Registration{Product=other,DisplayName=other.Name,Publisher=other.Publishers.First(),InstallPath=s.Inventory.Bases["Programs64"]+"\\"+other.Name});s.Scope.CurrentInventory=s.Inventory;
            throws(()=>Run(s,plan,true),"late shared owner blocks safeguarding and cleanup");assert(s.Storage.Contains(cache)&&s.Storage.ReadText(model)=="3mf unchanged"&&s.Storage.RemovedFiles==0,"cache and original model remain untouched");
        });}
        foreach(string productId in new[]{"chitubox","chitubox-basic"})foreach(bool active in new[]{false,true})foreach(bool reciprocal in new[]{false,true}){string id=productId;bool installed=active,mutual=reciprocal;test("Shared CHITUBOX orphan cleanup requires reciprocal namespace policy and absent other registration / "+id+" / "+installed+" / "+mutual,delegate{
            Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();Product p=Catalog.Get(id),other=Catalog.Get(id=="chitubox"?"chitubox-basic":"chitubox");
            string root=s.Inventory.Bases["Roaming"]+@"\ChiTuBox",cache=root+@"\cache\old.json",model=root+@"\part.3mf";
            s.Storage.AddFile(root+@"\ChiTuBox.ini","[CHITUBOX]");s.Storage.AddFile(cache,"old orphan cache");s.Storage.AddFile(model,"untouched 3mf bytes");
            Installation target=new Installation{Product=p,DataOnly=true};s.Inventory.Installations.Add(target);s.Inventory.Installations.Add(new Installation{Product=other,DataOnly=true});
            if(installed)s.Inventory.Raw.Add(new Registration{Product=other,DisplayName=other.Name,Publisher=other.Publishers.First(),InstallPath=s.Inventory.Bases["Programs64"]+"\\"+other.Name});
            string[] saved=other.Data[0].Conflicts;try{
                if(!mutual)other.Data[0].Conflicts=new string[0];
                var found=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);
                if(installed||!mutual){assert(!found.Matches.Any(m=>PathRules.Same(m.Path,root)),"active or undeclared shared namespace preserved");throws(()=>CleanupWorkflow.Build(s.Inventory,new[]{target},true,s.Scope,CancellationToken.None,null,false),"ambiguous cleanup blocked");assert(s.Storage.Contains(cache)&&s.Storage.ReadText(model)=="untouched 3mf bytes","nothing removed when another registration or missing reciprocal rule blocks cleanup");return;}
                assert(found.Matches.Any(m=>PathRules.Same(m.Path,root)),"both generic and Basic can discover unregistered shared remnants");
                var plan=CleanupWorkflow.Build(s.Inventory,new[]{target},true,s.Scope,CancellationToken.None,null,false);var result=Run(s,plan);assert(result.Failures==0&&!s.Storage.Contains(cache),"ordinary shared orphan cache removed");assert(s.Storage.ReadText(model)=="untouched 3mf bytes","shared orphan 3mf unchanged");
            }finally{other.Data[0].Conflicts=saved;}
        });}
        foreach(string[] reviewed in new[]{new[]{"chitubox","C314B91120BC03B0B256F0A5F8BB0356E26178078F0C084E790F0B599A6737C8"},new[]{"chitubox-pro","1A9AD1E4365173860AB83E210B2334FC40D85635D8C87961880E09F46CC8CCD5"},new[]{"chitubox-dental","746DF69EF2238AA8413FBB78E9FD4861FCBC76A14110A1865E2C2A12498C4D1A"}}){Product p=Catalog.Get(reviewed[0]);string digest=reviewed[1];test("CHITUBOX product main uses its distinct reviewed official bytes only / "+p.Id,delegate{string main=p.Name+".exe";assert(p.Executables.Contains(main,StringComparer.OrdinalIgnoreCase),"exact executable name configured");assert(p.RegistrationExecutableHashes!=null&&p.RegistrationExecutableHashes.SequenceEqual(new[]{main+"|"+digest}),"actual product/version digest pinned");assert((p.UnregisteredExecutableHashes??new string[0]).Length==0&&!p.AllowMissingRegistrationPublisher,"registration and known publisher still required");});}
        foreach(string productId in new[]{"creality-slicer","chitubox","chitubox-pro","chitubox-dental"})foreach(int variation in Enumerable.Range(0,8)){int mode=variation;string id=productId;test("Registered metadata-free main requires reviewed bytes, publisher and immutable witness: "+id+" / "+mode,delegate{
            Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();Product p=Catalog.Get(id);Registration reg=s.Add(p.Id,p.Name+" 4.8.2",p.Name+" 4.8.2");Discovery.MatchRegistrations(s.Inventory);Installation install=s.Inventory.Installations.Single();
            string filename=id=="creality-slicer"?"CrealitySlicer.exe":p.Name+".exe";
            string root=reg.InstallPath,main=Path.Combine(root,filename),cache=root+@"\cache\old.tmp",model=root+@"\project.3mf";
            s.Storage.AddFile(main,"MZ exact registered vendor main");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});s.Storage.AddFile(cache,"disposable cache");s.Storage.AddFile(model,"protected model bytes");
            string[] saved=p.RegistrationExecutableHashes;try{
                p.RegistrationExecutableHashes=new[]{filename+"|"+PublishedHex(s.Storage.ReadText(main))};
                if(mode==1){s.Storage.AddFile(main,"MZ unreviewed replacement");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});}
                if(mode==2)s.Storage.SetLinks(main,2);
                if(mode==3)s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=false});
                if(mode==4){reg.Publisher="Other publisher";s.Registry.Put(reg);}
                if(mode==5)install.Registration=null;
                if(mode==7)s.Storage.SetReparse(main);
                if(mode!=0&&mode!=6){throws(()=>PlanBuilder.Build(s.Inventory,new[]{install},false,s.Scope,CancellationToken.None,null),"unreviewed identity must fail before deletion");assert(s.Storage.RemovedFiles==0&&s.Storage.ReadText(model)=="protected model bytes","no deletion on failed ownership");return;}
                CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{install},false,s.Scope,CancellationToken.None,null);
                assert(plan.Roots.Single().VerifiedApplications.Contains(main)&&plan.Roots.Single().AutomaticProof.Any(e=>e.Path==main&&!e.Executable),"exact main and content witness are sealed");
                if(mode==6){s.Storage.AddFile(main,"MZ changed after review");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});throws(()=>Run(s,plan),"late substitution rejected");assert(s.Storage.Contains(cache)&&s.Storage.ReadText(model)=="protected model bytes","late substitution preserves all reviewed data");}
                else{CleanupResult result=Run(s,plan);assert(result.Failures==0&&!s.Storage.Contains(main)&&!s.Storage.Contains(cache),"reviewed registered application removed");assert(s.Storage.ReadText(model)=="protected model bytes","3MF remains byte-identical");}
            }finally{p.RegistrationExecutableHashes=saved;}
        });}
        foreach(int variation in Enumerable.Range(0,7)){int mode=variation;test("QIDI Print empty ARP publisher needs its exact independently identified main and path hints: "+mode,delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("qidi-print");string root=VirtualStorage.Boundary+@"\Programs\QIDI Print 6.5",main=root+@"\QIDI.exe";
            s.Storage.AddFile(main,"MZ QIDI fixture");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="QIDI Print",CompanyName="QIDI B.V."});
            var reg=new Registration{Product=p,DisplayName="QIDI Print 6.5.4",Publisher="",InstallPath=root,DisplayIcon=main,OriginalUninstall=root+@"\uninst.exe"};
            if(mode==1)reg.Publisher="Other publisher";
            if(mode==2)s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="QIDI Print",CompanyName="Other company"});
            if(mode==3)s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="QIDI Studio",CompanyName="QIDI B.V."});
            if(mode==4)reg.DisplayIcon=VirtualStorage.Boundary+@"\Programs\Other\QIDI.exe";
            if(mode==5)reg.OriginalUninstall=VirtualStorage.Boundary+@"\Programs\Other\uninst.exe";
            if(mode==6)main=root+@"\uninst.exe";
            assert(RegistrationPublisherProof.Accepts(p,reg,root,new[]{main},s.Scope)==(mode==0),"only independently proven QIDI main authorizes blank-publisher registration");
        });}
        test("Creality NSIS component schema stays bounded and distinct from Dremel and CuraLE",delegate{
            var values=new System.Collections.Generic.Dictionary<string,int>{{"arduino",1},{"vcredist",1},{"_cura",1}};
            string proof=DremelComponentPolicy.Binding("creality-slicer",values);
            assert(proof.StartsWith("CrealitySlicer-NSIS-1|",StringComparison.Ordinal)&&proof!=DremelComponentPolicy.Binding("dremel",values),"separate product binding despite shared component names");
            values.Add("foreign",1);throws(()=>DremelComponentPolicy.Binding("creality-slicer",values),"unknown component rejected");values.Remove("foreign");values["arduino"]=2;throws(()=>DremelComponentPolicy.Binding("creality-slicer",values),"unexpected component value rejected");
        });
        foreach(int variation in Enumerable.Range(0,7)){int mode=variation;test("Anker placeholder ARP publisher never substitutes for independent product PE evidence: "+mode,delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("ankermake-studio");string root=VirtualStorage.Boundary+@"\Programs\AnkerMake Studio",main=root+@"\ankermake studio.exe";
            s.Storage.AddFile(main,"MZ independently identified application");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="AnkerMake Studio",CompanyName="Anker Research"});
            var reg=new Registration{Product=p,DisplayName="AnkerMake Studio V_1.5.25.5_E1.8.0",Publisher="My company, Inc.",InstallPath=root,DisplayIcon=main,OriginalUninstall="\""+root+@"\uninst.exe"+"\""};
            switch(mode){case 1:reg.Publisher="Other company";break;case 2:s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="AnkerMake Studio",CompanyName="My company, Inc."});break;case 3:s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="eufyMake Studio",CompanyName="Anker Research"});break;case 4:reg.DisplayIcon=null;break;case 5:reg.OriginalUninstall=root+@"\uninst.exe & arbitrary.exe";break;case 6:reg.WindowsInstaller=1;break;}
            assert(RegistrationPublisherProof.Accepts(p,reg,root,new[]{main},s.Scope)==(mode==0),"placeholder accepted only with independently matching exact main PE and both dedicated path hints");assert(!ProductIdentity.PublisherMatches(p,"My company, Inc."),"generic publisher never added as a trusted vendor");
        });}
        test("Anker 3D discovery leaves the separately distributed eufy UV application intact",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("ankermake-studio");string root=s.Inventory.Bases["Local"]+@"\eufyMakeStudio";s.Storage.AddFile(root+@"\eufyMakeStudio.json","{\"applicationName\":\"eufyMakeStudio\"}");s.Storage.AddFile(root+@"\cache\discard.json","another product cache");s.Storage.AddFile(root+@"\project.3mf","another product model");
            var matches=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);assert(!matches.Matches.Any(m=>PathRules.Within(root,m.Path)||PathRules.Within(m.Path,root)),"old shared-brand namespace is not a cleanup candidate");assert(Catalog.Match("Anker Make Studio V_5.0.4")==null,"observed UV display name does not become the 3D slicer");
        });
        test("Legacy blank-publisher application requires reviewed bytes and seals them against later substitution",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("bcn3d-cura");string root=VirtualStorage.Boundary+@"\Programs\Cura-BCN3D-0.1.5-beta2",main=root+@"\CuraEngine.exe";s.Storage.AddFile(main,"MZ exact archived vendor engine");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});s.Storage.AddFile(root+@"\cache\old.tmp","disposable cache");s.Storage.AddFile(root+@"\project.3mf","protected legacy project");
            var reg=new Registration{Product=p,DisplayName="Cura-BCN3D-0.1.5-beta2",Publisher="",InstallPath=root,OriginalLocation=root,DisplayIcon="",OriginalUninstall="\""+root+@"\uninstall.exe"+"\"",Hive=Microsoft.Win32.RegistryHive.CurrentUser,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+@"\LegacyBCN",Store=s.Registry};s.Registry.Put(reg);s.Inventory.Raw.Add(reg);var install=new Installation{Product=p,Registration=reg,InstallPath=root};s.Inventory.Installations.Add(install);
            string[] saved=p.RegistrationExecutableHashes;try{p.RegistrationExecutableHashes=new[]{"CuraEngine.exe|"+PublishedHex(s.Storage.ReadText(main))};CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{install},false,s.Scope,CancellationToken.None,null);assert(plan.Roots.Single().AutomaticProof.Any(e=>e.Path==main&&!e.Executable),"hash witness part of reviewed plan");
                s.Storage.AddFile(main,"MZ substituted engine");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});throws(()=>Run(s,plan),"late substitution blocks all cleanup");assert(s.Storage.Contains(root+@"\cache\old.tmp")&&s.Storage.ReadText(root+@"\project.3mf")=="protected legacy project","cache and 3MF preserved after failed revalidation");assert(!RegistrationPublisherProof.Accepts(p,reg,root,new[]{main},s.Scope),"wrong reviewed bytes not accepted even with original metadata");
            }finally{p.RegistrationExecutableHashes=saved;}
        });
        test("Exact uninstall registry paths reject native string truncation and ambiguous leaves",delegate{
            var entry=new Registration{Hive=Microsoft.Win32.RegistryHive.CurrentUser,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+"\\SlicerCleaner-fixture"};
            assert(RegistryKeyLease.ValidEntry(entry),"one exact uninstall record accepted");
            foreach(string leaf in new[]{"", ".", "..", "item\\child", "item\0other", "item\r", "item\n", new string('x',256)}){entry.SubKey=Discovery.UninstallKey+"\\"+leaf;assert(!RegistryKeyLease.ValidEntry(entry),"invalid or truncated leaf refused");}
            entry.SubKey=Discovery.UninstallKey+"\\SlicerCleaner-fixture";entry.Hive=Microsoft.Win32.RegistryHive.ClassesRoot;assert(!RegistryKeyLease.ValidEntry(entry),"other hive refused");entry.Hive=Microsoft.Win32.RegistryHive.CurrentUser;entry.View=Microsoft.Win32.RegistryView.Default;assert(!RegistryKeyLease.ValidEntry(entry),"implicit registry view refused");assert(!RegistryKeyLease.ValidEntry(null),"missing entry refused");
        });
        test("Published SHA-256 hex is compared to the opaque storage fingerprint encoding",delegate{
            const string expected="BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";
            byte[] bytes;using(var sha=System.Security.Cryptography.SHA256.Create())bytes=sha.ComputeHash(Encoding.UTF8.GetBytes("abc"));
            assert(KnownUnregisteredApplications.DigestMatches(Convert.ToBase64String(bytes),expected),"native Base64 fingerprint matches independent standard SHA-256 vector");
            assert(KnownUnregisteredApplications.DigestMatches(expected.ToLowerInvariant(),expected),"hex fingerprints remain compatible");
            assert(!KnownUnregisteredApplications.DigestMatches("invalid",expected)&&!KnownUnregisteredApplications.DigestMatches(Convert.ToBase64String(new byte[31]),expected),"malformed and wrong-length digests refused");
            assert(!KnownUnregisteredApplications.DigestMatches(Convert.ToBase64String(new byte[32]),expected),"different SHA-256 bytes refused");
        });
        test("Published vendor bytes discover an unregistered application and respect application exclusion",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("nova");string root=Path.Combine(s.Inventory.Bases["Local"],"NovaMaker"),main=root+@"\NovaMaker.exe";
            s.Storage.AddFile(main,"MZ exact reviewed Nova fixture");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});s.Storage.AddFile(root+@"\cache\old.tmp","cache");s.Storage.AddFile(root+@"\project.nmk","protected Nova project");
            string[] saved=p.UnregisteredExecutableHashes;
            try{
                p.UnregisteredExecutableHashes=new[]{"NovaMaker.exe|"+PublishedHex(s.Storage.ReadText(main))};
                KnownUnregisteredApplications.Add(s.Inventory,x=>s.Scope,CancellationToken.None);Installation install=s.Inventory.Installations.Single(i=>i.Product==p&&!i.DataOnly);
                assert(install.Registration==null&&PathRules.Same(install.InstallPath,root),"automatic discovery uses approved vendor bytes without inventing ARP metadata");
                KnownUnregisteredApplications.Add(s.Inventory,x=>s.Scope,CancellationToken.None);assert(s.Inventory.Installations.Count(i=>i.Product==p&&!i.DataOnly)==1,"no duplicate application");
                CleanupPlan excluded=PlanBuilder.Build(s.Inventory,new[]{install},true,s.Scope,CancellationToken.None,null,false,true);assert(!excluded.Roots.Any(r=>PathRules.Within(main,r.Path)),"application remains excluded even though it lives in LocalAppData");
                CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{install},true,s.Scope,CancellationToken.None,null);assert(plan.Roots.Any(r=>r.AutomaticProof.Any(e=>PathRules.Same(e.Path,main)&&!e.Executable)),"exact-byte witness is sealed into review");
                CleanupResult result=Run(s,plan);assert(result.Failures==0&&!s.Storage.Contains(main)&&!s.Storage.Contains(root+@"\cache\old.tmp"),"unregistered application and cache removed");assert(s.Storage.ReadText(root+@"\project.nmk")=="protected Nova project","Nova model retained");
            }finally{p.UnregisteredExecutableHashes=saved;}
        });
        test("Unregistered vendor executable changes abort before any reviewed file is deleted",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("nova");string root=Path.Combine(s.Inventory.Bases["Local"],"NovaMaker"),main=root+@"\NovaMaker.exe";
            s.Storage.AddFile(main,"MZ original vendor fixture");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});s.Storage.AddFile(root+@"\cache\old.tmp","cache");string[] saved=p.UnregisteredExecutableHashes;
            try{p.UnregisteredExecutableHashes=new[]{"NovaMaker.exe|"+PublishedHex(s.Storage.ReadText(main))};KnownUnregisteredApplications.Add(s.Inventory,x=>s.Scope,CancellationToken.None);var install=s.Inventory.Installations.Single(i=>i.Product==p&&!i.DataOnly);CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{install},true,s.Scope,CancellationToken.None,null);s.Storage.AddFile(main,"MZ substituted vendor fixture");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});throws(()=>Run(s,plan),"changed executable witness is rejected at preflight");assert(s.Storage.Contains(root+@"\cache\old.tmp"),"no cache deletion before ownership proof succeeds");}finally{p.UnregisteredExecutableHashes=saved;}
        });
        test("Unknown unregistered vendor versions remain intact instead of becoming disposable cache",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("nova");string root=Path.Combine(s.Inventory.Bases["Local"],"NovaMaker"),main=root+@"\NovaMaker.exe";
            s.Storage.AddFile(main,"MZ unreviewed Nova version");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true});s.Storage.AddFile(root+@"\cache\old.tmp","cache");KnownUnregisteredApplications.Add(s.Inventory,x=>s.Scope,CancellationToken.None);
            assert(!s.Inventory.Installations.Any(i=>i.Product==p&&!i.DataOnly),"unknown main hash cannot authorize an application");var result=ResidueDiscovery.Locate(s.Inventory,p,s.Scope,CancellationToken.None);assert(!result.Matches.Any(m=>PathRules.Same(m.Path,root)),"unknown application root cannot be reclassified as disposable data");assert(s.Storage.Contains(main),"unreviewed bytes remain intact");
        });
        test("Reviewed uninstaller icon hints identify a folder but never become a main executable",delegate{
            Product p=Catalog.Get("photon");string root=VirtualStorage.Boundary+@"\Programs\AnycubicPhotonWorkshop";
            assert(Discovery.InstallFromIcon(p,"\""+root+@"\AnycubicUninstaller.exe"+"\"")==root,"observed custom uninstaller icon resolves only its dedicated product parent");
            assert(Discovery.InstallFromIcon(p,@"C:\VERYSILENT\AnycubicUninstaller.exe")==null,"incorrect generic test-install folder cannot become an authorized target");
            assert(Discovery.InstallFromIcon(p,root+@"\OtherUninstaller.exe")==null,"another icon basename is not a reviewed hint");
            assert(!p.Executables.Contains("AnycubicUninstaller.exe"),"uninstaller never substitutes for the exact main executable");
        });
        test("CuraLE NSIS records use a separate bounded schema with no cross-product authorization",delegate{
            var components=new System.Collections.Generic.Dictionary<string,int>{{"drivers",1},{"vcredist",1},{"_cura",1}};string proof=DremelComponentPolicy.Binding("lulzbot-cura",components);assert(proof.StartsWith("CuraLE-NSIS-1|",StringComparison.Ordinal),"CuraLE identity is distinct");
            throws(()=>DremelComponentPolicy.Binding(components),"CuraLE driver is not a Dremel component");components.Remove("drivers");components.Add("arduino",1);throws(()=>DremelComponentPolicy.Binding("lulzbot-cura",components),"Dremel Arduino entry is not a CuraLE component");throws(()=>DremelComponentPolicy.Binding("orca",components),"unknown NSIS product refused");
            assert(Catalog.Match("CuraLE 4.13")==Catalog.Get("lulzbot-cura"),"actual package name remains separate from UltiMaker Cura");assert(ProductIdentity.PublisherMatches(Catalog.Get("lulzbot-cura"),"Fargo Additive Manufacturing Equipment 3D, LLC."),"observed ARP publisher matches");assert(ProductIdentity.PublisherMatches(Catalog.Get("lulzbot-cura"),"FAME3D, LLC."),"observed PE publisher matches");
        });
        test("Documented dental, SLS and resin projects survive cache cleanup with compound backups",delegate{
            Simulation s=new Simulation();string root=Data(s);string[] formats={"i3dp","acku","ibf","sspf","sspfz","scode","zprj","zslr","fpp","cx3d","zcodex2"};
            foreach(string format in formats){s.Storage.AddFile(root+@"\cache\work."+format,"project:"+format);s.Storage.AddFile(root+@"\cache\work."+format.ToUpperInvariant()+".tmp","backup:"+format);}
            CleanupResult result=Run(s,Orca(s));assert(result.Failures==0&&!s.Storage.Contains(root+@"\cache\old.tmp"),"ordinary cache still removed");
            foreach(string format in formats){assert(s.Storage.ReadText(root+@"\cache\work."+format)=="project:"+format,"native project retained "+format);assert(s.Storage.ReadText(root+@"\cache\work."+format.ToUpperInvariant()+".tmp")=="backup:"+format,"compound backup retained "+format);}
        });
        foreach(int variation in Enumerable.Range(0,11)){int mode=variation;test("Missing ARP publisher requires reviewed exact executable evidence: "+mode,delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("halot");string root=VirtualStorage.Boundary+@"\Programs\HALOT BOX",main=root+@"\HalotBox.exe";
            s.Storage.AddFile(main,"MZ test main");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="HALOT BOX",CompanyName="HalotBox"});
            Registration r=new Registration{Product=p,DisplayName="HALOT BOX",Publisher="",InstallPath=root,DisplayIcon=main,OriginalUninstall=root+@"\Uninstall.exe"};string[] apps={main};
            switch(mode){case 1:s.Storage.SimulateInstallerRemoval(main);break;case 2:r.Publisher="Unreviewed company";break;case 3:s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="HALOT BOX",CompanyName="Other company"});break;case 4:r.DisplayIcon=VirtualStorage.Boundary+@"\Programs\Other\app.exe";break;case 5:r.OriginalUninstall+=" & evil.exe";break;case 6:r.DisplayName="HALOT BOX Helper";break;case 7:apps=new[]{root+@"\helper.exe"};s.Storage.AddFile(apps[0],"MZ helper");s.Storage.SetExecutableIdentity(apps[0],new ExecutableIdentity{PortableExecutable=true,ProductName="HALOT BOX",CompanyName="HalotBox"});break;case 8:r.WindowsInstaller=1;break;case 9:apps=null;break;case 10:r.Product=Catalog.Get("orca");break;}
            assert(RegistrationPublisherProof.Accepts(p,r,root,apps,s.Scope)==(mode==0),"only independent exact main PE and unchanged dedicated metadata are accepted");
        });}
        test("HALOT blank-publisher cleanup keeps models and binds the catalog exception into review",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("halot");string root=VirtualStorage.Boundary+@"\Programs\HALOT BOX",main=root+@"\HalotBox.exe";
            s.Storage.AddFile(main,"MZ main");s.Storage.SetExecutableIdentity(main,new ExecutableIdentity{PortableExecutable=true,ProductName="HALOT BOX",CompanyName="HalotBox"});s.Storage.AddFile(root+@"\project.3mf","protected project");
            Registration r=new Registration{Product=p,DisplayName="HALOT BOX",Publisher="",InstallPath=root,OriginalLocation=root,DisplayIcon=main,OriginalUninstall=root+@"\Uninstall.exe",Hive=Microsoft.Win32.RegistryHive.LocalMachine,View=Microsoft.Win32.RegistryView.Registry32,SubKey=Discovery.UninstallKey+@"\HALOT BOX",Store=s.Registry};
            s.Registry.Put(r);s.Inventory.Raw.Add(r);Installation install=new Installation{Product=p,Registration=r,InstallPath=root};s.Inventory.Installations.Add(install);
            CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{install},false,s.Scope,CancellationToken.None,null);bool flag=p.AllowMissingRegistrationPublisher;
            try{p.AllowMissingRegistrationPublisher=false;throws(()=>plan.AssertAuthorized(plan.Roots.Single()),"changing the reviewed catalog exception invalidates authorization");}finally{p.AllowMissingRegistrationPublisher=flag;}
            CleanupResult result=Run(s,plan);assert(result.Failures==0&&result.DeletedRegistrations==1&&!s.Storage.Contains(main),"reviewed installed HALOT removed");assert(s.Storage.ReadText(root+@"\project.3mf")=="protected project","model retained");
        });
        test("NovaMaker NMK and Asiga STM manufacturer model files survive disposable cache cleanup",delegate{
            Simulation s=new Simulation();string root=Data(s);string[] leaves={"build.nmk","build.nmk.tmp","compressed.STM","compressed.stm.bak"};
            foreach(string leaf in leaves)s.Storage.AddFile(root+@"\cache\"+leaf,"manufacturer model bytes:"+leaf);
            CleanupResult result=Run(s,Orca(s));assert(result.Failures==0&&!s.Storage.Contains(root+@"\cache\old.tmp"),"ordinary cache removed");
            foreach(string leaf in leaves)assert(s.Storage.ReadText(root+@"\cache\"+leaf)=="manufacturer model bytes:"+leaf,"manufacturer model and backup retained: "+leaf);
        });
        test("Multiple reviewed aliases share an exact per-run link-count ledger",delegate{
            Simulation s=new Simulation();string root=Data(s),first=root+@"\cache\old.tmp",second=root+@"\cache\also.tmp",outside=VirtualStorage.Boundary+@"\Personal\outside-cache.dat";
            s.Storage.AddHardLink(first,second);s.Storage.AddHardLink(first,outside);s.Storage.SetAttributes(first,FileAttributes.Hidden|FileAttributes.ReadOnly);s.Storage.ForceAccess=true;
            CleanupPlan plan=Orca(s);CleanupResult result=Run(s,plan);
            assert(result.Failures==0&&!s.Storage.Contains(first)&&!s.Storage.Contains(second),"both owned aliases removed");
            assert(s.Storage.ReadText(outside)=="temporary synthetic cache"&&s.Storage.Snapshot(outside,false).Links==1,"outside alias and bytes remain");
            assert(s.Storage.Attributes(outside)==(FileAttributes.Hidden|FileAttributes.ReadOnly),"outside attributes unchanged");
            assert(s.Scope.Aliases==null,"alias ledger is cleared after execution");
        });
        test("An external link-count change is never credited to this cleaner",delegate{
            Simulation s=new Simulation();string path=Data(s)+@"\cache\old.tmp";s.Storage.AddHardLink(path,VirtualStorage.Boundary+@"\Personal\outside-cache.dat");CleanupPlan plan=Orca(s);s.Storage.SetLinks(path,1);
            CleanupResult result=Run(s,plan);assert(result.Failures>0&&s.Storage.Contains(path),"unexpected alias change is refused");
        });
        test("MSI legacy path resolution requires the same installed state in one exact context",delegate{
            assert(MsiComponentPolicy.LegacyPathProvesInstalled(-1,true,0,3,3),"local exact-context path accepted");
            assert(MsiComponentPolicy.LegacyPathProvesInstalled(-1,true,0,4,4),"source exact-context path accepted");
            assert(!MsiComponentPolicy.LegacyPathProvesInstalled(-1,false,0,3,3),"ambiguous visible contexts refused");
            foreach(int extended in Enumerable.Range(-7,13).Where(v=>v!=-1))assert(!MsiComponentPolicy.LegacyPathProvesInstalled(extended,true,0,3,3),"corrupt/absent/valid Ex state is not replaced");
            foreach(int queried in Enumerable.Range(-7,13))foreach(int legacy in Enumerable.Range(-7,13))assert(MsiComponentPolicy.LegacyPathProvesInstalled(-1,true,0,queried,legacy)==((queried==3||queried==4)&&queried==legacy),"exact state boundary");
            foreach(uint error in new uint[]{87,1605,1607,1610})assert(!MsiComponentPolicy.LegacyPathProvesInstalled(-1,true,error,3,3),"failed authoritative lookup refused");
        });
        test("MSI optional-component proof accepts only explicit absent feature states",delegate{
            foreach(int state in Enumerable.Range(-10,20))assert(MsiComponentPolicy.DefinitelyAbsent(state)==(state==2||state==-7),"component state boundary "+state);
            assert(MsiComponentPolicy.FeatureProvesAbsent(-1,true,new[]{1,2}),"all features explicitly uninstalled in one context");
            assert(!MsiComponentPolicy.FeatureProvesAbsent(-1,false,new[]{1,2}),"ambiguous context refused");
            foreach(int[] states in new[]{new int[0],new[]{-1},new[]{1,3},new[]{2,4},new[]{2,-4}})assert(!MsiComponentPolicy.FeatureProvesAbsent(-1,true,states),"uncertain or installed feature refused");
            assert(!MsiComponentPolicy.FeatureProvesAbsent(-1,true,null)&&!MsiComponentPolicy.FeatureProvesAbsent(-6,true,new[]{2}),"missing/corrupt proof refused");
        });
        test("Reviewed Dremel NSIS component records have a bounded exact schema",delegate{
            var values=new System.Collections.Generic.Dictionary<string,int>{{"arduino",1},{"vcredist",0},{"_cura",1}};
            string binding=DremelComponentPolicy.Binding(values);
            assert(binding==DremelComponentPolicy.Binding(new System.Collections.Generic.Dictionary<string,int>{{"_cura",1},{"vcredist",0},{"arduino",1}}),"component order does not change authorization");
            values["foreign"]=1;throws(()=>DremelComponentPolicy.Binding(values),"unknown child is refused");values.Remove("foreign");values["arduino"]=2;throws(()=>DremelComponentPolicy.Binding(values),"unknown value refused");
            Registration expected=new Registration{Product=Catalog.Get("dremel"),ChildKeys=1,DremelComponents=binding};RegistrationState state=expected.State();
            assert(state.Matches(expected),"reviewed exact component state matches");state.DremelComponents+="changed";assert(!state.Matches(expected),"changed component state is refused");
        });
        test("Stale Win32 uninstall entry can be removed without an application folder",delegate{
            Simulation s=new Simulation();Registration r=s.Add("dremel","Dremel DigiLab 3D Slicer","Dremel DigiLab 3D Slicer");Installation i=new Installation{Product=r.Product,Registration=r,InstallPath=r.InstallPath};s.Inventory.Installations.Add(i);s.Storage.SimulateInstallerRemoval(r.InstallPath);
            CleanupPlan plan=CleanupWorkflow.Build(s.Inventory,new[]{i},false,s.Scope,CancellationToken.None,null,true);
            assert(plan.Roots.Single().Complete&&!plan.Roots.Single().Existed,"absent application root is an explicit stale-entry review");
            CleanupResult result=Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\stale.log",true,null);
            assert(result.DeletedRegistrations==1&&s.Registry.Read(r)==null&&s.Storage.RemovedFiles==0,"only the approved stale entry is removed");
        });
        test("Current QIDI executable is recognized alongside the legacy filename",delegate{
            Simulation s=new Simulation();Product p=Catalog.Get("qidi-slicer");string root=s.Inventory.Bases["UserPrograms"]+@"\QIDISlicer",current=root+@"\QIDISlicer.exe",legacy=root+@"\qidi-slicer.exe";
            s.Storage.AddFile(current,"MZ current official QIDI layout");s.Storage.SetExecutableIdentity(current,new ExecutableIdentity{PortableExecutable=true,ProductName="QIDISlicer",Description="QIDISlicer",CompanyName="QIDI Technology"});
            assert(ProductIdentity.FindMainFiles(p,root,s.Scope).SequenceEqual(new[]{current}),"current executable found without legacy file");assert(ProductIdentity.Matches(p,s.Storage.ReadExecutableIdentity(current)),"actual PE product/company accepted");
            s.Storage.AddFile(legacy,"MZ legacy layout");assert(ProductIdentity.FindMainFiles(p,root,s.Scope).Length==2,"legacy support retained");assert(p.Executables.Contains("QIDISlicer.exe"),"current process name included in product guard");
        });
        test("Visually recognizable Unicode model extensions remain protected",delegate{Simulation s=new Simulation();string file=Data(s)+"\\part\uff0e\uff13\uff4d\uff46";s.Storage.AddFile(file,"unicode named model");CleanupPlan p=Orca(s);assert(ModelArchive.IsModel(p.Items.Single(i=>i.Path==file)),"NFKC model token recognized");Run(s,p);assert(s.Storage.ReadText(file)=="unicode named model","Unicode named 3MF retained");});
        test("MSI busy transaction is restart eligible without residual deletion",delegate{Simulation s=new Simulation(true);CleanupPlan p=Managed(s);s.Scope.PackageBackend.OutcomeCode=1618;CleanupResult r=Run(s,p);assert(r.RetryableFailures==1&&r.Failures>0&&r.RemovedPackages==0&&s.Storage.RemovedFiles==0,"busy Windows installer retained");});
        test("Changed automatic ownership marker blocks restart continuation",delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);string marker=Data(s)+@"\OrcaSlicer.conf";string reason;RootTarget root=p.Roots.First(r=>PathRules.Same(r.Path,Data(s)));root.AutomaticProof.Add(new EvidenceFile{Path=marker,Stamp=s.Storage.SnapshotContent(marker,CancellationToken.None,out reason,false,true)});p.Seal();DeferredJob job=DeferredCleanup.Capture(p,false,null);MemoryDeferredRuntime rt=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredCleanup.Schedule(job,rt,true);rt.Boot="boot-2";s.Storage.AddFile(marker,"other application identity");throws(()=>DeferredCleanup.Resume(job.Id,rt,s.Scope,s.Registry,null,CancellationToken.None),"changed ownership witness");assert(s.Storage.RemovedFiles==0,"no resumed removal");
        });
        test("Reused filesystem ID with a new creation stamp is not the reviewed root",delegate{Simulation s=new Simulation();CleanupPlan p=Orca(s);s.Storage.ReplaceWithReusedId(Data(s));throws(()=>Run(s,p,true),"reused root ID blocked");assert(s.Storage.RemovedFiles==0&&s.Storage.Contains(Data(s)+@"\projects\part.3mf"),"originals not relocated or cleaned");});
        test("Reviewed file fingerprints cannot be silently replaced by mutated plan data",delegate{Simulation s=new Simulation();CleanupPlan p=Orca(s);PlanItem file=p.Items.First(i=>i.Eligible);s.Storage.AddFile(file.Path,"replacement");string reason;file.Stamp=s.Storage.SnapshotContent(file.Path,CancellationToken.None,out reason,false,true);throws(()=>Run(s,p),"sealed file authorization");assert(s.Storage.ReadText(file.Path)=="replacement"&&s.Storage.RemovedFiles==0,"substituted file retained");});
        test("Directory authorization cannot include a folder added after review",delegate{Simulation s=new Simulation();CleanupPlan p=Orca(s);RootTarget root=p.Roots.First(r=>r.Kind==RootKind.Data);string path=root.Path+@"\unreviewed-empty";s.Storage.AddDirectory(path);root.Directories.Add(new DirectoryStamp{Path=path,Identity=s.Storage.Snapshot(path,true)});throws(()=>Run(s,p),"sealed directory set");assert(s.Storage.Contains(path)&&s.Storage.RemovedFiles==0,"unreviewed directory retained");});
        test("Protected copy leases block mutation and release after disposal",delegate{
            VirtualStorage v=new VirtualStorage();string file=VirtualStorage.Boundary+@"\Copy\part.3mf";v.AddFile(file,"original");
            using(v.HoldRead(new[]{file}))using(v.HoldRead(new[]{file})){throws(()=>v.AddFile(file,"tampered"),"overwrite blocked");throws(()=>v.SimulateInstallerRemoval(Path.GetDirectoryName(file)),"parent removal blocked");assert(v.ReadText(file)=="original","bytes held");}
            v.AddFile(file,"after operation");assert(v.ReadText(file)=="after operation","lease released");
        });
        foreach(bool optional in new[]{false,true}){bool archive=optional;test("Windows transaction cannot alter secured copies; optional archive="+archive,delegate{
            Simulation s=new Simulation(true);CleanupPlan p=Managed(s);int denied=0;
            s.Scope.PackageBackend.OnRemove=delegate{
                foreach(DeferredSaved copy in p.SavedRecovery){try{s.Storage.AddFile(copy.Path,"tampered recovery");}catch(IOException){denied++;}}
                if(p.SavedModels!=null)foreach(ModelArchiveEntry copy in p.SavedModels.Files){try{s.Storage.AddFile(copy.Saved,"tampered archive");}catch(IOException){denied++;}}
            };
            CleanupResult r=Run(s,p,archive);assert(r.Failures==0&&r.RemovedPackages==1&&denied>0,"safe copies held through uninstall");
            foreach(DeferredSaved copy in p.SavedRecovery)assert(ModelArchive.Fingerprint(s.Scope,copy.Path,CancellationToken.None).Hash==copy.Hash,"Recovery byte hash retained");
            if(p.SavedModels!=null)foreach(ModelArchiveEntry copy in p.SavedModels.Files)assert(ModelArchive.Fingerprint(s.Scope,copy.Saved,CancellationToken.None).Hash==copy.Hash,"archive byte hash retained");
        });}
        test("Recovery restore failure stops residue cleanup and retains copies",delegate{
            Simulation s=new Simulation(true);CleanupPlan p=Managed(s);bool uninstall=false;s.Scope.PackageBackend.OnRemove=x=>{uninstall=true;};s.Storage.BeforeCopy=(a,b)=>{if(uninstall)throw new IOException("Simulated restore destination unavailable");};
            CleanupResult r=Run(s,p);assert(r.Failures>0&&s.Storage.RemovedFiles==0,"no residual deletion after protection failure");assert(p.SavedRecovery.Count>0&&p.SavedRecovery.All(c=>s.Storage.Contains(c.Path)),"durable models retained");
        });
        test("Replaced managed root is blocked even with optional relocation disabled",delegate{
            Simulation s=new Simulation(true);CleanupPlan p=Managed(s);RootTarget root=p.Roots.First(r=>r.Kind==RootKind.ManagedPayload);s.Storage.SimulateInstallerRemoval(root.Path);s.Storage.AddFile(root.Path+@"\replacement.exe","new unrelated payload");throws(()=>Run(s,p),"root identity check");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.ReadText(root.Path+@"\replacement.exe")=="new unrelated payload","no uninstall");
        });
        test("A package missing one authorized payload scope is inactive",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==PackageKind.Msi);string second=VirtualStorage.Boundary+@"\Programs\SuperSlicer extra";s.Storage.AddFile(second+@"\data.dll","installed");i.Package.PayloadPaths=i.Package.PayloadPaths.Concat(new[]{second}).ToArray();CleanupPlan p=Managed(s);p.Roots.RemoveAll(r=>PathRules.Same(r.Path,second));assert(CleanupWorkflow.Active(p).Length==0,"all payload scopes required");
        });
        test("Incomplete application ownership blocks all direct cleanup before mutation",delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);s.Inventory.RegistrationsComplete=false;throws(()=>Run(s,p),"ownership unreadable");assert(s.Storage.RemovedFiles==0&&s.Storage.Contains(Data(s)+@"\projects\part.3mf"),"models and cache untouched");
        });
        test("New registered application inside an exact root blocks cleanup",delegate{
            Simulation s=new Simulation();CleanupPlan p=Orca(s);s.Inventory.Raw.Add(new Registration{DisplayName="Other tool",InstallPath=Data(s)+@"\Cache\Other"});throws(()=>Run(s,p),"ownership changed");assert(s.Storage.RemovedFiles==0,"preflight before deletion");
        });
        test("Model archive progress journal grows linearly with model count",delegate{
            Simulation s=new Simulation();for(int i=0;i<180;i++)s.Storage.AddFile(Data(s)+@"\Models\part-"+i+".3mf","model "+i);CleanupPlan p=Orca(s);ModelArchiveReceipt receipt=ModelArchive.Prepare(p,VirtualStorage.Boundary+@"\BulkArchive",null,CancellationToken.None);
            string[] progress=s.Storage.Entries(receipt.Folder).Where(x=>Path.GetFileName(x).StartsWith("saved-")).ToArray();assert(progress.Length==receipt.Files.Count,"one progress record per model");assert(progress.All(x=>s.Storage.ReadText(x).Length<1400),"progress contains one entry, not repeated full inventory");assert(receipt.Files.All(x=>s.Storage.Contains(x.Saved)),"all models have verified copies");
        });
        test("No duplicate CHITUBOX orphan is inferred from an installed Basic edition",delegate{
            Simulation s=new Simulation(true);assert(!s.Inventory.Installations.Any(i=>i.DataOnly&&i.Product.Id=="chitubox"),"shared namespace is not falsely offered as an unrelated orphan");
        });
        foreach(int value in Enumerable.Range(0,12)){int mode=value;test("Malformed restart metadata rejected before claim: "+mode,delegate{
            Simulation s=new Simulation();DeferredJob job=DeferredCleanup.Capture(Orca(s),false,null);MemoryDeferredRuntime rt=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredCleanup.Schedule(job,rt,true);DeferredJob bad=rt.Load(job.Id);
            switch(mode){case 0:bad.Roots=null;break;case 1:bad.Roots[0].Files=null;break;case 2:bad.Roots[0].Directories=null;break;case 3:bad.Packages=null;break;case 4:bad.Saved=null;break;case 5:bad.Registrations=null;break;case 6:bad.ExpiresUtc=bad.CreatedUtc.AddMinutes(-1);break;case 7:bad.Roots[0].Files.Add(null);break;case 8:bad.Roots.Add(bad.Roots[0]);break;case 9:bad.Roots[0].Kind=(RootKind)99;break;case 10:bad.Roots[0].Files.Add(new DeferredFile{Path=VirtualStorage.Boundary+@"\Personal\Do not touch.3mf"});break;case 11:bad.Saved.Add(new DeferredSaved{Path=null});break;}
            MemoryDeferredRuntime malformed=new MemoryDeferredRuntime{Sid=rt.Sid,Boot="boot-1"};malformed.Stage(bad);malformed.Boot="boot-2";throws(()=>DeferredCleanup.Resume(job.Id,malformed,s.Scope,s.Registry,null,CancellationToken.None),"invalid authorization");assert(malformed.Claims==0&&s.Storage.RemovedFiles==0,"no claim or deletion");
        });}
        test("Cancelled restart before staging creates no task or restart",delegate{
            Simulation s=new Simulation();MemoryDeferredRuntime rt=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};CancellationTokenSource c=new CancellationTokenSource();c.Cancel();throws(()=>DeferredCleanup.Schedule(DeferredCleanup.Capture(Orca(s),false,null),rt,true,c.Token),"cancelled");assert(rt.Stages==0&&rt.Restarts==0,"zero runtime operations");
        });
        test("Task validation inspects real actions rather than matching text in descriptions",delegate{
            string id=Guid.NewGuid().ToString("N"),sid="S-1-5-21-100-200-300-1001",folder=VirtualStorage.Boundary+@"\Queue\"+id,xml=DeferredTaskPolicy.Xml(sid,folder,id);DeferredTaskPolicy.AssertMatches(xml,sid,folder,id);assert(true,"exact task accepted");
            foreach(string changed in new[]{xml.Replace("<Command>","<Command>evil-"),xml.Replace("<Arguments>--resume-cleanup","<Arguments>--other"),xml.Replace("<Delay>PT30S","<Delay>PT1S"),xml.Replace("<LogonType>InteractiveToken","<LogonType>Password"),xml.Replace("</Actions>","<Exec><Command>evil.exe</Command></Exec></Actions>"),xml.Replace("</Triggers>","<BootTrigger/></Triggers>")})throws(()=>DeferredTaskPolicy.AssertMatches(changed,sid,folder,id),"tampered task rejected");
            throws(()=>DeferredTaskPolicy.AssertMatches("<!DOCTYPE a [<!ENTITY x SYSTEM 'file:///never'>]>"+xml,sid,folder,id),"DTD prohibited");
        });
        test("Windows task export accepts omitted true and SID-verified account names",delegate{
            string id=Guid.NewGuid().ToString("N"),sid="S-1-5-21-100-200-300-1001",folder=VirtualStorage.Boundary+@"\Queue\"+id,xml=DeferredTaskPolicy.Xml(sid,folder,id);
            string canonical=xml.Replace("<Enabled>true</Enabled>","").Replace("<LogonTrigger><UserId>"+sid,"<LogonTrigger><UserId>VM\\Tester");
            DeferredTaskPolicy.AssertMatches(canonical,sid,folder,id,account=>account==@"VM\Tester"?sid:"different-sid");assert(true,"Windows default true and resolved account accepted");
            throws(()=>DeferredTaskPolicy.AssertMatches(canonical,sid,folder,id),"unresolved name rejected");
            throws(()=>DeferredTaskPolicy.AssertMatches(canonical,sid,folder,id,account=>"different-sid"),"foreign account rejected");
            throws(()=>DeferredTaskPolicy.AssertMatches(xml.Replace("<LogonTrigger>","<LogonTrigger><Enabled>false</Enabled>"),sid,folder,id),"ambiguous enabled rejected");
            throws(()=>DeferredTaskPolicy.AssertMatches(xml.Replace("<LogonTrigger><Enabled>true","<LogonTrigger><Enabled>false"),sid,folder,id),"disabled trigger rejected");
        });
        test("NSIS path hint handles missing location and malformed Orca icon without execution",delegate{
            Product p=Catalog.Get("orca");string root=VirtualStorage.Boundary+@"\Programs\OrcaSlicer",command="\""+root+"\\Uninstall.exe\"";
            assert(Discovery.InstallFromUninstall(p,command)==root,"quoted dedicated uninstall parent inferred");
            assert(Discovery.InstallFromUninstall(p,command+" /S")==root,"recognized silent option tolerated as metadata");
            assert(Discovery.InstallFromUninstall(p,command+" && evil.exe")==null,"shell expression rejected");
            assert(Discovery.InstallFromUninstall(p,"\"C:\\Program Files\\Uninstall.exe\"")==null,"generic parent rejected");
            assert(Discovery.InstallFromUninstall(p,"\""+root+"\\orca-slicer.exe\"")==null,"main app command not treated as uninstall evidence");
            InventorySnapshot inventory=new InventorySnapshot();var entry=new Registration{DisplayName="OrcaSlicer",Publisher="SoftFever",OriginalUninstall=command,DisplayIcon=root+"\\"+root+"\\orca-slicer.exe"};inventory.Raw.Add(entry);Discovery.MatchRegistrations(inventory);assert(entry.InstallPath==root,"real malformed installer metadata resolves dedicated parent");
        });
        test("Official vendor registration variants retain strict product boundaries",delegate{
            assert(Catalog.Match("MatterControl version 2.22.04.11829")==Catalog.Get("mattercontrol"),"Inno version label recognized");
            assert(Catalog.Match("LycheeSlicer - 8.0.3")==Catalog.Get("lychee"),"vendor hyphen separator recognized");
            assert(Catalog.Match("Repetier-Host version 2.3.2")==Catalog.Get("repetier-host"),"standard version label recognized");
            assert(Catalog.Match("MatterControl version helper")==null&&Catalog.Match("LycheeSlicer - helper")==null,"separator never authorizes an arbitrary suffix");
            Product maker=Catalog.Get("makerbot-print");assert(Catalog.Match("MakerBotPrint")==maker,"real MSI name without spaces matches");
            assert(Catalog.Match("MakerBot USB Support")==null,"separate driver package is not the slicer");assert(Catalog.Match("MakerBotPrint Helper")==null,"unreviewed helper is not matched");
            Product flsun=Catalog.Get("flsun");assert(ProductIdentity.PublisherMatches(flsun,"郑州潮阔"),"observed official installer publisher accepted");
            assert(!ProductIdentity.PublisherMatches(flsun,"Other 郑州潮阔Fake"),"publisher still uses token boundaries");
            assert(!flsun.RequireMetadataProof&&flsun.Executables.SequenceEqual(new[]{"FlsunSlicer.exe"}),"only reviewed empty-metadata main executable is recognized");
            Product dremel=Catalog.Get("dremel");assert(!dremel.RequireMetadataProof&&dremel.Executables.SequenceEqual(new[]{"Dremel3DSlicer.exe"}),"engine/driver helper is not main identity");
        });
        test("Independent Dremel installation does not block Orca product data",delegate{
            Simulation s=new Simulation();Registration d=s.Add("dremel","Dremel DigiLab 3D Slicer","Dremel DigiLab 3D Slicer");s.Inventory.Installations.Add(new Installation{Product=d.Product,Registration=d,InstallPath=d.InstallPath});
            string automatic=s.Inventory.Bases["Local"]+@"\OrcaSlicer";s.Storage.AddFile(automatic+@"\OrcaSlicer.json","{\"applicationName\":\"OrcaSlicer\"}");s.Storage.AddFile(automatic+@"\cache\separate.json","Orca-only cache");s.Storage.AddFile(automatic+@"\work.3mf","Orca protected model");
            var located=ResidueDiscovery.Locate(s.Inventory,Catalog.Get("orca"),s.Scope,CancellationToken.None);assert(located.Matches.Any(m=>PathRules.Same(m.Path,automatic)),"automatic Local namespace remains discoverable alongside independent Dremel");
            CleanupPlan plan=Orca(s);assert(plan.Roots.Any(r=>PathRules.Same(r.Path,Data(s))),"independent Orca data can be reviewed");
            CleanupResult result=Run(s,plan);assert(result.Failures==0&&s.Storage.Contains(d.InstallPath+@"\Dremel3DSlicer.exe"),"unselected Dremel remains intact");
        });
        test("Unquoted NSIS path with spaces is metadata and never a shell command",delegate{
            Product p=Catalog.Get("dremel");string root=VirtualStorage.Boundary+@"\Programs\Dremel DigiLab 3D Slicer";
            assert(Discovery.InstallFromUninstall(p,root+@"\Uninstall.exe")==root,"official unquoted spaced path resolves");
            assert(Discovery.InstallFromUninstall(p,root+@"\Uninst.exe /S")==root,"common NSIS filename resolves");
            foreach(string bad in new[]{root+@"\Uninstall.exe & calc.exe",root+@"\Uninstall.exe /unknown",root+@"\Uninstall.exe"+"\r\n",@"C:\Program Files\Uninstall.exe",root+@"\CuraEngine.exe"})assert(Discovery.InstallFromUninstall(p,bad)==null,"unapproved path/argument rejected");
            InventorySnapshot inventory=new InventorySnapshot();Registration r=new Registration{DisplayName=p.Name,Publisher="Dremel",OriginalUninstall=root+@"\Uninstall.exe",DisplayIcon=root+@"\Dremel3DSlicer.ico"};inventory.Raw.Add(r);Discovery.MatchRegistrations(inventory);assert(r.InstallPath==root,"real ICO-only metadata falls back to dedicated uninstaller parent");
            r=new Registration{DisplayName=p.Name,Publisher="Unrelated",OriginalUninstall=root+@"\Uninstall.exe"};inventory=new InventorySnapshot();inventory.Raw.Add(r);Discovery.MatchRegistrations(inventory);assert(r.InstallPath==null,"foreign publisher never provides a path hint");
        });
        test("Plan authorization survives reflection cache churn and still binds all stamp values",delegate{
            Simulation s=new Simulation();CleanupPlan plan=Orca(s);RootTarget root=plan.Roots[0];
            for(int n=0;n<20;n++){typeof(Product).GetProperty(n%2==0?"Name":"Automatic");typeof(FileStamp).GetField(n%2==0?"Hash":"IndexLow");if(n%5==0)GC.Collect();plan.AssertAuthorized(root);plan.AssertItems();plan.AssertManaged();assert(true,"unchanged plan remains authorized "+n);}
            FileStamp stamp=root.Identity;uint links=stamp.Links;stamp.Links++;throws(()=>plan.AssertAuthorized(root),"stamp link count remains bound");stamp.Links=links;
            string shortcut=root.ShortcutProofHash;root.ShortcutProofHash="forged";throws(()=>plan.AssertAuthorized(root),"shortcut proof remains bound");root.ShortcutProofHash=shortcut;plan.AssertAuthorized(root);assert(true,"restored metadata remains authorized");
        });
        test("Task absence accepts Windows dynamic COM exception mappings only for not-found",delegate{
            assert(DeferredTaskPolicy.IsMissingTask(new FileNotFoundException()),"mapped file-not-found is normal absence");assert(DeferredTaskPolicy.IsMissingTask(new System.Runtime.InteropServices.COMException("missing",unchecked((int)0x80070002))),"raw COM not-found is normal absence");
            assert(!DeferredTaskPolicy.IsMissingTask(new UnauthorizedAccessException()),"access denied is not absence");assert(!DeferredTaskPolicy.IsMissingTask(new IOException()),"general IO failure is not absence");assert(!DeferredTaskPolicy.IsMissingTask(new System.Runtime.InteropServices.COMException("denied",unchecked((int)0x80070005))),"COM access denied is not absence");
        });
        test("Opaque custom controls repaint reused native buffers completely",delegate{
            Control[] controls={new SurfaceButton{Text="Next"},new ChoiceToggle{Text="Models",Checked=true},new WindowGlyphButton{Text="×"},new FilterChoice()};
            foreach(Control c in controls)using(c){c.AutoSize=false;c.Size=new Size(180,40);c.BackColor=Color.FromArgb(237,244,249);using(Bitmap bitmap=new Bitmap(c.Width,c.Height))using(Graphics graphics=Graphics.FromImage(bitmap)){graphics.Clear(Color.Fuchsia);MethodInfo paint=c.GetType().GetMethod("OnPaint",BindingFlags.NonPublic|BindingFlags.Instance);paint.Invoke(c,new object[]{new PaintEventArgs(graphics,c.ClientRectangle)});assert(bitmap.GetPixel(c.Width-1,c.Height-1).ToArgb()==c.BackColor.ToArgb(),"no prior control pixels survive: "+c.GetType().Name);}}
        });
        test("Read-only text survives handle creation, repeated content and resize without recreation",delegate{
            using(QuietTextBox box=new QuietTextBox()){int creations=0;box.HandleCreated+=delegate{creations++;};box.Size=new Size(180,32);IntPtr original=box.Handle;for(int n=0;n<30;n++){box.Text=n%2==0?"":"Long details\r\nMore details\r\nFinal details";box.Size=n%2==0?new Size(180,32):new Size(400,120);Application.DoEvents();assert(box.Handle==original,"stable edit HWND "+n);}assert(creations==1&&box.ScrollBars==ScrollBars.Vertical,"no handle destruction during layout");}
        });
        test("Detached wizard pages scale alongside the active page",delegate{
            using(Font font=new Font("Segoe UI",10))using(PageDeck deck=new PageDeck()){for(int n=0;n<3;n++){Panel page=new Panel{Padding=new Padding(10)};page.Controls.Add(new Label{Text="Page "+n,Size=new Size(120,30)});deck.AddPage(page);}deck.Scale(new SizeF(1.5f,1.5f));foreach(Panel page in deck.TabPages){assert(page.Padding.Left==15,"same DPI padding on attached and detached page");assert(page.Controls[0].Height==45,"same DPI child height");}deck.Font=font;foreach(Panel page in deck.TabPages)assert(page.Font.SizeInPoints==10,"detached font follows deck");}
        });
        test("Native directory buffer rejects overlap, misalignment and malformed UTF16",delegate{
            byte[] b=new byte[120];Buffer.BlockCopy(BitConverter.GetBytes(8),0,b,60,4);Buffer.BlockCopy(Encoding.Unicode.GetBytes("test"),0,b,104,8);string[] paths=DirectoryRecordParser.Parse(b,VirtualStorage.Boundary);assert(paths.Length==1&&paths[0].EndsWith(@"\test"),"valid record");
            foreach(uint next in new uint[]{1,104,111,112,119,uint.MaxValue}){byte[] x=(byte[])b.Clone();Buffer.BlockCopy(BitConverter.GetBytes(next),0,x,0,4);throws(()=>DirectoryRecordParser.Parse(x,VirtualStorage.Boundary),"bad next offset");}
            foreach(uint length in new uint[]{0,1,18,uint.MaxValue}){byte[] x=(byte[])b.Clone();Buffer.BlockCopy(BitConverter.GetBytes(length),0,x,60,4);throws(()=>DirectoryRecordParser.Parse(x,VirtualStorage.Boundary),"bad length");}
            byte[] invalid=(byte[])b.Clone();invalid[104]=0;invalid[105]=0xd8;throws(()=>DirectoryRecordParser.Parse(invalid,VirtualStorage.Boundary),"invalid UTF16");
        });
        test("Native directory parser adversarial buffers stay bounded",delegate{
            Random random=new Random(2603);for(int i=0;i<1200;i++){byte[] bytes=new byte[random.Next(0,260)];random.NextBytes(bytes);bool rejected=false;try{DirectoryRecordParser.Parse(bytes,VirtualStorage.Boundary);}catch(IOException){rejected=true;}catch(DecoderFallbackException){rejected=true;}assert(rejected,"random invalid record "+i);}
        });
        test("Disposition BOOLEAN uses the documented one byte ABI",delegate{Type info=typeof(NativeFiles).GetNestedType("Disposition",BindingFlags.NonPublic);assert(System.Runtime.InteropServices.Marshal.SizeOf(info)==1,"one byte BOOLEAN");});
        test("Scheduler ACL validation requires protected owner and both trusted principals",delegate{
            MethodInfo validate=typeof(WindowsDeferredRuntime).GetMethod("VerifyTaskSecurity",BindingFlags.Static|BindingFlags.NonPublic);
            validate.Invoke(null,new object[]{"O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)"});assert(true,"protected admin/system full control");
            foreach(string acl in new[]{"O:BAG:BAD:P(A;;FA;;;SY)","O:BAG:BAD:P(A;;FA;;;BA)","O:BAG:BAD:(A;;FA;;;SY)(A;;FA;;;BA)","O:BAG:BAD:P(A;;FR;;;SY)(A;;FA;;;BA)","O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;BU)"})throws(()=>validate.Invoke(null,new object[]{acl}),"unsafe ACL rejected");
        });
        test("Directory-only scans share the total review entry budget",delegate{Simulation s=new Simulation();CleanupPlan p=new CleanupPlan{Product=Catalog.Get("orca"),Scope=s.Scope,ScannedDirectories=200000};RootTarget root=new RootTarget{Product=p.Product,Kind=RootKind.Data,Path=Data(s)};Scanner.Scan(root,p,CancellationToken.None,null);assert(!root.Complete&&p.Items.Count==0,"empty directory flood cannot exceed budget");});
        test("Large complete restart review cleans indexed cache and retains models",delegate{Simulation s=new Simulation();for(int i=0;i<2000;i++)s.Storage.AddFile(Data(s)+@"\BulkCache\entry-"+i+".cache","garbage "+i);DeferredJob job=DeferredCleanup.Capture(Orca(s),false,null);MemoryDeferredRuntime rt=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};DeferredCleanup.Schedule(job,rt,true);rt.Boot="boot-2";CleanupResult result=DeferredCleanup.Resume(job.Id,rt,s.Scope,s.Registry,null,CancellationToken.None);assert(result.Failures==0&&result.DeletedFiles>=2000,"all reviewed cache removed in RAM");assert(s.Storage.ReadText(Data(s)+@"\projects\part.3mf")=="project bytes","3MF intact");});
        test("New native read leases fail before any owner IO",delegate{throws(()=>new NativeReadLease(new[]{@"C:\NeverAccess.3mf"}),"native read guard");throws(()=>Discovery.ReadRegistrationInventory(CancellationToken.None),"ownership inventory guard");});
        test("GDI text honors translated clips and does not draw into neighboring controls",delegate{
            using(Bitmap bitmap=new Bitmap(260,110))using(Graphics g=Graphics.FromImage(bitmap))using(Font font=new Font("Segoe UI",11)){
                g.Clear(Color.Magenta);g.TranslateTransform(75,35);g.SetClip(new Rectangle(0,0,100,35));UiPaint.Text(g,"Next: review previous step",font,new Rectangle(-15,0,180,35),Color.Black,TextFormatFlags.SingleLine);
                bool clipped=true;int changed=0;for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++){if(x<75||x>=175||y<35||y>=70)clipped&=bitmap.GetPixel(x,y).ToArgb()==Color.Magenta.ToArgb();else if(bitmap.GetPixel(x,y).ToArgb()!=Color.Magenta.ToArgb())changed++;}assert(clipped,"no paint outside translated clip");assert(changed>0,"text actually drawn");
            }
        });
        test("Only one wizard page is parented through repeated switches and resize",delegate{
            using(MainForm f=new MainForm(new Simulation(true),new Dialogs())){
                GC.KeepAlive(f.Handle);PageDeck deck=Field<PageDeck>(f,"Tabs");for(int cycle=0;cycle<8;cycle++)foreach(int page in new[]{0,1,2,3,4,5,6,3,1,0}){deck.SelectedIndex=page;f.Size=cycle%2==0?new Size(1060,760):new Size(1380,920);f.PerformLayout();assert(deck.Controls.Count==1&&deck.Controls[0]==deck.TabPages[page],"only selected page is attached");foreach(Panel other in deck.TabPages.Where(p=>p!=deck.TabPages[page]))assert(other.Parent==null,"old page cannot paint over active page");}assert(!f.Visible,"hidden UI only");
            }
        });
        test("Failed Next then retry and repeated navigation retain correct checked states",delegate{
            Simulation s=new Simulation(true);using(MainForm f=new MainForm(s,new Dialogs())){
                GC.KeepAlive(f.Handle);ListView found=Field<ListView>(f,"Found");GC.KeepAlive(found.Handle);foreach(ListViewItem row in found.Items)if(((Installation)row.Tag).Product.Id=="orca")row.Selected=true;
                s.Inventory.RegistrationsComplete=false;Invoke(f,"Next");PageDeck deck=Field<PageDeck>(f,"Tabs");assert(deck.SelectedIndex==0&&Field<CleanupPlan>(f,"Plan")==null,"failed review leaves one selection page");
                s.Inventory.RegistrationsComplete=true;Invoke(f,"Next");assert(deck.SelectedIndex==1,"retry opens review");CleanupPlan p=Field<CleanupPlan>(f,"Plan");
                for(int n=0;n<5;n++){foreach(ListViewItem row in Field<ListView>(f,"Roots").Items)assert(row.Checked==((RootTarget)row.Tag).Enabled&&row.Checked,"visual checked intent matches cleanup plan");Invoke(f,"Next");Invoke(f,"Next");assert(deck.SelectedIndex==3&&!Field<CheckBox>(f,"Consent").Checked,"confirm requires independent consent");Invoke(f,"Back");Invoke(f,"Back");assert(deck.SelectedIndex==1&&Field<CleanupPlan>(f,"Plan")==p,"Back preserves review");}
                assert(s.Storage.RemovedFiles==0&&s.Scope.PackageBackend.Calls==0&&!f.Visible,"no real window or any cleanup during navigation");
            }
        });
    }
}
