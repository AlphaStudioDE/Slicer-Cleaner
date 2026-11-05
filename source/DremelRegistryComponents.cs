using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Security.AccessControl;
namespace SlicerCleaner {
    internal static class DremelComponentPolicy {
        internal static bool Supports(string product){return product=="dremel"||product=="lulzbot-cura"||product=="creality-slicer";}
        internal static string[] Names(string product){if(product=="dremel"||product=="creality-slicer")return new[]{"arduino","vcredist","_cura"};if(product=="lulzbot-cura")return new[]{"drivers","vcredist","_cura"};throw new IOException("Unreviewed NSIS component schema.");}
        internal static string Binding(IDictionary<string,int> values){return Binding("dremel",values);}
        internal static string Binding(string product,IDictionary<string,int> values){
            string[] allowed=Names(product);
            if(values==null||values.Count>3||values.Any(v=>!allowed.Contains(v.Key,StringComparer.OrdinalIgnoreCase)||(v.Value!=0&&v.Value!=1)))throw new IOException("Unreviewed NSIS component registration.");
            return (product=="dremel"?"Dremel":product=="creality-slicer"?"CrealitySlicer":"CuraLE")+"-NSIS-1|"+String.Join("|",values.OrderBy(v=>v.Key,StringComparer.OrdinalIgnoreCase).Select(v=>v.Key.ToLowerInvariant()+"="+v.Value));
        }
    }
    internal static class WindowsDremelComponents {
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,EntryPoint="RegOpenKeyExW")]
        private static extern int RegOpenKeyEx(SafeRegistryHandle parent,string name,uint options,int access,out SafeRegistryHandle result);
        private static RegistryKey Open(RegistryKey parent,string name,bool remove){
            RuntimeIsolation.RequireProductionAccess();
            SafeRegistryHandle handle;int code=RegOpenKeyEx(parent.Handle,name,8,(int)(RegistryRights.QueryValues|RegistryRights.EnumerateSubKeys|(remove?RegistryRights.Delete:0))|(int)parent.View,out handle);
            if(code!=0){if(handle!=null)handle.Dispose();throw new Win32Exception(code);}
            return RegistryKey.FromHandle(handle,parent.View);
        }
        private static Dictionary<string,int> Inspect(RegistryKey components,bool remove,List<RegistryKey> leaves,string product){
            if(components.GetValueNames().Length!=0)throw new IOException("Unexpected Dremel component parent values or registry link.");
            string[] names=components.GetSubKeyNames();
            if(names.Length>3||names.Any(n=>!DremelComponentPolicy.Names(product).Contains(n,StringComparer.OrdinalIgnoreCase)))throw new IOException("Unexpected Dremel registry child.");
            var values=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in names){
                RegistryKey leaf=Open(components,name,remove);
                try{
                    if(leaf.SubKeyCount!=0||leaf.GetValueNames().Length!=1||!leaf.GetValueNames().Contains("Installed",StringComparer.OrdinalIgnoreCase)||leaf.GetValueKind("Installed")!=RegistryValueKind.DWord)throw new IOException("Unreviewed Dremel component values or registry link.");
                    values.Add(name,Convert.ToInt32(leaf.GetValue("Installed")));
                    if(leaves!=null){leaves.Add(leaf);leaf=null;}
                }finally{if(leaf!=null)leaf.Dispose();}
            }
            DremelComponentPolicy.Binding(product,values);return values;
        }
        internal static string Read(RegistryKey root,string display,int children){
            RuntimeIsolation.RequireProductionAccess();
            Product product=Catalog.Match(display);
            if(children!=1||product==null||!DremelComponentPolicy.Supports(product.Id))return null;
            try{
                if(!root.GetSubKeyNames().SequenceEqual(new[]{"Components"},StringComparer.OrdinalIgnoreCase))return null;
                using(RegistryKey components=Open(root,"Components",false))return DremelComponentPolicy.Binding(product.Id,Inspect(components,false,null,product.Id));
            }catch(Win32Exception){return null;}catch(UnauthorizedAccessException){return null;}catch(IOException){return null;}catch(ArgumentException){return null;}
        }
        internal static void Remove(RegistryKey root,Registration expected){
            RuntimeIsolation.RequireProductionAccess();
            if(expected.Product==null||!DremelComponentPolicy.Supports(expected.Product.Id)||String.IsNullOrEmpty(expected.DremelComponents))throw new IOException("No reviewed Dremel component authorization.");
            using(RegistryKey components=Open(root,"Components",true)){
                var leaves=new List<RegistryKey>();
                try{
                    string binding=DremelComponentPolicy.Binding(expected.Product.Id,Inspect(components,true,leaves,expected.Product.Id));
                    if(binding!=expected.DremelComponents||!Discovery.ReadState(root).Matches(expected))throw new IOException("Dremel component registration changed.");
                    foreach(RegistryKey leaf in leaves)WindowsRegistrationStore.DeleteOpen(leaf);
                    if(components.SubKeyCount!=0||components.ValueCount!=0)throw new IOException("Dremel component tree changed during removal.");
                    WindowsRegistrationStore.DeleteOpen(components);
                }finally{foreach(RegistryKey leaf in leaves)leaf.Dispose();}
            }
        }
    }
}
