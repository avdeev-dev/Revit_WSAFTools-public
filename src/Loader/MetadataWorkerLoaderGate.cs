#if REVIT2024
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.HotUpdate
{
    internal sealed class MetadataWorkerPendingException : InvalidOperationException
    { internal MetadataWorkerPendingException():base("Проверка MetadataWorker выполняется. Повторите операцию."){} }

    // One background request per loader/session; no Revit API on worker threads.
    // Called only under the existing loader's single-writer synchronization.
    internal sealed class MetadataWorkerLoaderGate
    {
        Task<MetadataWorkerClient.Result> pending;
        string key;
        internal bool HasPins(string product)
        { return MetadataWorkerPackage.Approved(product,"2024").Count>0; }

        internal MetadataWorkerClient.Result Require(string product,string path,byte[] baseline,byte[] candidate,byte mode)
        {
            var pins=MetadataWorkerPackage.Approved(product,"2024");
            if(pins.Count==0)throw new InvalidDataException("MetadataWorker не принят. Требуется полная установка.");
            string candidateHash=MetadataWorkerClient.Hash(candidate);
            string baselineHash=baseline.Length==0?"-":MetadataWorkerClient.Hash(baseline);
            string request=product+":"+mode+":"+baselineHash+":"+candidateHash;
            if(pending!=null&&!pending.IsCompleted)throw new MetadataWorkerPendingException();
            if(pending==null||key!=request)
            {
                if(pending!=null&&pending.IsFaulted){var ignored=pending.Exception;}
                key=request;
                // Read the installed loader and perform all subprocess work off the UI thread.
                // Baseline/candidate are private immutable-by-convention loader-owned byte arrays.
                pending=Task.Run(async ()=>{
                    byte[] loader;
                    using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        if(s.Length<=0||s.Length>64L*1024*1024)throw new InvalidDataException("Loader size.");
                        loader=new byte[(int)s.Length];int offset=0;
                        while(offset<loader.Length){int n=s.Read(loader,offset,loader.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
                        if(s.ReadByte()!=-1)throw new InvalidDataException("Loader changed.");
                    }
                    return await MetadataWorkerClient.InspectAsync(path,pins,(byte)(product=="WFAS_Tools"?1:2),mode,loader,baseline,candidate,CancellationToken.None).ConfigureAwait(false);
                });
                throw new MetadataWorkerPendingException();
            }
            // Completed only: GetResult cannot wait on a worker here.
            var result=pending.GetAwaiter().GetResult();
            if(result.CandidateHash!=candidateHash||result.BaselineHash!=baselineHash)
                throw new InvalidDataException("Worker evidence mismatch.");
            // Consume successful evidence once; a later activation must re-inspect.
            pending=null;key=null;
            return result;
        }
    }
}
#endif
