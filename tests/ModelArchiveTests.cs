using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SlicerCleaner;
internal static class ModelArchiveTests
{
    private static readonly string Safe=VirtualStorage.Boundary+@"\UserSelectedModels";
    private static CleanupPlan Plan(Simulation s){return PlanBuilder.Build(s.Inventory,new[]{s.Inventory.Installations.First(i=>i.Product.Id=="orca")},true,s.Scope,CancellationToken.None,null);}
    private static CleanupResult Run(Simulation s,CleanupPlan p,bool enabled=true,string destination=null){return ModelArchive.Execute(p,VirtualStorage.Boundary+@"\Reports\"+Guid.NewGuid().ToString("N")+".log",enabled,destination??Safe,true,null,CancellationToken.None);}
    private static string Model(Simulation s){return s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\projects\part.3mf";}
    private sealed class Dialogs:ICleanupDialogs {public string Path=Safe;public string PresetPath=Safe;public bool Approve=true;public bool ApproveRestart=true;public int Folders,PresetFolders,Confirmations;public string Order="";public string ChooseModelFolder(IWin32Window owner,bool simulation){Folders++;Order+="folder;";if(!simulation)throw new Exception("Only virtual UI tests");return Path;}public string ChoosePresetFolder(IWin32Window owner,bool simulation,string error){if(!simulation)throw new Exception("Only virtual UI tests");PresetFolders++;return PresetPath;}public bool Confirm(IWin32Window owner,string message,string title){Confirmations++;Order+="confirm;";return title=="Approve restart and automatic continuation"?ApproveRestart:Approve;}}
    private sealed class Context:SynchronizationContext {private readonly Control Anchor;public Context(Control c){Anchor=c;}public override SynchronizationContext CreateCopy(){return this;}public override void Post(SendOrPostCallback callback,object state){Anchor.BeginInvoke(new Action(delegate{SynchronizationContext.SetSynchronizationContext(this);callback(state);}));}}
    private static T Field<T>(MainForm f,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    private static void Handles(Control c){try{GC.KeepAlive(c.Handle);}catch(System.ComponentModel.Win32Exception ex){throw new Exception("Window handle diagnostic: "+c.GetType().Name+" size="+c.Size+" textLength="+c.Text.Length+" native="+ex.NativeErrorCode,ex);}foreach(Control child in c.Controls)Handles(child);}
    private static void Invoke(MainForm f,string method){if(method=="Clean"&&Field<PageDeck>(f,"Tabs").SelectedIndex==2){Invoke(f,"Next");Pump(f);if(Field<PageDeck>(f,"Tabs").SelectedIndex==3)Field<CheckBox>(f,"Consent").Checked=true;}SynchronizationContext.SetSynchronizationContext(new Context(f));typeof(MainForm).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,new object[0]);}
    private static void Pump(MainForm f){var watch=System.Diagnostics.Stopwatch.StartNew();while(Field<bool>(f,"Busy")&&watch.ElapsedMilliseconds<15000){Application.DoEvents();Thread.Sleep(2);}Application.DoEvents();if(Field<bool>(f,"Busy"))throw new Exception("Virtual UI did not finish");}
    private static void Review(MainForm f){Handles(f);foreach(ListViewItem row in Field<ListView>(f,"Found").Items)if(((Installation)row.Tag).Product.Id=="orca")row.Selected=true;Invoke(f,"Review");Pump(f);Invoke(f,"Next");Pump(f);Field<CheckBox>(f,"Consent").Checked=true;}
    public static void Run(Action<string,Action> test,Action<bool,string> assert,Action<Action,string> throws){
        test("Profile backup retries once outside Desktop and stops if the retry fails",delegate{
            foreach(bool failAgain in new[]{false,true}){
                var s=new Simulation();string profile=PresetArchiveTests.AddProfile(s,"orca");
                s.Storage.BeforeDirectoryCreate=path=>{
                    if(PathRules.Within(path,s.Scope.Desktop)||failAgain&&PathRules.Within(path,Safe))throw new IOException("Simulated destination denied");
                };
                var dialogs=new Dialogs();
                using(MainForm f=new MainForm(s,dialogs)){
                    Review(f);Field<CheckBox>(f,"SecureModels").Checked=false;Field<CheckBox>(f,"Consent").Checked=true;
                    Invoke(f,"Clean");Pump(f);CleanupPlan plan=Field<CleanupPlan>(f,"Plan");
                    assert(dialogs.PresetFolders==1&&dialogs.Confirmations==1,"one retry with no automatic restart");
                    if(failAgain)assert(plan.SavedPresets==null&&s.Storage.RemovedFiles==0&&s.Storage.Contains(profile),"both failures leave original files intact");
                    else assert(plan.SavedPresets!=null&&PathRules.Within(plan.SavedPresets.Folder,Safe)&&s.Storage.RemovedFiles>0,"verified alternate destination permits cleanup");
                    assert(s.Storage.Contains(Model(s)),"model protection remains independent");
                }
            }
        });
        test("Official resource classification requires product, installation path, length and exact bytes",delegate{
            Product product=Catalog.Get("snapmaker-orca");
            string rootPath=VirtualStorage.Boundary+@"\Programs\Snapmaker_Orca";
            var root=new RootTarget{Product=product,Path=rootPath,Kind=RootKind.Installation};
            var item=new PlanItem{Root=root,Path=rootPath+@"\resources\calib\filament_flow\flowrate-test-pass1.3mf"};
            var fingerprint=new FileStamp{Length=151525,Links=1,Hash="boYoDvbdkS3Ev4xesA0LIdIY90d0YC6xDHPDblzCql8="};
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.BundledResource,"exact reference from official Snapmaker Orca Windows v2.4.1");
            fingerprint.Length--;
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.ProjectOrBackup,"wrong length preserved as a project candidate");
            fingerprint.Length++;
            root.Kind=RootKind.Data;
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.ProjectOrBackup,"identical file in a data folder stays with projects");
            root.Kind=RootKind.Installation;root.Product=Catalog.Get("cura");
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.ProjectOrBackup,"another product cannot borrow the reference");
            root.Product=product;fingerprint.Links=2;
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.ProjectOrBackup,"shared hard link stays with projects");
            fingerprint.Links=1;
            item.Path=rootPath+@"\projects\flowrate-test-pass1.3mf";
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.ProjectOrBackup,"same name and bytes elsewhere stay with projects");
        });
        test("Exact factory resources can live outside the resources folder",delegate{
            string rootPath=VirtualStorage.Boundary+@"\Programs\ideaMaker";
            var root=new RootTarget{Product=Catalog.Get("ideamaker"),Path=rootPath,Kind=RootKind.Installation};
            var item=new PlanItem{Root=root,Path=rootPath+@"\test_models\20mm_Calibration_Box.stl"};
            var fingerprint=new FileStamp{Length=684,Links=1,Hash="Ppkxd1PjUGC1gmFqQ5xJEsoUNaNrJPBgL/sFD2s/hag="};
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.BundledResource,"exact official ideaMaker sample");
            item.Path=rootPath+@"\test_models\20mm_Calibration_Box.stl.bak";
            assert(ModelSorting.ForArchive(item,fingerprint)==ModelGroup.PossibleRecovery,"a compound backup name cannot inherit the reference");
        });
        test("Modified factory-path models and autosaves stay protected in their archive groups",delegate{
            var s=new Simulation();
            Registration registration=s.Add("snapmaker-orca","Snapmaker Orca 2.4.1","Snapmaker_Orca");
            s.Inventory.Installations.Clear();Discovery.MatchRegistrations(s.Inventory);
            string model=registration.InstallPath+@"\resources\calib\filament_flow\flowrate-test-pass1.3mf";
            string backup=s.Inventory.Bases["Roaming"]+@"\Snapmaker_Orca\autosave\unfinished.3mf.tmp";
            s.Storage.AddBytes(model,new byte[151525]);
            s.Storage.AddFile(backup,"unfinished project bytes");
            CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{s.Inventory.Installations.Single(i=>i.Registration==registration)},true,s.Scope,CancellationToken.None,null);
            ModelSorting.ClassifyReview(plan,CancellationToken.None);
            PlanItem edited=plan.Items.Single(i=>i.Path==model), autosave=plan.Items.Single(i=>i.Path==backup);
            assert(edited.ModelGroup==ModelGroup.ProjectOrBackup&&!edited.Remove,"same path and size with different bytes stays protected");
            assert(autosave.ModelGroup==ModelGroup.PossibleRecovery&&!autosave.Remove,"possible autosave identified and protected");
            assert(ModelSorting.ReviewOrder(autosave)<ModelSorting.ReviewOrder(edited),"possible recovery is shown before other projects");
            CleanupResult result=Run(s,plan);
            ModelArchiveEntry saved=plan.SavedModels.Files.Single(e=>e.Original==backup);
            assert(result.Failures==0&&result.SavedRecoveryFiles>=1&&result.SavedBundledFiles==0,"separate counts in the result");
            assert(saved.Saved.Contains(@"\Possible recovery\")&&s.Storage.ReadText(saved.Saved)=="unfinished project bytes","autosave copied to the recovery group");
            ModelArchiveEntry modified=plan.SavedModels.Files.Single(e=>e.Original==model);
            assert(modified.Saved.Contains(@"\Projects and backups\")&&s.Storage.FingerprintForCopy(modified.Saved,CancellationToken.None).Hash==modified.Hash,"modified model copied and verified");
            assert(s.Storage.ReadText(result.ModelFolder+@"\completed.json").Contains("Possible recovery"),"archive manifest records file categories");
        });
        foreach(string extension in new[]{"rvwj","fcode","nxs","3dprint","ctl","zpr","zbd","mjpddd","sladdd","bpz","bpf","ctm","xmlddd","model","catpart","catproduct","f4x","rpproj","3cp","vxd","vxp","ast","asat","asab","cgr","catdrawing","ipt","iam","jt","psm","xcgm","exp","session","sbf"})foreach(bool safeguard in new[]{false,true}){string ext=extension;bool enabled=safeguard;test((ext=="sbf"?"Ackuretta SOL print job":new[]{"vxd","vxp","ast","asat","asab","cgr","catdrawing","ipt","iam","jt","psm","xcgm","exp","session"}.Contains(ext)?"VoxelDance documented native model/project":ext=="3cp"?"XYZprint native model/project":ext=="rpproj"?"Envision One RP native project":ext=="nxs"?"NexaX scene":ext=="rvwj"||ext=="fcode"?"REALvision native workspace/print output":"3D Sprint model/project/build")+" survives cleanup and compound backup / "+ext+" / archive="+enabled,delegate{
            Simulation s=new Simulation();string root=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";
            var models=new System.Collections.Generic.Dictionary<string,string>{{root+@"\cache\project."+ext,"SYNTHETIC NATIVE "+ext+" MODEL DATA"},{root+@"\cache\project."+ext.ToUpperInvariant()+".tmp","SYNTHETIC NATIVE BACKUP "+ext}};
            foreach(var model in models)s.Storage.AddFile(model.Key,model.Value);
            string cache=root+@"\cache\discard.json";s.Storage.AddFile(cache,"OPAQUE DISPOSABLE CACHE");
            CleanupPlan plan=Plan(s);CleanupResult result=Run(s,plan,enabled);
            assert(result.Failures==0&&!s.Storage.Contains(cache),"ordinary cache still deleted");
            foreach(var model in models){
                if(enabled){ModelArchiveEntry saved=plan.SavedModels.Files.SingleOrDefault(e=>e.Original==model.Key);assert(saved!=null,"native "+ext+" model was secured before cleanup");assert(s.Storage.ReadText(saved.Saved)==model.Value&&!s.Storage.Contains(model.Key),"verified copy before relocation");}
                else assert(s.Storage.ReadText(model.Key)==model.Value,"native model preserved with relocation disabled");
            }
            assert(s.Storage.ReadText(VirtualStorage.Boundary+@"\Personal\Do not touch.3mf")=="personal model","outside 3MF unchanged");
        });}

        test("Native model extensions do not preserve opaque session caches or model-named cache folders",delegate{
            Simulation s=new Simulation();string root=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";
            string[] disposable={root+@"\cache\session.json",root+@"\cache\session.cache",root+@"\cache\project.vxd\session.db",root+@"\cache\project.vxp\state.tmp"};
            foreach(string file in disposable)s.Storage.AddFile(file,"DISPOSABLE OPAQUE CACHE");
            string model=root+@"\cache\model.vxp";s.Storage.AddFile(model,"NATIVE MODEL CONTENT");
            CleanupPlan plan=Plan(s);CleanupResult result=Run(s,plan,false);
            assert(result.Failures==0,"reviewed cache cleanup succeeds");
            foreach(string file in disposable)assert(!s.Storage.Contains(file),"ordinary cache still removed: "+file);
            assert(s.Storage.ReadText(model)=="NATIVE MODEL CONTENT","recognized VXP model retained without relocation");
        });
        foreach(bool safeguard in new[]{false,true}){bool enabled=safeguard;test("Kiri workspace and IceSL geometry scripts remain safe through complete cache cleanup / archive="+enabled,delegate{
            Simulation s=new Simulation();string root=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";
            var models=new System.Collections.Generic.Dictionary<string,string>{{root+@"\cache\workspace.kmz","SYNTHETIC KIRI WORKSPACE FIXTURE"},{root+@"\cache\workspace.KMZ.tmp","KIRI WORKSPACE BACKUP"},{root+@"\cache\geometry.lua","emit(cube(10))"},{root+@"\cache\geometry.LUA.bak","ICESL GEOMETRY BACKUP"}};
            foreach(var model in models)s.Storage.AddFile(model.Key,model.Value);
            string ordinary=root+@"\cache\discard.zip";s.Storage.AddFile(ordinary,"DISPOSABLE ORDINARY CACHE");
            CleanupPlan plan=Plan(s);CleanupResult result=Run(s,plan,enabled);
            assert(result.Failures==0&&!s.Storage.Contains(ordinary),"ordinary cache removed");
            foreach(var model in models){
                if(enabled){ModelArchiveEntry entry=plan.SavedModels.Files.SingleOrDefault(e=>e.Original==model.Key);assert(entry!=null,"native model/project was recognised before cleanup: "+model.Key);assert(s.Storage.ReadText(entry.Saved)==model.Value&&!s.Storage.Contains(model.Key),"byte-identical safe copy precedes source removal");}
                else assert(s.Storage.ReadText(model.Key)==model.Value,"model remains byte-identical without relocation");
            }
            assert(s.Storage.ReadText(VirtualStorage.Boundary+@"\Personal\Do not touch.3mf")=="personal model","outside 3MF unchanged");
        });}
        foreach(string restored in new[]{"sindoh","xyzprint","xyzware"})foreach(bool safeguard in new[]{false,true}){string id=restored;bool enabled=safeguard;test("Reinstated automatic orphan cleanup secures models / "+id+" / archive="+enabled,delegate{
            Simulation s=new Simulation();s.Inventory.Raw.Clear();s.Inventory.Installations.Clear();Product product=Catalog.Get(id);string root=Path.Combine(s.Inventory.Bases["Local"],product.Automatic.Namespaces[0]);
            var models=new System.Collections.Generic.Dictionary<string,string>();var hashes=new System.Collections.Generic.Dictionary<string,string>();
            foreach(string extension in new[]{"3mf","STL","STEP","stp","stop","bak","3dox","3cp","3mf.tmp","3cp.bak"}){string path=root+@"\Cache\found."+extension;string value="SYNTHETIC RESTORED PRODUCT MODEL "+id+" "+extension;s.Storage.AddFile(path,value);models.Add(path,value);string reason;hashes.Add(path,s.Storage.SnapshotContent(path,CancellationToken.None,out reason,false,true).Hash);}
            foreach(string name in new[]{"old.tmp","workspace.ldb","session.db","settings.json"})s.Storage.AddFile(root+@"\Cache\"+name,"DISPOSABLE OWNED CACHE");
            ResidueDiscoveryResult found=ResidueDiscovery.Locate(s.Inventory,product,s.Scope,CancellationToken.None);assert(found.Matches.Any(m=>PathRules.Same(m.Path,root)),"orphan automatically detected without folder selection");
            Installation installation=new Installation{Product=product,DataOnly=true};s.Inventory.Installations.Add(installation);CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{installation},true,s.Scope,CancellationToken.None,null,false);
            CleanupResult result=Run(s,plan,enabled);assert(result.Failures==0,"restored orphan cleanup completed");
            foreach(string name in new[]{"old.tmp","workspace.ldb","session.db","settings.json"})assert(!s.Storage.Contains(root+@"\Cache\"+name),"owned cache removed "+name);
            foreach(var model in models){string target=model.Key;if(enabled){ModelArchiveEntry saved=plan.SavedModels.Files.Single(e=>PathRules.Same(e.Original,model.Key));assert(saved.Hash==hashes[model.Key],"archive manifest keeps original SHA256");target=saved.Saved;assert(!s.Storage.Contains(model.Key),"verified model relocated to safe archive");}assert(s.Storage.ReadText(target)==model.Value,"model bytes retained");string reason;assert(s.Storage.SnapshotContent(target,CancellationToken.None,out reason,false,true).Hash==hashes[model.Key],"complete saved/retained model SHA256 unchanged");}
            assert(s.Scope.PackageBackend.Calls==0,"orphan cleanup does not run package uninstall");assert(s.Storage.ReadText(VirtualStorage.Boundary+@"\Personal\Do not touch.3mf")=="personal model","outside 3MF unchanged");
        });}
        test("Shared hard-linked models get independent safe copies while originals stay",delegate{
            Simulation s=new Simulation();string model=Model(s),cache=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\cache\old.tmp";s.Storage.SetLinks(model,2);s.Storage.AddHardLink(cache,VirtualStorage.Boundary+@"\Personal\outside-cache.dat");CleanupPlan plan=Plan(s);
            CleanupResult result=Run(s,plan);ModelArchiveEntry saved=plan.SavedModels.Files.Single(e=>PathRules.Same(e.Original,model));
            assert(result.Failures==0&&saved.KeepOriginal&&saved.Status.Contains("hard-linked"),"shared model stays while ordinary cleanup continues");
            assert(s.Storage.ReadText(model)=="project bytes"&&s.Storage.ReadText(saved.Saved)=="project bytes","original and independent saved bytes match");
            assert(s.Storage.Snapshot(model,false).Links==2&&s.Storage.Snapshot(saved.Saved,false).Links==1,"source aliases unchanged and backup independent");
            assert(!s.Storage.Contains(cache)&&s.Storage.ReadText(VirtualStorage.Boundary+@"\Personal\outside-cache.dat")=="temporary synthetic cache","only owned cache alias is unlinked; outside bytes unchanged");
        });
        test("Hard-link count changes while copying abort before any source deletion",delegate{
            Simulation s=new Simulation();string model=Model(s);s.Storage.SetLinks(model,2);CleanupPlan plan=Plan(s);s.Storage.BeforeCopy=delegate(string source,string target){if(source==model)s.Storage.SetLinks(source,3);};
            throws(()=>Run(s,plan),"changed alias set refused");assert(s.Storage.ReadText(model)=="project bytes"&&s.Storage.RemovedFiles==0,"source intact and cache untouched");
        });
        test("Chosen-folder safeguard moves byte-identical models before ordinary/orphan cleanup",delegate{
            Simulation s=new Simulation();string source=Model(s);s.Storage.AddFile(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\loose.BAK","backup bytes");s.Storage.AddFile(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\part.stop","STOP bytes");CleanupPlan p=Plan(s);CleanupResult result=Run(s,p);
            assert(result.SavedModelFiles>=5&&result.MovedModelFiles==result.SavedModelFiles,"all writable model/backup files relocated");assert(!s.Storage.Contains(source),"model removed from old location only after verification");assert(p.SavedModels.Files.Single(x=>PathRules.Same(x.Original,source)).Hash!=null,"model hash recorded");assert(s.Storage.ReadText(p.SavedModels.Files.Single(x=>PathRules.Same(x.Original,source)).Saved)=="project bytes","3MF bytes unchanged");assert(s.Storage.ReadText(result.ModelFolder+@"\completed.json").Contains("loose.BAK"),"standalone BAK in durable manifest");assert(!s.Storage.Contains(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\cache\old.tmp"),"garbage removed after archive");assert(result.Failures==0,"cleanup and movement successful");
        });
        test("Option off leaves protected files in place and creates no model archive",delegate{Simulation s=new Simulation();string source=Model(s);CleanupResult result=Run(s,Plan(s),false);assert(s.Storage.ReadText(source)=="project bytes","original remains");assert(result.ModelFolder==null&&result.SavedModelFiles==0,"no chosen-folder archive");});
        test("Model safeguard preserves verified shortcut proof during its complete rescan",delegate{
            Simulation s=new Simulation();CleanupPlan p=Plan(s);string shortcut=VirtualStorage.Boundary+@"\Shortcuts\OrcaSlicer.lnk";s.Storage.AddFile(shortcut,"synthetic shortcut bytes");string reason;FileStamp stamp=s.Storage.SnapshotContent(shortcut,CancellationToken.None,out reason,false,true);
            RootTarget root=new RootTarget{Product=p.Product,Path=shortcut,Kind=RootKind.Shortcut,SingleFile=true,ShortcutProofHash=stamp.Hash,Evidence="Verified product shortcut fixture"};p.Roots.Add(root);Scanner.Scan(root,p);p.Seal();assert(root.Complete,"initial shortcut scan complete");
            CleanupResult result=Run(s,p);assert(result.Failures==0&&result.SavedModelFiles>0,"safeguard and cleanup succeed with shortcut");assert(!s.Storage.Contains(shortcut),"verified shortcut removed after model safeguard");assert(p.SavedModels.Files.Any(x=>PathRules.Same(x.Original,Model(s))),"user 3mf securely archived");
        });
        test("All copies must succeed before any original model is removed",delegate{
            Simulation s=new Simulation();CleanupPlan p=Plan(s);string[] models=p.Items.Where(ModelArchive.IsModel).Select(i=>i.Path).ToArray();int copies=0;s.Storage.BeforeCopy=delegate(string a,string b){if(++copies==2)throw new IOException("simulated full destination");};throws(()=>Run(s,p),"copy failure blocks cleanup");foreach(string file in models)assert(s.Storage.Contains(file),"original preserved "+file);assert(s.Storage.RemovedFiles==0&&s.Scope.PackageBackend.Calls==0,"no ordinary/native cleanup");
        });
        test("Destination inside an included or excluded slicer root is refused",delegate{
            Simulation s=new Simulation();CleanupPlan p=Plan(s);string data=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";throws(()=>Run(s,p,true,data+@"\SavedModels"),"inside root refused");assert(s.Storage.ReadText(Model(s))=="project bytes","nothing moved");
            p=Plan(s);p.Roots.First(r=>r.Path==data).Enabled=false;CleanupPlan excluded=p;throws(()=>Run(s,excluded,true,data+@"\SavedModels"),"excluded root is still not safe storage");
        });
        test("Same-name models from multiple roots retain paths and never overwrite destination files",delegate{
            Simulation s=new Simulation();string app=s.Inventory.Installations.First(i=>i.Product.Id=="orca").InstallPath;s.Storage.AddFile(app+@"\projects\part.3mf","different app model");s.Storage.AddFile(Safe+@"\part.3mf","pre-existing destination file");CleanupPlan p=Plan(s);CleanupResult result=Run(s,p);ModelArchiveEntry[] same=p.SavedModels.Files.Where(e=>Path.GetFileName(e.Original)=="part.3mf").ToArray();assert(same.Length==2&&same[0].Saved!=same[1].Saved,"separate source mappings");assert(s.Storage.ReadText(Safe+@"\part.3mf")=="pre-existing destination file","existing destination untouched");assert(result.ModelFolder.StartsWith(Safe+"\\",StringComparison.OrdinalIgnoreCase),"unique run subfolder");
        });
        test("Excluded roots and unrelated personal models never move",delegate{Simulation s=new Simulation();CleanupPlan p=Plan(s);string data=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";p.Roots.First(r=>PathRules.Same(r.Path,data)).Enabled=false;Run(s,p);assert(s.Storage.ReadText(Model(s))=="project bytes","excluded source stays");assert(s.Storage.ReadText(VirtualStorage.Boundary+@"\Personal\Do not touch.3mf")=="personal model","outside source stays");});
        test("Keep selected model makes a safe copy while retaining the original",delegate{Simulation s=new Simulation();CleanupPlan p=Plan(s);p.Items.Single(i=>i.Path==Model(s)).Reason="Kept by user";CleanupResult result=Run(s,p);assert(s.Storage.ReadText(Model(s))=="project bytes","Keep original honored");ModelArchiveEntry entry=p.SavedModels.Files.Single(e=>e.Original==Model(s));assert(entry.KeepOriginal&&s.Storage.ReadText(entry.Saved)=="project bytes","copy still secured");assert(result.MovedModelFiles<result.SavedModelFiles,"copy-only counted separately");});
        test("Saving models works even when only protected files remain",delegate{Simulation s=new Simulation();Product product=Catalog.Get("ideamaker");string root=VirtualStorage.Boundary+@"\Confirmed\ideaMaker";s.Storage.AddFile(root+@"\only.3mf","only model bytes");Discovery.AddConfirmedData(s.Inventory,product,root,s.Scope,true);Installation i=s.Inventory.Installations.Last();CleanupPlan p=PlanBuilder.Build(s.Inventory,new[]{i},false,s.Scope,CancellationToken.None,null,false);CleanupResult result=Run(s,p);assert(result.SavedModelFiles==1&&result.MovedModelFiles==1,"model-only relocation allowed");assert(!s.Storage.Contains(root+@"\only.3mf"),"original relocated");});
        test("Models added while copying stop relocation and cleanup",delegate{Simulation s=new Simulation();CleanupPlan p=Plan(s);bool added=false;s.Storage.BeforeCopy=delegate(string a,string b){if(!added){added=true;s.Storage.AddFile(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\new.3mf","late model");}};throws(()=>Run(s,p),"changed model set rejected");assert(s.Storage.Contains(Model(s))&&s.Storage.RemovedFiles==0,"no source removal before stable model set");});
        test("Changed original or changed safe copy prevents source relocation",delegate{
            Simulation s=new Simulation();CleanupPlan p=Plan(s);s.Storage.BeforeModelMove=path=>s.Storage.ChangeBytesKeepingMetadata(path,new byte[]{1,2,3});throws(()=>Run(s,p),"changed original rejected");assert(s.Storage.RemovedFiles==0,"garbage not cleaned");
            s=new Simulation();p=Plan(s);s.Storage.BeforeModelMove=delegate(string path){ModelArchiveEntry entry=p.SavedModels.Files.Single(x=>PathRules.Same(x.Original,path));s.Storage.ChangeBytesKeepingMetadata(entry.Saved,new byte[]{9,8,7});};Simulation changed=s;CleanupPlan bad=p;throws(()=>Run(changed,bad),"changed archive rejected");assert(s.Storage.Contains(Model(s)),"source still present");
        });
        test("Standalone BAK, STOP and all model filename tokens are safeguard candidates",delegate{
            Simulation s=new Simulation();string root=s.Inventory.Bases["Roaming"]+@"\OrcaSlicer";foreach(string ext in Preservation.ModelExtensions.Split(' '))s.Storage.AddFile(root+@"\archive-test\part."+ext,"bytes "+ext);CleanupPlan p=Plan(s);ModelArchiveReceipt receipt=ModelArchive.Prepare(p,Safe,null,CancellationToken.None);foreach(string ext in Preservation.ModelExtensions.Split(' ')){ModelArchiveEntry entry=receipt.Files.Single(x=>x.Original.EndsWith(@"\archive-test\part."+ext));assert(s.Storage.ReadText(entry.Saved)=="bytes "+ext,"format bytes "+ext);}assert(receipt.Files.Any(e=>e.Original.EndsWith(".bak"))&&receipt.Files.Any(e=>e.Original.EndsWith(".stop")),"requested extensions included");
        });
        foreach(PackageKind value in new[]{PackageKind.Msi,PackageKind.Msix}){PackageKind kind=value;test("Chosen model folder survives "+kind+" removal without restoring exported models to the old app",delegate{
            Simulation s=new Simulation(true);Installation i=s.Inventory.Installations.First(x=>x.Package!=null&&x.Package.Kind==kind);CleanupPlan p=CleanupWorkflow.Build(s.Inventory,new[]{i},true,s.Scope,CancellationToken.None,null,true);CleanupResult result=Run(s,p);assert(result.RemovedPackages==1&&result.SavedModelFiles>0&&result.Failures==0,"package + model archive works");foreach(ModelArchiveEntry entry in p.SavedModels.Files){assert(s.Storage.Contains(entry.Saved),"archive remains");assert(!s.Storage.Contains(entry.Original),"Windows/original relocation does not recreate exported models");}assert(s.Storage.ReadText(result.ModelFolder+@"\completed.json").Contains("installerOwned"),"installer deferred originals recorded");
        });}
        test("Relocation cancellation retains originals until verified copies are complete",delegate{Simulation s=new Simulation();CleanupPlan p=Plan(s);CancellationTokenSource cancel=new CancellationTokenSource();s.Storage.BeforeCopy=delegate{cancel.Cancel();};throws(()=>ModelArchive.Execute(p,VirtualStorage.Boundary+@"\Reports\cancel.log",true,Safe,true,null,cancel.Token),"cancel during copying");assert(s.Storage.Contains(Model(s))&&s.Storage.RemovedFiles==0,"original remains, no cleanup");});
        test("Missing destination, running slicer and stale review never move files",delegate{Simulation s=new Simulation();CleanupPlan p=Plan(s);throws(()=>ModelArchive.Prepare(p,null,null,CancellationToken.None),"destination required");s.Scope.SimulateRunning=true;throws(()=>Run(s,p),"running slicer");s.Scope.SimulateRunning=false;p.CreatedUtc=DateTime.UtcNow.AddHours(-1);throws(()=>Run(s,p),"expired review");assert(s.Storage.Contains(Model(s))&&s.Storage.RemovedFiles==0,"no mutation");});
        test("UI safeguard defaults on; cancelling folder selection performs no action",delegate{
            Simulation s=new Simulation();Dialogs dialogs=new Dialogs{Path=null};using(MainForm f=new MainForm(s,dialogs)){Review(f);assert(Field<CheckBox>(f,"SecureModels").Checked,"on by default");Invoke(f,"Clean");Pump(f);assert(dialogs.Folders==1&&dialogs.Confirmations==0,"folder prompt first, cancellation stops");assert(!Field<CleanupPlan>(f,"Plan").Consumed&&s.Storage.RemovedFiles==0,"review remains usable, no cleanup");assert(s.Storage.Contains(Model(s)),"model intact");}
        });
        test("UI confirms chosen folder before virtual relocation and cleanup",delegate{
            Simulation s=new Simulation();Dialogs dialogs=new Dialogs();using(MainForm f=new MainForm(s,dialogs)){Review(f);Invoke(f,"Clean");Pump(f);assert(dialogs.Order=="folder;confirm;","folder selection precedes final consent");assert(!s.Storage.Contains(Model(s)),"model moved after confirmation");assert(Field<CleanupPlan>(f,"Plan").SavedModels!=null,"archive receipt retained");assert(!f.Visible,"no real window shown");}
        });
        test("UI declining final confirmation or disabling safeguard respects choice",delegate{
            Simulation s=new Simulation();Dialogs dialogs=new Dialogs{Approve=false};using(MainForm f=new MainForm(s,dialogs)){Review(f);Invoke(f,"Clean");Pump(f);assert(s.Storage.Contains(Model(s))&&s.Storage.RemovedFiles==0,"final No makes no changes");}
            s=new Simulation();dialogs=new Dialogs();using(MainForm f=new MainForm(s,dialogs)){Review(f);Field<CheckBox>(f,"SecureModels").Checked=false;assert(!Field<CheckBox>(f,"Consent").Checked,"option change clears consent");Field<CheckBox>(f,"Consent").Checked=true;Invoke(f,"Clean");Pump(f);assert(dialogs.Folders==0&&dialogs.Confirmations==1,"no picker when disabled");assert(s.Storage.Contains(Model(s)),"filename protection remains");}
        });
        test("UI busy root stays selectable; explicit restart consent stages only a RAM job",delegate{
            foreach(bool approve in new[]{false,true}){
                Simulation s=new Simulation();s.Storage.SetLocked(s.Inventory.Bases["Roaming"]+@"\OrcaSlicer\cache\old.tmp",true);Dialogs dialogs=new Dialogs{ApproveRestart=approve};MemoryDeferredRuntime runtime=new MemoryDeferredRuntime{Sid=s.Scope.Packages.CurrentUser};
                using(MainForm f=new MainForm(s,dialogs,runtime)){
                    Review(f);CleanupPlan p=Field<CleanupPlan>(f,"Plan");RootTarget data=p.Roots.Single(root=>PathRules.Same(root.Path,s.Inventory.Bases["Roaming"]+@"\OrcaSlicer"));assert(!data.Complete&&data.Enabled,"busy root retains selected intent");Invoke(f,"Clean");Pump(f);
                    assert(dialogs.Confirmations==2,"separate final and restart consent");assert(runtime.Stages==(approve?1:0)&&runtime.Restarts==(approve?1:0),"restart follows explicit consent");assert(s.Storage.RemovedFiles==0&&s.Storage.Contains(Model(s)),"locked-root safeguard stops immediate cleanup");
                    if(approve){assert(Field<Button>(f,"CancelRestartButton").Enabled,"cancel available after queue");Invoke(f,"CancelQueuedRestart");assert(runtime.Cancels==1&&!Field<Button>(f,"CancelRestartButton").Enabled,"cancel consumes queue without reboot");}
                    assert(!f.Visible,"no desktop window shown");
                }
            }
        });
        test("Native relocation adapter is blocked before any owner IO",delegate{throws(()=>NativeFiles.RemoveRelocatedModel(null,null,null,CancellationToken.None),"native relocation guard");});
    }
}
