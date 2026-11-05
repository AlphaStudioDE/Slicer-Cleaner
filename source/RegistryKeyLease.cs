using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
namespace SlicerCleaner {
    internal sealed class RegistryKeyLease:IDisposable {
        private readonly List<RegistryKey> Keys=new List<RegistryKey>();
        internal RegistryKey Root {get;private set;}
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,EntryPoint="RegOpenKeyExW")]
        private static extern int RegOpenKeyEx(SafeRegistryHandle parent,string name,uint options,int access,out SafeRegistryHandle result);
        internal static bool ValidEntry(Registration entry){
            string prefix=Discovery.UninstallKey+"\\";
            if(entry==null||(entry.Hive!=RegistryHive.LocalMachine&&entry.Hive!=RegistryHive.CurrentUser)||(entry.View!=RegistryView.Registry64&&entry.View!=RegistryView.Registry32)||
                String.IsNullOrEmpty(entry.SubKey)||entry.SubKey.Any(Char.IsControl)||!entry.SubKey.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
            string leaf=entry.SubKey.Substring(prefix.Length);
            return leaf.Length>0&&leaf.Length<=255&&leaf!="."&&leaf!=".."&&!leaf.Contains('\\');
        }
        internal RegistryKeyLease(Registration entry,bool remove){
            RuntimeIsolation.RequireProductionAccess();
            if(!ValidEntry(entry))throw new IOException("Unapproved uninstall key path.");
            try{
                RegistryKey parent=RegistryKey.OpenBaseKey(entry.Hive,entry.View);Keys.Add(parent);string[] parts=entry.SubKey.Split('\\');
                for(int n=0;n<parts.Length;n++){
                    if(parts[n].Length==0||parts[n]=="."||parts[n]=="..")throw new IOException("Invalid uninstall key path.");
                    int access=(int)(RegistryRights.QueryValues|RegistryRights.EnumerateSubKeys|(remove&&n==parts.Length-1?RegistryRights.Delete:0))|(int)entry.View;
                    SafeRegistryHandle handle;int error=RegOpenKeyEx(parent.Handle,parts[n],8,access,out handle);
                    if(error!=0){if(handle!=null)handle.Dispose();if(error==2||error==3)return;throw new Win32Exception(error);}
                    RegistryKey current;
                    try{current=RegistryKey.FromHandle(handle,entry.View);}catch{handle.Dispose();throw;}
                    Keys.Add(current);
                    if(current.GetValueNames().Contains("SymbolicLinkValue",StringComparer.OrdinalIgnoreCase))throw new IOException("A registry link is not an approved uninstall record; refresh review.");
                    parent=current;
                }
                Root=parent;
            }catch{Dispose();throw;}
        }
        public void Dispose(){for(int n=Keys.Count-1;n>=0;n--)Keys[n].Dispose();Keys.Clear();Root=null;}
    }
}
