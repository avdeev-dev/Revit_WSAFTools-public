using System;
using System.IO;
using System.Text;
using System.Linq;

namespace WFAS.Update
{
    public sealed class UpdateSource
    {
        public string Mode { get; }
        public string Folder { get; }
        public UpdateSource(string mode,string folder="")
        {
            if(mode!="GitHub"&&mode!="Folder")throw new ArgumentException("Источник обновлений.");
            if(mode=="Folder"){
                folder=(folder??"").Trim();
                // Reuse constructor validation without accessing the network.
                using(var check=new FolderReleaseClient(folder,"WFAS_Tools",2024,Channel.Stable)){}
                if(folder.Any(char.IsControl))throw new ArgumentException("Недопустимый путь.");
                Folder=Path.GetFullPath(folder);
            }else Folder="";
            Mode=mode;
        }
        public IReleaseClient Open(string product,int year,Channel channel)
            =>Mode=="Folder"?(IReleaseClient)new FolderReleaseClient(Folder,product,year,channel):new GitHubCatalogClient(product,year,channel);
        public byte[] Encode()=>new UTF8Encoding(false,true).GetBytes(Mode+"\n"+Folder+"\n");
        public static UpdateSource Decode(byte[] bytes)
        {
            if(bytes==null||bytes.Length>4096)throw new InvalidDataException("Размер настроек источника.");
            var rows=new UTF8Encoding(false,true).GetString(bytes).Split('\n');
            if(rows.Length!=3||rows[2]!="")throw new InvalidDataException("Формат настроек источника.");
            var s=new UpdateSource(rows[0],rows[1]);
            if(!s.Encode().SequenceEqual(bytes))throw new InvalidDataException("Настройки источника неканонические.");
            return s;
        }
    }
}
