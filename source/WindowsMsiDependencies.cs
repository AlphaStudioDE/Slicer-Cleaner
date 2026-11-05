using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
namespace SlicerCleaner {
    internal static class WindowsMsiDependencies {
        internal static string[] Read(ManagedPackage package){
            RuntimeIsolation.RequireProductionAccess();

            if(package.Kind!=PackageKind.Msi||package.Context!=4)return new string[0];
            Guid product;if(!Guid.TryParseExact(package.Id,"B",out product))throw new IOException("Invalid MSI dependency identity.");
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(RegistryView view in new[]{RegistryView.Registry64,RegistryView.Registry32})using(var basis=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
            using(var key=basis.OpenSubKey(@"SOFTWARE\Classes\Installer\Dependencies\"+package.Id+@"\Dependents",false)){
                if(key==null)continue;
                if(key.SubKeyCount>256)throw new IOException("MSI bundle dependency limit reached.");
                foreach(string name in key.GetSubKeyNames()){
                    Guid dependent;if(Guid.TryParseExact(name,"B",out dependent))result.Add(dependent.ToString("B").ToUpperInvariant());
                }
            }
            return result.OrderBy(v=>v,StringComparer.Ordinal).ToArray();
        }
    }
}
