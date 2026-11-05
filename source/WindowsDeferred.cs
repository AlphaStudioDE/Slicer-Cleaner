using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
namespace SlicerCleaner
{
    internal static class WindowsWorkerImage
    {
        private static byte[] Image,Config;
        private static System.IO.FileStream ImageLock,ConfigLock;
        internal static void Capture(){
            RuntimeIsolation.RequireProductionAccess();if(Image!=null)return;
            string path=Assembly.GetExecutingAssembly().Location;PathRules.AssertNoLinks(path);PathRules.AssertNoLinks(path+".config");
            ImageLock=new System.IO.FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            ConfigLock=new System.IO.FileStream(path+".config",FileMode.Open,FileAccess.Read,FileShare.Read);
            Image=Read(ImageLock,16*1024*1024);Config=Read(ConfigLock,65536);
        }
        private static byte[] Read(System.IO.FileStream stream,int limit){if(stream.Length<=0||stream.Length>limit)throw new IOException("Worker image/config size invalid.");byte[] b=new byte[(int)stream.Length];int offset=0,read;while(offset<b.Length&&(read=stream.Read(b,offset,b.Length-offset))>0)offset+=read;if(offset!=b.Length)throw new IOException("Worker image read incomplete.");return b;}
        internal static byte[] Executable{get{RuntimeIsolation.RequireProductionAccess();Capture();return (byte[])Image.Clone();}}
        internal static byte[] Configuration{get{RuntimeIsolation.RequireProductionAccess();Capture();return (byte[])Config.Clone();}}
        internal static string Hash(byte[] bytes){using(SHA256 hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(bytes));}
    }
    internal sealed class WindowsDeferredRuntime:IDeferredRuntime
    {
        private const string Security="O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)";
        private const string FileSecurity="O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)";
        private readonly string Sid,QueueRoot;
        private readonly string Boot;private bool RequestedRestart;
        [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes {public uint Length;public IntPtr Descriptor;[MarshalAs(UnmanagedType.Bool)]public bool Inherit;}
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl,uint revision,out IntPtr descriptor,out uint size);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateFile(string path,uint access,uint share,ref SecurityAttributes security,uint creation,uint flags,IntPtr template);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool InitiateSystemShutdownEx(string machine,string message,uint timeout,bool force,bool reboot,uint reason);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool AbortSystemShutdown(string machine);
        internal WindowsDeferredRuntime(){
            RuntimeIsolation.RequireProductionAccess();Sid=WindowsStartup.AssertAdministrator();
            QueueRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"SlicerCleaner\Pending");
            using(ManagementObjectSearcher search=new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
            using(ManagementObjectCollection rows=search.Get()){
                foreach(ManagementObject row in rows)using(row){Boot=ManagementDateTimeConverter.ToDateTime((string)row["LastBootUpTime"]).ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);break;}
            }
            if(String.IsNullOrEmpty(Boot))throw new IOException("The Windows boot identity could not be established.");
        }
        public string UserSid{get{RuntimeIsolation.RequireProductionAccess();return Sid;}}public string BootId{get{RuntimeIsolation.RequireProductionAccess();return Boot;}}public DateTime UtcNow{get{RuntimeIsolation.RequireProductionAccess();return DateTime.UtcNow;}}
        private string Folder(string id){Guid value;if(!Guid.TryParseExact(id,"N",out value))throw new IOException("Invalid pending job ID.");return Path.Combine(QueueRoot,id);}
        private static void ValidateSecurity(string path,bool directory){
            PathRules.AssertNoLinks(path);FileSystemSecurity acl=directory?(FileSystemSecurity)Directory.GetAccessControl(path):File.GetAccessControl(path);
            string owner=((SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier))).Value;
            if(owner!="S-1-5-32-544"&&owner!="S-1-5-18")throw new UnauthorizedAccessException("Pending job owner is not Administrators/System.");
            if(!acl.AreAccessRulesProtected)throw new UnauthorizedAccessException("Pending job ACL inheritance is not protected.");
            AuthorizationRuleCollection rules=acl.GetAccessRules(true,true,typeof(SecurityIdentifier));bool admin=false,system=false;
            foreach(FileSystemAccessRule rule in rules){string principal=((SecurityIdentifier)rule.IdentityReference).Value;if(rule.AccessControlType!=AccessControlType.Allow||(principal!="S-1-5-18"&&principal!="S-1-5-32-544")||(rule.FileSystemRights&FileSystemRights.FullControl)!=FileSystemRights.FullControl)throw new UnauthorizedAccessException("Pending job permissions were modified.");if(principal=="S-1-5-18")system=true;else admin=true;}
            if(!admin||!system)throw new UnauthorizedAccessException("Incomplete protected job permissions.");
        }
        private static void SecureDirectory(string path){
            RuntimeIsolation.RequireProductionAccess();PathRules.AssertNoLinks(path);
            using(IDisposable lease=new NativeFiles.DirectoryChainLease(Path.GetDirectoryName(path))){
            PathRules.AssertNoLinks(path);
            if(!Directory.Exists(path)){DirectorySecurity acl=new DirectorySecurity();acl.SetSecurityDescriptorSddlForm(Security);Directory.CreateDirectory(path,acl);}
            ValidateSecurity(path,true);
            }
        }
        private void AssertQueue(){
            string parent=Path.GetDirectoryName(QueueRoot);ValidateSecurity(parent,true);ValidateSecurity(QueueRoot,true);
        }
        private static void WriteNew(string path,byte[] bytes){
            RuntimeIsolation.RequireProductionAccess();PathRules.AssertNoLinks(path);IntPtr descriptor;uint size;
            if(!ConvertStringSecurityDescriptorToSecurityDescriptor(FileSecurity,1,out descriptor,out size))throw new Win32Exception(Marshal.GetLastWin32Error());
            try{
                SecurityAttributes sa=new SecurityAttributes{Length=(uint)Marshal.SizeOf(typeof(SecurityAttributes)),Descriptor=descriptor};
                using(SafeFileHandle handle=CreateFile(WindowsPath.IO(path),0x40000000u,1,ref sa,1,0x00200000u,IntPtr.Zero)){
                    if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());using(System.IO.FileStream file=new System.IO.FileStream(handle,FileAccess.Write)){file.Write(bytes,0,bytes.Length);file.Flush(true);}
                }
            }finally{LocalFree(descriptor);}ValidateSecurity(path,false);
        }
        private static byte[] ReadTrusted(string path,int limit){
            ValidateSecurity(path,false);using(System.IO.FileStream file=new System.IO.FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(file.Length<=0||file.Length>limit)throw new IOException("Pending file size invalid.");byte[] b=new byte[(int)file.Length];int n=0,read;while(n<b.Length&&(read=file.Read(b,n,b.Length-n))>0)n+=read;if(n!=b.Length)throw new IOException("Pending file incomplete.");return b;
            }
        }
        private static byte[] Entropy(string id){return Encoding.UTF8.GetBytes("SlicerCleaner/2.6/Restart/"+id);}
        public void Stage(DeferredJob job){
            RuntimeIsolation.RequireProductionAccess();if(job.UserSid!=Sid||!job.RestartConsent||job.BootId!=Boot)throw new IOException("Wrong restart job owner/consent/boot.");
            string folder=Folder(job.Id);SecureDirectory(Path.GetDirectoryName(QueueRoot));SecureDirectory(QueueRoot);if(Directory.Exists(folder))throw new IOException("Pending job already exists.");SecureDirectory(folder);
            using(IDisposable lease=new NativeFiles.DirectoryChainLease(folder)){
                byte[] worker=WindowsWorkerImage.Executable,config=WindowsWorkerImage.Configuration;job.WorkerHash=WindowsWorkerImage.Hash(worker);job.ConfigHash=WindowsWorkerImage.Hash(config);
                WriteNew(Path.Combine(folder,"SlicerCleaner.exe"),worker);WriteNew(Path.Combine(folder,"SlicerCleaner.exe.config"),config);
                byte[] document=Encoding.UTF8.GetBytes(DeferredCleanup.Json.Serialize(job));byte[] sealedDocument=ProtectedData.Protect(document,Entropy(job.Id),DataProtectionScope.LocalMachine);
                WriteNew(Path.Combine(folder,"authorized.dpapi"),sealedDocument);
                WriteNew(Path.Combine(folder,"scheduled.txt"),Encoding.UTF8.GetBytes("User explicitly approved restart and one-shot automatic cleanup. "+DateTime.UtcNow.ToString("o")));Register(job,folder);
            }
        }
        public DeferredJob Load(string id){
            RuntimeIsolation.RequireProductionAccess();AssertQueue();string folder=Folder(id);ValidateSecurity(folder,true);
            using(IDisposable lease=new NativeFiles.DirectoryChainLease(folder)){
                byte[] encrypted=ReadTrusted(Path.Combine(folder,"authorized.dpapi"),64*1024*1024);
                DeferredJob job=DeferredCleanup.Json.Deserialize<DeferredJob>(Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted,Entropy(id),DataProtectionScope.LocalMachine)));
                if(job==null||job.Id!=id||job.UserSid!=Sid)throw new IOException("Pending job identity/owner changed.");
                if(job.WorkerHash!=WindowsWorkerImage.Hash(ReadTrusted(Path.Combine(folder,"SlicerCleaner.exe"),16*1024*1024))||job.ConfigHash!=WindowsWorkerImage.Hash(ReadTrusted(Path.Combine(folder,"SlicerCleaner.exe.config"),65536)))throw new IOException("Pending worker/config was modified.");
                return job;
            }
        }
        public bool Claim(string id){
            RuntimeIsolation.RequireProductionAccess();AssertQueue();string folder=Folder(id);ValidateSecurity(folder,true);
            if(File.Exists(Path.Combine(folder,"claimed.txt"))||File.Exists(Path.Combine(folder,"cancelled.txt")))return false;
            try{WriteNew(Path.Combine(folder,"claimed.txt"),Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("o")));return true;}catch(Win32Exception ex){if(ex.NativeErrorCode==80||ex.NativeErrorCode==183)return false;throw;}
        }
        public void Finish(string id,string report){
            RuntimeIsolation.RequireProductionAccess();AssertQueue();string folder=Folder(id);ValidateSecurity(folder,true);
            try{string final=Path.Combine(folder,"result.txt");if(!File.Exists(final))WriteNew(final,Encoding.UTF8.GetBytes(report));else ValidateSecurity(final,false);}finally{Unregister(id);}
            string logs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"SlicerCleaner\Logs");WindowsStorage storage=new WindowsStorage();storage.EnsureDirectory(logs);
            using(IDisposable lease=storage.Lease(logs)){
            string userReport=Path.Combine(logs,"restart-result-"+id+".txt");if(SafeFile.Exists(userReport))return;
            using(var output=new SafeFileStream(userReport,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){byte[] bytes=Encoding.UTF8.GetBytes(report);output.Write(bytes,0,bytes.Length);output.Flush(true);}
            }
        }
        public void Restart(){RuntimeIsolation.RequireProductionAccess();using(new WindowsPrivilege("SeShutdownPrivilege")){if(!InitiateSystemShutdownEx(null,"Slicer Cleaner: approved restart. Save your work. Cleanup resumes once after signing in to this Windows account.",60,false,true,0x80040001u))throw new Win32Exception(Marshal.GetLastWin32Error());RequestedRestart=true;}}
        public void Cancel(string id){
            RuntimeIsolation.RequireProductionAccess();Load(id);string path=Path.Combine(Folder(id),"cancelled.txt");if(!File.Exists(path))WriteNew(path,Encoding.UTF8.GetBytes("Cancelled "+DateTime.UtcNow.ToString("o")));Unregister(id);
            if(RequestedRestart)using(new WindowsPrivilege("SeShutdownPrivilege")){if(!AbortSystemShutdown(null)){int code=Marshal.GetLastWin32Error();if(code!=1116)throw new Win32Exception(code);}}
        }
        private static string Escape(string s){return SecurityElement.Escape(s);}
        private static string TaskName(string id){return "SlicerCleaner-Resume-"+id;}
        private void Register(DeferredJob job,string folder){
            RuntimeIsolation.RequireProductionAccess();string xml=DeferredTaskPolicy.Xml(Sid,folder,job.Id);
            dynamic service=null,root=null,task=null;
            try{service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));service.Connect();root=service.GetFolder("\\");task=root.RegisterTask(TaskName(job.Id),xml,DeferredTaskPolicy.CreationFlags,Sid,null,3,FileSecurity);
                try{VerifyTaskSecurity((string)task.GetSecurityDescriptor(7));DeferredTaskPolicy.AssertMatches((string)task.Xml,Sid,folder,job.Id,ResolveTaskUser);}
                catch{try{task.Enabled=false;}finally{root.DeleteTask(TaskName(job.Id),0);}throw;}
            }
            finally{Release(task);Release(root);Release(service);}
        }
        private static void VerifyTaskSecurity(string sddl){
            RawSecurityDescriptor acl=new RawSecurityDescriptor(sddl);
            if(acl.Owner==null||(acl.Owner.Value!="S-1-5-18"&&acl.Owner.Value!="S-1-5-32-544")||acl.DiscretionaryAcl==null||(acl.ControlFlags&ControlFlags.DiscretionaryAclProtected)==0)throw new UnauthorizedAccessException("Scheduled task owner/ACL is not protected.");
            bool admin=false,system=false;
            foreach(GenericAce entry in acl.DiscretionaryAcl){QualifiedAce ace=entry as QualifiedAce;if(ace==null||ace.AceQualifier!=AceQualifier.AccessAllowed||(ace.SecurityIdentifier.Value!="S-1-5-18"&&ace.SecurityIdentifier.Value!="S-1-5-32-544")||(ace.AccessMask&0x1f01ff)!=0x1f01ff)throw new UnauthorizedAccessException("An unapproved principal can access the elevated task.");if(ace.SecurityIdentifier.Value=="S-1-5-18")system=true;else admin=true;}
            if(!admin||!system)throw new UnauthorizedAccessException("Incomplete scheduled task permissions.");
        }
        private static string ResolveTaskUser(string account){RuntimeIsolation.RequireProductionAccess();return ((SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier))).Value;}
        private void Unregister(string id){
            RuntimeIsolation.RequireProductionAccess();Folder(id);dynamic service=null,root=null,task=null;
            try{service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));service.Connect();root=service.GetFolder("\\");try{task=root.GetTask(TaskName(id));}catch(Exception ex){if(DeferredTaskPolicy.IsMissingTask(ex))return;throw;}
                DeferredTaskPolicy.AssertMatches((string)task.Xml,Sid,Folder(id),id,ResolveTaskUser);root.DeleteTask(TaskName(id),0);
            }finally{Release(task);Release(root);Release(service);}
        }
        private static void Release(object com){if(com!=null&&Marshal.IsComObject(com))Marshal.FinalReleaseComObject(com);}
        internal static int Run(string id){
            RuntimeIsolation.RequireProductionAccess();WindowsDeferredRuntime runtime=new WindowsDeferredRuntime();
            if(!PathRules.Same(Assembly.GetExecutingAssembly().Location,Path.Combine(runtime.Folder(id),"SlicerCleaner.exe")))throw new IOException("Only the protected staged worker can resume this job.");
            try{
                DeferredJob job=runtime.Load(id);
                if(job.BootId==runtime.BootId)return 0;
                CleanupResult result=DeferredCleanup.Resume(id,runtime,new WindowsExecutionScope(Catalog.Get(job.ProductId)),new WindowsRegistrationStore(),null,CancellationToken.None);
                System.Windows.Forms.MessageBox.Show("Restart cleanup finished.\r\n\r\n"+result.DeletedFiles+" file(s) removed\r\n"+result.RemovedPackages+" application(s) removed\r\n"+result.SavedModelFiles+" model / backup file(s) secured\r\n"+result.Failures+" issue(s) to review\r\n\r\n"+(String.IsNullOrEmpty(result.ModelFolder)?"":"Model folder:\r\n"+result.ModelFolder+"\r\n\r\n")+"Activity log:\r\n"+result.LogPath,"Slicer Cleaner — restart cleanup complete");return result.Failures==0?0:1;
            }catch(Exception ex){
                string report="Automatic cleanup stopped: "+ex.Message+". Create a fresh review. Protected copies retained.";
                try{runtime.Finish(id,report);}catch{try{runtime.Unregister(id);}catch{ }}
                System.Windows.Forms.MessageBox.Show(report+"\r\n\r\nReports: "+Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"SlicerCleaner\Logs"),"Slicer Cleaner — restart cleanup stopped");return 1;
            }
        }
    }
}
