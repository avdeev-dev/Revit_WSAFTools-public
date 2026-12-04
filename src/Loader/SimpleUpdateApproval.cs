using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WFAS.HotUpdate
{
    // Local publisher approval, NOT a signature or a trust root. Never read this
    // from a downloaded ZIP. Only the trusted local publisher creates it after
    // package checks and explicit approval. No Revit API or PE parser here.
    internal sealed class SimpleUpdateApproval
    {
        internal const int MaxText = 1024;
        internal const int MaxDll = 64 * 1024 * 1024;
        internal readonly string Product, Year, Channel, RequestId, PackageHash,
            LoaderHash, BaselineHash, CandidateHash, Operation;
        internal readonly Version BaselineVersion, CandidateVersion;
        internal SimpleUpdateApproval(string product,string year,string channel,string requestId,
            string packageHash,string loaderHash,string baselineHash,string candidateHash,
            string operation,Version baselineVersion,Version candidateVersion)
        {
            Product=product;Year=year;Channel=channel;RequestId=requestId;PackageHash=packageHash;
            LoaderHash=loaderHash;BaselineHash=baselineHash;CandidateHash=candidateHash;
            Operation=operation;BaselineVersion=baselineVersion;CandidateVersion=candidateVersion;
            Guid id;
            if((product!="WFAS_Tools"&&product!="PBCord")||
                (year!="2024"&&year!="2025"&&year!="2026"&&year!="2027")||
                !(product=="WFAS_Tools"?(channel=="Alpha"||channel=="Stable"):(product=="PBCord"&&channel=="main"))||
                !Guid.TryParseExact(requestId,"N",out id)||id==Guid.Empty||id.ToString("N")!=requestId||
                !new[]{packageHash,loaderHash,baselineHash,candidateHash}.All(IsHash)||
                baselineHash==candidateHash||!ValidVersion(baselineVersion)||!ValidVersion(candidateVersion)||
                (operation=="upgrade"?candidateVersion<=baselineVersion:
                    operation=="rollback"?candidateVersion>=baselineVersion:true))
                throw new InvalidDataException("Invalid Simple approval.");
        }
        static bool ValidVersion(Version value) { return value!=null&&value.Revision==0&&value>new Version(0,0,0,0); }
        static bool IsHash(string value) { return value!=null&&value.Length==64&&value.All(c=>(c>='0'&&c<='9')||(c>='A'&&c<='F')); }
        internal static string Hash(byte[] bytes)
        {
            if(bytes==null||bytes.Length==0||bytes.Length>MaxDll)throw new InvalidDataException("DLL size.");
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","");
        }
        internal string Canonical() { return string.Join("\n",new[]{"WFAS-SIMPLE-1",Product,Year,Channel,RequestId,
            PackageHash,LoaderHash,BaselineHash,CandidateHash,Operation,BaselineVersion.ToString(4),CandidateVersion.ToString(4)})+"\n"; }
        internal static SimpleUpdateApproval Parse(byte[] bytes)
        {
            if(bytes==null||bytes.Length==0||bytes.Length>MaxText||bytes.Any(b=>b>127))
                throw new InvalidDataException("Approval size or encoding.");
            string text=Encoding.ASCII.GetString(bytes);
            var rows=text.Split('\n');
            Version baseline,candidate;
            if(rows.Length!=13||rows[0]!="WFAS-SIMPLE-1"||rows[12]!=""||
                !Version.TryParse(rows[10],out baseline)||!Version.TryParse(rows[11],out candidate))
                throw new InvalidDataException("Approval format.");
            var value=new SimpleUpdateApproval(rows[1],rows[2],rows[3],rows[4],rows[5],rows[6],
                rows[7],rows[8],rows[9],baseline,candidate);
            if(value.Canonical()!=text)throw new InvalidDataException("Noncanonical approval.");
            return value;
        }
        // Caller supplies independently established request fields and active bytes.
        // Never infer a trusted channel, package digest, baseline or request id from
        // the approval itself. Recheck under existing single-writer/idle gate.
        internal Version Require(string product,string year,string channel,string requestId,string packageHash,
            string operation,Version activeVersion,Version requestedVersion,byte[] loader,byte[] active,byte[] candidate)
        {
            if(Product!=product||Year!=year||Channel!=channel||RequestId!=requestId||PackageHash!=packageHash||
                Operation!=operation||BaselineVersion!=activeVersion||CandidateVersion!=requestedVersion||
                LoaderHash!=Hash(loader)||BaselineHash!=Hash(active)||CandidateHash!=Hash(candidate))
                throw new InvalidDataException("Simple approval does not match exact request/session bytes.");
            return CandidateVersion;
        }
    }
    // Receipt is outside the ZIP, next to the locally staged request. Caller
    // owns publish.lock. Write approval before publishing pending.txt; a
    // duplicate write must never replace an existing approval.
    internal static class SimpleApprovalStore
    {
        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Approval path is a reparse point.");
        }
        static string PathFor(string root,string id)
        {
            Guid parsed;
            if(!Guid.TryParseExact(id,"N",out parsed)||parsed==Guid.Empty||parsed.ToString("N")!=id)
                throw new InvalidDataException("Invalid request id.");
            string job=Path.Combine(Path.GetFullPath(root),id);
            if(!Directory.Exists(job))throw new InvalidDataException("Missing local request folder.");
            Ordinary(job);
            return Path.Combine(job,"simple.approval");
        }
        internal static void Write(string root,SimpleUpdateApproval approval)
        {
            string path=PathFor(root,approval.RequestId),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] bytes=Encoding.ASCII.GetBytes(approval.Canonical());
                    if(bytes.Length>SimpleUpdateApproval.MaxText)throw new InvalidDataException("Approval size.");
                    stream.Write(bytes,0,bytes.Length);stream.Flush(true);
                }
                File.Move(temp,path);
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
        internal static SimpleUpdateApproval Read(string root,string requestId)
        {
            string path=PathFor(root,requestId);
            if(!File.Exists(path))throw new InvalidDataException("Missing local Simple approval.");
            Ordinary(path);
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(stream.Length<=0||stream.Length>SimpleUpdateApproval.MaxText)
                    throw new InvalidDataException("Approval size.");
                var bytes=new byte[(int)stream.Length];int offset=0;
                while(offset<bytes.Length)
                {
                    int n=stream.Read(bytes,offset,bytes.Length-offset);
                    if(n==0)throw new EndOfStreamException();
                    offset+=n;
                }
                if(stream.ReadByte()!=-1)throw new InvalidDataException("Approval changed.");
                var result=SimpleUpdateApproval.Parse(bytes);
                if(result.RequestId!=requestId)throw new InvalidDataException("Approval request mismatch.");
                return result;
            }
        }
    }

}
