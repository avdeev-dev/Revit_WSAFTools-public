using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.Update3
{
    // Shared filesystem validation and single-flight I/O; no channel selection.
    internal sealed class FolderReleaseIo
    {
        int running;
        internal static string Root(string root)
        {
            if(string.IsNullOrWhiteSpace(root)||root.Length>1024||!Path.IsPathRooted(root))
                throw new ArgumentException("Укажите полный путь к папке обновлений.");
            if(Path.DirectorySeparatorChar=='\\'){
                if(root.StartsWith(@"\\?\",StringComparison.Ordinal)||root.StartsWith(@"\\.\",StringComparison.Ordinal)||
                    !(root.StartsWith(@"\\",StringComparison.Ordinal)||(root.Length>=3&&char.IsLetter(root[0])&&root[1]==':'&&(root[2]=='\\'||root[2]=='/'))))
                    throw new ArgumentException("Требуется обычный абсолютный путь или UNC.");
            }
            return Path.GetFullPath(root);
        }
        // Never start a second file operation while the first one is blocked.
        // Windows SMB opens may remain in OS I/O beyond cancellation; this
        // does not block Revit UI, nor spawn new abandoned workers.
        internal Task<T> Run<T>(Func<CancellationToken,T> work,CancellationToken token)
        {
            if(Interlocked.CompareExchange(ref running,1,0)!=0)
                throw new InvalidOperationException("Проверка папки уже выполняется.");
            return Task.Run(()=>{
                try{
                    using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                        deadline.CancelAfter(TimeSpan.FromMinutes(2));
                        deadline.Token.ThrowIfCancellationRequested();
                        return work(deadline.Token);
                    }
                }finally{Interlocked.Exchange(ref running,0);}
            });
        }
        internal static void Ordinary(string path,CancellationToken token)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p)){
                token.ThrowIfCancellationRequested();
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Ссылки в папке обновлений не поддерживаются.");
            }
        }
        internal static byte[] Read(string path,int limit,long? exact,CancellationToken token,bool pointer=false)
        {
            Ordinary(path,token);
            token.ThrowIfCancellationRequested();
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,pointer?FileShare.Read|FileShare.Delete:FileShare.Read)){
                long length=f.Length;
                if(length<=0||length>limit||(exact.HasValue&&length!=exact.Value))
                    throw new InvalidDataException("Недопустимый размер файла обновления.");
                byte[] data=new byte[(int)length];int offset=0;
                while(offset<data.Length){
                    token.ThrowIfCancellationRequested();
                    int n=f.Read(data,offset,Math.Min(32768,data.Length-offset));
                    if(n==0)throw new EndOfStreamException("Файл обновления не полностью опубликован.");
                    offset+=n;
                }
                if(f.ReadByte()!=-1)throw new InvalidDataException("Файл изменился при чтении.");
                token.ThrowIfCancellationRequested();
                return data;
            }
        }
    }
}
