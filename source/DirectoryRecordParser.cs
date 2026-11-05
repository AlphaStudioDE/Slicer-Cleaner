using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
namespace SlicerCleaner
{
    internal static class DirectoryRecordParser
    {
        internal static string[] Parse(byte[] buffer,string directory){
            if(buffer==null||buffer.Length<104||buffer.Length>65536)throw new IOException("Invalid directory buffer.");
            PathRules.Normalize(directory);var names=new List<string>();int offset=0;
            while(true){
                if(offset<0||offset>buffer.Length-104)throw new IOException("Truncated directory record.");
                uint next=BitConverter.ToUInt32(buffer,offset),length=BitConverter.ToUInt32(buffer,offset+60);
                if(length==0||(length&1)!=0||length>(uint)(buffer.Length-offset-104))throw new IOException("Invalid directory filename length.");
                if(next!=0&&((next&7)!=0||next<104+length||next>(uint)(buffer.Length-offset-104)))throw new IOException("Overlapping or unaligned directory record.");
                string name=new UnicodeEncoding(false,false,true).GetString(buffer,offset+104,(int)length);
                if(name!="."&&name!=".."){
                    if(name.IndexOfAny(new[]{'\\','/',':','\0'})>=0)throw new IOException("Invalid directory name.");
                    string path=Path.Combine(directory,name);PathRules.Normalize(path);names.Add(path);
                }
                if(next==0)break;offset=checked(offset+(int)next);
            }
            return names.ToArray();
        }
    }
}
