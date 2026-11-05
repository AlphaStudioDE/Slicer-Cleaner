using System;
using System.Text;
using System.Text.RegularExpressions;

namespace SlicerCleaner
{
    internal sealed class ModelTextDetector
    {
        private readonly Decoder Decoder;
        private readonly bool Conservative;
        private readonly char[] Chars = new char[65540];
        private string Carry = "";
        private bool Asset, Meshes, Metadata, Geometry, Vertices, Faces;
        private ModelTextDetector(Encoding encoding, bool conservative = false) { Decoder = encoding.GetDecoder(); Conservative = conservative; }

        public static ModelTextDetector Create(byte[] bytes, int count, bool strict = false)
        {
            if(count>=2 && bytes[0]==0xFF && bytes[1]==0xFE)return new ModelTextDetector(Encoding.Unicode, strict);
            if(count>=2 && bytes[0]==0xFE && bytes[1]==0xFF)return new ModelTextDetector(Encoding.BigEndianUnicode, strict);
            if(count==0)return null;

            int evenZero=0, oddZero=0, pairs=Math.Min(count/2,512);
            for(int i=0;i<pairs;i++){if(bytes[i*2]==0)evenZero++;if(bytes[i*2+1]==0)oddZero++;}
            if(pairs>=4 && oddZero*4>pairs*3 && evenZero*4<pairs)return new ModelTextDetector(Encoding.Unicode, strict);
            if(pairs>=4 && evenZero*4>pairs*3 && oddZero*4<pairs)return new ModelTextDetector(Encoding.BigEndianUnicode, strict);
            int controls=0, sample=Math.Min(count,1024);
            for(int i=0;i<sample;i++)if(bytes[i]==0 || (bytes[i]<32 && bytes[i]!=9 && bytes[i]!=10 && bytes[i]!=13))controls++;
            return controls*20>sample ? null : new ModelTextDetector(strict ? (Encoding)new UTF8Encoding(false, true) : Encoding.UTF8, strict);
        }

        public string Feed(byte[] bytes, int count) { return FeedCore(bytes, count, false); }
        public string Finish() { return FeedCore(new byte[0], 0, true); }
        private string FeedCore(byte[] bytes, int count, bool flush)
        {
            int chars=Decoder.GetChars(bytes,0,count,Chars,0,flush);
            string text=Carry+new string(Chars,0,chars);
            if (Conservative && Regex.IsMatch(text, "\"(?:model|models|mesh|meshes|vertices|geometry|geometries|project|workspace|scene|objects|nodes)\"\\s*:", RegexOptions.IgnoreCase)) return "Possible embedded project/workspace data preserved";
            Asset |= text.Contains("\"asset\""); Meshes |= text.Contains("\"meshes\"") || text.Contains("\"scenes\"");
            Metadata |= text.Contains("\"metadata\""); Geometry |= text.Contains("\"geometries\"") || text.Contains("\"vertices\"");
            if((Asset&&Meshes)||(Metadata&&Geometry))return "JSON model markers found during full-file scan";
            if(text.IndexOf("schemas.microsoft.com/3dmanufacturing",StringComparison.OrdinalIgnoreCase)>=0 || text.IndexOf("<amf",StringComparison.OrdinalIgnoreCase)>=0)
                return "XML model markers found during full-file scan";
            if(text.IndexOf("ISO-10303-21;",StringComparison.OrdinalIgnoreCase)>=0)return "STEP model markers found during full-file scan";
            Vertices |= Regex.IsMatch(text,@"(?m)^v[ \t]+[-+\d.]"); Faces |= Regex.IsMatch(text,@"(?m)^f[ \t]+\d");
            if(Vertices&&Faces)return "OBJ model markers found during full-file scan";
            if(Regex.IsMatch(text,@"(?im)^[ \t]*(?:N\d{1,12}[ \t]+)?[GM](?:0?[012389]|2[0189]|9[012]|10[49]|1[49]0)(?:[ \t]|[XYZEFSP])"))
                return "G-code markers found during full-file scan";
            Carry=text.Substring(Math.Max(0,text.Length-4096));
            return null;
        }
    }
}
