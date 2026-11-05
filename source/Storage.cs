using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
namespace SlicerCleaner
{
    public interface IStorage
    {
        bool Exists(string path, bool directory);
        FileAttributes Attributes(string path);
        byte[] ReadSlice(string path, long offset, int maximum);
        ExecutableIdentity ReadExecutableIdentity(string path);
        IEnumerable<string> Entries(string directory);
        void AssertNoLinks(string path);
        FileStamp Snapshot(string path, bool directory);
        FileStamp SnapshotIdentity(string path,bool directory);
        FileStamp FingerprintForCopy(string path,CancellationToken cancellation);
        FileStamp SnapshotContent(string path, CancellationToken cancellation, out string reason, bool preserveOpaque = false, bool fingerprintOnly = false);
        void DeleteVerified(PlanItem item, ExecutionScope scope, CancellationToken cancellation);
        bool DeleteEmptyDirectory(DirectoryStamp directory, RootTarget root, ExecutionScope scope);
        IDisposable Lease(string directory);
        IDisposable HoldRead(IEnumerable<string> files);
        void EnsureDirectory(string path);
        TextWriter OpenText(string path);
        void CopyVerified(string source,string target,FileStamp expected,CancellationToken token);
        void WriteNewFile(string path,byte[] bytes);
        void RemoveRelocatedModel(ModelArchiveReceipt receipt,ModelArchiveEntry entry,ExecutionScope scope,CancellationToken token);
    }
    internal sealed class WindowsStorage : IStorage
    {
        public WindowsStorage() { RuntimeIsolation.RequireProductionAccess(); }
        public bool Exists(string path, bool directory) { return NativeFiles.Exists(path, directory); }
        public FileAttributes Attributes(string path) { return SafeFile.GetAttributes(path); }
        public ExecutableIdentity ReadExecutableIdentity(string path) { return WindowsExecutableIdentity.Read(path); }
        public byte[] ReadSlice(string path, long offset, int maximum) {
            RuntimeIsolation.RequireProductionAccess();
            if (offset < 0 || maximum < 0 || maximum > 2097152) throw new IOException("Evidence read limit.");
            PathRules.AssertNoLinks(path);
            using (IDisposable lease = new NativeFiles.DirectoryChainLease(Path.GetDirectoryName(path)))
            using (SafeFileStream input = new SafeFileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                FileStamp before = NativeFiles.Snapshot(path, false); if (before.Links != 1) throw new IOException("Linked evidence skipped.");
                input.Seek(offset, SeekOrigin.Begin); byte[] buffer = new byte[maximum]; int total = 0, read;
                while (total < maximum && (read = input.Read(buffer, total, maximum-total)) > 0) total += read;
                if (!before.SameFile(NativeFiles.Snapshot(path, false))) throw new IOException("Evidence changed during read.");
                Array.Resize(ref buffer, total); return buffer;
            }
        }

