using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities.Loader
{
    // Local publisher protocol, deliberately independent of Revit and PBCord types.
    internal sealed class HotUpdateRequest
    {
        internal const long MaxArchive=100L*1024*1024;
        internal readonly string Id,Hash,Channel;
        internal readonly Version Version;
        HotUpdateRequest(string id,string hash,Version version,string channel)
        { Id=id;Hash=hash;Version=version;Channel=channel; }

        internal static bool TryParse(string text,out HotUpdateRequest request)
        {
            request=null;
            if(string.IsNullOrEmpty(text)||text.Length>512)return false;
            var rows=text.Replace("\r\n","\n").TrimEnd('\n').Split('\n');
            if((rows.Length!=3&&rows.Length!=4)||!Guid.TryParseExact(rows[0],"N",out var id)||id==Guid.Empty||
                !Regex.IsMatch(rows[1],@"\A[0-9a-fA-F]{64}\z")||
                !Regex.IsMatch(rows[2],@"\A[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\z")||
                !System.Version.TryParse(rows[2],out var v)||v.ToString(3)!=rows[2]||
                (rows.Length==4&&rows[3]!="Alpha"&&rows[3]!="Stable"))return false;
            request=new HotUpdateRequest(id.ToString("N"),rows[1].ToUpperInvariant(),new Version(v.Major,v.Minor,v.Build,0),rows.Length==4?rows[3]:null);
            return true;
        }

        internal string Text=>Channel==null?Id+"\n"+Hash+"\n"+Version.ToString(3)+"\n":Id+"\n"+Hash+"\n"+Version.ToString(3)+"\n"+Channel+"\n";
        internal string Key=>Id+":"+Hash+":"+Version.ToString(3)+":"+(Channel??"legacy");
        internal string Package(string root)=>Path.Combine(root,Id,"package.zip");
        internal string Status(string root)=>Path.Combine(root,"status_"+Id+".txt");
        internal static bool IsYear(string year)=>year=="2024"||year=="2025"||year=="2026"||year=="2027";
        internal static bool Newer(Version candidate,Version current)=>candidate!=null&&current!=null&&candidate>current;

        internal static string ReadSmall(string file)
        {
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(f.Length>8192)throw new InvalidDataException("Слишком большой файл очереди.");
                using(var reader=new StreamReader(f,Encoding.UTF8,true))return reader.ReadToEnd();
            }
        }

        internal static void AtomicWrite(string path,string text,bool replace)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] data=new UTF8Encoding(false).GetBytes(text);
                    f.Write(data,0,data.Length);f.Flush(true);
                }
                if(replace&&File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
        }
    }
}
