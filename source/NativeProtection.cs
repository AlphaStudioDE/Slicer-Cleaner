using System;
using System.IO;
using System.Threading;
namespace SlicerCleaner
{
    internal static class NativeProtection
    {
        public static void Copy(string source,string target,FileStamp expected,CancellationToken token){
            RuntimeIsolation.RequireProductionAccess();if(expected==null||String.IsNullOrEmpty(expected.Hash)||expected.Links<1)throw new IOException("Model has no complete protection fingerprint.");
            PathRules.AssertNoLinks(source);PathRules.AssertNoLinks(target);
            using(IDisposable sourceLease=new NativeFiles.DirectoryChainLease(Path.GetDirectoryName(source)))
            using(IDisposable targetLease=new NativeFiles.DirectoryChainLease(Path.GetDirectoryName(target)))
            using(SafeFileStream input=new SafeFileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read)){
                FileStamp before=NativeFiles.Snapshot(source,false);if(!expected.SameFile(before))throw new IOException("Model changed before protection copy.");
                using(SafeFileStream output=new SafeFileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){
                    byte[] buffer=new byte[1048576];int count;while((count=input.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();output.Write(buffer,0,count);}output.Flush(true);
                }
                string reason;FileStamp copy=NativeFiles.SnapshotContent(target,token,out reason,false,true);
                if(reason!=null||copy.Hash!=expected.Hash||copy.Length!=expected.Length||!expected.SameFile(NativeFiles.Snapshot(source,false)))throw new IOException("Durable protection copy verification failed.");
            }
        }
    }
}