        public IEnumerable<string> Entries(string directory) { return SafeDirectory.EnumerateFileSystemEntries(directory); }
        public void AssertNoLinks(string path) { RuntimeIsolation.RequireProductionAccess(); PathRules.AssertNoLinks(path); }
        public FileStamp Snapshot(string path, bool directory) { return NativeFiles.Snapshot(path, directory); }
        public FileStamp SnapshotIdentity(string path,bool directory){return NativeFiles.SnapshotIdentity(path,directory);}
        public FileStamp FingerprintForCopy(string path,CancellationToken cancellation){return NativeFiles.FingerprintForCopy(path,cancellation);}
        public FileStamp SnapshotContent(string path, CancellationToken cancellation, out string reason, bool preserveOpaque = false, bool fingerprintOnly = false) { return NativeFiles.SnapshotContent(path, cancellation, out reason, preserveOpaque, fingerprintOnly); }
        public void DeleteVerified(PlanItem item, ExecutionScope scope, CancellationToken cancellation) { NativeFiles.DeleteVerified(item, scope, cancellation); }
        public bool DeleteEmptyDirectory(DirectoryStamp directory, RootTarget root, ExecutionScope scope) { return NativeFiles.DeleteEmptyDirectory(directory, root, scope); }
        public IDisposable Lease(string directory) { RuntimeIsolation.RequireProductionAccess(); return new NativeFiles.DirectoryChainLease(directory); }
        public IDisposable HoldRead(IEnumerable<string> files){RuntimeIsolation.RequireProductionAccess();return new NativeReadLease(files);}
        public void EnsureDirectory(string path) { RuntimeIsolation.RequireProductionAccess();DirectoryCreation.Ensure(this,path,Path.GetPathRoot(PathRules.Normalize(path)),p=>SafeDirectory.CreateDirectory(p)); }
        public TextWriter OpenText(string path) { RuntimeIsolation.RequireProductionAccess(); return new StreamWriter(new SafeFileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true)); }
        public void CopyVerified(string source,string target,FileStamp expected,CancellationToken token){NativeProtection.Copy(source,target,expected,token);}
        public void RemoveRelocatedModel(ModelArchiveReceipt receipt,ModelArchiveEntry entry,ExecutionScope scope,CancellationToken token){NativeFiles.RemoveRelocatedModel(receipt,entry,scope,token);}
        public void WriteNewFile(string path,byte[] bytes){RuntimeIsolation.RequireProductionAccess();PathRules.AssertNoLinks(path);using(IDisposable lease=new NativeFiles.DirectoryChainLease(Path.GetDirectoryName(path)))using(SafeFileStream output=new SafeFileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){output.Write(bytes,0,bytes.Length);output.Flush(true);}}
    }
    internal static class DirectoryCreation
    {
        internal static void Ensure(IStorage storage,string path,string anchor,Action<string> createSingle){
            path=PathRules.Normalize(path);anchor=PathRules.Normalize(anchor);
            if(!PathRules.Within(path,anchor))throw new IOException("Directory destination is outside its storage boundary.");
            storage.AssertNoLinks(anchor);if(!storage.Exists(anchor,true))throw new DirectoryNotFoundException("Directory anchor is unavailable.");
            string parent=anchor;
            foreach(string part in path.Substring(anchor.Length).TrimStart('\\').Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries)){
                string child=Path.Combine(parent,part);
                using(IDisposable lease=storage.Lease(parent)){
                    storage.AssertNoLinks(parent);if(!storage.Exists(parent,true))throw new DirectoryNotFoundException("Directory parent disappeared.");
                    storage.AssertNoLinks(child);if(!storage.Exists(child,true))createSingle(child);
                    storage.AssertNoLinks(child);storage.SnapshotIdentity(child,true);
                }
                parent=child;
            }
        }
    }

    public sealed class VirtualStorage : IStorage
    {
        private sealed class Node
        {
            public uint Id,Created,Revision = 1;
            public byte[] Bytes;
            public FileAttributes Attributes;
            public uint Links = 1;
            public bool Locked, Denied;
        }
        public const string Boundary = @"C:\SlicerCleanerVirtual";
        private readonly Dictionary<string, Node> Nodes = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        private uint NextId = 1;
        private readonly Dictionary<string,int> ReadHolds=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        private void AssertWritable(string path){int count;if(ReadHolds.TryGetValue(Key(path),out count)&&count>0)throw new IOException("Virtual protected copy is held read-only.");}
        public int RemovedFiles, RemovedDirectories, Reads;
        public bool ForceAccess;
        public Action<PlanItem> BeforeDelete;
        public Action<string,string> BeforeCopy;
        public Action<string> BeforeModelMove;
        public Action<string> BeforeDirectoryCreate;
        public Func<string, TextWriter> AuditFactory;
        public VirtualStorage() { AddDirectory(Boundary); }
        private static string Key(string path)
        {
            path = PathRules.Normalize(path);
            if (!PathRules.Within(path, Boundary)) throw new IOException("The simulator accepts only virtual paths.");
            return path;
        }
        private Node Get(string path)
        {
            Node node;
            if (!Nodes.TryGetValue(Key(path), out node)) throw new FileNotFoundException("Virtual entry missing.", path);
            if (node.Denied&&!ForceAccess) throw new UnauthorizedAccessException("Simulated access denied.");
            return node;
        }
        public void AddDirectory(string path)
        {
            path = Key(path);
            if (Nodes.ContainsKey(path)) { if ((Get(path).Attributes & FileAttributes.Directory) == 0) throw new IOException("Virtual file occupies directory."); return; }
            if (!PathRules.Same(path, Boundary)) AddDirectory(Path.GetDirectoryName(path));
            Nodes.Add(path, new Node { Id = NextId++,Created=NextId, Attributes = FileAttributes.Directory });
        }
        public void AddFile(string path, string content) { AddBytes(path, Encoding.UTF8.GetBytes(content)); }
        private void UnlinkNode(string path){AssertWritable(path);Node node=Nodes[path];Nodes.Remove(path);if((node.Attributes&FileAttributes.Directory)==0&&node.Links>1)node.Links--;}
        public void AddBytes(string path, byte[] bytes)
        { path = Key(path);AssertWritable(path); AddDirectory(Path.GetDirectoryName(path));if(Nodes.ContainsKey(path))UnlinkNode(path); Nodes[path] = new Node { Id = NextId++,Created=NextId, Bytes = (byte[])bytes.Clone(), Attributes = FileAttributes.Normal }; Identities.Remove(path); }
        public void ChangeBytesKeepingMetadata(string path, byte[] bytes) { AssertWritable(path);Get(path).Bytes = (byte[])bytes.Clone(); }
        private readonly Dictionary<string, ExecutableIdentity> Identities = new Dictionary<string, ExecutableIdentity>(StringComparer.OrdinalIgnoreCase);
        public void SetExecutableIdentity(string path, ExecutableIdentity identity) { Get(path); Identities[Key(path)] = identity.Clone(); }
        public ExecutableIdentity ReadExecutableIdentity(string path) { Snapshot(path, false); ExecutableIdentity value; return Identities.TryGetValue(Key(path), out value) ? value.Clone() : null; }
        public void SetLinks(string path, uint count) { Get(path).Links = count; }
        public void AddHardLink(string existing,string alias){Node node=Get(existing);if((node.Attributes&FileAttributes.Directory)!=0)throw new IOException("Directory hard links are not supported.");alias=Key(alias);if(Nodes.ContainsKey(alias))throw new IOException("Alias exists.");AddDirectory(Path.GetDirectoryName(alias));Nodes.Add(alias,node);node.Links++;}
        public void SetLocked(string path, bool locked) { Get(path).Locked = locked; }
        public void SetDenied(string path, bool denied) { Nodes[Key(path)].Denied = denied; }
        public void SetAttributes(string path,FileAttributes attrs){Get(path).Attributes=attrs;}
        public void SetReparse(string path) { Get(path).Attributes |= FileAttributes.ReparsePoint; }
        public byte[] ReadSlice(string path, long offset, int maximum) {
            if (offset < 0 || maximum < 0 || maximum > 2097152) throw new IOException("Evidence read limit.");
            Snapshot(path, false); byte[] bytes = Get(path).Bytes; int count = (int)Math.Min(maximum, Math.Max(0, bytes.LongLength-offset)); byte[] result = new byte[count]; if(count>0) Array.Copy(bytes, offset, result, 0, count); return result;
        }
        public string ReadText(string path) { return Encoding.UTF8.GetString(Get(path).Bytes); }
        public bool Contains(string path) { return Nodes.ContainsKey(Key(path)); }
        public int Count { get { return Nodes.Count; } }
        public bool Exists(string path, bool directory)
        {
            Node node;
            if (!Nodes.TryGetValue(Key(path), out node)) return false;
            bool actual = (Get(path).Attributes & FileAttributes.Directory) != 0;
            if (actual != directory) throw new IOException("Virtual entry type changed.");
            return true;
        }
        public FileAttributes Attributes(string path) { return Get(path).Attributes; }
        public IEnumerable<string> Entries(string directory)
        {
            if (!Exists(directory, true)) throw new DirectoryNotFoundException();
            string parent=Key(directory);string prefix=parent+"\\";
            return Nodes.Keys.Where(p=>p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&p.IndexOf('\\',prefix.Length)<0).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray();
        }
        public void AssertNoLinks(string path)
        {
            path = Key(path);
            while (PathRules.Within(path, Boundary))
            {
                Node n;
                if (Nodes.TryGetValue(path, out n) && (n.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Virtual reparse point preserved.");
                if (PathRules.Same(path, Boundary)) break;
                path = Path.GetDirectoryName(path);
            }
        }
        public FileStamp Snapshot(string path, bool directory)
        {
            AssertNoLinks(path);
            if (!Exists(path, directory)) throw new FileNotFoundException();
            Node n = Get(path);
            if (n.Locked) throw new IOException("Virtual file locked.");
            return new FileStamp { Volume = 1, IndexLow = n.Id,CreatedLow=n.Created, WriteLow = n.Revision, Length = directory ? 0 : n.Bytes.Length, Links = n.Links, Directory = directory };
        }
        public FileStamp SnapshotIdentity(string path,bool directory){AssertNoLinks(path);if(!Exists(path,directory))throw new FileNotFoundException();Node n=Get(path);return new FileStamp{Volume=1,IndexLow=n.Id,CreatedLow=n.Created,WriteLow=n.Revision,Length=directory?0:n.Bytes.Length,Links=n.Links,Directory=directory};}
        public FileStamp FingerprintForCopy(string path,CancellationToken cancellation){
            FileStamp stamp=Snapshot(path,false);if(stamp.Links<1)throw new IOException("Invalid model link count.");
            string reason;using(MemoryStream input=new MemoryStream(Get(path).Bytes,false))stamp.Hash=NativeFiles.InspectContent(b=>input.Read(b,0,b.Length),stamp,cancellation,out reason,false,true);
            if(reason!=null||String.IsNullOrEmpty(stamp.Hash))throw new IOException("Model copy fingerprint unavailable: "+reason);return stamp;
        }
        public void ReplaceWithReusedId(string path){Node old=Get(path);uint id=old.Id;UnlinkNode(Key(path));if((old.Attributes&FileAttributes.Directory)!=0)AddDirectory(path);else AddBytes(path,old.Bytes);Get(path).Id=id;}
        public FileStamp SnapshotContent(string path, CancellationToken cancellation, out string reason, bool preserveOpaque = false, bool fingerprintOnly = false)
        {
            FileStamp stamp = Snapshot(path, false);
            reason = stamp.Links == 1 ? null : "Hard-linked file preserved";
            if (reason == null)
            {
                Reads++;
                using (MemoryStream stream = new MemoryStream(Get(path).Bytes, false))
                    stamp.Hash = NativeFiles.InspectContent(delegate(byte[] b) { return stream.Read(b, 0, b.Length); }, stamp, cancellation, out reason, preserveOpaque, fingerprintOnly);
            }
            return stamp;
        }
        public void DeleteVerified(PlanItem item, ExecutionScope scope, CancellationToken cancellation)
        {
            if (BeforeDelete != null) BeforeDelete(item);
            scope.AssertTarget(item.Root.Path); scope.AssertPath(item.Path);
            if (item.IsDirectory || !item.Remove || item.Stamp == null || !PathRules.Within(item.Path, item.Root.Path) || (!item.Root.SingleFile && PathRules.Same(item.Path, item.Root.Path))) throw new IOException("Invalid removal.");
            if (OwnedCleanupPolicy.KeepReason(item.Path, item.Root, false) != null || !OwnedCleanupPolicy.CanRemove(item.Path, item.Root)) throw new IOException("Preservation policy rejected this file.");
            if (!item.Root.Identity.SameIdentity(Snapshot(item.Root.Path, !item.Root.SingleFile))) throw new IOException("Root replaced.");
            FileStamp now = FingerprintForCopy(item.Path,cancellation);
            if (!scope.DeletionStampMatches(item.Stamp,now) || String.IsNullOrEmpty(now.Hash) || item.Stamp.Hash != now.Hash) throw new IOException("Virtual file changed or protected; preserved.");
            if((Get(item.Path).Attributes&FileAttributes.ReadOnly)!=0&&!ForceAccess)throw new UnauthorizedAccessException("Simulated readonly deletion denied.");
            if(now.Links>1&&scope.Aliases==null)throw new IOException("Shared-file unlinking requires a reviewed cleanup batch.");
            UnlinkNode(Key(item.Path));if(scope.Aliases!=null)scope.Aliases.Deleted(now);RemovedFiles++;
        }
        public bool DeleteEmptyDirectory(DirectoryStamp directory, RootTarget root, ExecutionScope scope)
        {
            if(root.Kind==RootKind.ManagedPayload)throw new IOException("Package directories are owned by the package service.");
            scope.AssertTarget(root.Path); scope.AssertPath(directory.Path);
            if (!PathRules.Within(directory.Path, root.Path)) throw new IOException("Directory outside target.");
            if (OwnedCleanupPolicy.KeepReason(directory.Path, root, true) != null) return false;
            if (!root.Identity.SameIdentity(Snapshot(root.Path, true)) || !directory.Identity.SameIdentity(Snapshot(directory.Path, true))) throw new IOException("Virtual directory replaced.");
            if (Entries(directory.Path).Any()) return false;
            Nodes.Remove(Key(directory.Path)); RemovedDirectories++; return true;
        }
        private sealed class NoOpLease : IDisposable { public void Dispose() { } }
        public IDisposable Lease(string directory) { AssertNoLinks(directory); return new NoOpLease(); }
        private sealed class ReadLease:IDisposable{private Action Release;internal ReadLease(Action release){Release=release;}public void Dispose(){if(Release!=null){Action r=Release;Release=null;r();}}}
        public IDisposable HoldRead(IEnumerable<string> files){string[] paths=files.Select(Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();foreach(string p in paths){AssertNoLinks(p);Snapshot(p,false);}foreach(string p in paths){int n;ReadHolds.TryGetValue(p,out n);ReadHolds[p]=n+1;}return new ReadLease(delegate{foreach(string p in paths){int n=ReadHolds[p]-1;if(n==0)ReadHolds.Remove(p);else ReadHolds[p]=n;}});}

        public void EnsureDirectory(string path) {DirectoryCreation.Ensure(this,path,Boundary,p=>{if(BeforeDirectoryCreate!=null)BeforeDirectoryCreate(p);AddDirectory(p);});}
        private sealed class CommitWriter : StringWriter
        {
            private readonly Action<string> Commit;
            public CommitWriter(Action<string> commit) { Commit = commit; }
            public override void Flush() { Commit(ToString()); }
            protected override void Dispose(bool disposing) { if (disposing) Commit(ToString()); base.Dispose(disposing); }
        }
        public TextWriter OpenText(string path)
        {
            path = Key(path); AssertNoLinks(path);
            if (Contains(path)) throw new IOException("Report already exists.");
            AddFile(path, ""); if (AuditFactory != null) return AuditFactory(path);
            return new CommitWriter(delegate(string text) { Get(path).Bytes = Encoding.UTF8.GetBytes(text); });
        }
        public void CopyVerified(string source,string target,FileStamp expected,CancellationToken token){
            token.ThrowIfCancellationRequested();if(BeforeCopy!=null)BeforeCopy(source,target);string reason;FileStamp actual=FingerprintForCopy(source,token);
            if(expected==null||!expected.SameFile(actual)||expected.Hash!=actual.Hash||Contains(target))throw new IOException("Protection copy verification failed.");
            AssertNoLinks(target);AddBytes(target,Get(source).Bytes);FileStamp copy=SnapshotContent(target,token,out reason,false,true);if(reason!=null||copy.Hash!=expected.Hash)throw new IOException("Protection copy hash mismatch.");
        }
        public void WriteNewFile(string path,byte[] bytes){if(Contains(path))throw new IOException("Recovery journal already exists.");AssertNoLinks(path);AddBytes(path,bytes);}
        public void SimulateInstallerRemoval(string path){string[] keys=Nodes.Keys.Where(p=>PathRules.Within(p,path)).ToArray();foreach(string key in keys)AssertWritable(key);foreach(string key in keys)UnlinkNode(key);}
        public void RemoveRelocatedModel(ModelArchiveReceipt receipt,ModelArchiveEntry entry,ExecutionScope scope,CancellationToken token){
            if(BeforeModelMove!=null)BeforeModelMove(entry.Original);receipt.ValidateEntry(entry,scope,token);scope.AssertTarget(entry.Root.Path);scope.AssertPath(entry.Original);
            if(entry.InstallerOwned||entry.KeepOriginal||entry.Root.Kind==RootKind.ManagedPayload||!entry.Root.Enabled||!PathRules.Within(entry.Original,entry.Root.Path)||OwnedCleanupPolicy.KeepReason(entry.Original,entry.Root,false)==null)throw new IOException("Not an authorized model relocation.");
            if(!entry.Root.Identity.SameIdentity(Snapshot(entry.Root.Path,!entry.Root.SingleFile)))throw new IOException("Model root was replaced.");
            string reason;FileStamp now=SnapshotContent(entry.Original,token,out reason,false,true);if(reason!=null||!entry.SourceStamp.SameFile(now)||now.Hash!=entry.Hash)throw new IOException("Original model changed; safe copy retained, cleanup stopped.");
            AssertWritable(entry.Original);Nodes.Remove(Key(entry.Original));
        }
    }
}
