using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using SlicerCleaner;

internal static class PresetArchiveTests
{
    private const string UserProfile = "{\"type\":\"filament\",\"name\":\"My ASA\",\"version\":\"2.4.1.0\",\"from\":\"User\",\"inherits\":\"Factory ASA\",\"filament_settings_id\":[\"My ASA\"],\"nozzle_temperature\":[\"260\"],\"printhost_apikey\":\"test-secret\"}";

    internal static string AddProfile(Simulation simulation, string id)
    {
        Product product = Catalog.Get(id);
        if (!simulation.Inventory.Installations.Any(i => i.Product.Id == id))
        {
            simulation.Add(id, product.Name, product.Name);
            simulation.Inventory.Installations.Clear();
            Discovery.MatchRegistrations(simulation.Inventory);
        }
        string root = Path.Combine(simulation.Inventory.Bases["Roaming"], product.Data.Any() ? product.Data.First().Relative : product.Automatic.Namespaces[0]);
        string path = root + @"\user\default\filament\My ASA.json";
        simulation.Storage.AddFile(path, UserProfile);
        return path;
    }

    private static CleanupPlan Plan(Simulation simulation, string id)
    {
        return PlanBuilder.Build(simulation.Inventory, new[] { simulation.Inventory.Installations.First(i => i.Product.Id == id) },
            true, simulation.Scope, CancellationToken.None, null);
    }

