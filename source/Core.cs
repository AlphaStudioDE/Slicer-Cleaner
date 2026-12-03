using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using File = SlicerCleaner.SafeFile;
using Directory = SlicerCleaner.SafeDirectory;
using FileStream = SlicerCleaner.SafeFileStream;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Globalization;
using Microsoft.Win32.SafeHandles;

namespace SlicerCleaner
{
    public enum RootKind { Data, Temporary, Installation, Shortcut, ManagedPayload }

    public sealed class RootTarget
    {
        public string Path;
        public string Evidence;
        public Product Product;
        public string ShortcutProofHash;
        public DataLocation DataRule;
        public ManagedPackage Package;
        public string[] VerifiedApplications = new string[0];
        public readonly List<EvidenceFile> AutomaticProof = new List<EvidenceFile>();
        public bool UserConfirmedData;
        public RootKind Kind;
        public bool SingleFile;
        public FileStamp Identity;
        public bool Existed;
        public bool Complete;
        public bool RetryAfterRestart;
        public bool Enabled = true;
        public readonly List<DirectoryStamp> Directories = new List<DirectoryStamp>();
        internal RootTarget FreshScanTarget(){
            RootTarget copy=new RootTarget{Path=Path,Product=Product,Evidence=Evidence,ShortcutProofHash=ShortcutProofHash,DataRule=DataRule,Package=Package,VerifiedApplications=(string[])VerifiedApplications.Clone(),UserConfirmedData=UserConfirmedData,Kind=Kind,SingleFile=SingleFile,Enabled=Enabled};
            copy.AutomaticProof.AddRange(AutomaticProof);return copy;
        }
    }

    public sealed class DirectoryStamp
    {
        public string Path;
        public FileStamp Identity;
    }

    public sealed class PlanItem
    {
        public RootTarget Root;
        public string Path;
        public string Reason;
        public bool Remove;
        public bool IsDirectory;
        public FileStamp Stamp;
        internal ModelGroup ModelGroup;
        public bool Eligible { get { return Remove && Root.Complete && Root.Enabled; } }
        public long Bytes { get { return Stamp == null ? 0 : Stamp.Length; } }
    }

    public sealed class CleanupPlan
    {
        public readonly List<RootTarget> Roots = new List<RootTarget>();
        public readonly List<PlanItem> Items = new List<PlanItem>();
        public readonly List<Registration> Registrations = new List<Registration>();
        public readonly List<string> Notes = new List<string>();
        public DateTime CreatedUtc = DateTime.UtcNow;
        public bool Consumed;
        public ExecutionScope Scope;
        internal int ScannedDirectories;
        public Product Product;
        public readonly List<ManagedPackage> ManagedPackages=new List<ManagedPackage>();
        internal ModelArchiveReceipt SavedModels;
        internal PresetArchive SavedPresets;
        internal readonly List<DeferredSaved> SavedRecovery=new List<DeferredSaved>();
        internal readonly List<RegistrationWitness> ProductRegistrations=new List<RegistrationWitness>();internal bool ProductRegistrationsCaptured;
        private string ProductRegistrationsSeal;
        private string ManagedBinding;
        public void AssertManaged(){if(ManagedBinding!=AuthorizationBindings.Packages(ManagedPackages))throw new IOException("Managed package authorization changed; review again.");}
        private readonly Dictionary<RootTarget, string> Authorizations = new Dictionary<RootTarget, string>();
        private readonly Dictionary<PlanItem,bool> ReviewedRemoval=new Dictionary<PlanItem,bool>();
        private readonly Dictionary<PlanItem,string> ItemBindings=new Dictionary<PlanItem,string>();
        private readonly Dictionary<RootTarget,string> DirectoryBindings=new Dictionary<RootTarget,string>();
        private static string DirectoryBinding(RootTarget root){using(SHA256 hash=SHA256.Create()){
            using(CryptoStream output=new CryptoStream(Stream.Null,hash,CryptoStreamMode.Write))using(StreamWriter writer=new StreamWriter(output,new UTF8Encoding(false))){foreach(DirectoryStamp d in root.Directories){FileStamp s=d.Identity;writer.WriteLine(PathRules.Normalize(d.Path));writer.WriteLine(s==null?"null":s.Volume+"|"+s.IndexHigh+"|"+s.IndexLow+"|"+s.CreatedHigh+"|"+s.CreatedLow+"|"+s.Directory);}}
            return Convert.ToBase64String(hash.Hash);
        }}
        private string ItemBinding(PlanItem item){return AuthorizationBindings.Item(Roots.IndexOf(item.Root),item);}
        public void AssertItems(){if(ProductRegistrationsSeal!=SafetyChecks.ProductRegistrationsBinding(this))throw new IOException("Reviewed product-version ownership changed; review again.");if(ItemBindings.Count!=Items.Count||DirectoryBindings.Count!=Roots.Count)throw new IOException("Reviewed file set changed; review again.");foreach(RootTarget root in Roots){string digest;if(!DirectoryBindings.TryGetValue(root,out digest)||digest!=DirectoryBinding(root))throw new IOException("Reviewed directory authorization changed; review again.");}foreach(PlanItem item in Items){string binding;bool remove;if(!ItemBindings.TryGetValue(item,out binding)||binding!=ItemBinding(item)||!ReviewedRemoval.TryGetValue(item,out remove)||!remove&&item.Remove)throw new IOException("Reviewed file authorization changed; review again.");}}
        public bool ExplicitlyKept(PlanItem item){bool original;return ReviewedRemoval.TryGetValue(item,out original)&&original&&!item.Remove;}
        private string RootBinding(RootTarget root) {return AuthorizationBindings.Root(root);}
        public void Seal() { CreatedUtc = DateTime.UtcNow;ProductRegistrationsSeal=SafetyChecks.ProductRegistrationsBinding(this);Authorizations.Clear();ReviewedRemoval.Clear();ItemBindings.Clear();DirectoryBindings.Clear();foreach(PlanItem item in Items){ReviewedRemoval.Add(item,item.Remove);ItemBindings.Add(item,ItemBinding(item));} ManagedBinding=AuthorizationBindings.Packages(ManagedPackages);foreach (RootTarget root in Roots){DirectoryBindings.Add(root,DirectoryBinding(root));Authorizations.Add(root, RootBinding(root));} }
        public void AssertAuthorized(RootTarget root) {
            string binding;
            if (Product == null || root.Product != Product || !Authorizations.TryGetValue(root, out binding) || binding != RootBinding(root))
                throw new IOException("Cleanup target authorization changed. Review a new plan.");
        }
        public int RemoveCount { get { return Items.Count(x => x.Eligible); } }
        public int KeepCount { get { return Items.Count(x => !x.Eligible); } }
        public long RemoveBytes { get { return Items.Where(x => x.Eligible).Sum(x => x.Bytes); } }
    }

