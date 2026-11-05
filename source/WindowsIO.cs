using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SlicerCleaner
{
    public static class WindowsPath
    {
        public static string IO(string ordinary) { return @"\\?\" + PathRules.Normalize(ordinary); }
        public static string Ordinary(string internalPath)
        { return internalPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? internalPath.Substring(4) : internalPath; }
    }

    public class SafeFileStream : System.IO.FileStream
    {
        private static Microsoft.Win32.SafeHandles.SafeFileHandle StreamHandle(string path,FileMode mode,FileAccess access,FileShare share){
            RuntimeIsolation.RequireProductionAccess();var privileged=NativeFiles.OpenStream(path,mode,access,share);if(privileged!=null)return privileged;
            return OpenOutput(WindowsPath.IO(path),mode,access,share);
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sa,uint creation,uint flags,IntPtr template);
        private static Microsoft.Win32.SafeHandles.SafeFileHandle OpenOutput(string path,FileMode mode,FileAccess access,FileShare share){
            uint creation=mode==FileMode.CreateNew?1u:mode==FileMode.Create?2u:mode==FileMode.Open?3u:0u;if(creation==0)throw new IOException("Unsupported guarded stream mode.");
            uint desired=(access==FileAccess.Read?0x80000000u:access==FileAccess.Write?0x40000000u:0xc0000000u);
            var h=CreateFile(path,desired,(uint)share,IntPtr.Zero,creation,0x00200000u,IntPtr.Zero);if(h.IsInvalid){int error=System.Runtime.InteropServices.Marshal.GetLastWin32Error();h.Dispose();throw new System.ComponentModel.Win32Exception(error);}return h;
        }
        public SafeFileStream(string path, FileMode mode, FileAccess access) : base(StreamHandle(path,mode,access,FileShare.None),access) { }
        public SafeFileStream(string path, FileMode mode, FileAccess access, FileShare share) : base(StreamHandle(path,mode,access,share),access) { }
    }

    public static class SafeFile
    {
        public static bool Exists(string path) { RuntimeIsolation.RequireProductionAccess(); return System.IO.File.Exists(WindowsPath.IO(path)); }
        public static FileAttributes GetAttributes(string path) { RuntimeIsolation.RequireProductionAccess(); return NativeFiles.Attributes(path); }
        public static void SetAttributes(string path, FileAttributes attrs) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.SetAttributes(WindowsPath.IO(path), attrs); }
        public static void Delete(string path) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.Delete(WindowsPath.IO(path)); }
        public static void Move(string source, string destination) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.Move(WindowsPath.IO(source), WindowsPath.IO(destination)); }
        public static string ReadAllText(string path) { RuntimeIsolation.RequireProductionAccess(); return System.IO.File.ReadAllText(WindowsPath.IO(path)); }
        public static byte[] ReadAllBytes(string path) { RuntimeIsolation.RequireProductionAccess(); return System.IO.File.ReadAllBytes(WindowsPath.IO(path)); }
        public static void WriteAllText(string path, string text) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.WriteAllText(WindowsPath.IO(path), text); }
        public static void WriteAllText(string path, string text, Encoding encoding) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.WriteAllText(WindowsPath.IO(path), text, encoding); }
        public static void WriteAllBytes(string path, byte[] bytes) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.WriteAllBytes(WindowsPath.IO(path), bytes); }
        public static void WriteAllLines(string path, string[] lines) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.WriteAllLines(WindowsPath.IO(path), lines); }
        public static SafeFileStream OpenRead(string path) { RuntimeIsolation.RequireProductionAccess(); return new SafeFileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        public static DateTime GetLastWriteTimeUtc(string path) { RuntimeIsolation.RequireProductionAccess(); return System.IO.File.GetLastWriteTimeUtc(WindowsPath.IO(path)); }
        public static void SetLastWriteTimeUtc(string path, DateTime value) { RuntimeIsolation.RequireProductionAccess(); System.IO.File.SetLastWriteTimeUtc(WindowsPath.IO(path), value); }
    }

    public static class SafeDirectory
    {
        public static bool Exists(string path) { RuntimeIsolation.RequireProductionAccess(); return System.IO.Directory.Exists(WindowsPath.IO(path)); }
        public static DirectoryInfo CreateDirectory(string path) { RuntimeIsolation.RequireProductionAccess(); return System.IO.Directory.CreateDirectory(WindowsPath.IO(path)); }
        public static DirectoryInfo GetParent(string path)
        {
            path = PathRules.Normalize(path);
            if (path.Length <= 3) return null;
            string parent = Path.GetDirectoryName(path);
            return String.IsNullOrEmpty(parent) ? null : new DirectoryInfo(parent);
        }
        public static IEnumerable<string> EnumerateFileSystemEntries(string path)
        { RuntimeIsolation.RequireProductionAccess(); return NativeFiles.Enumerate(path); }
        public static string[] GetFileSystemEntries(string path) { return EnumerateFileSystemEntries(path).ToArray(); }
        public static string[] GetFiles(string path, string pattern) { return GetFiles(path, pattern, SearchOption.TopDirectoryOnly); }
        public static string[] GetFiles(string path, string pattern, SearchOption option)
        {
            if (option != SearchOption.TopDirectoryOnly) throw new IOException("Recursive wildcard enumeration is not supported.");
            RuntimeIsolation.RequireProductionAccess(); return System.IO.Directory.GetFiles(WindowsPath.IO(path), pattern, option).Select(WindowsPath.Ordinary).ToArray();
        }
        public static void Move(string source, string destination) { RuntimeIsolation.RequireProductionAccess(); System.IO.Directory.Move(WindowsPath.IO(source), WindowsPath.IO(destination)); }
        public static void Delete(string path, bool recursive)
        {
            if (recursive) throw new IOException("Recursive directory deletion is forbidden.");
            RuntimeIsolation.RequireProductionAccess(); System.IO.Directory.Delete(WindowsPath.IO(path), false);
        }
    }
}