    private static Dictionary<string, string> OpenZip(Simulation simulation, string path)
    {
        using (var data = new MemoryStream(simulation.Storage.ReadSlice(path, 0, 65536)))
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read))
            return zip.Entries.ToDictionary(entry => entry.FullName, entry =>
            {
                using (var reader = new StreamReader(entry.Open(), Encoding.UTF8)) return reader.ReadToEnd();
            });
    }

    public static void Run(Action<string, Action> test, Action<bool, string> assert, Action<Action, string> throws)
    {



        foreach (string sample in new[] {
            "flashprint|custom.fcfg","flashdl|custom.fss","ideamaker|templates/custom.bin",
            "kisslicer|styles.ini","mattercontrol|custom.printer","makerbot-print|profiles/custom.json",
            "luban|custom.def.json","chitubox|custom.cfgx","lychee|custom.lyr","preform|custom.fps",
            "kirimoto|custom.km","halot|profiles/custom.cfg","heygears|materials/custom.json",
            "rayware|profiles/custom.xml","nova|parameters/custom.ini" })
        {
            string id = sample.Split('|')[0];
            string relative = sample.Split('|')[1].Replace('/','\\');
            test("Original profile recovery " + id, delegate {
                var sim = new Simulation();
                var info = Catalog.Get(id);
                if (!sim.Inventory.Installations.Any(x=>x.Product.Id==id))
                {
                    sim.Add(id,info.Name,info.Name);
                    sim.Inventory.Installations.Clear();
                    Discovery.MatchRegistrations(sim.Inventory);
                }
                string root = Path.Combine(sim.Inventory.Bases["Roaming"],info.Automatic.Namespaces.First());
                sim.Storage.AddFile(Path.Combine(root,relative),"private original");
                sim.Storage.AddFile(Path.Combine(root,"cache",relative),"cache copy");
                sim.Storage.AddFile(Path.Combine(root,"project.3mf"),"model");
                if (id == "chitubox")
                {
                    throws(delegate { PlanBuilder.Build(sim.Inventory,sim.Inventory.Installations.Where(x=>x.Product.Id==id),true,sim.Scope,CancellationToken.None,null,false); }, "shared CHITUBOX data blocked");
                    sim.Inventory.Raw.RemoveAll(r=>r.Product!=null && r.Product.Id=="chitubox-basic");
                    sim.Inventory.Installations.Clear();
                    Discovery.MatchRegistrations(sim.Inventory);
                }
                var plan=PlanBuilder.Build(sim.Inventory,sim.Inventory.Installations.Where(x=>x.Product.Id==id),true,sim.Scope,CancellationToken.None,null,false);
                var archive=PresetArchive.Prepare(plan,sim.Scope.Desktop,CancellationToken.None);
                var originals=OpenZip(sim,archive.Folder+@"\Originals.zip");
                assert(originals.Values.Contains("private original"),"profile preserved");
                assert(!originals.Values.Contains("cache copy") && !originals.Values.Contains("model"),"scope");
                assert(sim.Storage.Contains(Path.Combine(root,"project.3mf")) && sim.Storage.RemovedFiles==0,"sources intact");
            });
        }
        foreach (string product in new[] { "cura","creality-slicer","bcn3d-stratos","lulzbot-cura","qidi-print" })
        {
            string id = product;
            test("Cura recovery " + id, delegate {
                var sim = new Simulation();
                var info = Catalog.Get(id);
                if (!sim.Inventory.Installations.Any(x=>x.Product.Id==id))
                {
                    sim.Add(id,info.Name,info.Name);
                    sim.Inventory.Installations.Clear();
                    Discovery.MatchRegistrations(sim.Inventory);
                }
                string root = Path.Combine(sim.Inventory.Bases["Roaming"],info.Automatic.Namespaces[0]);
                string folder = root + @"\5.8\quality_changes\";
                string header = "[general]\nversion = 4\nname = Fine\ndefinition = fdmprinter\n[metadata]\ntype = quality_changes\nquality_type = normal\nsetting_version = 23\n";
                string main = header + "[values]\nlayer_height = 0.14";
                string nozzle = header + "position = 0\n[values]\nmaterial_print_temperature = 220";
                sim.Storage.AddFile(folder+"Fine%20global.inst.cfg",main);
                sim.Storage.AddFile(folder+"nozzle.inst.cfg",nozzle);
                sim.Storage.AddFile(folder+"broken.inst.cfg","invalid");
                sim.Storage.AddFile(root+@"\5.8\materials\ASA.xml.fdm_material","material");
                sim.Storage.AddFile(root+@"\5.7\quality_changes\nozzle.inst.cfg",nozzle);
                sim.Storage.AddFile(root+@"\5.8\cache\skip.cfg","cache");
                var plan=PlanBuilder.Build(sim.Inventory,sim.Inventory.Installations.Where(x=>x.Product.Id==id),true,sim.Scope,CancellationToken.None,null,false);
                var archive=PresetArchive.Prepare(plan,sim.Scope.Desktop,CancellationToken.None);
                var original=OpenZip(sim,archive.Folder+@"\Originals.zip");
                var native=OpenZip(sim,archive.Folder+@"\Individual\001.curaprofile");
                assert(native.Count==2 && native["Fine global"]==main && native["nozzle"]==nozzle,"global and extruder together");
                assert(original.Values.Contains("invalid") && original.Values.Contains("material") && !original.Values.Contains("cache"),"raw recovery scope");
                assert(sim.Storage.ReadText(archive.Folder+@"\Read me.txt").Contains("missing global"),"separate version incomplete");
                assert(sim.Storage.RemovedFiles==0,"no removal");
            });
        }
        foreach (string product in new[] { "prusa", "super", "qidi-slicer", "flsun", "slic3r" })
        {
            string id = product;
            test("INI recovery " + id, delegate {
                var sim = new Simulation();
                var productInfo = Catalog.Get(id);
                if (!sim.Inventory.Installations.Any(x => x.Product.Id == id))
                {
                    sim.Add(id,productInfo.Name,productInfo.Name);
                    sim.Inventory.Installations.Clear();
                    Discovery.MatchRegistrations(sim.Inventory);
                }
                string root = Path.Combine(sim.Inventory.Bases["Roaming"],productInfo.Automatic.Namespaces.First());
                string raw = "inherits = Factory\nlayer_height = 0.15\nprinthost_apikey = private";
                sim.Storage.AddFile(root + @"\print\Fine.ini",raw);
                sim.Storage.AddFile(root + @"\filament\Other.ini","inherits = Missing\ntemperature = 220");
                sim.Storage.AddFile(root + @"\vendor\Vendor.ini","[vendor]\nname = Vendor\n[print:Factory]\nperimeters = 4\nlayer_height = 0.30");
                var dataPlan = PlanBuilder.Build(sim.Inventory,sim.Inventory.Installations.Where(x => x.Product.Id == id),true,sim.Scope,CancellationToken.None,null,false);
                var archive = PresetArchive.Prepare(dataPlan,sim.Scope.Desktop,CancellationToken.None);
                string folder = archive.Folder + @"\Set-001\";
                string first = sim.Storage.ReadText(folder+"01 - My presets.ini");
                string rescue = sim.Storage.ReadText(folder+"02 - Rescue presets.ini");
                assert(first.Contains("[print:Fine]") && first.Contains("inherits = Factory") && !first.Contains("private"),"primary");
                assert(rescue.Contains("perimeters = 4") && rescue.Contains("layer_height = 0.15") && !rescue.Contains("inherits") && !rescue.Contains("Missing"),"resolved only");
                assert(sim.Storage.ReadText(folder+@"03 - Individual\001.ini")==rescue,"individual");
                assert(OpenZip(sim,archive.Folder+@"\Originals.zip").Values.Contains(raw),"original");
                assert(sim.Storage.ReadText(archive.Folder+@"\Read me.txt").Contains("filament:Other") && sim.Storage.RemovedFiles==0,"missing base reported");
            });
        }
        foreach (string product in new[] { "snapmaker-orca", "orca", "bambu", "qidi-studio", "elegoo", "orca-flashforge", "flash-studio", "anycubic-next", "creality-print" })
        {
            string id = product;
            test("Preset archive creates verified desktop ZIP for " + id, delegate
            {
                var simulation = new Simulation();
                string path = AddProfile(simulation, id);
                CleanupPlan plan = Plan(simulation, id);
                var archive = PresetArchive.Prepare(plan, simulation.Scope.Desktop, CancellationToken.None);
                assert(archive != null && PathRules.Within(archive.Folder, simulation.Scope.Desktop), "backup under virtual Desktop");
                string primary = archive.Folder + @"\Set-001\01 - My presets.zip";
                string originals = archive.Folder + @"\Originals.zip";
                assert(OpenZip(simulation, primary).Values.Single().Contains("Factory ASA"), "first ZIP keeps inheritance");
                assert(!OpenZip(simulation, primary).Values.Single().Contains("test-secret"), "no connection secret in import ZIP");
                assert(OpenZip(simulation, originals).Values.Single() == UserProfile, "local original preserved byte-for-byte");
                assert(simulation.Storage.ReadText(archive.Folder + @"\Read me.txt").Contains("Missing or ambiguous base: Factory ASA"), "missing base reported");
                assert(simulation.Storage.Contains(path) && simulation.Storage.RemovedFiles == 0, "backup alone preserves originals");
            });
        }

        test("Rescue presets preserve inherited settings and use isolated individual ZIPs", delegate
        {
            var simulation = new Simulation();
            AddProfile(simulation, "snapmaker-orca");
            string install = simulation.Inventory.Installations.First(i => i.Product.Id == "snapmaker-orca").InstallPath;
            string factory = install + @"\resources\profiles\Snapmaker\filament";
            simulation.Storage.AddFile(factory + @"\Factory ASA.json", "{\"type\":\"filament\",\"from\":\"system\",\"name\":\"Factory ASA\",\"inherits\":\"ASA root\",\"filament_flow_ratio\":[\"0.96\"]}");
            simulation.Storage.AddFile(factory + @"\ASA root.json", "{\"type\":\"filament\",\"from\":\"system\",\"name\":\"ASA root\",\"filament_diameter\":[\"1.75\"],\"nozzle_temperature\":[\"250\"]}");
            CleanupPlan plan = Plan(simulation, "snapmaker-orca");
            var archive = PresetArchive.Prepare(plan, simulation.Scope.Desktop, CancellationToken.None);
            string folder = archive.Folder + @"\Set-001";
            var rescue = OpenZip(simulation, folder + @"\02 - Rescue presets.zip").Values.Single();
            assert(!rescue.Contains("inherits") && rescue.Contains("0.96") && rescue.Contains("1.75") && rescue.Contains("260") && !rescue.Contains("250"), "multi-level values and child override");
            string single = simulation.Storage.Entries(folder + @"\03 - Individual").Single();
            assert(OpenZip(simulation, single).Values.Single() == rescue, "same independent preset in individual ZIP");
            assert(OpenZip(simulation, archive.Folder + @"\Originals.zip").Count == 3, "user file and two factory ancestors archived");
        });

        test("Changed preset archive blocks model relocation and uninstall", delegate
        {
            var simulation = new Simulation();
            string path = AddProfile(simulation, "orca");
            CleanupPlan plan = Plan(simulation, "orca");
            plan.SavedPresets = PresetArchive.Prepare(plan, simulation.Scope.Desktop, CancellationToken.None);
            simulation.Storage.AddFile(plan.SavedPresets.Folder + @"\Originals.zip", "changed archive");
            throws(() => ModelArchive.Execute(plan, VirtualStorage.Boundary + @"\Reports\blocked.log", true,
                VirtualStorage.Boundary + @"\SavedModels", true, null, CancellationToken.None), "changed profile backup stops all cleanup");
            assert(simulation.Storage.Contains(path) && simulation.Storage.RemovedFiles == 0 && simulation.Scope.PackageBackend.Calls == 0,
                "profile and models preserved before destructive actions");
        });
    }
}
