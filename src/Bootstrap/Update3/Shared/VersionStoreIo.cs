using System;
using System.IO;

namespace WFAS.Update3
{
    internal static class VersionStoreIo
    {
        internal static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Reparse point");
        }
        internal static void MakeDirectory(string p)
        {
            if(!Directory.Exists(p)){
                string parent=Path.GetDirectoryName(p);
                if(string.IsNullOrEmpty(parent)||parent==p)throw new DirectoryNotFoundException(p);
                MakeDirectory(parent);Directory.CreateDirectory(p);
            }
            Ordinary(p);
        }
        internal static byte[] Read(string path,int max)
        {
            Ordinary(path);
            using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(s.Length<=0||s.Length>max)throw new InvalidDataException("File size");
                var bytes=new byte[(int)s.Length];int pos=0;
                while(pos<bytes.Length){int n=s.Read(bytes,pos,bytes.Length-pos);if(n==0)throw new EndOfStreamException();pos+=n;}
                if(s.ReadByte()!=-1)throw new InvalidDataException("File changed");
                return bytes;
            }
        }
        internal static void WriteNew(string p,byte[] bytes)
        {
            Ordinary(Path.GetDirectoryName(p));
            using(var s=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)){s.Write(bytes,0,bytes.Length);s.Flush(true);}
        }
        internal static FileStream Lock(string p,FileShare share)
        {
            Ordinary(Path.GetDirectoryName(p));
            if(File.Exists(p))Ordinary(p);
            var f=new FileStream(p,FileMode.OpenOrCreate,FileAccess.ReadWrite,share);
            try{Ordinary(p);return f;}catch{f.Dispose();throw;}
        }
    }
}