    public static class PathRules
    {
        public static string Normalize(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 3 || path[1] != ':' ||
                !Char.IsLetter(path[0]) || (path[2] != '\\' && path[2] != '/') ||
                path.IndexOf(':', 2) >= 0 || path.IndexOf('*') >= 0 || path.IndexOf('?') >= 0)
                throw new IOException("Only ordinary local drive paths are supported.");
            foreach (string part in path.Replace('/', '\\').Substring(3).Split('\\'))
                if (part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.Any(c => c < 32 || "<>\"|".IndexOf(c) >= 0) ||
                    System.Text.RegularExpressions.Regex.IsMatch(part, @"^(?:CON|PRN|AUX|NUL|COM[1-9\u00b9\u00b2\u00b3]|LPT[1-9\u00b9\u00b2\u00b3])(?:\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    throw new IOException("Ambiguous path component.");
            string result = System.IO.Path.GetFullPath(path).TrimEnd('\\');
            return result.Length == 2 ? result + "\\" : result;
        }

        public static bool Same(string a, string b)
        { return String.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase); }

        public static bool Within(string child, string root)
        {
            child = Normalize(child); root = Normalize(root);
            return String.Equals(child, root, StringComparison.OrdinalIgnoreCase) ||
                child.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public static void AssertNotManagedApplicationPayload(string path)
        {
            string[] components = Normalize(path).Split('\\');
            if (components.Any(c => c.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase) || c.Equals("Package Cache", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Managed application/installer payload is not a direct cleanup target. Clean its user data instead; uninstall the package through Windows.");
        }

        public static void AssertRoot(string path)
        {
            RuntimeIsolation.RequireProductionAccess();
            path = Normalize(path);
            if (path.Length <= 3) throw new IOException("A drive root cannot be a cleanup target.");
            AssertNotManagedApplicationPayload(path);
            DriveType drive = new DriveInfo(System.IO.Path.GetPathRoot(path)).DriveType;
            if (drive != DriveType.Fixed && drive != DriveType.Removable && drive != DriveType.Ram)
                throw new IOException("Cleanup supports local fixed/removable drives only.");
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!String.IsNullOrEmpty(windows) && Within(path, windows))
                throw new IOException("Windows system directories are not cleanup targets.");
            Environment.SpecialFolder[] blocked = {
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.Programs,
                Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.CommonDesktopDirectory
            };
            foreach (Environment.SpecialFolder special in blocked)
            {
                string value = Environment.GetFolderPath(special);
                if (!String.IsNullOrEmpty(value) && Within(value, path))
                    throw new IOException("A general Windows/user folder cannot be a cleanup target.");
            }
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!String.IsNullOrEmpty(profile) && Same(path, System.IO.Path.Combine(profile, "Downloads")))
                throw new IOException("Downloads cannot be a cleanup target.");
            if (Same(path, System.IO.Path.GetTempPath())) throw new IOException("The whole Temp folder cannot be cleaned.");
            string internalRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"SlicerCleaner");
            if(Within(path,internalRoot)||Within(internalRoot,path))throw new IOException("Slicer Cleaner continuation storage cannot be a cleanup target.");
            string self = Process.GetCurrentProcess().MainModule.FileName;
            if (Within(self, path)) throw new IOException("Move the cleaner outside the folder you want to clean.");
            AssertNoLinks(path);
        }

        public static void AssertNoLinks(string path)
        {
            RuntimeIsolation.RequireProductionAccess();
            string current = Normalize(path);
            while (!String.IsNullOrEmpty(current))
            {
                try
                {
                    FileAttributes attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Links, junctions and cloud placeholders are skipped: " + current);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                DirectoryInfo parent = Directory.GetParent(current);
                current = parent == null ? null : parent.FullName;
            }
        }
    }

    public static class Preservation
    {

