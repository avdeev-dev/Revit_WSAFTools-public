using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WFAS.HotUpdate
{
    // Shared C# 5 receiver for Loader and native Developer Center.
    // No caller-supplied public key, network trust, or mutable settings.
    internal static class PublicPublisherTrust
    {
        // Populate only after independent key custody and release acceptance.
        // An empty key or release allowlist deliberately disables execution.
        const string ModulusBase64 = "";
        const string ExponentBase64 = "";
        // Exact canonical identity: product|year|channel|tag|commit|asset|size|digest
        static readonly string[] AcceptedReleases = new string[0];

        internal static bool TryGet(PublicProduct product,string year,ReleaseChannel channel,
            string tag,string commit,string asset,long size,string digest,out RSAParameters key)
        {
            key=default(RSAParameters);
            if(ModulusBase64.Length==0||ExponentBase64.Length==0||
                !Regex.IsMatch(commit??"",@"\A[0-9a-f]{40}\z")||commit==new string('0',40))return false;
            SignedReleaseManifest.Canonical(product,year,channel,tag,commit,asset,size,digest);
            string identity=product+"|"+year+"|"+channel+"|"+tag+"|"+commit+"|"+asset+"|"+
                size.ToString(System.Globalization.CultureInfo.InvariantCulture)+"|"+digest;
            if(Array.IndexOf(AcceptedReleases,identity)<0)return false;
            key=new RSAParameters{Modulus=Convert.FromBase64String(ModulusBase64),Exponent=Convert.FromBase64String(ExponentBase64)};
            return true;
        }
    }

    // Private read-only bytes. Creation is restricted to the receiver, not
    // the diagnostic route or a claimed SHA256 supplied by the sender.
    internal sealed class ReceivedPublicPackage
    {
        readonly byte[] payload;
        internal ReceivedPublicPackage(byte[] bytes,PublicProduct product,string year,
            ReleaseChannel channel,Version version,string tag,string commit,string digest)
        {payload=(byte[])bytes.Clone();Product=product;Year=year;Channel=channel;Version=version;Tag=tag;Commit=commit;Digest=digest;}
        internal PublicProduct Product {get;private set;}
        internal string Year {get;private set;}
        internal ReleaseChannel Channel {get;private set;}
        internal Version Version {get;private set;}
        internal string Tag {get;private set;}
        internal string Commit {get;private set;}
        internal string Digest {get;private set;}
        internal Stream OpenRead(){return new MemoryStream(payload,0,payload.Length,false,false);}
    }

    internal static class PublicSignedReceiver
    {
        internal const int MaxZip=100*1024*1024;
        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Reparse point in signed handoff.");
        }
        static byte[] Read(string path,int max)
        {
            Ordinary(path);
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(f.Length<=0||f.Length>max)throw new InvalidDataException("Signed handoff size.");
                byte[] bytes=new byte[(int)f.Length];int offset=0;
                while(offset<bytes.Length)
                {int n=f.Read(bytes,offset,bytes.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
                if(f.ReadByte()!=-1)throw new InvalidDataException("Signed handoff changed.");
                return bytes;
            }
        }
        internal static string Digest(byte[] bytes)
        {
            using(var sha=SHA256.Create())return "sha256:"+BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        // The expected identity comes from the receiving product, not a
        // mutable queue route. Pin both publisher and exact accepted release.
        // No production receiver is exposed as a command in this candidate.
        internal static ReceivedPublicPackage Receive(string zip,PublicProduct product,string year,
            ReleaseChannel channel,string tag,string commit,Version installedVersion)
        {
            Version version;
            if(!ReleaseChannelPolicy.TryVersion(tag,false,channel==ReleaseChannel.Alpha,channel,out version)||
                !ReleaseChannelPolicy.IsNewer(version,installedVersion))
                throw new InvalidDataException("Invalid or non-newer signed update.");
            string path=Path.GetFullPath(zip),asset=Path.GetFileName(path);
            var manifest=Read(path+".manifest",4096);
            var signature=Read(path+".sig",1024);
            var bytes=Read(path,MaxZip);
            string digest=Digest(bytes);
            RSAParameters key;
            if(!PublicPublisherTrust.TryGet(product,year,channel,tag,commit,asset,bytes.LongLength,digest,out key)||
                !SignedReleaseManifest.Verify(manifest,signature,key,product,year,channel,tag,commit,asset,bytes.LongLength,digest))
                throw new InvalidDataException("Publisher or exact release is not independently accepted.");
            return new ReceivedPublicPackage(bytes,product,year,channel,version,tag,commit,digest);
        }
    }
}
