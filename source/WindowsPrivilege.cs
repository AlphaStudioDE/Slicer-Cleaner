using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
namespace SlicerCleaner
{
    internal sealed class WindowsPrivilege : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Luid { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] private struct TokenPrivileges { public uint Count; public Luid Id; public uint Attributes; }
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool ImpersonateSelf(int level);
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool RevertToSelf();
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenThreadToken(IntPtr thread,uint access,bool self,out IntPtr token);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool LookupPrivilegeValue(string system,string name,out Luid id);
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool AdjustTokenPrivileges(IntPtr token,bool disable,ref TokenPrivileges privileges,uint length,IntPtr previous,IntPtr returned);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        private bool Active;
        internal WindowsPrivilege(params string[] names) {
            RuntimeIsolation.RequireProductionAccess();

            if(!ImpersonateSelf(2))throw new Win32Exception(Marshal.GetLastWin32Error());Active=true;
            IntPtr token=IntPtr.Zero;
            try {
                if(!OpenThreadToken(GetCurrentThread(),0x28,true,out token))throw new Win32Exception(Marshal.GetLastWin32Error());
                foreach(string name in names){Luid id;if(!LookupPrivilegeValue(null,name,out id))throw new Win32Exception(Marshal.GetLastWin32Error());TokenPrivileges p=new TokenPrivileges{Count=1,Id=id,Attributes=2};if(!AdjustTokenPrivileges(token,false,ref p,0,IntPtr.Zero,IntPtr.Zero)||Marshal.GetLastWin32Error()!=0)throw new Win32Exception(Marshal.GetLastWin32Error(),"Required Windows privilege unavailable: "+name);}
            }catch{Dispose();throw;}finally{if(token!=IntPtr.Zero)CloseHandle(token);}
        }
        public void Dispose(){if(Active){Active=false;if(!RevertToSelf())Environment.FailFast("Cannot drop temporary Windows thread privileges.");}}
    }
    internal static class WindowsStartup
    {
        [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool WTSQuerySessionInformation(IntPtr server,int session,int info,out IntPtr buffer,out uint bytes);
        [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr memory);
        private static string SessionText(int information){IntPtr buffer;uint bytes;if(!WTSQuerySessionInformation(IntPtr.Zero,Process.GetCurrentProcess().SessionId,information,out buffer,out bytes))throw new Win32Exception(Marshal.GetLastWin32Error());try{return Marshal.PtrToStringUni(buffer)??"";}finally{WTSFreeMemory(buffer);}}
        internal static string AssertAdministrator(){
            RuntimeIsolation.RequireProductionAccess();
            using(WindowsIdentity current=WindowsIdentity.GetCurrent()){
                if(!new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator))throw new UnauthorizedAccessException("Administrator rights are required. Accept the Windows UAC prompt to start Slicer Cleaner.");
                string user=SessionText(5),domain=SessionText(7);if(String.IsNullOrWhiteSpace(user))throw new UnauthorizedAccessException("No interactive Windows account could be verified.");
                string sid=((SecurityIdentifier)new NTAccount(domain,user).Translate(typeof(SecurityIdentifier))).Value;
                if(current.User.Value!=sid)throw new UnauthorizedAccessException("Elevation used a different Windows account. Start from an administrator's own session so the correct user data and MSIX profile are protected.");
                return sid;
            }
        }
    }
}
