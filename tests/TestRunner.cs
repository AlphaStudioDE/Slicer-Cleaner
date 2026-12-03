using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using SlicerCleaner;
internal static class TestRunner
{
    private static int Assertions, Scenarios, Failures;
    private static void Assert(bool value, string message) { Assertions++; if (!value) throw new Exception(message); }
    private static void Throws(Action action, string message) { bool caught = false; try { action(); } catch { caught = true; } Assert(caught, message); }
    private static void Case(string name, Action run) { Scenarios++; try { run(); Console.WriteLine("PASS " + name); } catch (Exception ex) { Failures++; Console.WriteLine("FAIL " + name + " | " + ex); } }
    private static Installation Find(Simulation s, string id) { return s.Inventory.Installations.First(i => i.Product.Id == id); }
    private static CleanupPlan Plan(Simulation s, string id, bool shared) { return PlanBuilder.Build(s.Inventory, new[] { Find(s,id) }, shared, s.Scope, CancellationToken.None, null); }
    private static CleanupResult Execute(Simulation s, CleanupPlan p) { return Executor.Execute(p, VirtualStorage.Boundary + @"\Reports\" + Guid.NewGuid().ToString("N") + ".log", true, null); }
    private static string Data(Simulation s, string id) { Product p = Catalog.Get(id); return Path.Combine(s.Inventory.Bases[p.Data[0].Base], p.Data[0].Relative); }
    private sealed class FailingWriter : StringWriter { public override void WriteLine(string text) { throw new IOException("Injected audit failure"); } }
    [STAThread]
    private static int Main()
    {
        Case("Native discovery and mutation entry points fail before IO", delegate {
            Throws(() => RuntimeIsolation.RequireProductionAccess(), "build guard");
            Throws(() => Discovery.ReadInventory(CancellationToken.None), "inventory blocked");
            Throws(() => new WindowsExecutionScope(Catalog.Get("orca")), "scope blocked");
            Throws(() => new WindowsStorage(), "adapter blocked");
            Throws(() => NativeFiles.Snapshot(@"C:\NeverAccess", false), "native read blocked");
            Throws(() => NativeFiles.DeleteVerified(null, null, CancellationToken.None), "native removal blocked");
            Throws(() => NativeFiles.DeleteEmptyDirectory(null, null, null), "native folder removal blocked");
            Throws(() => SafeFile.Delete(@"C:\NeverAccess"), "wrapper delete blocked");
            Throws(() => SafeFile.ReadAllText(@"C:\NeverAccess"), "wrapper read blocked");
            Throws(() => SafeDirectory.Delete(@"C:\NeverAccess", false), "directory wrapper blocked");
            Throws(() => new SafeFileStream(@"C:\NeverAccess", FileMode.CreateNew, FileAccess.Write), "stream blocked before base open");
            Throws(() => new WindowsRegistrationStore().RemoveIfUnchanged(null), "registry blocked");
            Throws(() => WindowsMsiDependencies.Read(null), "MSI dependency registry blocked before access");
            Throws(() => new RegistryKeyLease(null,false), "registry object-chain reads blocked before access");
            Throws(() => WindowsRegistrationStore.VerifyUnlinked(null), "registry preflight blocked before access");
            Throws(() => PathRules.AssertRoot(@"C:\NeverAccess"), "drive inspection blocked");
            Throws(() => PathRules.AssertNoLinks(@"C:\NeverAccess"), "attribute inspection blocked");
        });
        Case("Catalog complete aliases and version suffixes are unambiguous", delegate {
            Assert(Catalog.All.Count() == 78, "expected catalog count"); Assert(Catalog.All.Count(p => p.CanClean) == 73, "reviewed count");
            foreach (Product p in Catalog.All.Where(p => p.Category != "Web / embedded")) foreach (string alias in p.Aliases)
            { Assert(Catalog.Match(alias) == p, "exact " + alias); Assert(Catalog.Match(alias + " 2.3.1") == p, "version " + alias); Assert(Catalog.Match(alias + " v2.3.1-beta") == p, "prerelease " + alias); Assert(Catalog.Match(alias + " Plugin") == null, "no arbitrary prefix match " + alias); }
        });
        Case("Owner-reinstated slicers retain cleanup policies, aliases and protected model formats", delegate {
            foreach(string id in new[]{"sindoh","xyzprint","xyzware"}){Product p=Catalog.Get(id);Assert(p.CanClean&&p.Automatic!=null,"restored cleanup policy "+id);foreach(string alias in p.Aliases){Assert(Catalog.Match(alias)==p,"restored alias "+alias);Assert(Catalog.Match(alias+" 4.2.1")==p,"restored version alias "+alias);}}
            foreach(string ext in new[]{"3dox","3cp","3mf","stl","step","stp","stop","bak"})Assert(Preservation.KeepFilenameReason("retained-model."+ext)!=null,"restored product model protection "+ext);
        });
        Case("Medical Slicer and CAD suites are never inferred", delegate {
            foreach (string name in new[] { "Slicer", "Slicer 5.8.1", "3D Slicer", "3D Slicer 5.6", "Autodesk Fusion", "Bambu Studio Plugin", "OrcaSlicer Helper", "OrcaSlicer\r\n2.0" }) { Assert(Catalog.Match(name) == null, name); Assert(!Discovery.UnknownCandidate(name), "unknown exclusion " + name); }
            Assert(Discovery.UnknownCandidate("Future Slicer Pro"), "unknown detected, no cleanup"); Assert(!Discovery.Unknown("Future Slicer Pro").CanClean, "unknown blocked");
        });
        Case("All reviewed products expose bounded shared namespaces", delegate {
            foreach (Product p in Catalog.All.Where(p => p.CanClean)) { Assert((p.Executables.Length > 0 || p.RequireMetadataProof) && p.Publishers.Length > 0, p.Id); foreach (DataLocation d in p.Data) Assert(d.Relative != "Creality" && d.Relative != "Autodesk", "no vendor root"); }
        });
        foreach (string id in new[] { "orca", "prusa", "bambu", "cura", "qidi-studio" })
        {
            string current = id;
            Case("Product isolation and model survival: " + current, delegate {
                Simulation s = new Simulation(); CleanupPlan p = Plan(s, current, true);
                var other = s.Inventory.Installations.Where(i => i.Product.Id != current).ToDictionary(i => i.InstallPath, i => s.Storage.Snapshot(i.InstallPath, true));
                Assert(p.RemoveCount >= 4, "meaningful cleanup"); Assert(p.Items.Any(i => i.Path.EndsWith("renamed-model.json") && i.Eligible), "embedded cache payload is disposable");
                CleanupResult r = Execute(s, p); Assert(r.DeletedFiles >= 4 && r.Failures == 0, "cleanup succeeded " + r.Failures); Assert(r.DeletedRegistrations == 1, "only selected registry removed");
                foreach (var entry in other) Assert(entry.Value.SameIdentity(s.Storage.Snapshot(entry.Key, true)), "other installation intact");
                Assert(s.Storage.Contains(Find(s,current).InstallPath + @"\resources\sample.STL"), "shipped STL kept");
                Assert(!s.Storage.Contains(Find(s,current).InstallPath + @"\personal-notes.txt"), "non-model file in approved app root removed");
                Assert(s.Storage.Contains(VirtualStorage.Boundary + @"\Personal\Do not touch.3mf"), "outside untouched");
                Assert(s.Storage.Contains(Data(s,current) + (current == "cura" ? @"\5.10" : "") + @"\projects\part.3mf"), "3mf survived");
                Assert(s.Storage.Contains(Data(s,current) + (current == "cura" ? @"\5.10" : "") + @"\cache\print.3mf.tmp"), "compound backup survived");
            });
        }
        Case("Every reviewed family including forks accepts its own identity", delegate {
            foreach (Product product in Catalog.All.Where(p => p.CanClean)) {
                Simulation s = new Simulation(); s.Inventory.Raw.Clear(); s.Inventory.Installations.Clear();
                s.Add(product.Id, product.Name + " 2.0", product.Name); Discovery.MatchRegistrations(s.Inventory);
                CleanupPlan p = Plan(s, product.Id, true); CleanupResult r = Execute(s,p); Assert(r.DeletedFiles >= 2 && r.DeletedRegistrations == 1 && r.Failures == 0, product.Id);
            }
        });
        Case("All protected extensions and compound backups are opaque", delegate {
            Simulation s = new Simulation(); string root = Data(s,"orca"); int count = 0;
            foreach (string ext in Preservation.ModelExtensions.Split(' ')) {
                foreach (string suffix in new[] { "." + ext.ToUpperInvariant(), "." + ext + ".tmp", "." + ext + ".bak" }) { string path = root + @"\cache\model" + suffix; s.Storage.AddFile(path, "must survive"); count++; }
            }
            CleanupPlan p = Plan(s,"orca",true); Assert(p.Items.Count(i => i.Path.Contains(@"\cache\model") && !i.Remove) == count,"all extensions preserved"); Execute(s,p);
            foreach (string ext in Preservation.ModelExtensions.Split(' ')) { string model = root + @"\cache\model." + ext.ToUpperInvariant(); Assert(s.Storage.Contains(model), ext); Assert(s.Storage.ReadText(model)=="must survive", "protected model bytes unchanged: "+ext); }
        });
        Case("Unicode, folder, and trailing backup protections", delegate {
            foreach (string name in new[] { "x.\uFF13\uFF4D\uFF46.tmp", "x.sTl~.json", "x.blend1", "x.fcstd2~", "x.3mf.config", "x.\u202Estl.json" }) Assert(Preservation.KeepReason(VirtualStorage.Boundary+@"\OrcaSlicer\"+name, VirtualStorage.Boundary+@"\OrcaSlicer") != null, name);
        });
        Case("Unreadable owned subtree disables its whole root", delegate { Simulation s = new Simulation(); string folder = Data(s,"orca") + @"\my-stuff"; s.Storage.SetDenied(folder + @"\notes.json", true); CleanupPlan p = Plan(s,"orca",true); Assert(!p.Roots.Single(r=>r.Path==Data(s,"orca")).Complete,"incomplete root"); Assert(p.Items.Where(i=>i.Root.Path==Data(s,"orca")).All(i=>!i.Eligible),"no deletion after partial scan"); });
        Case("Embedded cache content is disposable regardless of payload signature", delegate {
            var bytes = new List<byte[]> { Encoding.ASCII.GetBytes("PK\x03\x04model"), Encoding.ASCII.GetBytes("ISO-10303-21;\nMODEL"), Encoding.ASCII.GetBytes("solid test\n facet normal 0 0 1\n"), Encoding.ASCII.GetBytes("G1 X1 Y2 E3\n"), Encoding.UTF8.GetBytes("{\"asset\":{},\"meshes\":[]}"), Encoding.Unicode.GetBytes("G1 X1 Y2 E3\r\n") };
            byte[] stl = new byte[134]; BitConverter.GetBytes(1u).CopyTo(stl,80); bytes.Add(stl); bytes.Add(new byte[]{0x1f,0x8b,8,0}); bytes.Add(Encoding.ASCII.GetBytes("glTFhello")); bytes.Add(Encoding.ASCII.GetBytes("GCDEbinary"));
            Simulation s = new Simulation(); string root = Data(s,"orca"); for (int i=0;i<bytes.Count;i++) s.Storage.AddBytes(root + @"\cache\hidden" + i + ".json",bytes[i]);
            CleanupPlan p = Plan(s,"orca",true); Assert(p.Items.Count(i => i.Path.Contains(@"\hidden") && i.Eligible) == bytes.Count,"all embedded cache payloads eligible");
        });
        Case("G-code text embedded in a cache log is disposable", delegate { Simulation s = new Simulation(); string path = Data(s,"orca")+@"\cache\late.log"; s.Storage.AddFile(path,new string(' ',200000)+"\nG1 X1 Y2 E3\n"); CleanupPlan p = Plan(s,"orca",true); Assert(p.Items.Single(i=>i.Path==path).Eligible,"cache is removed by ownership and filename policy"); });
        Case("Only reviewed hard-link aliases are unlinked; junctions remain untouched", delegate { Simulation s=new Simulation(); string root=Data(s,"orca"),outside=VirtualStorage.Boundary+@"\Personal\outside-cache.dat"; s.Storage.AddHardLink(root+@"\cache\old.tmp",outside); s.Storage.AddDirectory(root+@"\cache\junction"); s.Storage.SetReparse(root+@"\cache\junction"); CleanupPlan p=Plan(s,"orca",true); Assert(p.Items.Any(i=>i.Path==root+@"\cache\old.tmp"&&i.Remove&&i.Stamp.Hash!=null),"reviewed alias has a complete fingerprint"); Assert(p.Items.Any(i=>i.Reason.Contains("junction")&&!i.Remove),"junction"); Execute(s,p); Assert(!s.Storage.Contains(root+@"\cache\old.tmp")&&s.Storage.ReadText(outside)=="temporary synthetic cache","outside alias and bytes preserved"); });
        Case("Root junction blocks the whole root", delegate { Simulation s=new Simulation(); s.Storage.SetReparse(Data(s,"orca")); Throws(()=>Plan(s,"orca",true),"reparse root refused before scan"); Assert(s.Storage.RemovedFiles==0,"zero mutations"); });
        Case("Partial scan disables entire root", delegate { Simulation s=new Simulation(); string path=Data(s,"orca")+@"\cache\z-denied.tmp"; s.Storage.AddFile(path,"secret"); s.Storage.SetDenied(path,true); CleanupPlan p=Plan(s,"orca",true); RootTarget root=p.Roots.Single(r=>r.Path==Data(s,"orca")); Assert(!root.Complete,"incomplete"); Assert(p.Items.Where(i=>i.Root==root).All(i=>!i.Eligible),"whole root ineligible"); Execute(s,p); Assert(s.Storage.Contains(Data(s,"orca")+@"\cache\old.tmp"),"earlier file not removed"); });
        Case("MSI packages block direct uninstallation", delegate { Simulation s=new Simulation(); Throws(()=>Plan(s,"super",true),"managed package"); Registration r=Find(s,"orca").Registration; r.OriginalUninstall="MsiExec.exe /I{test}"; Assert(r.ManagedPackage,"uninstaller detection"); Throws(()=>Plan(s,"orca",true),"msiexec blocked"); });
        Case("Detection-only and mixed selections have zero mutations", delegate { Simulation s=new Simulation(); Assert(Plan(s,"lychee",true).Product.Id=="lychee","Lychee policy available"); Throws(()=>PlanBuilder.Build(s.Inventory,new[]{Find(s,"orca"),Find(s,"cura")},true,s.Scope,CancellationToken.None,null),"mixed product"); Assert(s.Storage.RemovedFiles==0,"no deletion"); });
        Case("Shared data excluded by default survives", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",false); Assert(p.Roots.All(candidate=>candidate.Kind!=RootKind.Data),"no data targets"); Execute(s,p); Assert(s.Storage.Contains(Data(s,"orca")+@"\cache\old.tmp"),"shared data survived"); });
        Case("Another version blocks shared data unless explicitly included", delegate { Simulation s=new Simulation(); Registration extra=s.Add("orca","OrcaSlicer 2.2.0","OrcaSlicer 2.2.0"); s.Inventory.Installations.Add(new Installation{Product=Catalog.Get("orca"),Registration=extra,InstallPath=extra.InstallPath}); Throws(()=>Plan(s,"orca",true),"other version block"); CleanupPlan p=PlanBuilder.Build(s.Inventory,s.Inventory.Installations.Where(i=>i.Product.Id=="orca"),true,s.Scope,CancellationToken.None,null); Assert(p.Roots.Count(candidate=>candidate.Kind==RootKind.Installation)==2,"both included"); CleanupResult r=Execute(s,p); Assert(r.DeletedRegistrations==2,"both exact records removed"); });
        Case("Anycubic identity collision blocks Orca shared cleanup", delegate { Simulation s=new Simulation(); Registration r=s.Add("anycubic-next","Anycubic Slicer Next 1.0","Anycubic Slicer Next"); s.Inventory.Installations.Add(new Installation{Product=Catalog.Get("anycubic-next"),Registration=r,InstallPath=r.InstallPath}); Throws(()=>Plan(s,"orca",true),"ambiguous shared root"); Assert(Plan(s,"orca",false).Roots.All(x=>x.Kind!=RootKind.Data),"install only allowed"); });
        Case("Overlapping registered software blocks parent removal", delegate { Simulation s=new Simulation(); s.Inventory.Raw.Add(new Registration{DisplayName="Independent software",InstallPath=Find(s,"orca").InstallPath+@"\tools\Other"}); Throws(()=>Plan(s,"orca",false),"nested app"); });
        Case("Generic install leaf and publisher mismatches are blocked", delegate { Simulation s=new Simulation(); Installation i=Find(s,"orca"); string path=VirtualStorage.Boundary+@"\Programs\Shared"; s.Storage.AddFile(path+@"\orca-slicer.exe","MZ"); i.InstallPath=path; Throws(()=>Plan(s,"orca",false),"generic folder"); s=new Simulation(); Find(s,"orca").Registration.Publisher="Unrelated Company"; Throws(()=>Plan(s,"orca",false),"publisher"); });
        Case("No InstallLocation is guessed from an arbitrary uninstall command", delegate { Simulation s=new Simulation(); Find(s,"orca").InstallPath=null; Throws(()=>Plan(s,"orca",false),"missing path"); });
        Case("Empty selection, foreign selection, mode mismatch", delegate { Simulation s=new Simulation(); Throws(()=>PlanBuilder.Build(s.Inventory,new Installation[0],false,s.Scope,CancellationToken.None,null),"empty"); Throws(()=>PlanBuilder.Build(s.Inventory,new[]{new Installation{Product=Catalog.Get("orca")}},false,s.Scope,CancellationToken.None,null),"foreign row"); s.Inventory.Virtual=false; Throws(()=>Plan(s,"orca",true),"mode mismatch"); });
        Case("Keep selected and root exclusion control actual deletion", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); PlanItem item=p.Items.First(i=>i.Eligible&&i.Root.Kind==RootKind.Data); item.Remove=false; string file=item.Path; p.Roots.First(candidate=>candidate.Kind==RootKind.Installation).Enabled=false; CleanupResult r=Execute(s,p); Assert(s.Storage.Contains(file),"kept file"); Assert(r.DeletedRegistrations==0,"excluded registry"); Assert(s.Registry.Read(Find(s,"orca").Registration)!=null,"registration survived"); });
        Case("Changed content with identical size/time is preserved", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); PlanItem item=p.Items.First(i=>i.Eligible&&i.Path.EndsWith("old.tmp")); s.Storage.ChangeBytesKeepingMetadata(item.Path,Enumerable.Repeat((byte)'x',(int)item.Bytes).ToArray()); CleanupResult r=Execute(s,p); Assert(r.Failures>0&&s.Storage.Contains(item.Path),"hash mismatch"); });
        Case("Replaced file identity is preserved", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); PlanItem item=p.Items.First(i=>i.Eligible); s.Storage.AddFile(item.Path,"different"); CleanupResult r=Execute(s,p); Assert(r.Failures>0&&s.Storage.Contains(item.Path),"identity mismatch"); Assert(r.DeletedRegistrations==0,"failed install keeps registry"); });
        Case("Locked files remain with explicit failures", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); PlanItem item=p.Items.First(i=>i.Eligible); s.Storage.SetLocked(item.Path,true); CleanupResult r=Execute(s,p); Assert(r.Failures>0&&s.Storage.Contains(item.Path),"locked kept"); });
        Case("Root replacement stops its cleanup", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); RootTarget root=p.Roots.First(); s.Storage.ReplaceWithReusedId(root.Path); CleanupResult r=Execute(s,p); Assert(r.Failures>0,"root ID"); Assert(s.Storage.Contains(Find(s,"orca").InstallPath+@"\orca-slicer.exe"),"exe survived"); });
        Case("Forged plan binding cannot reach another product", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); p.Roots.First().Path=Find(s,"cura").InstallPath; Throws(()=>Execute(s,p),"binding seal"); Assert(s.Storage.RemovedFiles==0,"no mutation"); });
        Case("Forged item/root path rejected before audit or deletion", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); p.Items.First().Path=VirtualStorage.Boundary+@"\Personal\Do not touch.3mf"; Throws(()=>Execute(s,p),"outside root"); Assert(s.Storage.RemovedFiles==0,"zero deletion"); });
        Case("Expired, future, and reused plans refused", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); p.CreatedUtc=DateTime.UtcNow.AddMinutes(-21); Throws(()=>Execute(s,p),"expired"); p.CreatedUtc=DateTime.UtcNow.AddMinutes(5); Throws(()=>Execute(s,p),"future"); p.CreatedUtc=DateTime.UtcNow; Execute(s,p); Throws(()=>Execute(s,p),"consumed"); });
        Case("Running application blocks cleanup without closing it", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); s.Scope.SimulateRunning=true; Throws(()=>Execute(s,p),"running"); Assert(s.Storage.RemovedFiles==0,"zero deletion"); });
        Case("Process starts during cleanup: remaining work stops", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); s.Storage.BeforeDelete=delegate{ s.Scope.SimulateRunning=true; }; CleanupResult r=Execute(s,p); Assert(r.Cancelled,"stopped"); Assert(r.DeletedFiles==1,"only in-flight file"); Assert(r.DeletedRegistrations==0,"no registry removal"); });
        Case("Cancellation before mutation and during work", delegate { Simulation s=new Simulation(); CancellationTokenSource t=new CancellationTokenSource(); t.Cancel(); Throws(()=>PlanBuilder.Build(s.Inventory,new[]{Find(s,"orca")},true,s.Scope,t.Token,null),"scan cancellation"); CleanupPlan p=Plan(s,"orca",true); Throws(()=>Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\cancel.log",true,null,t.Token),"pre cancelled"); Assert(s.Storage.RemovedFiles==0,"zero deletion"); t=new CancellationTokenSource(); CleanupResult r=Executor.Execute(p,VirtualStorage.Boundary+@"\Reports\during.log",true,delegate(string line){if(line.StartsWith("DELETED "))t.Cancel();},t.Token); Assert(r.Cancelled&&r.DeletedFiles==1,"bounded cancellation"); });
        Case("Audit write failure stops before first removal", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); s.Storage.AuditFactory=delegate{return new FailingWriter();}; Throws(()=>Execute(s,p),"audit fail"); Assert(s.Storage.RemovedFiles==0&&s.Storage.RemovedDirectories==0,"zero deletion without audit"); });
        Case("Audit cannot be written inside a cleanup root", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); Throws(()=>Executor.Execute(p,Data(s,"orca")+@"\audit.log",true,null),"log outside roots"); Assert(!p.Consumed&&s.Storage.RemovedFiles==0,"not consumed"); });
        Case("Changed registry identity stays registered", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); Registration r=Find(s,"orca").Registration; RegistrationState changed=r.State(); changed.Publisher="changed"; s.Registry.Change(r,changed); Throws(()=>Execute(s,p),"changed registry blocks preflight"); Assert(s.Storage.RemovedFiles==0&&s.Registry.Read(r)!=null,"no files or registration removed"); });
        Case("Registry children and arbitrary subkeys are preserved", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); Registration r=Find(s,"orca").Registration; RegistrationState state=r.State(); state.Children=1; s.Registry.Change(r,state); Simulation withChildren=s;CleanupPlan childPlan=p;Throws(()=>Execute(withChildren,childPlan),"registry children block preflight");Assert(s.Storage.RemovedFiles==0,"no deletion with changed child keys"); s=new Simulation(); p=Plan(s,"orca",true); r=Find(s,"orca").Registration; r.SubKey=@"SOFTWARE\Other"; Simulation foreign=s;CleanupPlan foreignPlan=p;Throws(()=>Execute(foreign,foreignPlan),"changed registry path invalidates the reviewed version ownership");Assert(s.Storage.RemovedFiles==0,"foreign registry path blocks all deletion"); });
        Case("Registry provider cannot cross simulator scopes", delegate { Simulation s=new Simulation(); Simulation other=new Simulation(); CleanupPlan p=Plan(s,"orca",true); p.Registrations[0].Store=other.Registry; Throws(()=>Execute(s,p),"registry scope"); Assert(s.Storage.RemovedFiles==0,"preflight"); });
        Case("Virtual boundaries reject device/UNC/ADS/dot aliases", delegate {
            foreach(string path in new[]{ @"\\server\share\OrcaSlicer", @"\\?\C:\OrcaSlicer", @"C:\OrcaSlicer:file", @"C:\OrcaSlicer\..\target", @"C:\OrcaSlicer\NUL.json", @"C:\OrcaSlicer\trailing.\x", @"C:\OrcaSlicer\file?" }) Throws(()=>PathRules.Normalize(path),path);
            Simulation s=new Simulation(); Throws(()=>s.Scope.AssertPath(@"C:\RealUser\file"),"real path"); Throws(()=>s.Scope.AssertTarget(VirtualStorage.Boundary),"anchor");
        });
        Case("Report includes full plan, exclusions, CSV injection safety and no overwrite", delegate { Simulation s=new Simulation(); string root=Data(s,"orca"); for(int i=0;i<650;i++)s.Storage.AddFile(root+@"\cache\extra"+i+".tmp","cache"); CleanupPlan p=Plan(s,"orca",true); p.Roots.First(candidate=>candidate.Kind==RootKind.Installation).Enabled=false; p.Items.First(i=>i.Root.Kind==RootKind.Data).Reason="  \t=FORMULA"; string path=VirtualStorage.Boundary+@"\Reports\plan.csv"; s.Storage.EnsureDirectory(Path.GetDirectoryName(path)); Reports.Export(p,path); string csv=s.Storage.ReadText(path); Assert(csv.Contains("extra649.tmp"),"not UI truncated"); Assert(csv.Contains("KEEP REGISTRY"),"excluded registry"); Assert(csv.Contains("\"'  \t=FORMULA\""),"formula neutralized even after whitespace"); Assert(csv.Contains("Root excluded by user"),"exclusion"); Throws(()=>Reports.Export(p,path),"no overwrite"); Throws(()=>Reports.Export(p,root+@"\report.csv"),"outside root"); });
        Case("Empty reviewed directories removed, unknown new content retained", delegate { Simulation s=new Simulation(); s.Storage.AddDirectory(Find(s,"orca").InstallPath+@"\locale"); CleanupPlan p=Plan(s,"orca",true); string root=Data(s,"orca"); s.Storage.AddFile(root+@"\cache\new-personal.txt","after scan"); CleanupResult r=Execute(s,p); Assert(s.Storage.Contains(root+@"\cache\new-personal.txt"),"new unknown content"); Assert(r.DeletedFolders>0,"known empty subfolders"); });
        Case("Model bytes injected immediately before deletion are preserved", delegate { Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); string target=p.Items.First(i=>i.Eligible&&i.Path.EndsWith("old.tmp")).Path; s.Storage.BeforeDelete=delegate(PlanItem i){if(i.Path==target)s.Storage.ChangeBytesKeepingMetadata(target,Encoding.ASCII.GetBytes("ISO-10303-21;"));}; CleanupResult r=Execute(s,p); Assert(r.Failures>0&&s.Storage.Contains(target),"race reinspection"); });
        Case("Exact DisplayIcon fallback requires a recognized main executable and leaf", delegate {
            Product p=Catalog.Get("orca"); string root=VirtualStorage.Boundary+@"\Programs\OrcaSlicer";
            Assert(Discovery.InstallFromIcon(p,"\""+root+"\\orca-slicer.exe\",0")==root,"quoted icon");
            Assert(Discovery.InstallFromIcon(p,root+"\\orca-slicer.exe,0")==root,"unquoted icon");
            foreach(string icon in new[]{root+"\\Uninstall.exe",root+"\\orca-slicer.exe --flag",@"C:\Program Files\other.exe",@"C:\Shared\orca-slicer.exe"})Assert(Discovery.InstallFromIcon(p,icon)==null,"icon rejected "+icon);
        });
        Case("Custom product data folders require a marker and remain scoped", delegate {
            Simulation s=new Simulation(); Product p=Catalog.Get("orca"); string path=VirtualStorage.Boundary+@"\Custom\OrcaSlicer";
            s.Storage.AddFile(path+@"\OrcaSlicer.conf","config"); s.Storage.AddFile(path+@"\cache\old.tmp","cache"); s.Storage.AddFile(path+@"\cache\model.3mf","model");
            Discovery.AddPortable(s.Inventory,p,path,s.Scope); Installation added=s.Inventory.Installations.Last(); Assert(added.CustomDataPath==path&&added.DataOnly,"data classification");
            CleanupPlan plan=PlanBuilder.Build(s.Inventory,new[]{added},false,s.Scope,CancellationToken.None,null); Assert(plan.Roots.Count==1,"only custom folder"); Execute(s,plan); Assert(s.Storage.Contains(path+@"\cache\model.3mf"),"3mf preserved"); Assert(s.Storage.Contains(Find(s,"orca").InstallPath+@"\orca-slicer.exe"),"other registered application kept");
        });
        Case("Explicit custom standard data cannot bypass multi-version protection", delegate {
            Simulation s=new Simulation(); Discovery.AddPortable(s.Inventory,Catalog.Get("orca"),Data(s,"orca"),s.Scope);
            Throws(()=>PlanBuilder.Build(s.Inventory,new[]{s.Inventory.Installations.Last()},false,s.Scope,CancellationToken.None,null),"other detected install shares namespace");
        });
        Case("Portable discovery rejects generic, missing and duplicate identities", delegate {
            Simulation s=new Simulation(); Product p=Catalog.Get("orca");
            Throws(()=>Discovery.AddPortable(s.Inventory,p,Find(s,"orca").InstallPath,s.Scope),"duplicate");
            string generic=VirtualStorage.Boundary+@"\Generic"; s.Storage.AddFile(generic+@"\orca-slicer.exe","MZ"); Throws(()=>Discovery.AddPortable(s.Inventory,p,generic,s.Scope),"generic");
            string missing=VirtualStorage.Boundary+@"\Custom\OrcaSlicer"; s.Storage.AddDirectory(missing); Throws(()=>Discovery.AddPortable(s.Inventory,p,missing,s.Scope),"missing marker");
            Throws(()=>Discovery.AddPortable(s.Inventory,Catalog.Get("fusion"),generic,s.Scope),"informational");
        });
        Case("Data-only entries require an explicit shared-data choice", delegate {
            Simulation s=new Simulation(); s.Inventory.Installations.RemoveAll(i=>i.Product.Id=="orca"); s.Inventory.Installations.Add(new Installation{Product=Catalog.Get("orca"),DataOnly=true});
            Throws(()=>Plan(s,"orca",false),"empty data-only plan"); CleanupPlan p=Plan(s,"orca",true); Assert(p.Roots.All(r=>r.Kind==RootKind.Data),"data roots only");
        });
        Case("Opaque Unicode cache payloads are disposable", delegate {
            Simulation s=new Simulation(); string root=Data(s,"orca"); s.Storage.AddBytes(root+@"\cache\be.json",Encoding.BigEndianUnicode.GetBytes("G1 X1 Y2 E3\n"));
            s.Storage.AddBytes(root+@"\cache\utf32.json",new byte[]{0xff,0xfe,0,0,65,0,0,0}); CleanupPlan p=Plan(s,"orca",true); Assert(p.Items.Where(i=>i.Path.EndsWith("be.json")||i.Path.EndsWith("utf32.json")).All(i=>i.Eligible),"unicode cache payloads");
        });
        Case("Known browser cache internals including embedded content are disposable", delegate {
            Simulation s=new Simulation(); string root=Data(s,"orca"); s.Storage.AddFile(root+@"\browser\Cache\index","cache index"); s.Storage.AddFile(root+@"\browser\Cache\data_0","G1 X1 Y2 E3\n");
            CleanupPlan p=Plan(s,"orca",true); Assert(p.Items.Single(i=>i.Path.EndsWith("\\index")).Eligible,"known cache index"); Assert(p.Items.Single(i=>i.Path.EndsWith("\\data_0")).Eligible,"embedded content does not block cache deletion");
        });
        Case("Root-level exclusions appear in CSV and cannot remove records", delegate {
            Simulation s=new Simulation(); CleanupPlan p=Plan(s,"orca",true); foreach(RootTarget root in p.Roots)root.Enabled=false; CleanupResult r=Execute(s,p); Assert(r.DeletedFiles==0&&r.DeletedFolders==0&&r.DeletedRegistrations==0,"all excluded");
        });
        Case("Cura configuration payloads are disposable even when compressed", delegate {
            Simulation s=new Simulation(); string root=Data(s,"cura")+@"\5.10\materials";s.Storage.AddFile(root+@"\user.fdm_material","<fdmmaterial />");s.Storage.AddBytes(root+@"\backup.fdm_material",new byte[]{0x50,0x4b,3,4,1,2,3});
            CleanupPlan p=Plan(s,"cura",true);Assert(p.Items.Single(i=>i.Path.EndsWith("user.fdm_material")).Eligible,"material preset");Assert(p.Items.Single(i=>i.Path.EndsWith("backup.fdm_material")).Eligible,"compressed configuration removed");
        });
        Case("Simulator UI creates only in-memory samples, no default consent", delegate { using(MainForm form=new MainForm(new Simulation())) { Assert(form.Text.Contains("MEMORY ONLY"),"mode shown"); Assert(form.Controls.Count>0,"UI composed"); } });
        ExpansionTests.Run(Case, Assert, Throws);
        AutomaticTests.Run(Case, Assert, Throws);
        ManagedTests.Run(Case, Assert, Throws);
        ModelArchiveTests.Run(Case, Assert, Throws);
        PresetArchiveTests.Run(Case, Assert, Throws);
        DeferredTests.Run(Case, Assert, Throws);
        AuditRegressionTests.Baseline(Case, Assert, Throws);
        HardeningTests.Run(Case, Assert, Throws);
        Console.WriteLine("RESULT scenarios="+Scenarios+" assertions="+Assertions+" failures="+Failures+" storage=memory-only native-IO=blocked");
        return Failures==0?0:1;
    }
}
