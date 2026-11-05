using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace SlicerCleaner
{
    internal static partial class NativeFiles
    {
        [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public long Creation,Access,Write,Change;public uint Attributes; }
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle,int kind,IntPtr buffer,uint bytes);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,ref BasicInfo info,uint bytes);
        [StructLayout(LayoutKind.Sequential)] private struct DispositionEx {public uint Flags;}
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,ref DispositionEx info,uint bytes);
        private static void UnlinkSharedFile(SafeFileHandle handle){
            RuntimeIsolation.RequireProductionAccess();

            DispositionEx info=new DispositionEx{Flags=1u|2u|16u};
            if(!SetFileInformationByHandle(handle,21,ref info,(uint)Marshal.SizeOf(typeof(DispositionEx))))throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows could not unlink this reviewed shared-file name; other aliases were preserved.");
        }
        private static void ForceDisposition(SafeFileHandle handle){
            RuntimeIsolation.RequireProductionAccess();ByHandleInfo info;if(!GetFileInformationByHandle(handle,out info))throw new Win32Exception(Marshal.GetLastWin32Error());
            uint old=info.Attributes;uint cleared=old&~7u;bool changed=(old&7u)!=0;
            if(changed){BasicInfo b=new BasicInfo{Attributes=cleared==0?128u:cleared};if(!SetFileInformationByHandle(handle,0,ref b,(uint)Marshal.SizeOf(typeof(BasicInfo))))throw new Win32Exception(Marshal.GetLastWin32Error());}
            Disposition d=new Disposition{Delete=true};if(SetFileInformationByHandle(handle,4,ref d,(uint)Marshal.SizeOf(typeof(Disposition))))return;
            int error=Marshal.GetLastWin32Error();
            if(changed){BasicInfo restore=new BasicInfo{Attributes=old};if(!SetFileInformationByHandle(handle,0,ref restore,(uint)Marshal.SizeOf(typeof(BasicInfo))))throw new IOException("Delete failed and original attributes could not be restored (Windows error "+error+").");}
            throw new Win32Exception(error);
        }
        internal static SafeFileHandle OpenStream(string path,FileMode mode,FileAccess access,FileShare share){
            RuntimeIsolation.RequireProductionAccess();
            if(mode!=FileMode.Open||access!=FileAccess.Read)return null;
            using(new WindowsPrivilege("SeBackupPrivilege")){
                SafeFileHandle h=CreateFile(WindowsPath.IO(path),0x80000000u,(uint)share,IntPtr.Zero,3,0x02200000u,IntPtr.Zero);
                if(h.IsInvalid){int error=Marshal.GetLastWin32Error();h.Dispose();throw new Win32Exception(error);}return h;
            }
        }
        internal static FileStamp SnapshotIdentity(string path,bool directory){
            RuntimeIsolation.RequireProductionAccess();using(new WindowsPrivilege("SeBackupPrivilege"))using(SafeFileHandle h=CreateFile(WindowsPath.IO(path),128,7,IntPtr.Zero,3,0x02200000u,IntPtr.Zero)){
                if(h.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());FileStamp stamp=Inspect(h,path);if(stamp.Directory!=directory)throw new IOException("Identity type changed.");return stamp;
            }
        }
        internal static FileAttributes Attributes(string path){
            RuntimeIsolation.RequireProductionAccess();using(new WindowsPrivilege("SeBackupPrivilege")){
                using(SafeFileHandle h=CreateFile(WindowsPath.IO(path),128,7,IntPtr.Zero,3,0x02200000u,IntPtr.Zero)){
                    if(h.IsInvalid){int error=Marshal.GetLastWin32Error();if(error==2)throw new FileNotFoundException("File not found",path);if(error==3)throw new DirectoryNotFoundException();throw new Win32Exception(error);}
                    ByHandleInfo info;if(!GetFileInformationByHandle(h,out info))throw new Win32Exception(Marshal.GetLastWin32Error());return (FileAttributes)info.Attributes;
                }
            }
        }

        internal static IEnumerable<string> Enumerate(string directory){
            RuntimeIsolation.RequireProductionAccess();
            using(SafeFileHandle handle=Open(directory,true,false))return EnumerateHandle(handle,directory);
        }
        private static IEnumerable<string> EnumerateHandle(SafeFileHandle handle,string directory){
                List<string> paths=new List<string>();if(!Inspect(handle,directory).Directory)throw new IOException("Not a directory.");
                IntPtr buffer=Marshal.AllocHGlobal(65536);
                try{
                    while(true){
                        if(!GetFileInformationByHandleEx(handle,10,buffer,65536)){int error=Marshal.GetLastWin32Error();if(error==18)break;throw new Win32Exception(error);}
                        byte[] bytes=new byte[65536];Marshal.Copy(buffer,bytes,0,bytes.Length);
                        paths.AddRange(DirectoryRecordParser.Parse(bytes,directory));
                        if(paths.Count>200000)throw new IOException("Directory entry safety limit reached.");
                    }
                }finally{Marshal.FreeHGlobal(buffer);}
            return paths;
        }
    }
}
