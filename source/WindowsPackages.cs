using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace SlicerCleaner
{
    public sealed class WindowsPackageRuntime : IPackageRuntime
    {
        public readonly List<string> Warnings=new List<string>();
        public WindowsPackageRuntime(){RuntimeIsolation.RequireProductionAccess();}
        public bool Virtual{get{return false;}}
        public string CurrentUser{get{RuntimeIsolation.RequireProductionAccess();using(WindowsIdentity identity=WindowsIdentity.GetCurrent())return identity.User.Value;}}
        public ManagedPackage[] Inventory(CancellationToken token){
            RuntimeIsolation.RequireProductionAccess();Warnings.Clear();List<ManagedPackage> result=new List<ManagedPackage>();
            try{result.AddRange(MsiPackages(null,token));}catch(OperationCanceledException){throw;}catch(Exception ex){Warnings.Add("MSI inventory unavailable: "+ex.Message);}
            try{result.AddRange(MsixPackages(token));}catch(OperationCanceledException){throw;}catch(Exception ex){Warnings.Add("MSIX inventory unavailable: "+ex.Message);}
            if(Warnings.Count>0)throw new IOException("Windows package inventory is incomplete. "+String.Join("; ",Warnings));
            return result.ToArray();
        }
        public ManagedPackage Lookup(ManagedPackage expected,CancellationToken token){
            RuntimeIsolation.RequireProductionAccess();ManagedPackage[] values=expected.Kind==PackageKind.Msi?MsiPackages(expected.Id,token):MsixPackages(token);
            ManagedPackage found=values.SingleOrDefault(p=>p.Key==expected.Key);if(found!=null)found.ProductId=expected.ProductId;return found;
        }
        public PackageOutcome Remove(ManagedPackage expected){
            RuntimeIsolation.RequireProductionAccess();ManagedPackage current=Lookup(expected,CancellationToken.None);
            if(current==null)return new PackageOutcome{Removed=true,Message="Package already absent"};
            if(current.Binding()!=expected.Binding())throw new IOException("Windows package identity changed before removal.");
            if(expected.Kind==PackageKind.Msi){

                if(MsiPackages(expected.Id,CancellationToken.None).Length!=1)throw new IOException("Multiple MSI contexts share the same product code; removal blocked.");
                uint previous=MsiSetInternalUI(2,IntPtr.Zero),code;
                try{code=MsiConfigureProductEx(expected.Id,0,2,"REBOOT=ReallySuppress MSIRESTARTMANAGERCONTROL=Disable");}finally{MsiSetInternalUI(previous,IntPtr.Zero);}
                return new PackageOutcome{Removed=code==0||code==3010,RebootRequired=code==3010||code==1641,Code=unchecked((int)code),Message="Windows Installer result "+code};
            }
            string payload=Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(expected)));
            string script="$target=ConvertFrom-Json ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('"+payload+"')));"+
                "$p=@(Appx\\Get-AppxPackage -PackageTypeFilter Main,Bundle | Where-Object {$_.PackageFullName -ceq $target.Id});"+
                "if($p.Count -eq 0){'{\"removed\":true}';exit 0};"+
                "if($p.Count -ne 1 -or $p[0].PackageFamilyName -cne $target.Family -or $p[0].Publisher -cne $target.Publisher -or $p[0].IsFramework -or $p[0].IsResourcePackage -or $p[0].NonRemovable){throw 'Package identity mismatch'};"+
                "Appx\\Remove-AppxPackage -Package $p[0].PackageFullName -ErrorAction Stop -Confirm:$false;'{\"removed\":true}';";
            RunAppx(script,CancellationToken.None);return new PackageOutcome{Removed=true,Message="Windows Appx removal completed for current user"};
        }
        private sealed class MsiContext {internal string Id,Sid;internal uint Context;}
        private ManagedPackage[] MsiPackages(string filter,CancellationToken token){
            List<ManagedPackage> result=new List<ManagedPackage>();var contexts=new List<MsiContext>();bool finished=false;

            for(uint index=0;index<20000;index++){
                token.ThrowIfCancellationRequested();StringBuilder code=new StringBuilder(39),sid=new StringBuilder(256);uint length=256,context;
                uint error=MsiEnumProductsEx(filter,null,7,index,code,out context,sid,ref length);if(error==259){finished=true;break;}if(error!=0)throw new IOException("MSI enumeration error "+error);
                string user=context==4?null:sid.ToString();if(context!=4&&user!=CurrentUser)continue;
                contexts.Add(new MsiContext{Id=code.ToString().ToUpperInvariant(),Sid=user,Context=context});
            }
            if(!finished)throw new IOException("MSI inventory limit reached.");
            foreach(MsiContext entry in contexts){
                token.ThrowIfCancellationRequested();string id=entry.Id,user=entry.Sid;uint context=entry.Context;
                if(Info(id,user,context,"State")!="5")continue;
                string name=Info(id,user,context,"InstalledProductName"),publisher=Info(id,user,context,"Publisher");Product product=Catalog.Match(name);
                if(product==null||!product.CanClean||!ProductIdentity.PublisherMatches(product,publisher))continue;
                ManagedPackage p=new ManagedPackage{Kind=PackageKind.Msi,Id=id,Name=name,Publisher=publisher,Version=Info(id,user,context,"VersionString"),Context=(int)context,UserSid=CurrentUser,ProductId=product.Id};
                p.BundleDependents=WindowsMsiDependencies.Read(p);
                string location=Info(p.Id,user,context,"InstallLocation");
                try{if(!String.IsNullOrWhiteSpace(location))p.PayloadPaths=new[]{PathRules.Normalize(location)};
                    MsiFiles(p,Info(p.Id,user,context,"LocalPackage"),user,product,token,contexts.Count(c=>c.Id==id)==1);
                }catch(OperationCanceledException){throw;}catch(Exception ex){p.ProtectionComplete=false;p.ProtectionError=ex.Message;}
                result.Add(p);
            }
            return result.ToArray();
        }
        private static string Info(string id,string sid,uint context,string field){
            uint length=32767;StringBuilder value=new StringBuilder((int)length);uint code=MsiGetProductInfoEx(id,sid,context,field,value,ref length);
            if(code==1605)return "";if(code!=0)throw new IOException("MSI property unavailable: "+field+" ("+code+")");return value.ToString();
        }
        private sealed class MsiFile {public string Component,Directory,Key,Id,File,ComponentName;}
        private static string Field(uint record,uint index){uint size=32767;StringBuilder value=new StringBuilder((int)size);if(MsiRecordGetString(record,index,value,ref size)!=0)throw new IOException("MSI record field unavailable.");return value.ToString();}
        private static Dictionary<string,int[]> ReadFeatureStates(uint database,ManagedPackage package,CancellationToken token){
            var result=new Dictionary<string,List<int>>(StringComparer.Ordinal);uint view=0;
            try{
                if(MsiDatabaseOpenView(database,"SELECT `Feature_`, `Component_` FROM `FeatureComponents`",out view)!=0||MsiViewExecute(view,0)!=0)return new Dictionary<string,int[]>();
                var states=new Dictionary<string,int>(StringComparer.Ordinal);
                for(int n=0;n<200000;n++){
                    token.ThrowIfCancellationRequested();uint record;uint code=MsiViewFetch(view,out record);if(code==259)return result.ToDictionary(v=>v.Key,v=>v.Value.ToArray(),StringComparer.Ordinal);if(code!=0)throw new IOException("MSI feature manifest unreadable.");
                    try{
                        string feature=Field(record,1),component=Field(record,2);int state;
                        if(!states.TryGetValue(feature,out state)){state=MsiQueryFeatureState(package.Id,feature);states.Add(feature,state);}
                        List<int> values;if(!result.TryGetValue(component,out values)){values=new List<int>();result.Add(component,values);}values.Add(state);
                    }finally{MsiCloseHandle(record);}
                }
                throw new IOException("MSI feature manifest limit reached.");
            }finally{if(view!=0)MsiCloseHandle(view);}
        }
        private static void MsiFiles(ManagedPackage p,string cached,string sid,Product product,CancellationToken token,bool uniqueContext){
            if(String.IsNullOrWhiteSpace(cached))throw new IOException("Cached MSI unavailable; cannot enumerate installed model files.");
            PathRules.AssertNoLinks(cached);string reason;FileStamp proof=NativeFiles.SnapshotContent(cached,token,out reason,false,true);if(reason!=null)throw new IOException(reason);p.ManifestHash=proof.Hash;
            uint database=0,view=0;
            try{
                if(MsiOpenDatabase(cached,IntPtr.Zero,out database)!=0)throw new IOException("Cached MSI cannot be read.");
                const string query="SELECT `Component`.`ComponentId`, `Component`.`Directory_`, `Component`.`KeyPath`, `File`.`File`, `File`.`FileName`, `Component`.`Component` FROM `Component`, `File` WHERE `Component`.`Component` = `File`.`Component_`";
                if(MsiDatabaseOpenView(database,query,out view)!=0||MsiViewExecute(view,0)!=0)throw new IOException("MSI file manifest unavailable.");
                List<MsiFile> files=new List<MsiFile>();Dictionary<string,string> directories=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);Dictionary<string,string> components=new Dictionary<string,string>();
                for(int n=0;n<200000;n++){
                    token.ThrowIfCancellationRequested();uint record;uint code=MsiViewFetch(view,out record);if(code==259)break;if(code!=0)throw new IOException("MSI file table unreadable.");
                    try{files.Add(new MsiFile{Component=Field(record,1),Directory=Field(record,2),Key=Field(record,3),Id=Field(record,4),File=Field(record,5).Split('|').Last(),ComponentName=Field(record,6)});}finally{MsiCloseHandle(record);}
                    if(n==199999)throw new IOException("MSI file-table limit reached.");
                }
                var componentFiles=files.GroupBy(f=>f.Component).ToDictionary(g=>g.Key,g=>new HashSet<string>(g.Select(f=>f.Id),StringComparer.Ordinal));
                var componentStates=new Dictionary<string,int>();var registeredPaths=new Dictionary<string,string>();
                foreach(MsiFile file in files.Where(f=>f.Component.Length>0).GroupBy(f=>f.Component).Select(g=>g.First())){
                    uint size=32767;StringBuilder path=new StringBuilder((int)size);int state=MsiGetComponentPathEx(p.Id,file.Component,sid,(uint)p.Context,path,ref size);
                    if(state==-1&&uniqueContext){
                        int queried;uint queryCode=MsiQueryComponentState(p.Id,sid,(uint)p.Context,file.Component,out queried);
                        if(queryCode==0&&(queried==3||queried==4)){
                            uint legacySize=32767;StringBuilder legacyPath=new StringBuilder((int)legacySize);int legacyState=MsiGetComponentPath(p.Id,file.Component,legacyPath,ref legacySize);
                            if(MsiComponentPolicy.LegacyPathProvesInstalled(state,uniqueContext,queryCode,queried,legacyState)){state=legacyState;path=legacyPath;}
                        }
                    }
                    componentStates[file.Component]=state;registeredPaths[file.Component]=path.ToString();
                    if(state!=3&&state!=4)continue;string absolute;
                    try{absolute=PathRules.Normalize(path.ToString());}catch(IOException){continue;}
                    components[file.Component]=absolute;
                    if(componentFiles[file.Component].Contains(file.Key))directories[file.Directory]=Path.GetDirectoryName(absolute);
                }
                var featureStates=ReadFeatureStates(database,p,token);
                List<string> models=new List<string>(),roots=new List<string>(p.PayloadPaths);
                foreach(MsiFile file in files){
                    if(String.IsNullOrWhiteSpace(file.File)||Path.GetFileName(file.File)!=file.File)throw new IOException("MSI file table contains an invalid leaf filename.");
                    int installedState;int[] states;featureStates.TryGetValue(file.ComponentName,out states);
                    if(componentStates.TryGetValue(file.Component,out installedState)&&MsiComponentPolicy.FeatureProvesAbsent(installedState,uniqueContext,states))continue;
                    string directory,absolute=null;if(directories.TryGetValue(file.Directory,out directory))absolute=Path.Combine(directory,file.File);
                    else {string key;if(components.TryGetValue(file.Component,out key)&&file.Id==file.Key)absolute=key;}
                    bool model=Preservation.KeepReason(@"C:\Probe\"+file.File,@"C:\Probe")!=null;
                    if(model&&absolute==null){string registered;registeredPaths.TryGetValue(file.Component,out registered);throw new IOException("An MSI model file has an unresolved install path: "+file.File+" | component="+file.Component+" directory="+file.Directory+" key="+file.Key+" state="+(componentStates.ContainsKey(file.Component)?componentStates[file.Component].ToString():"unregistered")+" features="+(states==null?"unknown":String.Join(",",states))+" registered="+registered);}
                    if(absolute==null)continue;
                    if(model)models.Add(PathRules.Normalize(absolute));
                    if(p.PayloadPaths.Length==0){string parent=Path.GetDirectoryName(absolute);while(parent!=null&&parent.Length>3){if(Discovery.DedicatedLeaf(product,parent)){roots.Add(parent);break;}parent=Path.GetDirectoryName(parent);}}
                }
                p.ExtraModels=models.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();p.PayloadPaths=roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                p.ExecutableNames=files.Where(f=>f.File.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)).Select(f=>Path.GetFileName(f.File)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f=>f,StringComparer.Ordinal).ToArray();
                if(p.PayloadPaths.Length==0)throw new IOException("Dedicated MSI payload location unavailable.");
                FileStamp after=NativeFiles.SnapshotContent(cached,token,out reason,false,true);if(reason!=null||after.Hash!=proof.Hash||!proof.SameFile(after))throw new IOException("MSI manifest changed during enumeration.");
            }finally{if(view!=0)MsiCloseHandle(view);if(database!=0)MsiCloseHandle(database);}
        }
        private ManagedPackage[] MsixPackages(CancellationToken token){
            const string script="$rows=@(Appx\\Get-AppxPackage -PackageTypeFilter Main,Bundle,Resource | ForEach-Object {"+
                "$label=$_.Name;$exe=@();$manifestRead=$false;try{$m=Appx\\Get-AppxPackageManifest -Package $_.PackageFullName -ErrorAction Stop;$manifestRead=$true;$exe=@($m.Package.Applications.Application | ForEach-Object {[string]$_.Executable});$v=[string]$m.Package.Properties.DisplayName;if($v -and $v -notlike 'ms-resource:*'){$label=$v}}catch{};"+
                "[pscustomobject]@{FullName=$_.PackageFullName;Family=$_.PackageFamilyName;Name=$label;Publisher=$_.Publisher;Version=[string]$_.Version;Location=$_.InstallLocation;ManifestRead=$manifestRead;Executables=[string[]]$exe;Framework=[bool]$_.IsFramework;Resource=[bool]$_.IsResourcePackage;NonRemovable=[bool]$_.NonRemovable;Bundle=[bool]$_.IsBundle}});ConvertTo-Json -InputObject @($rows) -Depth 4 -Compress;";
            return ParseMsix(RunAppx(script,token),CurrentUser,Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }
        public sealed class MsixRow {public string FullName,Family,Name,Publisher,Version,Location;public bool Framework,Resource,NonRemovable,Bundle,ManifestRead;public string[] Executables=new string[0];}
        public static ManagedPackage[] ParseMsix(string json,string sid,string local){
            MsixRow[] rows=new JavaScriptSerializer{MaxJsonLength=16777216}.Deserialize<MsixRow[]>(json);List<ManagedPackage> result=new List<ManagedPackage>();
            foreach(var family in rows.Where(r=>!r.Framework&&!r.Resource&&!r.NonRemovable).GroupBy(r=>r.Family)){
                MsixRow row=family.OrderByDescending(r=>r.Bundle).ThenBy(r=>r.FullName,StringComparer.Ordinal).First();
                ManagedPackage p=new ManagedPackage{Kind=PackageKind.Msix,Id=row.FullName,Family=row.Family,Name=row.Name,Publisher=row.Publisher,Version=row.Version,UserSid=sid,Context=1,Bundle=row.Bundle,DataPath=Path.Combine(local,@"Packages\"+row.Family)};
                if(ManagedIdentity.Product(p)==null)continue;
                if(family.Select(r=>r.Version).Distinct(StringComparer.Ordinal).Count()!=1)throw new IOException("Ambiguous MSIX package versions in one family.");
                p.PayloadPaths=rows.Where(r=>r.Family==row.Family&&r.Publisher==row.Publisher&&!r.Framework&&!(r.Bundle&&String.IsNullOrWhiteSpace(r.Location))).Select(r=>PathRules.Normalize(r.Location)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();result.Add(p);
                p.ExecutableNames=rows.Where(r=>r.Family==row.Family).SelectMany(r=>r.Executables??new string[0]).Where(e=>!String.IsNullOrWhiteSpace(e)).Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e=>e,StringComparer.Ordinal).ToArray();
                if(!family.Any(r=>r.ManifestRead)||p.ExecutableNames.Length==0){p.ProtectionComplete=false;p.ProtectionError="MSIX application manifest/executable identity unavailable; data-only cleanup remains available.";}
            }
            return result.ToArray();
        }
        private static string RunAppx(string body,CancellationToken token){
            RuntimeIsolation.RequireProductionAccess();string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string system=Path.Combine(windows,Environment.Is64BitOperatingSystem&&!Environment.Is64BitProcess?"Sysnative":"System32");
            string shell=Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe"),module=Path.Combine(system,@"WindowsPowerShell\v1.0\Modules\Appx\Appx.psd1");
            string preamble="$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false);Import-Module '"+module.Replace("'","''")+"' -ErrorAction Stop;";
            ProcessStartInfo start=new ProcessStartInfo{FileName=shell,WorkingDirectory=system,Arguments="-NoLogo -NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(preamble+body)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            start.EnvironmentVariables["PSModulePath"]=Path.Combine(system,@"WindowsPowerShell\v1.0\Modules");
            using(Process process=new Process{StartInfo=start}){
                StringBuilder output=new StringBuilder(),error=new StringBuilder();bool overflow=false;object gate=new object();
                process.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data==null)return;lock(gate){if(output.Length+e.Data.Length>16777216)overflow=true;else output.AppendLine(e.Data);}};
                process.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data==null)return;lock(gate){if(error.Length<131072)error.AppendLine(e.Data);}};
                token.ThrowIfCancellationRequested();process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();
                while(!process.WaitForExit(100)){if(token.IsCancellationRequested){process.Kill();process.WaitForExit();token.ThrowIfCancellationRequested();}}
                process.WaitForExit();if(overflow||process.ExitCode!=0)throw new IOException("Windows Appx operation failed ("+process.ExitCode+"): "+error);return output.ToString();
            }
        }
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiEnumProductsExW")]private static extern uint MsiEnumProductsEx(string product,string sid,uint context,uint index,StringBuilder id,out uint installedContext,StringBuilder installedSid,ref uint sidLength);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiGetProductInfoExW")]private static extern uint MsiGetProductInfoEx(string product,string sid,uint context,string property,StringBuilder value,ref uint size);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiGetComponentPathExW")]private static extern int MsiGetComponentPathEx(string product,string component,string sid,uint context,StringBuilder path,ref uint size);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiGetComponentPathW")]private static extern int MsiGetComponentPath(string product,string component,StringBuilder path,ref uint size);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiQueryComponentStateW")]private static extern uint MsiQueryComponentState(string product,string sid,uint context,string component,out int state);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiQueryFeatureStateW")]private static extern int MsiQueryFeatureState(string product,string feature);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiConfigureProductExW")]private static extern uint MsiConfigureProductEx(string product,int level,int state,string properties);
        [DllImport("msi.dll")]private static extern uint MsiSetInternalUI(uint level,IntPtr window);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiOpenDatabaseW")]private static extern uint MsiOpenDatabase(string path,IntPtr persistence,out uint database);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiDatabaseOpenViewW")]private static extern uint MsiDatabaseOpenView(uint database,string query,out uint view);
        [DllImport("msi.dll")]private static extern uint MsiViewExecute(uint view,uint record);
        [DllImport("msi.dll")]private static extern uint MsiViewFetch(uint view,out uint record);
        [DllImport("msi.dll",CharSet=CharSet.Unicode,EntryPoint="MsiRecordGetStringW")]private static extern uint MsiRecordGetString(uint record,uint field,StringBuilder value,ref uint size);
        [DllImport("msi.dll")]private static extern uint MsiCloseHandle(uint handle);
    }
}
