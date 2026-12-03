#if REVIT2024
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace WFAS.HotUpdate
{
    // Transitional internal names preserve the existing queue exception handling.
    // No worker process is started by this candidate gate.
    internal sealed class MetadataWorkerPendingException : InvalidOperationException
    {
        internal MetadataWorkerPendingException():base("Проверка метаданных выполняется. Повторите операцию.") {}
    }

    // Called under the product's existing single-writer lock.
    internal sealed class MetadataWorkerLoaderGate
    {
        const int LimitSeconds = 30;
        Task<MetadataWorkerClient.Result> pending;
        string key;
        Stopwatch elapsed;
        internal bool HasPins(string product) { return product=="WFAS_Tools" || product=="PBCord"; }

        internal MetadataWorkerClient.Result Require(string product,string path,byte[] baseline,byte[] candidate,byte mode)
        {
            if (!HasPins(product) || mode>2 || baseline==null || (mode==0)!=(baseline.Length==0) ||
                baseline.Length>LiteMetadata2024.MaxDll || candidate==null || candidate.Length==0 ||
                candidate.Length>LiteMetadata2024.MaxDll)
                throw new InvalidDataException("Invalid inspection request.");
            string candidateHash=LiteMetadata2024.Hash(candidate);
            string baselineHash=baseline.Length==0?"-":LiteMetadata2024.Hash(baseline);
            string request=product+":"+mode+":"+baselineHash+":"+candidateHash;
            if(pending!=null&&!pending.IsCompleted)
            {
                // No second concurrent inspection or unsafe thread abort.
                if(elapsed.Elapsed.TotalSeconds>LimitSeconds)
                    throw new InvalidDataException("Metadata inspection timeout; restart required if inspection remains blocked.");
                throw new MetadataWorkerPendingException();
            }
            if(pending==null||key!=request)
            {
                if(pending!=null&&pending.IsFaulted){var ignored=pending.Exception;}
                key=request;
                var clock=Stopwatch.StartNew();
                elapsed=clock;
                pending=Task.Run(()=>{
                    byte[] loader;
                    using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        if(s.Length<=0||s.Length>LiteMetadata2024.MaxDll)throw new InvalidDataException("Loader size.");
                        loader=new byte[(int)s.Length];int offset=0;
                        while(offset<loader.Length)
                        {int count=s.Read(loader,offset,loader.Length-offset);if(count==0)throw new EndOfStreamException();offset+=count;}
                        if(s.ReadByte()!=-1)throw new InvalidDataException("Loader changed.");
                    }
                    var host=typeof(MetadataWorkerLoaderGate).Assembly;
                    if(!string.Equals(Path.GetFullPath(path),Path.GetFullPath(host.Location),StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unexpected loader path.");
                    var l=LiteMetadata2024.Read(loader);
                    if(l.Name!=(product=="WFAS_Tools"?"VKiPT.Utilities":"PBCord.Loader")||
                        l.Version!=host.GetName().Version||l.Version.Revision!=0||l.Version<=new Version(0,0,0,0)||
                        l.Year!="2024"||!HotContractPolicy.Matches(product,l.Schema,l.Product,l.Revision)||
                        !HotContractRuntimeGate.MatchesAssembly(host,product,"2024"))
                        throw new InvalidDataException("Loader identity.");
                    var b=mode==0?null:LiteMetadata2024.Require(baseline,product,l.ToolsContract,null,null);
                    var e=LiteMetadata2024.Require(candidate,product,l.ToolsContract,b,mode==1?b.Version:null);
                    if(clock.Elapsed.TotalSeconds>LimitSeconds)
                        throw new InvalidDataException("Metadata inspection exceeded deadline.");
                    if(e.Digest!=candidateHash||(b!=null&&b.Digest!=baselineHash))
                        throw new InvalidDataException("Inspection bytes changed.");
                    return new MetadataWorkerClient.Result(l.Digest,baselineHash,e.Digest,e.Version);
                });
                throw new MetadataWorkerPendingException();
            }
            var result=pending.GetAwaiter().GetResult();
            if(result.CandidateHash!=candidateHash||result.BaselineHash!=baselineHash)
                throw new InvalidDataException("Inspection evidence mismatch.");
            pending=null;key=null;elapsed=null;
            return result;
        }
    }
}
#endif
