using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
namespace SlicerCleaner
{
    public sealed class PackageStorageName { public string Name; public EvidenceFile Proof; }
    public static class PackageIdentity
    {
        private const int Limit = 262144;
        private static Dictionary<string, object> Object(byte[] bytes)
        {
            string json = new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
            return new JavaScriptSerializer { MaxJsonLength=2097152, RecursionLimit=40 }.DeserializeObject(json) as Dictionary<string,object>;
        }
        private static byte[] Slice(IStorage storage,string path,long offset,int size)
        { byte[] bytes=storage.ReadSlice(path,offset,size);if(bytes.Length!=size)throw new IOException("Truncated package metadata.");return bytes; }
        private static byte[] Metadata(IStorage storage,string path,bool asar)
        {
            FileStamp stamp=storage.Snapshot(path,false);if(stamp.Links!=1)throw new IOException("Linked metadata rejected.");
            if(!asar){if(stamp.Length>Limit)throw new IOException("Package JSON size limit.");return Slice(storage,path,0,(int)stamp.Length);}
            byte[] initial=Slice(storage,path,0,16);
            uint size=BitConverter.ToUInt32(initial,4), length=BitConverter.ToUInt32(initial,12);
            if(BitConverter.ToUInt32(initial,0)!=4 || size<8 || size>2097152 || length>size-8 || 8L+size>stamp.Length || BitConverter.ToUInt32(initial,8)>size-4)throw new IOException("Invalid ASAR header.");
            Dictionary<string,object> header=Object(Slice(storage,path,16,(int)length));object files,entry;
            if(header==null||!header.TryGetValue("files",out files)||!(files is Dictionary<string,object>)||!((Dictionary<string,object>)files).TryGetValue("package.json",out entry)||!(entry is Dictionary<string,object>))return null;
            Dictionary<string,object> file=(Dictionary<string,object>)entry;object offsetValue,sizeValue;
            if(file.ContainsKey("link")||file.ContainsKey("unpacked")||!file.TryGetValue("offset",out offsetValue)||!file.TryGetValue("size",out sizeValue))return null;
            long offset;int count;
            if(!(offsetValue is string)||!Int64.TryParse((string)offsetValue,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out offset)||!Int32.TryParse(Convert.ToString(sizeValue,System.Globalization.CultureInfo.InvariantCulture),out count)||offset<0||count<0||count>Limit)throw new IOException("Invalid ASAR package bounds.");
            long start=checked(8L+size+offset);if(start>stamp.Length-count)throw new IOException("ASAR package outside file.");
            return Slice(storage,path,start,count);
        }
        public static IEnumerable<PackageStorageName> StorageNames(Product p,string directory,ExecutionScope scope,List<string> notes,CancellationToken token)
        {
            List<PackageStorageName> result=new List<PackageStorageName>();
            foreach(string relative in new[]{"package.json",@"resources\app\package.json",@"resources\app.asar.unpacked\package.json",@"resources\app.asar"}){
                token.ThrowIfCancellationRequested();string path=Path.Combine(directory,relative);
                try{
                    if(!scope.Storage.Exists(path,false))continue;scope.AssertPath(path);bool asar=path.EndsWith(".asar",StringComparison.OrdinalIgnoreCase);
                    byte[] bytes=Metadata(scope.Storage,path,asar);if(bytes==null)continue;
                    Dictionary<string,object> json=Object(bytes);object nameValue,productValue;
                    if(json==null||!json.TryGetValue("name",out nameValue)||!(nameValue is string))continue;
                    string name=(string)nameValue;
                    bool identity=json.TryGetValue("productName",out productValue)&&productValue is string&&ResidueDiscovery.IdentityValue(p,(string)productValue)||ResidueDiscovery.IdentityValue(p,name);
                    if(!identity||name.Length<5||name.Length>128||name!=Path.GetFileName(name)||name.IndexOfAny(new[]{'/','\\',':','*','?'})>=0||ResidueDiscovery.GenericName(name))continue;
                    PathRules.Normalize(@"C:\Validation\"+name);
                    string reason;FileStamp proof=scope.Storage.SnapshotContent(path,token,out reason,false,true);
                    if(reason!=null||!bytes.SequenceEqual(Metadata(scope.Storage,path,asar)))throw new IOException("Package metadata changed during discovery.");
                    result.Add(new PackageStorageName{Name=name,Proof=new EvidenceFile{Path=path,Stamp=proof}});
                }catch(OperationCanceledException){throw;}catch(Exception ex){notes.Add("Package metadata ignored: "+relative+" | "+ex.Message);}
            }
            return result;
        }
    }
}
