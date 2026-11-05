using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
namespace SlicerCleaner
{
    public sealed class Simulation
    {
        public readonly VirtualStorage Storage = new VirtualStorage();
        public readonly VirtualExecutionScope Scope;
        public readonly MemoryRegistrationStore Registry;
        public readonly InventorySnapshot Inventory = new InventorySnapshot { Virtual = true };
        public Simulation(bool automaticExamples = false)
        {
            Scope = new VirtualExecutionScope(Storage);Scope.CurrentInventory=Inventory; Registry = new MemoryRegistrationStore(Scope);
            Scope.PackageBackend.AfterRemoval=p=>Inventory.Raw.RemoveAll(r=>r.ManagedPackage&&r.Product!=null&&r.Product.Id==p.ProductId&&r.InstallPath!=null&&p.PayloadPaths.Any(path=>PathRules.Same(path,r.InstallPath)));
            Inventory.Bases.Add("Roaming", VirtualStorage.Boundary + @"\AppData\Roaming");
            Inventory.Bases.Add("Local", VirtualStorage.Boundary + @"\AppData\Local");
            Inventory.Bases.Add("ProgramData", VirtualStorage.Boundary + @"\ProgramData");
            Inventory.Bases.Add("Profile", VirtualStorage.Boundary + @"\Profile");
            Inventory.Bases.Add("LocalLow", VirtualStorage.Boundary + @"\AppData\LocalLow");
            Inventory.Bases.Add("Temp", VirtualStorage.Boundary + @"\Temp");
            Inventory.Bases.Add("Programs64",VirtualStorage.Boundary+@"\ProgramFiles");Inventory.Bases.Add("Programs32",VirtualStorage.Boundary+@"\ProgramFilesX86");Inventory.Bases.Add("UserPrograms",VirtualStorage.Boundary+@"\AppData\Local\Programs");
            Add("orca", "OrcaSlicer 2.3.1", "OrcaSlicer");
            Add("prusa", "PrusaSlicer 2.9.4", "PrusaSlicer");
            Add("bambu", "Bambu Studio 2.3.0", "Bambu Studio");
            Add("cura", "UltiMaker Cura 5.10.1", "UltiMaker Cura 5.10.1");
            Add("qidi-studio", "QIDI Studio 2.1.0", "QIDI Studio");
            Add("lychee", "Lychee Slicer 7.0", "Lychee Slicer");
            Add("chitubox-basic", "CHITUBOX Basic 2.3", "CHITUBOX Basic");
            Registration msi = Add("super", "SuperSlicer 2.7", "SuperSlicer"); msi.WindowsInstaller = 1; Registry.Put(msi);
            if(automaticExamples){
                foreach(string id in new[]{"ideamaker","flashprint","netfabb","photon"}){Product p=Catalog.Get(id);Add(id,p.Name+" 4.2",p.Name);AutomaticData(p);}
                AutomaticData(Catalog.Get("rayware"));
            }
            Discovery.MatchRegistrations(Inventory);
            ManagedPackage managed=new ManagedPackage{Kind=PackageKind.Msi,Id="{11111111-2222-3333-4444-555555555555}",Name="SuperSlicer 2.7",Publisher=Catalog.Get("super").Publishers[0],Version="2.7",Context=2,UserSid=Scope.Packages.CurrentUser,ProductId="super",PayloadPaths=new[]{msi.InstallPath},ManifestHash="synthetic-only"};
            Scope.PackageBackend.Records.Add(managed);Inventory.Installations.Single(i=>i.Registration==msi).Package=managed;
            if(automaticExamples){
                Product q=Catalog.Get("qidi-print");ManagedPackage msix=new ManagedPackage{Kind=PackageKind.Msix,Id="Qidi.QIDIPrint_4.2.0.0_x64__abcdefghijklm",Family="Qidi.QIDIPrint_abcdefghijklm",Name=q.Name,Publisher=q.Publishers[0],Version="4.2.0.0",Context=1,UserSid=Scope.Packages.CurrentUser,ProductId=q.Id,PayloadPaths=new[]{VirtualStorage.Boundary+@"\WindowsApps\Qidi.QIDIPrint_4.2.0.0_x64__abcdefghijklm"},DataPath=Path.Combine(Inventory.Bases["Local"],@"Packages\Qidi.QIDIPrint_abcdefghijklm")};
                Storage.AddFile(msix.PayloadPaths[0]+@"\app.exe","MZ virtual MSIX payload");Storage.AddFile(msix.PayloadPaths[0]+@"\samples\part.STL","protected virtual package model");Storage.AddFile(msix.DataPath+@"\LocalCache\cache.bin","disposable VFS cache");Storage.AddFile(msix.DataPath+@"\LocalCache\Roaming\models\part.3mf","protected virtual user model");Scope.PackageBackend.Records.Add(msix);Inventory.Installations.Add(new Installation{Product=q,Package=msix,InstallPath=msix.PayloadPaths[0],Description="MSIX: Windows package removal + automatic family/VFS residue cleanup"});
            }
            if(automaticExamples)Discovery.DiscoverResidues(Inventory,p=>Scope,System.Threading.CancellationToken.None);
            Storage.AddFile(VirtualStorage.Boundary + @"\Personal\Do not touch.3mf", "personal model");
            Inventory.Notes.Add("SIMULATION: synthetic names/versions and all file bytes are held in memory. No folders have been created at the displayed virtual paths.");
        }
        private void AutomaticData(Product p){
            string path=Path.Combine(Inventory.Bases["Local"],p.Automatic.Namespaces[0]);
            Storage.AddFile(path+@"\settings.json","{\"synthetic\":true}");Storage.AddFile(path+@"\Cache\old.tmp","synthetic binary cache");Storage.AddFile(path+@"\IndexedDB\workspace.ldb","embedded disposable workspace");Storage.AddFile(path+@"\Cache\protected.3mf","protected virtual model");
        }
        public Registration Add(string id, string display, string leaf)
        {
            Product p = Catalog.Get(id); leaf = leaf.Replace(":", ""); string install = VirtualStorage.Boundary + @"\Programs\" + leaf;
            Registration r = new Registration { Product = p, Hive = RegistryHive.CurrentUser, View = RegistryView.Registry64, SubKey = Discovery.UninstallKey + "\\" + id + "-" + Inventory.Raw.Count, DisplayName = display, InstallPath = install, OriginalLocation = install, OriginalUninstall = "\"" + install + "\\Uninstall.exe\"", Publisher = p.Publishers.FirstOrDefault() ?? p.Name, DisplayIcon = "", Store = Registry };
            Storage.AddFile(install + "\\" + (p.Executables.FirstOrDefault() ?? "app.exe"), "MZ synthetic application bytes");
            Storage.SetExecutableIdentity(install + "\\" + (p.Executables.FirstOrDefault() ?? "app.exe"), new ExecutableIdentity { ProductName = p.Name, Description = p.Name, CompanyName = p.Publishers.FirstOrDefault() ?? p.Name, PortableExecutable = true });
            Storage.AddFile(install + @"\Uninstall.exe", "MZ synthetic uninstaller bytes; never executed");
            Storage.AddFile(install + @"\resources\icon.png", "synthetic image");
            Storage.AddFile(install + @"\resources\sample.STL", "protected shipped model");
            Storage.AddFile(install + @"\personal-notes.txt", "private text, unknown file kept");
            foreach (DataLocation d in p.Data)
            {
                string path = Path.Combine(Inventory.Bases[d.Base], d.Relative);
                if (p.Family == "Cura") path += @"\5.10";
                Storage.AddFile(path + "\\" + (p.Family == "Cura" ? "cura.cfg" : d.Relative + (p.Family == "Prusa" ? ".ini" : ".conf")), "version=synthetic");
                Storage.AddFile(path + @"\cache\old.tmp", "temporary synthetic cache");
                Storage.AddFile(path + @"\cache\renamed-model.json", "ISO-10303-21;\nEND-ISO-10303-21;");
                Storage.AddFile(path + @"\cache\print.3mf.tmp", "model backup");
                Storage.AddFile(path + @"\projects\part.3mf", "project bytes");
                Storage.AddFile(path + @"\my-stuff\notes.json", "unknown folder, keep contents opaque");
            }
            Inventory.Raw.Add(r); Registry.Put(r); return r;
        }
    }
}
