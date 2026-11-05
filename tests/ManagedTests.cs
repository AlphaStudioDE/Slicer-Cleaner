using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SlicerCleaner;
internal static class ManagedTests
{
    private static Simulation Empty(){Simulation s=new Simulation();s.Inventory.Installations.Clear();s.Inventory.Raw.Clear();s.Scope.PackageBackend.Records.Clear();return s;}
    private static Installation Add(Simulation s,PackageKind kind,string id="qidi-print"){
        Product p=Catalog.Get(id);string identity="Fixture."+ResidueDiscovery.Token(p.Name),family=identity+"_abcdefghijklm";
        string root=VirtualStorage.Boundary+(kind==PackageKind.Msi?@"\Programs\"+p.Name.Replace(":",""):@"\WindowsApps\"+identity+"_4.2.0.0_x64__abcdefghijklm");
        ManagedPackage package=new ManagedPackage{Kind=kind,Id=kind==PackageKind.Msi?"{11111111-2222-3333-4444-555555555555}":identity+"_4.2.0.0_x64__abcdefghijklm",Name=p.Name,Publisher=p.Publishers[0],ProductId=p.Id,Version="4.2.0.0",UserSid=s.Scope.Packages.CurrentUser,Context=2,Family=kind==PackageKind.Msix?family:null,DataPath=kind==PackageKind.Msix?Path.Combine(s.Scope.LocalData,@"Packages\"+family):null,PayloadPaths=new[]{root},ManifestHash="RAM fixture"};
        s.Storage.AddFile(root+@"\app.exe","MZ fake executable");s.Storage.AddFile(root+@"\library.dll","fake payload");s.Storage.AddFile(root+@"\samples\part.STL","original STL bytes");s.Storage.AddFile(root+@"\user\project.3mf.tmp","original 3MF backup");
        string data=package.DataPath??Path.Combine(s.Inventory.Bases["Roaming"],p.Automatic.Namespaces[0]);
        s.Storage.AddFile(data+@"\LocalCache\Roaming\part.3mf","original user 3MF bytes");s.Storage.AddFile(data+@"\Cache\opaque.tmp","disposable");s.Storage.AddFile(data+@"\settings.json","{\"seed\":1}");s.Storage.AddFile(data+@"\keep.ini","explicitly kept settings");
        s.Scope.PackageBackend.Records.Add(package);Installation i=new Installation{Product=p,Package=package,InstallPath=root};s.Inventory.Installations.Add(i);return i;
    }
    private static Registration Bootstrap(Simulation s,Installation owner){
        const string provider="{77777777-8888-4999-aaaa-bbbbbbbbbbbb}";
        string cache=Path.Combine(s.Inventory.Bases["ProgramData"],"Package Cache",provider,"setup.exe");
        Registration r=new Registration{Product=owner.Product,Hive=Microsoft.Win32.RegistryHive.LocalMachine,View=Microsoft.Win32.RegistryView.Registry32,SubKey=Discovery.UninstallKey+"\\"+provider,DisplayName=owner.Product.Name,Publisher=owner.Package.Publisher,DisplayVersion=owner.Package.Version,BundleProviderKey=provider,BundleCachePath=cache,OriginalUninstall="\""+cache+"\" /uninstall",Store=s.Registry};
        s.Inventory.Raw.Add(r);s.Inventory.Installations.Add(new Installation{Product=owner.Product,Registration=r});return r;
    }
    private static void Link(Simulation s,Installation owner,Registration wrapper){
        BootstrapRegistrations.Attach(s.Inventory);
        if(wrapper.InstallPath!=null)s.Registry.Put(wrapper);
        s.Storage.SetExecutableIdentity(owner.InstallPath+@"\app.exe",new ExecutableIdentity{PortableExecutable=true,ProductName=owner.Product.Name,CompanyName=owner.Product.Publishers[0]});
    }
    private static string Data(Simulation s,Installation i){return i.Package.DataPath??Path.Combine(s.Inventory.Bases["Roaming"],i.Product.Automatic.Namespaces[0]);}
    private static CleanupPlan Plan(Simulation s,Installation i,bool shared=true){return CleanupWorkflow.Build(s.Inventory,new[]{i},shared,s.Scope,CancellationToken.None,null,true);}
    private static CleanupResult Run(Simulation s,CleanupPlan plan,CancellationToken token=default(CancellationToken)){return CleanupWorkflow.Execute(plan,VirtualStorage.Boundary+@"\Reports\"+Guid.NewGuid().ToString("N")+".log",true,null,token);}
    public static void Run(Action<string,Action> test,Action<bool,string> assert,Action<Action,string> throws){
        foreach(int variation in Enumerable.Range(0,11)){int mode=variation;test("Advanced Installer named MSI ARP alias exact linkage / "+mode,delegate{
            Simulation s=Empty();Installation seed=Add(s,PackageKind.Msi,"3dsprint");ManagedPackage pkg=seed.Package;pkg.Context=4;s.Inventory.Installations.Clear();
            Registration canonical=new Registration{Product=seed.Product,Hive=Microsoft.Win32.RegistryHive.LocalMachine,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+"\\"+pkg.Id,DisplayName=seed.Product.Name,Publisher=pkg.Publisher,DisplayVersion=pkg.Version,InstallPath=seed.InstallPath,OriginalLocation=seed.InstallPath,WindowsInstaller=1,OriginalUninstall="MsiExec.exe /I"+pkg.Id,Store=s.Registry};
            Registration alias=new Registration{Product=seed.Product,Hive=canonical.Hive,View=canonical.View,SubKey=Discovery.UninstallKey+"\\"+seed.Product.Name+" "+pkg.Version,DisplayName=seed.Product.Name,Publisher=pkg.Publisher,DisplayVersion=pkg.Version,InstallPath=seed.InstallPath,OriginalLocation=seed.InstallPath,WindowsInstaller=0,OriginalUninstall="msiexec.exe /i "+pkg.Id+" AI_UNINSTALLER_CTP=1",Store=s.Registry};
            switch(mode){case 1:alias.OriginalUninstall="msiexec /i {22222222-2222-3333-4444-555555555555} AI_UNINSTALLER_CTP=1";break;case 2:alias.OriginalUninstall+=" & arbitrary.exe";break;case 3:alias.OriginalUninstall+=" TRANSFORMS=evil.mst";break;case 4:alias.OriginalUninstall="C:\\Tools\\"+alias.OriginalUninstall;break;case 5:alias.SubKey=Discovery.UninstallKey+@"\OtherApplication 4.2.0.0";break;case 6:alias.Hive=Microsoft.Win32.RegistryHive.CurrentUser;break;case 7:alias.Publisher="Other vendor";break;case 8:alias.InstallPath=VirtualStorage.Boundary+@"\Programs\Other";break;case 9:alias.DisplayVersion="9.9.9";break;case 10:alias.ChildKeys=1;break;}
            s.Inventory.Raw.Add(alias);s.Inventory.Raw.Add(canonical);s.Registry.Put(alias);s.Registry.Put(canonical);Discovery.MatchRegistrations(s.Inventory);ManagedIdentity.Attach(s.Inventory,s.Scope.Packages,CancellationToken.None);
            if(mode==0){assert(s.Inventory.Installations.Count==1&&s.Inventory.Installations.Single().Package!=null,"actual named alias and canonical GUID entry produce one managed selection");CleanupPlan plan=Plan(s,s.Inventory.Installations.Single());assert(plan.ManagedPackages.Count==1,"only Windows Installer owns the payload transaction");}
            else assert(s.Inventory.Installations.Any(i=>i.Registration==alias&&i.Package==null),"unverified alias remains separate and cannot claim the package");
            assert(s.Scope.PackageBackend.Calls==0&&s.Registry.Read(alias)!=null&&s.Registry.Read(canonical)!=null,"linkage neither runs the ARP command nor removes registry data");
        });}

        test("Duplicate native MSI ARP registry views attach to one authoritative package",delegate{
            Simulation s=Empty();Installation seed=Add(s,PackageKind.Msi,"3dsprint");ManagedPackage pkg=seed.Package;pkg.Context=4;s.Inventory.Installations.Clear();
            foreach(var view in new[]{Microsoft.Win32.RegistryView.Registry64,Microsoft.Win32.RegistryView.Registry32}){
                Registration r=new Registration{Product=seed.Product,Hive=Microsoft.Win32.RegistryHive.LocalMachine,View=view,SubKey=Discovery.UninstallKey+"\\"+pkg.Id,DisplayName=seed.Product.Name,Publisher=pkg.Publisher,DisplayVersion=pkg.Version,InstallPath=seed.InstallPath,OriginalLocation=seed.InstallPath,WindowsInstaller=1,OriginalUninstall="msiexec.exe /i "+pkg.Id+(view==Microsoft.Win32.RegistryView.Registry64?" AI_UNINSTALLER_CTP=1":""),Store=s.Registry};
                s.Inventory.Raw.Add(r);s.Registry.Put(r);
            }
            Discovery.MatchRegistrations(s.Inventory);assert(s.Inventory.Installations.Count==2,"two genuine-style registry-view rows reproduced");
            ManagedIdentity.Attach(s.Inventory,s.Scope.Packages,CancellationToken.None);
            assert(s.Inventory.Installations.Count==1&&s.Inventory.Installations[0].Package!=null,"one verified MSI selection, no unsupported duplicate");
            Installation owner=s.Inventory.Installations.Single();CleanupPlan plan=Plan(s,owner);
            assert(plan.ManagedPackages.Count==1&&plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload),"payload remains managed through Windows, never direct Win32 removal");
            assert(s.Scope.PackageBackend.Calls==0&&s.Inventory.Raw.All(r=>s.Registry.Read(r)!=null),"discovery changes neither registry nor package");
            ManagedIdentity.Attach(s.Inventory,s.Scope.Packages,CancellationToken.None);assert(s.Inventory.Installations.Count==1,"attachment is idempotent");
        });
        foreach(int variation in Enumerable.Range(0,6)){int mode=variation;test("Conflicting MSI ARP evidence never collapses into a verified package / "+mode,delegate{
            Simulation s=Empty();Installation seed=Add(s,PackageKind.Msi,"3dsprint");ManagedPackage pkg=seed.Package;pkg.Context=4;s.Inventory.Installations.Clear();
            Registration r=new Registration{Product=seed.Product,Hive=Microsoft.Win32.RegistryHive.LocalMachine,View=Microsoft.Win32.RegistryView.Registry64,SubKey=Discovery.UninstallKey+"\\"+pkg.Id,DisplayName=seed.Product.Name,Publisher=pkg.Publisher,DisplayVersion=pkg.Version,InstallPath=seed.InstallPath,OriginalLocation=seed.InstallPath,WindowsInstaller=1,OriginalUninstall="msiexec.exe /i "+pkg.Id,Store=s.Registry};
            switch(mode){case 0:r.Publisher="Foreign vendor";break;case 1:r.DisplayVersion="9.9.9";break;case 2:r.InstallPath=VirtualStorage.Boundary+@"\Programs\Other";break;case 3:r.Hive=Microsoft.Win32.RegistryHive.CurrentUser;break;case 4:r.SubKey=Discovery.UninstallKey+@"\{22222222-2222-3333-4444-555555555555}";break;case 5:r.WindowsInstaller=0;r.OriginalUninstall="cmd.exe /c arbitrary";break;}
            s.Inventory.Raw.Add(r);s.Registry.Put(r);Discovery.MatchRegistrations(s.Inventory);ManagedIdentity.Attach(s.Inventory,s.Scope.Packages,CancellationToken.None);
            assert(s.Inventory.Installations.Any(i=>i.Registration==r&&i.Package==null),"conflicting/unmanaged row retained separately");
            assert(s.Inventory.Installations.Count(i=>i.Package!=null)==1&&s.Scope.PackageBackend.Calls==0,"authoritative package remains separate and not removed");
            assert(s.Registry.Read(r)!=null,"registry never changed by association");
        });}
        test("MSI attachment retains distinct user and machine contexts for the same code",delegate{
            Simulation s=Empty();Installation seed=Add(s,PackageKind.Msi,"3dsprint");ManagedPackage machine=seed.Package;machine.Context=4;
            ManagedPackage user=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<ManagedPackage>(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(machine));user.Context=2;s.Scope.PackageBackend.Records.Add(user);s.Inventory.Installations.Clear();
            foreach(var hive in new[]{Microsoft.Win32.RegistryHive.LocalMachine,Microsoft.Win32.RegistryHive.CurrentUser})foreach(var view in new[]{Microsoft.Win32.RegistryView.Registry64,Microsoft.Win32.RegistryView.Registry32}){
                Registration r=new Registration{Product=seed.Product,Hive=hive,View=view,SubKey=Discovery.UninstallKey+"\\"+machine.Id,DisplayName=seed.Product.Name,Publisher=machine.Publisher,DisplayVersion=machine.Version,InstallPath=seed.InstallPath,OriginalLocation=seed.InstallPath,WindowsInstaller=1,OriginalUninstall="msiexec /i "+machine.Id,Store=s.Registry};s.Inventory.Raw.Add(r);s.Registry.Put(r);
            }
            Discovery.MatchRegistrations(s.Inventory);ManagedIdentity.Attach(s.Inventory,s.Scope.Packages,CancellationToken.None);
            assert(s.Inventory.Installations.Count==2,"duplicate views collapse without merging package contexts");
            assert(s.Inventory.Installations.Select(i=>i.Package.Context).OrderBy(x=>x).SequenceEqual(new[]{2,4}),"both Windows identities remain available for ambiguity protection");
        });

        test("MSI model manifests reuse complete payload scans and retain separate outside models",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"preform");string nested=i.InstallPath+@"\samples\part.STL",outside=VirtualStorage.Boundary+@"\ExternalAssets\outside.3mf";
            s.Storage.AddFile(outside,"outside protected model");i.Package.ExtraModels=new[]{nested,nested,outside};CleanupPlan plan=Plan(s,i);
            assert(plan.Roots.Count(r=>r.Kind==RootKind.ManagedPayload)==2,"one complete payload and one outside single-file scope");
            assert(plan.Items.Count(item=>PathRules.Same(item.Path,nested))==1,"nested model reviewed only once");
            assert(plan.Roots.Single(r=>PathRules.Same(r.Path,outside)).SingleFile,"outside manifest model retains independent protection");
            CleanupResult result=Run(s,plan);assert(result.Failures==0&&result.RemovedPackages==1,"managed removal succeeds");
            assert(s.Storage.ReadText(nested)=="original STL bytes","model inside ordinary MSI payload is restored unchanged");
            assert(!s.Storage.Contains(outside),"simulated Windows removal processes the external manifest-owned file");
            DeferredSaved retained=plan.SavedRecovery.Single(copy=>Path.GetFileName(copy.Path)=="outside.3mf");assert(s.Storage.ReadText(retained.Path)=="outside protected model"&&ModelArchive.Fingerprint(s.Scope,retained.Path,CancellationToken.None).Hash==retained.Hash,"external model bytes remain in verified Recovery without recreating an arbitrary external path");
        });
        test("Exact MSI bootstrap entry is removed after Windows uninstall and model recovery",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"preform");Registration r=Bootstrap(s,i);Link(s,i,r);
            assert(s.Inventory.Installations.Count==1&&i.RelatedRegistrations.Single()==r,"duplicate wrapper is associated with one MSI");
            assert(r.OriginalLocation==null&&r.InstallPath==i.InstallPath,"effective path comes from verified MSI, original registry metadata remains unchanged");
            bool presentDuringTransaction=false;s.Scope.PackageBackend.OnRemove=p=>presentDuringTransaction=s.Registry.Read(r)!=null;
            CleanupPlan plan=Plan(s,i);CleanupResult result=Run(s,plan);
            assert(presentDuringTransaction&&s.Registry.Read(r)==null&&result.DeletedRegistrations==1,"wrapper deletion follows the Windows transaction");
            assert(result.RemovedPackages==1&&result.Failures==0,"complete managed cleanup succeeds");
            assert(s.Storage.ReadText(i.InstallPath+@"\samples\part.STL")=="original STL bytes","installer payload model survives");
        });

        test("Sparse Burn ARP entry requires its exact machine MSI dependency before cleanup",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"makerbot-print");Registration r=Bootstrap(s,i);
            string provider=r.BundleProviderKey;i.Package.Context=4;i.Package.BundleDependents=new[]{provider};
            r.Publisher="";r.DisplayVersion="";r.BundleProviderKey="";r.BundleCachePath="";r.OriginalUninstall="";r.OriginalLocation="";r.DisplayIcon="";
            Link(s,i,r);
            assert(s.Inventory.Installations.Count==1&&r.BootstrapPackage==i.Package,"sparse machine wrapper links only through exact Windows Installer dependency");
            bool existed=false;s.Scope.PackageBackend.OnRemove=p=>existed=s.Registry.Read(r)!=null;
            CleanupResult result=Run(s,Plan(s,i));
            assert(existed&&result.RemovedPackages==1&&result.DeletedRegistrations==1&&result.Failures==0,"registration removal follows successful Windows transaction");
            assert(s.Storage.ReadText(i.InstallPath+@"\samples\part.STL")=="original STL bytes","package model survives byte-identically");
        });
        foreach(int variation in Enumerable.Range(0,23)){int mode=variation;test("Sparse Burn dependency refuses unproved or conflicting registration / "+mode,delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"makerbot-print");Registration r=Bootstrap(s,i);
            string provider=r.BundleProviderKey;i.Package.Context=4;i.Package.BundleDependents=new[]{provider};
            r.Publisher="";r.DisplayVersion="";r.BundleProviderKey="";r.BundleCachePath="";r.OriginalUninstall="";r.OriginalLocation="";r.DisplayIcon="";
            if(mode==0)i.Package.BundleDependents=new string[0];
            if(mode==1)i.Package.BundleDependents=new[]{"{66666666-8888-4999-aaaa-bbbbbbbbbbbb}"};
            if(mode==2)r.Hive=Microsoft.Win32.RegistryHive.CurrentUser;
            if(mode==3)i.Package.Context=2;
            if(mode==4)r.Publisher="Unrelated publisher";
            if(mode==5)r.DisplayVersion="0.0.1";
            if(mode==6)r.OriginalUninstall="cmd.exe /c something";
            if(mode==7)r.BundleCachePath=VirtualStorage.Boundary+@"\Foreign\setup.exe";
            if(mode==8)r.WindowsInstaller=1;
            if(mode==9)r.ChildKeys=1;
            if(mode==10)r.SubKey=Discovery.UninstallKey+@"\Not-A-GUID";
            if(mode==11)r.DisplayName="Unrelated application";
            if(mode==12)i.Package.PayloadPaths=new[]{i.InstallPath,VirtualStorage.Boundary+@"\Foreign"};
            if(mode==13)i.Package.Publisher="Unrelated publisher";
            if(mode==14)i.Package.ProductId="preform";
            if(mode==15)r.DisplayIcon=VirtualStorage.Boundary+@"\Foreign\icon.exe";
            if(mode==16)r.OriginalLocation=VirtualStorage.Boundary+@"\Foreign";
            if(mode==17)r.DremelComponents="unproved components";
            if(mode==18)r.InstallPath=VirtualStorage.Boundary+@"\Foreign";
            if(mode==19)r.View=Microsoft.Win32.RegistryView.Default;
            if(mode==20)r.SubKey=@"Software\Foreign\"+provider;
            if(mode==21)r.BundleProviderKey=provider;
            if(mode==22)i.Package.PayloadPaths=new[]{VirtualStorage.Boundary};
            assert(!BootstrapRegistrations.Matches(r,i.Package),"unproved sparse registration must remain unlinked");
            BootstrapRegistrations.Attach(s.Inventory);assert(r.BootstrapPackage==null&&i.RelatedRegistrations.Count==0,"no related-key removal is authorised");
        });}
        test("A different Burn version requires its exact machine MSI dependency provider",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"makerbot-print");Registration r=Bootstrap(s,i);r.DisplayVersion="4.10.1.2056";i.Package.Version="8.10.2056.1";i.Package.Context=4;i.Package.BundleDependents=new[]{r.BundleProviderKey.ToUpperInvariant()};
            assert(BootstrapRegistrations.Matches(r,i.Package),"registered dependency permits distinct wrapper/payload versions");
            string bound=i.Package.Binding();i.Package.BundleDependents=new string[0];assert(bound!=i.Package.Binding()&&!BootstrapRegistrations.Matches(r,i.Package),"dependency changes invalidate identity and linkage");
            i.Package.BundleDependents=new[]{r.BundleProviderKey};i.Package.Context=2;assert(!BootstrapRegistrations.Matches(r,i.Package),"per-user relation not guessed");
            i.Package.Context=4;r.Hive=Microsoft.Win32.RegistryHive.CurrentUser;assert(!BootstrapRegistrations.Matches(r,i.Package),"machine dependency cannot authorize a user wrapper");
            r.Hive=Microsoft.Win32.RegistryHive.LocalMachine;i.Package.BundleDependents=new[]{"{66666666-8888-4999-aaaa-bbbbbbbbbbbb}"};assert(!BootstrapRegistrations.Matches(r,i.Package),"another wrapper provider refused");
        });
        foreach(int variation in Enumerable.Range(0,8)){int mode=variation;test("Ambiguous or changed bootstrap metadata is not associated: "+mode,delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"preform");Registration r=Bootstrap(s,i);
            switch(mode){case 0:r.DisplayVersion="9.9";break;case 1:r.Publisher="Other";break;case 2:r.BundleProviderKey="{66666666-8888-4999-aaaa-bbbbbbbbbbbb}";break;case 3:r.BundleCachePath=VirtualStorage.Boundary+@"\Personal\setup.exe";break;case 4:r.OriginalUninstall+=" & other.exe";break;case 5:r.WindowsInstaller=1;break;case 6:i.Package.ProtectionComplete=false;break;case 7:Add(s,PackageKind.Msi,"preform").Package.Id="{22222222-2222-4333-8444-555555555555}";break;}
            BootstrapRegistrations.Attach(s.Inventory);assert(i.RelatedRegistrations.Count==0&&r.BootstrapPackage==null,"unverified registration remains separate");
        });}
        test("Failed MSI uninstall, changed registry identity and opt-out retain the bootstrap entry",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"preform");Registration r=Bootstrap(s,i);Link(s,i,r);CleanupPlan plan=Plan(s,i);s.Scope.PackageBackend.OutcomeCode=1603;
            CleanupResult result=Run(s,plan);assert(result.Failures>0&&s.Registry.Read(r)!=null,"failed Windows transaction keeps registration");
            s=Empty();i=Add(s,PackageKind.Msi,"preform");r=Bootstrap(s,i);Link(s,i,r);plan=Plan(s,i);RegistrationState changed=r.State();changed.BundleCachePath+="changed";s.Registry.Change(r,changed);
            Simulation altered=s;CleanupPlan stale=plan;throws(()=>Run(altered,stale),"changed registry identity aborts before uninstall");assert(s.Scope.PackageBackend.Calls==0,"no package transaction on changed wrapper");
            s=Empty();i=Add(s,PackageKind.Msi,"preform");r=Bootstrap(s,i);Link(s,i,r);plan=Plan(s,i);result=CleanupWorkflow.Execute(plan,VirtualStorage.Boundary+@"\Reports\keep-wrapper.log",false,null,CancellationToken.None);
            assert(result.RemovedPackages==1&&s.Registry.Read(r)!=null&&result.DeletedRegistrations==0,"registration opt-out respected");
        });
        test("Bootstrap removal refuses a still-installed exact MSI",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,"preform");Registration r=Bootstrap(s,i);Link(s,i,r);throws(()=>r.RemoveIfUnchanged(s.Scope),"MSI must be absent first");assert(s.Registry.Read(r)!=null,"registration remains");
        });
        foreach(PackageKind k in new[]{PackageKind.Msi,PackageKind.Msix}){PackageKind kind=k;
            test("Windows "+kind+" uninstall, durable model protection and residual cleanup",delegate{
                Simulation s=Empty();Installation i=Add(s,kind);string data=Data(s,i),payload=i.InstallPath;CleanupPlan plan=Plan(s,i);
                s.Scope.PackageBackend.OnRemove=delegate(ManagedPackage p){s.Storage.SimulateInstallerRemoval(data);};
                CleanupResult result=Run(s,plan);assert(s.Scope.PackageBackend.Calls==1&&result.RemovedPackages==1,"real workflow invokes injected Windows service once");assert(result.Failures==0,"successful preservation/uninstall/cleanup");assert(result.ProtectedFiles>=3,"all scoped models staged");assert(s.Storage.ReadText(data+@"\LocalCache\Roaming\part.3mf")=="original user 3MF bytes","VFS/user 3MF restored byte-identically");assert(!s.Storage.Contains(data+@"\Cache\opaque.tmp")&&!s.Storage.Contains(data+@"\settings.json"),"cache and JSON removed");assert(!s.Storage.Contains(payload+@"\app.exe"),"installer owns app removal");
                string journal=s.Storage.ReadText(result.RecoveryPath+@"\prepared-001.json");assert(journal.Contains("original")||journal.Contains("Original"),"durable path/hash journal exists");
                if(kind==PackageKind.Msi)assert(s.Storage.ReadText(payload+@"\samples\part.STL")=="original STL bytes","MSI payload model restored");else {assert(!s.Storage.Contains(payload+@"\samples\part.STL"),"immutable WindowsApps is not rewritten");assert(result.Messages.Any(m=>m.Contains("Immutable/package payload model retained in Recovery")),"MSIX package models have recovery location");}
                assert(s.Storage.ReadText(VirtualStorage.Boundary+@"\Personal\Do not touch.3mf")=="personal model","outside scopes unchanged");
            });
            test(kind+" kept files and unchecked data survive vendor deletion",delegate{
                Simulation s=Empty();Installation i=Add(s,kind);string data=Data(s,i);CleanupPlan plan=Plan(s,i,false);s.Scope.PackageBackend.OnRemove=p=>s.Storage.SimulateInstallerRemoval(data);CleanupResult result=Run(s,plan);assert(result.Failures==0,"excluded data protection succeeds");assert(s.Storage.Contains(data+@"\settings.json")&&s.Storage.Contains(data+@"\Cache\opaque.tmp"),"unchecked data restored in full");
                s=Empty();i=Add(s,kind);data=Data(s,i);plan=Plan(s,i);foreach(PlanItem item in plan.Items.Where(x=>x.Path.EndsWith("keep.ini")))item.Remove=false;s.Scope.PackageBackend.OnRemove=p=>s.Storage.SimulateInstallerRemoval(data);result=Run(s,plan);assert(s.Storage.ReadText(data+@"\keep.ini")=="explicitly kept settings","Keep override survives package wipe");assert(!s.Storage.Contains(data+@"\Cache\opaque.tmp"),"other cache still removed");
            });
            test(kind+" missing/unreadable protection or copy failure blocks uninstall",delegate{
                Simulation s=Empty();Installation i=Add(s,kind);CleanupPlan plan=Plan(s,i);s.Storage.SetLocked(Data(s,i)+@"\LocalCache\Roaming\part.3mf",true);Simulation locked=s;CleanupPlan lockedPlan=plan;throws(()=>Run(locked,lockedPlan),"locked model aborts");assert(s.Scope.PackageBackend.Calls==0,"uninstaller not invoked");
                s=Empty();i=Add(s,kind);plan=Plan(s,i);s.Storage.BeforeCopy=delegate(string a,string b){throw new IOException("simulated disk full");};Simulation failed=s;CleanupPlan failedPlan=plan;throws(()=>Run(failed,failedPlan),"copy failure aborts");assert(s.Scope.PackageBackend.Calls==0,"no native mutation without backup");
            });
            test(kind+" failed uninstall and cancellation still preserve files",delegate{
                Simulation s=Empty();Installation i=Add(s,kind);string data=Data(s,i);CleanupPlan plan=Plan(s,i);s.Scope.PackageBackend.OutcomeCode=1603;s.Scope.PackageBackend.OnRemove=p=>s.Storage.SimulateInstallerRemoval(data);CleanupResult result=Run(s,plan);assert(result.Failures>0&&result.RemovedPackages==0,"failure reported, no residue cleanup");assert(s.Storage.ReadText(data+@"\LocalCache\Roaming\part.3mf")=="original user 3MF bytes","failure recovery runs");
                s=Empty();i=Add(s,kind);data=Data(s,i);plan=Plan(s,i);CancellationTokenSource cancel=new CancellationTokenSource();s.Scope.PackageBackend.OnRemove=delegate(ManagedPackage p){s.Storage.SimulateInstallerRemoval(data);cancel.Cancel();};result=Run(s,plan,cancel.Token);assert(result.Cancelled,"stop deferred until transaction ends");assert(s.Storage.ReadText(data+@"\LocalCache\Roaming\part.3mf")=="original user 3MF bytes","cancellation cannot interrupt restore");
            });
        }
        test("MSI 3010 restart outcome retains durable recovery and defers residue cleanup",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi);CleanupPlan plan=Plan(s,i);s.Scope.PackageBackend.OutcomeCode=3010;CleanupResult result=Run(s,plan);assert(result.RebootRequired&&result.RemovedPackages==1,"restart reported");assert(s.Storage.ReadText(result.RecoveryPath+@"\prepared-001.json").Contains("part.STL"),"payload model recovery remains durable for post-reboot restore");
        });
        test("Model added during protection blocks package removal until fresh review",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msix);CleanupPlan plan=Plan(s,i);bool once=false;s.Storage.BeforeCopy=delegate(string a,string b){if(!once){once=true;s.Storage.AddFile(Data(s,i)+@"\new.3mf","new model");}};throws(()=>Run(s,plan),"model set change aborts");assert(s.Scope.PackageBackend.Calls==0,"no uninstaller for unstable set");
        });
        test("Changed package identity, user or authorization prevents uninstall",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi);CleanupPlan plan=Plan(s,i);s.Scope.PackageBackend.Records[0].Version="9.9";throws(()=>Run(s,plan),"package version changed");assert(s.Scope.PackageBackend.Calls==0,"nothing removed");
            s=Empty();i=Add(s,PackageKind.Msix);i.Package.UserSid="S-1-5-21-999";Simulation other=s;Installation foreign=i;throws(()=>Plan(other,foreign),"other-user package rejected");
            s=Empty();i=Add(s,PackageKind.Msi);plan=Plan(s,i);plan.ManagedPackages.Clear();Simulation forged=s;CleanupPlan forgedPlan=plan;throws(()=>ManagedExecutor.Execute(forgedPlan,VirtualStorage.Boundary+@"\Reports\forged.log",null,CancellationToken.None),"sealed package list enforced");
        });
        test("Windows service success without package disappearance defers debris removal",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi);CleanupPlan plan=Plan(s,i);s.Scope.PackageBackend.RemainInstalled=true;CleanupResult result=Run(s,plan);assert(result.Failures>0&&result.RemovedPackages==0,"absence required");assert(s.Storage.Contains(Data(s,i)+@"\Cache\opaque.tmp"),"no residue deletion on ambiguous result");
        });
        test("Read-only package payload cannot enter the direct deletion executor",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msix);CleanupPlan plan=Plan(s,i);throws(()=>Executor.Execute(plan,VirtualStorage.Boundary+@"\Reports\unsafe.log",true,null),"direct executor rejects packages");assert(s.Scope.PackageBackend.Calls==0&&s.Storage.RemovedFiles==0,"no mutation");
        });
        test("Restore collision preserves both versions and reports protected recovery path",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi);string file=Data(s,i)+@"\LocalCache\Roaming\part.3mf";CleanupPlan plan=Plan(s,i);s.Scope.PackageBackend.OnRemove=p=>s.Storage.AddFile(file,"new replacement version");CleanupResult result=Run(s,plan);assert(s.Storage.ReadText(file)=="new replacement version","replacement is not overwritten");assert(result.Messages.Any(m=>m.Contains("both versions retained")),"collision reported with backup path");
        });
        test("Previously removed MSIX leaves an automatically cleanable family/VFS tree",delegate{
            Simulation s=Empty();Product p=Catalog.Get("qidi-print");string root=Path.Combine(s.Scope.LocalData,@"Packages\Qidi.QIDIPrint_abcdefghijklm");s.Storage.AddFile(root+@"\LocalCache\Roaming\settings.json","old settings");s.Storage.AddFile(root+@"\TempState\binary.cache","old binary");s.Storage.AddFile(root+@"\LocalState\part.3mf","orphan model");ManagedIdentity.FindOrphans(s.Inventory,s.Scope,CancellationToken.None);Installation i=s.Inventory.Installations.Single(x=>x.Product==p);CleanupPlan plan=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,false);CleanupResult result=Run(s,plan);assert(s.Scope.PackageBackend.Calls==0,"no installed package needed");assert(!s.Storage.Contains(root+@"\LocalCache\Roaming\settings.json")&&!s.Storage.Contains(root+@"\TempState\binary.cache"),"orphan garbage removed");assert(s.Storage.ReadText(root+@"\LocalState\part.3mf")=="orphan model","orphan 3MF intact");assert(result.Failures==0,"orphan cleanup succeeded");
        });
        test("Previously removed MSI/Win32 leaves automatic Program Files debris cleanup",delegate{
            Simulation s=Empty();Product p=Catalog.Get("ideamaker");string root=Path.Combine(s.Inventory.Bases["Programs64"],"ideaMaker 4.2");s.Storage.AddFile(root+@"\old-library.dll","old debris");s.Storage.AddFile(root+@"\model.STL","orphan STL");Discovery.DiscoverResidues(s.Inventory,x=>s.Scope,CancellationToken.None);Installation i=s.Inventory.Installations.Single(x=>x.Product==p);CleanupPlan plan=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,false);Run(s,plan);assert(!s.Storage.Contains(root+@"\old-library.dll"),"unregistered program folder debris removed");assert(s.Storage.ReadText(root+@"\model.STL")=="orphan STL","orphan model intact");assert(s.Scope.PackageBackend.Calls==0,"no installer is necessary");
        });
        test("Unrelated or ambiguous package-family names never qualify as slicer data",delegate{
            foreach(string name in new[]{"NotQIDIPrint_abcdefghijklm","Qidi.QIDIPrint_notvalid","Qidi.QIDIPrintShared_abcdefghijklm","CHITUBOX_abcdefghijklm","Microsoft.WindowsCalculator_abcdefghijklm"})assert(ManagedIdentity.FamilyProduct(name)==null,"reject "+name);
        });
        test("MSIX parsing chooses bundle and retains same-family payloads without dependencies",delegate{
            Simulation s=Empty();string json="[{\"FullName\":\"Qidi.QIDIPrint_4.2.0.0_neutral_~_abcdefghijklm\",\"Family\":\"Qidi.QIDIPrint_abcdefghijklm\",\"Name\":\"QIDI Print\",\"Publisher\":\"QIDI\",\"Version\":\"4.2.0.0\",\"Location\":\"C:\\\\Packages\\\\Bundle\",\"Bundle\":true},{\"FullName\":\"Qidi.QIDIPrint_4.2.0.0_x64__abcdefghijklm\",\"Family\":\"Qidi.QIDIPrint_abcdefghijklm\",\"Name\":\"QIDI Print\",\"Publisher\":\"QIDI\",\"Version\":\"4.2.0.0\",\"Location\":\"C:\\\\Packages\\\\Main\"}]";
            ManagedPackage[] parsed=WindowsPackageRuntime.ParseMsix(json,s.Scope.Packages.CurrentUser,s.Scope.LocalData);assert(parsed.Length==1&&parsed[0].Bundle&&parsed[0].PayloadPaths.Length==2,"bundle grouping without arbitrary dependency removal");
        });
        test("Native installer, package discovery and preservation adapters are unavailable in tests",delegate{throws(()=>new WindowsPackageRuntime(),"native MSI/MSIX unavailable");throws(()=>NativeProtection.Copy(@"C:\NeverRead.3mf",@"C:\NeverWrite.3mf",null,CancellationToken.None),"copy guard before disk IO");});
        test("Package binding is stable across clone, set order and metadata reflection caching",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msix,"up-studio");ManagedPackage p=i.Package;p.ExecutableNames=new[]{"z.exe","a.exe"};string expected=p.Binding();
            for(int n=0;n<100;n++){var clone=s.Scope.PackageBackend.Lookup(p,CancellationToken.None);assert(clone.Binding()==expected,"clone semantic identity "+n);clone.ExecutableNames=clone.ExecutableNames.Reverse().ToArray();assert(clone.Binding()==expected,"set order does not change authorization "+n);clone.Context++;assert(clone.Binding()!=expected,"context remains bound "+n);}
        });
        test("Data-only cleanup cannot delete a registered MSI payload through Program Files probes",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msi);string root=Path.Combine(s.Inventory.Bases["Programs64"],i.Product.Name);s.Storage.AddFile(root+@"\app.exe","MZ protected installer payload");s.Storage.SetExecutableIdentity(root+@"\app.exe",new ExecutableIdentity{ProductName=i.Product.Name,CompanyName=i.Product.Publishers[0],PortableExecutable=true});i.InstallPath=root;i.Package.PayloadPaths=new[]{root};CleanupPlan plan=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,false);Run(s,plan);assert(s.Storage.Contains(root+@"\app.exe"),"registered MSI application payload survives data-only cleanup");assert(s.Scope.PackageBackend.Calls==0,"no uninstall requested");
        });
        test("Windows can remove disposable hard-linked payload aliases while models remain protected",delegate{
            Simulation s=Empty();Installation i=Add(s,PackageKind.Msix);s.Storage.SetLinks(i.InstallPath+@"\library.dll",2);CleanupPlan plan=Plan(s,i);assert(plan.Items.Single(x=>x.Path.EndsWith("library.dll")).Eligible,"preview truthfully shows the alias removed by Windows");CleanupResult result=Run(s,plan);assert(result.RemovedPackages==1&&result.Failures==0,"Windows handles its own linked binary; not misclassified as user Keep");assert(s.Storage.ReadText(Data(s,i)+@"\LocalCache\Roaming\part.3mf")=="original user 3MF bytes","model still restored");
        });
        foreach(Product value in Catalog.All.Where(p=>p.CanClean)){Product product=value;
            test("MSI catalog workflow/model recovery: "+product.Id,delegate{Simulation s=Empty();Installation i=Add(s,PackageKind.Msi,product.Id);CleanupResult result=Run(s,Plan(s,i));assert(result.RemovedPackages==1&&result.Failures==0,"MSI workflow "+product.Id);assert(s.Storage.ReadText(i.InstallPath+@"\samples\part.STL")=="original STL bytes","catalog model bytes retained");});
            test("MSIX catalog workflow/VFS model recovery: "+product.Id,delegate{Simulation s=Empty();Installation i=Add(s,PackageKind.Msix,product.Id);CleanupResult result=Run(s,Plan(s,i));assert(result.RemovedPackages==1&&result.Failures==0,"MSIX workflow "+product.Id);assert(s.Storage.ReadText(Data(s,i)+@"\LocalCache\Roaming\part.3mf")=="original user 3MF bytes","catalog 3MF data bytes restored");});
        }
    }
}
