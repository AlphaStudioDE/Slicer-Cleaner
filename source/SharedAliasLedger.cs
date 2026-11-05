using System;
using System.Collections.Generic;
using System.IO;
namespace SlicerCleaner {
    internal sealed class SharedAliasLedger:IDisposable {
        private readonly ExecutionScope Scope;
        private readonly Dictionary<string,uint> Removed=new Dictionary<string,uint>();
        internal SharedAliasLedger(ExecutionScope scope){if(scope.Aliases!=null)throw new IOException("A cleanup alias batch is already active.");Scope=scope;scope.Aliases=this;}
        private static string Key(FileStamp s){return s.Volume+"|"+s.IndexHigh+"|"+s.IndexLow+"|"+s.CreatedHigh+"|"+s.CreatedLow;}
        internal bool Matches(FileStamp expected,FileStamp current){
            uint count;Removed.TryGetValue(Key(expected),out count);
            return expected.SameIdentity(current)&&expected.Length==current.Length&&expected.WriteHigh==current.WriteHigh&&expected.WriteLow==current.WriteLow&&expected.Links>count&&expected.Links-count==current.Links;
        }
        internal void Deleted(FileStamp stamp){string key=Key(stamp);uint count;Removed.TryGetValue(key,out count);Removed[key]=checked(count+1);}
        public void Dispose(){if(Scope.Aliases==this)Scope.Aliases=null;Removed.Clear();}
    }
}
