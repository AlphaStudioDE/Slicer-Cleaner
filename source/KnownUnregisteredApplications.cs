using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
namespace SlicerCleaner {
    internal static class KnownUnregisteredApplications {
        internal static bool DigestMatches(string fingerprint,string expectedHex){
            if(String.IsNullOrEmpty(fingerprint)||expectedHex==null||expectedHex.Length!=64||expectedHex.Any(c=>!Uri.IsHexDigit(c)))return false;
            if(fingerprint.Length==64&&fingerprint.All(Uri.IsHexDigit))return String.Equals(fingerprint,expectedHex,StringComparison.OrdinalIgnoreCase);
            try{byte[] bytes=Convert.FromBase64String(fingerprint);return bytes.Length==32&&String.Equals(BitConverter.ToString(bytes).Replace("-",""),expectedHex,StringComparison.OrdinalIgnoreCase);}catch(FormatException){return false;}
        }
        internal static EvidenceFile Witness(Product product,string path,ExecutionScope scope,CancellationToken token){
            return Witness(product,path,scope,token,product.UnregisteredExecutableHashes);
        }
        internal static EvidenceFile Witness(Product product,string path,ExecutionScope scope,CancellationToken token,IEnumerable<string> rules){
            if(String.IsNullOrWhiteSpace(path)||!Discovery.DedicatedLeaf(product,path))return null;
            foreach(string rule in rules??new string[0]){
                token.ThrowIfCancellationRequested();string[] parts=rule.Split('|');if(parts.Length!=2)throw new IOException("Invalid executable proof rule.");
                string file=Path.Combine(path,parts[0]);scope.AssertPath(file);if(!scope.Storage.Exists(file,false))continue;
                string reason;FileStamp stamp=scope.Storage.SnapshotContent(file,token,out reason,false,true);
                if(reason!=null||stamp==null||stamp.Links!=1||!DigestMatches(stamp.Hash,parts[1]))continue;
                ExecutableIdentity pe=scope.Storage.ReadExecutableIdentity(file);if(pe==null||!pe.PortableExecutable)continue;
                return new EvidenceFile{Path=file,Stamp=stamp,Executable=false};
            }
            return null;
        }
        internal static void Add(InventorySnapshot inventory,Func<Product,ExecutionScope> scopeFor,CancellationToken token){
            foreach(Product product in Catalog.All.Where(p=>p.CanClean&&p.Automatic!=null&&(p.UnregisteredExecutableHashes??new string[0]).Length>0)){
                ExecutionScope scope=scopeFor(product);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(string platform in product.Automatic.Bases)foreach(string relative in product.Automatic.Namespaces){
                    token.ThrowIfCancellationRequested();string basis;if(!inventory.Bases.TryGetValue(platform,out basis))continue;
                    string path=Path.Combine(basis,relative);if(!seen.Add(PathRules.Normalize(path)))continue;
                    try{
                        scope.AssertTarget(path);
                        if(inventory.Raw.Any(r=>r.InstallPath!=null&&(PathRules.Within(path,r.InstallPath)||PathRules.Within(r.InstallPath,path)))||
                            inventory.Installations.Any(i=>i.InstallPath!=null&&(PathRules.Within(path,i.InstallPath)||PathRules.Within(i.InstallPath,path))))continue;
                        if(Witness(product,path,scope,token)==null)continue;
                        inventory.Installations.Add(new Installation{Product=product,InstallPath=path,Description="Unregistered application; automatically verified against reviewed vendor files"});
                    }catch(OperationCanceledException){throw;}catch(Exception ex){inventory.Notes.Add("Unregistered application candidate preserved: "+product.Name+" | "+ex.Message);}
                }
            }
        }
    }
}