        public const string ModelExtensions = "3mf stl obj amf step stp stpz stepz iges igs ply off gltf glb fbx 3ds blend scad dxf dwg dae 3dm max ma mb lwo lws c4d skp fcstd brep brp sldprt sldasm slddrw prt asm f3d f3z fusion sat sab x_t x_b xmt_txt xmt_bin vdb vox usdz usd usda usdc wrl vrml u3d mesh nrrd nrrd5 mtl 3dxml 3dmanufacturing 3dmodel gcode gco g gc bgcode bcode x3g gx zcode uf2 ctb cbddlp cws prz fdg qdx fhd wow slc svgx pws pw0 photon photons pwmo pwms pwmx pwma pwsz pwmb phz pht cxdlp cxdlpv4 ctbx goo lgs lgs30 lgs120 lgs4k lgs8k lgs16k lyt lys lychee chitu chitubox chituboxpro photonworkshop form print zcodex zc3d makerbot thing s3d factory mcx mattercontrol gfp gx3d up3 ups task slice sl1 sl1s cwsp vdt tango vda magics mgx nfp netfabb sls job bff bfb hvs h5 nc cnc tap crv crv3d 3dox cubproj idea data3d bip m3d mqproj vlr vrj qjob zjob resin 3w nkg nxa sli cli cls ssl slm ngc s3g b9l b9j uvj uvdlp ctp ctbproj pwx dlp dl2p pmx2 pwsq px6s pm3 pm3n pm3m pm4m pm4u pm3r pm5 pm5s pwc pm7 pm7m pp1 pp1m jxs mdlp gr1 n4 n7 qdt osla osf svg snap3dp snaplzr snapcnc luban 3dp 3dsprint 3dsp stop bak nmk stm i3dp acku ibf sspf sspfz scode zprj zslr fpp cx3d zcodex2 kmz lua rvwj fcode nxs 3dprint ctl zpr zbd mjpddd sladdd bpz bpf ctm xmlddd model catpart catproduct f4x rpproj 3cp vxd vxp ast asat asab cgr catdrawing ipt iam jt psm xcgm exp session sbf";
        private static readonly HashSet<string> Protected = new HashSet<string>(ModelExtensions.Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> DataExtensions = new HashSet<string>((
            ".json .conf .config .ini .cfg .log .db .sqlite .sqlite3 .db-shm .db-wal .sqlite-shm .sqlite-wal " +
            ".cache .tmp .temp .bak .lock .journal .old .dll .dmp .dat .bin .ldb .leveldb .cfgx .fff .fdm_material .curaprofile .curamaterial").Split(' '), StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> InstallExtensions = new HashSet<string>((
            ".exe .dll .pdb .pak .dat .bin .mo .po .pot .png .jpg .jpeg .webp .svg .ico .bmp .gif " +
            ".ttf .otf .woff .woff2 .html .htm .css .js .mjs .map .wasm .vert .frag .glsl .xml .csv .wav .mp3 .qml .qm .qss .rcc .qrc .pyd .py .pyc .pyo .so .a .lib .sh .cmd .bat .ps1").Split(' '), StringComparer.OrdinalIgnoreCase);

        public static string KeepReason(string fullPath, string root)
        {
            if (!PathRules.Within(fullPath, root)) throw new IOException("Preservation path is outside its root.");
            string relative = PathRules.Normalize(fullPath).Substring(PathRules.Normalize(root).Length).TrimStart('\\');
            foreach (string component in relative.Split('\\'))
            {
                string reason=KeepFilenameReason(component);if(reason!=null)return reason;
            }
            return null;
        }
        internal static string KeepFilenameReason(string name){
            if(name.Any(c=>Char.GetUnicodeCategory(c)==UnicodeCategory.Format))return "Invisible/bidirectional filename characters preserved";
            foreach(string token in name.Normalize(NormalizationForm.FormKC).Split('.').Skip(1))if(IsProtectedToken(token))return "Protected model/project/G-code/archive format";
            return null;
        }

        private static bool IsProtectedToken(string token)
        {
            token = token.Normalize(NormalizationForm.FormKC);
            if (Protected.Contains(token.TrimEnd('~'))) return true;
            return System.Text.RegularExpressions.Regex.IsMatch(token, @"^(?:blend|fcstd|3mf|stl|obj|step|stp|sldprt|sldasm)\d+~?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        public static bool CanRemove(string path, RootKind kind)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (kind == RootKind.Shortcut) return ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
            if (System.IO.Path.GetFileName(path).Equals(".orcaslicer_machine_id", StringComparison.OrdinalIgnoreCase)) return true;
            if (DataExtensions.Contains(ext)) return true;
            string name = System.IO.Path.GetFileName(path);
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"\.log\.\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            if (kind == RootKind.Installation)
            {
                if (InstallExtensions.Contains(ext)) return true;
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^(LICENSE|COPYING|NOTICE|README)(\.[a-z0-9_-]+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            }
            return false;
        }
    }

    public sealed class FileStamp
    {
        public uint Volume, IndexHigh, IndexLow, WriteHigh, WriteLow,CreatedHigh,CreatedLow;
        public long Length;
        public uint Links;
        public string Hash;
        public bool Directory;
        public bool SameIdentity(FileStamp other)
        { return other != null && Volume == other.Volume && IndexHigh == other.IndexHigh && IndexLow == other.IndexLow && CreatedHigh==other.CreatedHigh && CreatedLow==other.CreatedLow && Directory==other.Directory; }
        public bool SameFile(FileStamp other)
        { return SameIdentity(other) && Length == other.Length && WriteHigh == other.WriteHigh && WriteLow == other.WriteLow && Links == other.Links; }
    }

    internal static partial class NativeFiles
    {
        [StructLayout(LayoutKind.Sequential)] private struct FileTime { public uint Low, High; }
        [StructLayout(LayoutKind.Sequential)] private struct ByHandleInfo
        {
            public uint Attributes; public FileTime Creation, Access, Write; public uint Volume;
            public uint SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Disposition
        { [MarshalAs(UnmanagedType.U1)] public bool Delete; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr sa, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleInfo info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref Disposition info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle handle, byte[] buffer, uint count, out uint read, IntPtr overlapped);

        private static SafeFileHandle Open(string path, bool directory, bool delete)
        {
            RuntimeIsolation.RequireProductionAccess();

            uint access = 0x81u | (delete ? 0x10100u : 0u);

            using(new WindowsPrivilege(delete ? new[]{"SeBackupPrivilege","SeRestorePrivilege"} : new[]{"SeBackupPrivilege"})) {
                SafeFileHandle handle = CreateFile(WindowsPath.IO(path), access, directory ? 3u : 1u, IntPtr.Zero, 3, 0x02200000u, IntPtr.Zero);
                if (handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error); }
                return handle;
            }
        }

        private static FileStamp Inspect(SafeFileHandle handle, string expected)
        {
            ByHandleInfo info;
            if (!GetFileInformationByHandle(handle, out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0) throw new IOException("Reparse point skipped.");
            if (info.IndexHigh == 0 && info.IndexLow == 0) throw new IOException("The filesystem did not provide a stable file identity.");
            StringBuilder path = new StringBuilder(32768);
            uint result = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, 0);
            if (result == 0 || result >= path.Capacity) throw new IOException("Could not verify final file path.");
            string actual = path.ToString();
            if (actual.StartsWith(@"\\?\", StringComparison.Ordinal)) actual = actual.Substring(4);
            if (!PathRules.Same(actual, expected)) throw new IOException("Resolved path differs from planned path.");
            return new FileStamp {
                Volume = info.Volume, IndexHigh = info.IndexHigh, IndexLow = info.IndexLow,
                WriteHigh = info.Write.High, WriteLow = info.Write.Low,CreatedHigh=info.Creation.High,CreatedLow=info.Creation.Low, Links = info.Links,
                Length = ((long)info.SizeHigh << 32) | info.SizeLow, Directory = (info.Attributes & (uint)FileAttributes.Directory) != 0
            };
        }

        public static FileStamp Snapshot(string path, bool directory)
        {
            using (SafeFileHandle handle = Open(path, directory, false))
            {
                FileStamp stamp = Inspect(handle, path);
                if (stamp.Directory != directory) throw new IOException("File/directory type differs from the planned type.");
                return stamp;
            }
        }

        internal sealed class DirectoryChainLease : IDisposable
        {
            private readonly List<SafeFileHandle> Handles = new List<SafeFileHandle>();
            public DirectoryChainLease(string directory)
            {
                List<string> parents = new List<string>();
                for (string path = PathRules.Normalize(directory); path != null; )
                {
                    parents.Add(path);
                    DirectoryInfo parent = Directory.GetParent(path); path = parent == null ? null : parent.FullName;
                }
                try
                {
                    foreach (string path in parents.AsEnumerable().Reverse())
                    {
                        SafeFileHandle handle = Open(path, true, false); Handles.Add(handle);
                        if (!Inspect(handle, path).Directory) throw new IOException("A path ancestor is not a directory.");
                    }
                }
                catch { Dispose(); throw; }
            }
            public void Dispose()
            { for (int i = Handles.Count - 1; i >= 0; i--) Handles[i].Dispose(); Handles.Clear(); }
        }

        public static bool Exists(string path, bool directory)
        {
            try
            {
                bool isDirectory = (File.GetAttributes(path) & FileAttributes.Directory) != 0;
                if (isDirectory != directory) throw new IOException("Target type changed or is not as expected: " + path);
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        internal static string ModelSignatureReason(byte[] header, int count, long length)
        {
            int read = count;
            if (read >= 4 && ((header[0] == 0xFF && header[1] == 0xFE && header[2] == 0 && header[3] == 0) || (header[0] == 0 && header[1] == 0 && header[2] == 0xFE && header[3] == 0xFF))) return "UTF-32 content preserved for manual review";
            if (read >= 4 && header[0] == 0x50 && header[1] == 0x4B &&
                ((header[2] == 3 && header[3] == 4) || (header[2] == 5 && header[3] == 6) || (header[2] == 7 && header[3] == 8)))
                return "ZIP/3MF container signature preserved, even with another extension";
            if (read >= 3 && ((header[0] == 0x1F && header[1] == 0x8B) ||
                (header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC) ||
                (header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72) ||
                (header[0] == 0x42 && header[1] == 0x5A && header[2] == 0x68)))
                return "Compressed archive signature preserved";
            if (read >= 84)
            {
                uint triangles = BitConverter.ToUInt32(header, 80);
                if (84L + 50L * triangles == length) return "Binary STL signature preserved";
            }
            if (read >= 4 && header[0] == 0x67 && header[1] == 0x6C && header[2] == 0x54 && header[3] == 0x46)
                return "Binary glTF model signature preserved";
            if (read >= 4 && header[0] == 0x47 && header[1] == 0x43 && header[2] == 0x44 && header[3] == 0x45)
                return "Binary G-code signature preserved";
            if (read >= 4 && header[0] == 0x28 && header[1] == 0xB5 && header[2] == 0x2F && header[3] == 0xFD)
                return "Zstandard archive signature preserved";
            if (read >= 6 && header[0] == 0xFD && header[1] == 0x37 && header[2] == 0x7A && header[3] == 0x58 && header[4] == 0x5A && header[5] == 0)
                return "XZ archive signature preserved";
            if (read >= 8 && header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0 && header[4] == 0xA1 && header[5] == 0xB1 && header[6] == 0x1A && header[7] == 0xE1)
                return "Compound document/CAD container signature preserved";
            if (read >= 6 && header[0] == 0x41 && header[1] == 0x43 && header[2] == 0x31 && header[3] == 0x30 && header[4] >= 0x30 && header[4] <= 0x39 && header[5] >= 0x30 && header[5] <= 0x39)
                return "DWG drawing signature preserved";
            if (read >= 262 && Encoding.ASCII.GetString(header, 257, 5) == "ustar") return "TAR archive signature preserved";
            string text = Encoding.UTF8.GetString(header, 0, read).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (text.StartsWith("ISO-10303-21;", StringComparison.OrdinalIgnoreCase)) return "STEP model signature preserved";
            if (text.StartsWith("solid", StringComparison.OrdinalIgnoreCase) && text.IndexOf("facet normal", StringComparison.OrdinalIgnoreCase) >= 0)
                return "ASCII STL signature preserved";
            if (text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) &&
                (text.IndexOf("<model", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("<amf", StringComparison.OrdinalIgnoreCase) >= 0))
                return "XML model signature preserved";
            if (text.StartsWith("ply", StringComparison.OrdinalIgnoreCase) && text.IndexOf("element vertex", StringComparison.OrdinalIgnoreCase) >= 0)
                return "PLY model signature preserved";
            if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(?m)^v[ \t]+[-+\d.]" ) &&
                System.Text.RegularExpressions.Regex.IsMatch(text, @"(?m)^f[ \t]+\d")) return "OBJ model signature preserved";
            if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(?im)^[ \t]*(?:N\d{1,12}[ \t]+)?[GM](?:0?[012389]|2[0189]|9[012]|10[49]|1[49]0)(?:[ \t]|[XYZEFSP])"))
                return "G-code signature preserved";
            if (text.StartsWith("{", StringComparison.Ordinal) &&
                ((text.Contains("\"asset\"") && (text.Contains("\"meshes\"") || text.Contains("\"scenes\""))) ||
                 (text.Contains("\"metadata\"") && (text.Contains("\"vertices\"") || text.Contains("\"geometries\"")))))
                return "JSON model signature preserved";
            return null;
        }

        private static string ReadContent(SafeFileHandle handle, FileStamp stamp, CancellationToken cancellation, out string reason, bool preserveOpaque = false, bool fingerprintOnly = false)
        {
            return InspectContent(delegate(byte[] buffer) {
                uint read;
                if (!ReadFile(handle, buffer, (uint)buffer.Length, out read, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
                return (int)read;
            }, stamp, cancellation, out reason, preserveOpaque, fingerprintOnly);
        }

        internal static string InspectContent(Func<byte[], int> readBlock, FileStamp stamp, CancellationToken cancellation, out string reason, bool preserveOpaque = false, bool fingerprintOnly = false)
        {
            reason = null;
            if (!fingerprintOnly && stamp.Length > 512L * 1024 * 1024) { reason = "File over 512 MB preserved for manual review"; return null; }
            using (SHA256 hash = SHA256.Create())
            {
                byte[] block = new byte[65536];
                bool first = true;
                long totalRead = 0;
                ModelTextDetector textDetector = null;
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int read = readBlock(block);
                    totalRead += read;
                    if (totalRead > stamp.Length) throw new IOException("Read exceeded the verified file length.");
                    if (first)
                    {
                        reason = fingerprintOnly ? null : ModelSignatureReason(block, (int)read, stamp.Length);
                        if (reason != null) return null;
                        textDetector = fingerprintOnly ? null : ModelTextDetector.Create(block, (int)read, preserveOpaque);
                        if (preserveOpaque && textDetector == null && read > 0) { reason = "Opaque binary data preserved: may contain embedded models/projects"; return null; }
                        first = false;
                    }
                    if (read == 0) {
                        if (textDetector != null) { try { reason = textDetector.Finish(); } catch (DecoderFallbackException) { reason = "Incomplete/opaque text encoding preserved"; } if (reason != null) return null; }
                        break;
                    }
                    if (textDetector != null)
                    {
                        try { reason = textDetector.Feed(block, (int)read); } catch (DecoderFallbackException) { reason = "Non-text/opaque data preserved"; return null; }
                        if (reason != null) return null;
                    }
                    hash.TransformBlock(block, 0, (int)read, block, 0);
                }
                if (totalRead != stamp.Length) throw new IOException("Incomplete file fingerprint; preserved.");
                hash.TransformFinalBlock(new byte[0], 0, 0);
                return Convert.ToBase64String(hash.Hash);
            }
        }

        public static FileStamp SnapshotContent(string path, CancellationToken cancellation, out string reason, bool preserveOpaque = false, bool fingerprintOnly = false)
        {
            using (SafeFileHandle handle = Open(path, false, false))
            {
                FileStamp stamp = Inspect(handle, path);
                reason = stamp.Links != 1 ? "Hard-linked file preserved" : null;
                if (reason == null) stamp.Hash = ReadContent(handle, stamp, cancellation, out reason, preserveOpaque, fingerprintOnly);
                if (!stamp.SameFile(Inspect(handle, path))) throw new IOException("File changed while scanning.");
                return stamp;
            }
        }

        public static FileStamp FingerprintForCopy(string path,CancellationToken cancellation){
            RuntimeIsolation.RequireProductionAccess();PathRules.AssertNoLinks(path);
            using(SafeFileHandle handle=Open(path,false,false)){
                FileStamp stamp=Inspect(handle,path);if(stamp.Directory||stamp.Links<1)throw new IOException("Invalid model copy source.");
                string reason;stamp.Hash=ReadContent(handle,stamp,cancellation,out reason,false,true);
                if(reason!=null||String.IsNullOrEmpty(stamp.Hash)||!stamp.SameFile(Inspect(handle,path)))throw new IOException("Model changed or could not be fingerprinted for copying: "+path);
                return stamp;
            }
        }
        public static void DeleteVerified(PlanItem item, ExecutionScope scope, CancellationToken cancellation)
        {
            RuntimeIsolation.RequireProductionAccess();
            if (item.IsDirectory || !item.Remove || item.Stamp == null) throw new IOException("Not a planned file removal.");
            scope.AssertTarget(item.Root.Path); scope.AssertPath(item.Path);
            if (!PathRules.Within(item.Path, item.Root.Path) || (!item.Root.SingleFile && PathRules.Same(item.Path, item.Root.Path))) throw new IOException("File outside cleanup root.");
            if (OwnedCleanupPolicy.KeepReason(item.Path, item.Root, false) != null || !OwnedCleanupPolicy.CanRemove(item.Path, item.Root))
                throw new IOException("Preservation policy rejected this file.");
            PathRules.AssertNoLinks(item.Path);
            string lockedRoot = item.Root.SingleFile ? System.IO.Path.GetDirectoryName(item.Root.Path) : item.Root.Path;
            using (DirectoryChainLease lease = new DirectoryChainLease(lockedRoot))
            {
            scope.AssertTarget(item.Root.Path); scope.AssertPath(item.Path);
            if (!item.Root.Identity.SameIdentity(Snapshot(item.Root.Path, !item.Root.SingleFile))) throw new IOException("Cleanup root changed since scan.");
            using (SafeFileHandle handle = Open(item.Path, false, true))
            {
                FileStamp current = Inspect(handle, item.Path);
                if (current.Directory) throw new IOException("A file was replaced by a directory.");
                if (current.Links < 1) throw new IOException("Invalid file link count.");
                if (!scope.DeletionStampMatches(item.Stamp,current)) throw new IOException("File changed since scan; scan again.");
                string signature;
                string contentHash = ReadContent(handle, current, cancellation, out signature, false, true);
                if (signature != null) throw new IOException(signature);
                if (String.IsNullOrEmpty(item.Stamp.Hash) || !String.Equals(item.Stamp.Hash, contentHash, StringComparison.Ordinal))
                    throw new IOException("File content changed since scan; preserved even if size/time match.");
                if (!current.SameFile(Inspect(handle, item.Path))) throw new IOException("File metadata/path changed during verification.");
                if(current.Links>1){if(scope.Aliases==null)throw new IOException("Shared-file unlinking requires an active reviewed cleanup batch.");UnlinkSharedFile(handle);}else ForceDisposition(handle);
                if(scope.Aliases!=null)scope.Aliases.Deleted(current);
            }
            }
        }

        public static bool DeleteEmptyDirectory(DirectoryStamp directory, RootTarget root, ExecutionScope scope)
        {
            RuntimeIsolation.RequireProductionAccess();
            if(root.Kind==RootKind.ManagedPayload)throw new IOException("Package directories are owned by Windows Installer/Appx.");
            scope.AssertTarget(root.Path); scope.AssertPath(directory.Path);
            if (!PathRules.Within(directory.Path, root.Path)) throw new IOException("Directory outside target.");
            if (OwnedCleanupPolicy.KeepReason(directory.Path, root, true) != null) return false;
            using (DirectoryChainLease lease = new DirectoryChainLease(System.IO.Path.GetDirectoryName(directory.Path)))
            {
            scope.AssertTarget(root.Path); scope.AssertPath(directory.Path);
            if (!root.Identity.SameIdentity(Snapshot(root.Path, true))) throw new IOException("Root changed before directory cleanup.");
            using (SafeFileHandle handle = Open(directory.Path, true, true))
            {
                FileStamp current = Inspect(handle, directory.Path);
                if (!current.Directory || !directory.Identity.SameIdentity(current)) throw new IOException("Directory was replaced; preserved.");
                if (EnumerateHandle(handle,directory.Path).Any()) return false;
                ForceDisposition(handle);
                return true;
            }
            }
        }

        public static void RemoveRelocatedModel(ModelArchiveReceipt receipt,ModelArchiveEntry entry,ExecutionScope scope,CancellationToken token){
            RuntimeIsolation.RequireProductionAccess();receipt.ValidateEntry(entry,scope,token);scope.AssertTarget(entry.Root.Path);scope.AssertPath(entry.Original);
            if(entry.InstallerOwned||entry.KeepOriginal||entry.Root.Kind==RootKind.ManagedPayload||!entry.Root.Enabled||!PathRules.Within(entry.Original,entry.Root.Path)||OwnedCleanupPolicy.KeepReason(entry.Original,entry.Root,false)==null)throw new IOException("Not an authorized model relocation.");
            using(DirectoryChainLease sourceLease=new DirectoryChainLease(entry.Root.SingleFile?Path.GetDirectoryName(entry.Original):entry.Root.Path))
            using(DirectoryChainLease destinationLease=new DirectoryChainLease(Path.GetDirectoryName(entry.Saved)))
            using(SafeFileStream savedLock=new SafeFileStream(entry.Saved,FileMode.Open,FileAccess.Read,FileShare.Read)){
                receipt.ValidateEntry(entry,scope,token);
                if(!entry.Root.Identity.SameIdentity(Snapshot(entry.Root.Path,!entry.Root.SingleFile)))throw new IOException("Original model root changed.");
                using(SafeFileHandle original=Open(entry.Original,false,true)){
                    FileStamp stamp=Inspect(original,entry.Original);if(stamp.Directory||stamp.Links!=1||!entry.SourceStamp.SameFile(stamp))throw new IOException("Original model changed before relocation.");
                    string reason;string hash=ReadContent(original,stamp,token,out reason,false,true);if(reason!=null||hash!=entry.Hash||!stamp.SameFile(Inspect(original,entry.Original)))throw new IOException("Original model content changed; relocation stopped.");
                    ForceDisposition(original);
                }
            }
        }
    }

    public static class Scanner
    {
        public static void Scan(RootTarget root, CleanupPlan plan, CancellationToken cancellation = default(CancellationToken), Action<string> progress = null)
        {
            root.Complete = false;root.RetryAfterRestart=false;
            try
            {
                if (plan.Scope == null) throw new IOException("An explicit execution scope is required.");
                if(root.Kind==RootKind.ManagedPayload)ManagedIdentity.AssertPayload(root,plan.Scope);else plan.Scope.AssertTarget(root.Path);
                cancellation.ThrowIfCancellationRequested();
                if (root.Kind == RootKind.Shortcut && !root.SingleFile || root.SingleFile && root.Kind == RootKind.Installation) throw new IOException("Invalid target type.");
                root.Existed = plan.Scope.Storage.Exists(root.Path, !root.SingleFile);
                if (!root.Existed) { root.Complete = true; return; }
                root.Identity = plan.Scope.Storage.Snapshot(root.Path, !root.SingleFile);
                if (root.SingleFile)
                {
                    string keep=OwnedCleanupPolicy.KeepReason(root.Path,root,false);
                    if(root.Identity.Links<1||root.Identity.Links!=1&&!(root.Kind==RootKind.ManagedPayload&&keep!=null))throw new IOException("Hard-linked file is not a directly removable single-file target.");
                    if(keep!=null){plan.Items.Add(new PlanItem{Root=root,Path=root.Path,Reason=keep});root.Complete=true;return;}
                    string signature;
                    root.Identity = plan.Scope.Storage.SnapshotContent(root.Path, cancellation, out signature,false,root.Kind!=RootKind.Shortcut);
                    if (root.Kind==RootKind.Shortcut && root.ShortcutProofHash != root.Identity.Hash) throw new IOException("Shortcut changed after target verification.");
                    plan.Items.Add(new PlanItem { Root = root, Path = root.Path, Stamp = root.Identity, Remove = signature == null && OwnedCleanupPolicy.CanRemove(root.Path,root), Reason = signature ?? "Verified product-owned file" });
                    root.Complete = true;
                    return;
                }
                Walk(root.Path, root, plan, 0, cancellation, progress);
                root.Complete = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { root.RetryAfterRestart=DeferredCleanup.IsRetryable(ex);if(root.Existed&&root.Identity==null&&root.RetryAfterRestart){try{root.Identity=plan.Scope.Storage.SnapshotIdentity(root.Path,!root.SingleFile);}catch{root.RetryAfterRestart=false;}}plan.Notes.Add("Root skipped: " + root.Path + " - " + ex.Message); }
        }

        private static void Walk(string directory, RootTarget root, CleanupPlan plan, int depth, CancellationToken cancellation, Action<string> progress)
        {
            cancellation.ThrowIfCancellationRequested();
            if (depth > 80 || plan.Items.Count+plan.ScannedDirectories >= 200000) throw new IOException("Scan safety limit reached; nothing in this root will be removed.");
            plan.Scope.Storage.AssertNoLinks(directory);
            plan.Scope.AssertPath(directory);
            plan.ScannedDirectories++;root.Directories.Add(new DirectoryStamp { Path = directory, Identity = plan.Scope.Storage.Snapshot(directory, true) });
            foreach (string entry in plan.Scope.Storage.Entries(directory))
            {
                cancellation.ThrowIfCancellationRequested();
                if (plan.Items.Count >= 200000) throw new IOException("Scan entry limit reached; this root is preserved.");
                if (progress != null && plan.Items.Count % 200 == 0) progress("Scanned " + plan.Items.Count.ToString("N0") + " entries | " + directory);
                FileAttributes attrs = plan.Scope.Storage.Attributes(entry);
                bool isDirectory = (attrs & FileAttributes.Directory) != 0;
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    plan.Items.Add(new PlanItem { Root = root, Path = entry, IsDirectory = isDirectory, Reason = "Link/junction/cloud placeholder preserved" });
                    continue;
                }
                string reason = OwnedCleanupPolicy.KeepReason(entry, root, isDirectory);
                if (isDirectory)
                {
                    if (reason == null && !OwnedCleanupPolicy.CanEnter(entry, root)) reason = "Unrecognized folder preserved";
                    if (reason != null)
                    { plan.Items.Add(new PlanItem { Root = root, Path = entry, IsDirectory = true, Reason = reason + " (contents not opened)" }); continue; }
                    Walk(entry, root, plan, depth + 1, cancellation, progress);
                    continue;
                }
                FileStamp stamp = null;
                bool removable = reason == null && (root.Kind==RootKind.ManagedPayload || OwnedCleanupPolicy.CanRemove(entry, root));
                if (removable)
                {
                    string signature;
                    stamp = plan.Scope.Storage.SnapshotContent(entry, cancellation, out signature, false, true);
                    if(root.Kind==RootKind.ManagedPayload&&stamp.Links>1)signature=null;
                    else if(stamp.Links>1){stamp=plan.Scope.Storage.FingerprintForCopy(entry,cancellation);signature=null;}
                    if (signature != null) { reason = signature; removable = false; }
                }
                plan.Items.Add(new PlanItem {
                    Root = root, Path = entry, Stamp = stamp, Remove = removable,
                    Reason = root.Kind==RootKind.ManagedPayload ? (removable?"Removed by Windows package uninstall":reason??"Protected package file; Recovery copy required before uninstall") : reason ?? (removable ? "Owned product file; embedded cache content is intentionally not retained" : "Unknown/personal file type preserved")
                });
            }
        }
    }

    public sealed class CleanupResult
    {
        public int RetryableFailures;
        public int DeletedFiles, DeletedFolders, DeletedRegistrations, Failures, RemovedPackages, ProtectedFiles, RestoredFiles;
        public bool RebootRequired;
        public string RecoveryPath;
        public string ModelFolder;
        public int SavedModelFiles,MovedModelFiles,SavedBundledFiles,SavedRecoveryFiles;
        public bool Cancelled;
        public string LogPath;
        public readonly List<string> Messages = new List<string>();
    }

    public sealed class AuditWriteException : IOException
    {
        public AuditWriteException(Exception inner) : base("The audit log could not be written. Cleanup stopped immediately.", inner) { }
    }

    public static class Executor
    {
        public static CleanupResult Execute(CleanupPlan plan, string logPath, bool registrations, Action<string> progress, CancellationToken cancellation = default(CancellationToken))
        {
            if (plan == null || plan.Scope == null) throw new IOException("An explicit scoped plan is required.");
            plan.AssertItems();
            if(plan.ManagedPackages.Count>0||plan.Roots.Any(r=>r.Kind==RootKind.ManagedPayload))throw new IOException("Managed packages require the protected Windows package workflow.");
            if (plan.Consumed) throw new IOException("This plan has already been used. Scan again.");
            if (DateTime.UtcNow - plan.CreatedUtc > TimeSpan.FromMinutes(20) || plan.CreatedUtc > DateTime.UtcNow.AddMinutes(1)) throw new IOException("The scan is no longer current. Scan again.");
            cancellation.ThrowIfCancellationRequested();plan.Scope.AssertCurrentOwnership(plan,cancellation);
            if (plan.Scope.ApplicationRunning()) throw new RestartEligibleException("Close the selected slicer and its background processes before cleaning. Unsaved work is not closed automatically.");
            foreach (RootTarget root in plan.Roots) { plan.AssertAuthorized(root); plan.Scope.AssertTarget(root.Path); if(root.Enabled)ResidueDiscovery.ValidateProof(root,plan.Scope,cancellation); }
            foreach (PlanItem item in plan.Items)
            {
                if (!plan.Roots.Contains(item.Root) || !PathRules.Within(item.Path, item.Root.Path)) throw new IOException("Invalid item/root binding.");
                if (item.Eligible && (item.Stamp == null || String.IsNullOrEmpty(item.Stamp.Hash))) throw new IOException("A removable file has no complete content fingerprint.");
            }
            foreach (Registration entry in plan.Registrations)
            { if (entry.Product != plan.Product || entry.ManagedPackage || !plan.Roots.Any(r => r.Kind == RootKind.Installation && PathRules.Same(r.Path, entry.InstallPath))) throw new IOException("Registration is not bound to a selected installation."); plan.Scope.AssertTarget(entry.InstallPath); plan.Scope.AssertStore(entry.Store); }
            string normalizedLog = PathRules.Normalize(logPath);
            plan.Scope.AssertPath(normalizedLog);
            foreach (RootTarget root in plan.Roots)
                if (PathRules.Within(normalizedLog, root.Path)) throw new IOException("The log must be outside cleanup folders.");
            plan.Scope.Storage.AssertNoLinks(Path.GetDirectoryName(normalizedLog));
            plan.Scope.Storage.EnsureDirectory(Path.GetDirectoryName(normalizedLog));
            CleanupResult result = new CleanupResult { LogPath = normalizedLog };
            using (SharedAliasLedger aliases=new SharedAliasLedger(plan.Scope))
            using (IDisposable auditLease = plan.Scope.Storage.Lease(Path.GetDirectoryName(normalizedLog)))
            using (TextWriter writer = plan.Scope.OpenAudit(normalizedLog))
            {
                Action<string> log = delegate(string message) {
                    try { writer.WriteLine(DateTime.UtcNow.ToString("o") + " " + message); writer.Flush(); }
                    catch (Exception ex) { throw new AuditWriteException(ex); }
                    if (result.Messages.Count < 5000 || message.StartsWith("FINISHED", StringComparison.Ordinal)) result.Messages.Add(message);
                    else if (result.Messages.Count == 5000) result.Messages.Add("Further detail is in the full log file.");
                    if (progress != null) progress(message);
                };
                plan.Consumed = true;
                log("Slicer Cleaner 2.6.2 RC3 | " + (plan.Scope.IsFixture ? "MEMORY-ONLY SIMULATION" : "current user: " + Environment.UserName));
                log("No recursive directory deletion and no third-party uninstaller execution.");
                foreach (string note in plan.Notes) log("NOTE " + note);
                Dictionary<RootTarget, bool> failedRoots = new Dictionary<RootTarget, bool>();
                Stopwatch processCheck = Stopwatch.StartNew();
                try
                {
                foreach (RootTarget root in plan.Roots)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!root.Enabled) { log("ROOT EXCLUDED " + root.Path); continue; }
                    bool failed = false;
                    try
                    {
                        plan.Scope.AssertTarget(root.Path);
                        if (!root.Complete) {if(root.RetryAfterRestart)throw new RestartEligibleException("Incomplete busy/unreadable scan; explicit restart consent is required.");throw new IOException("Incomplete scan; root is not eligible for cleanup.");}
                        if (root.Existed && !root.Identity.SameIdentity(plan.Scope.Storage.Snapshot(root.Path, !root.SingleFile)))
                            throw new IOException("Root changed since scan.");
                        if (!root.Existed && plan.Scope.Storage.Exists(root.Path, !root.SingleFile)) throw new IOException("Previously absent root has appeared; scan again.");
                        foreach (PlanItem item in plan.Items.Where(x => x.Root == root))
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (!item.Eligible) { log("KEEP " + item.Path + " | " + item.Reason); continue; }
                            try
                            {
                                if (plan.Scope.IsFixture || processCheck.ElapsedMilliseconds >= 250)
                                {
                                    if (plan.Scope.ApplicationRunning()) throw new OperationCanceledException("Selected slicer started; cleanup stopped.");
                                    processCheck.Restart();
                                }
                                log("DELETE BEGIN " + item.Path);
                                plan.Scope.Storage.DeleteVerified(item, plan.Scope, cancellation);
                                result.DeletedFiles++;
                                log("DELETED " + item.Path);
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (AuditWriteException) { throw; }
                            catch (Exception ex) { failed = true; result.Failures++;if(DeferredCleanup.IsRetryable(ex))result.RetryableFailures++; log("NOT REMOVED " + item.Path + " | " + ex.Message); }
                        }
                        foreach (DirectoryStamp directory in root.Directories.OrderByDescending(x => x.Path.Length))
                        {
                            cancellation.ThrowIfCancellationRequested();
                            try
                            {
                                log("EMPTY FOLDER BEGIN " + directory.Path);
                                if (plan.Scope.Storage.DeleteEmptyDirectory(directory, root, plan.Scope))
                                { result.DeletedFolders++; log("EMPTY FOLDER REMOVED " + directory.Path); }
                            }
                            catch (AuditWriteException) { throw; }
                            catch (Exception ex) { failed = true; result.Failures++;if(DeferredCleanup.IsRetryable(ex))result.RetryableFailures++; log("FOLDER LEFT " + directory.Path + " | " + ex.Message); }
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (AuditWriteException) { throw; }
                    catch (Exception ex) { failed = true; result.Failures++;if(DeferredCleanup.IsRetryable(ex))result.RetryableFailures++; log("ROOT LEFT " + root.Path + " | " + ex.Message); }
                    failedRoots[root] = failed;
                }
                if (registrations)
                    foreach (Registration registration in plan.Registrations)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (plan.Scope.ApplicationRunning()) throw new OperationCanceledException("Selected slicer started; registration cleanup stopped.");
                        try
                        {
                            RootTarget root = plan.Roots.FirstOrDefault(x => PathRules.Same(x.Path, registration.InstallPath));
                            if (root != null && !root.Enabled) { log("REGISTRATION EXCLUDED " + registration.Location); continue; }
                            if (root == null || !root.Complete || !failedRoots.ContainsKey(root) || failedRoots[root]) throw new IOException("Installation cleanup incomplete; registration preserved.");
                            if (root.VerifiedApplications.Any(file => plan.Scope.Storage.Exists(file, false))) throw new IOException("Application executable still exists; registration preserved.");
                            if (registration.RemoveIfUnchanged(plan.Scope))
                            { result.DeletedRegistrations++; log("REGISTRATION REMOVED " + registration.DisplayName + " | " + registration.Location); }
                            else log("REGISTRATION ALREADY ABSENT " + registration.Location);
                        }
                        catch (AuditWriteException) { throw; }
                        catch (Exception ex) { result.Failures++; log("REGISTRATION LEFT " + registration.Location + " | " + ex.Message); }
                    }
                }
                catch (OperationCanceledException ex) { result.Cancelled = true; log("STOPPED " + ex.Message + " Remaining files/registrations were not processed."); }
                log("FINISHED | deleted files=" + result.DeletedFiles + "; folders=" + result.DeletedFolders +
                    "; registrations=" + result.DeletedRegistrations + "; failures=" + result.Failures + "; cancelled=" + result.Cancelled);
            }
            return result;
        }
    }

    public static class Reports
    {
        private static string Csv(string value)
        {
            value = value ?? "";
            string trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@".IndexOf(trimmed[0]) >= 0) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        public static void Export(CleanupPlan plan, string path)
        {
            if (plan == null || plan.Scope == null) throw new IOException("A scoped plan is required.");
            string normalized = PathRules.Normalize(path);
            plan.Scope.AssertPath(normalized);
            if (!System.IO.Path.GetExtension(normalized).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                throw new IOException("A scan report must use a new .csv filename.");
            foreach (RootTarget root in plan.Roots)
                if (PathRules.Within(normalized, root.Path)) throw new IOException("Save the report outside cleanup folders.");
            plan.Scope.Storage.AssertNoLinks(normalized);
            using (IDisposable reportLease = plan.Scope.Storage.Lease(Path.GetDirectoryName(normalized)))
            {
            plan.Scope.AssertPath(normalized);
            using (TextWriter writer = plan.Scope.Storage.OpenText(normalized))
            {
                writer.WriteLine("Action,Path,Reason,Bytes,Category");
                writer.WriteLine(Csv("NOTE") + ",," + Csv("Scan-time plan for " + plan.Product.Name + "; created " + plan.CreatedUtc.ToString("o") + "; already executed=" + plan.Consumed) + ",0,");
                foreach (PlanItem item in plan.Items.OrderBy(ModelSorting.ReviewOrder))
                    writer.WriteLine(Csv(item.Eligible ? "REMOVE" : "KEEP") + "," + Csv(item.Path) + "," + Csv(item.Root.Enabled ? item.Reason : "Root excluded by user") + "," + (item.Stamp == null ? "" : item.Bytes.ToString(CultureInfo.InvariantCulture)) + "," + Csv(ModelSorting.Label(item.ModelGroup)));
                foreach (Registration entry in plan.Registrations)
                {
                    RootTarget root = plan.Roots.FirstOrDefault(candidate => PathRules.Same(candidate.Path, entry.InstallPath));
                    bool eligible = root != null && root.Enabled && root.Complete;
                    writer.WriteLine(Csv(eligible ? "REGISTRY (after successful install-file cleanup)" : "KEEP REGISTRY") + "," + Csv(entry.Location) + "," + Csv(eligible ? entry.DisplayName : "Installation excluded or incomplete") + ",0,");
                }
                foreach (string note in plan.Notes) writer.WriteLine(Csv("NOTE") + ",," + Csv(note) + ",0,");
            }
            }
        }
    }
}
