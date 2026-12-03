using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.HotUpdate
{
    // Verified staging only; no extraction, DLL loading, queue publication or installation.
    public static class PublicPackageDownloader
    {
        public static string Stage(PublicRelease release, PublicProduct product, string year,
            ReleaseChannel channel, string approvedCommit, RSAParameters trustedPublicKey, string stagingRoot)
        {
            if (release==null || !release.Immutable) throw new InvalidDataException("Immutable release required.");
            if (trustedPublicKey.Modulus==null || trustedPublicKey.Modulus.Length<256 || trustedPublicKey.Exponent==null)
                throw new InvalidDataException("Independently trusted signing key required.");
            // Validate identity, tag, size, digest and approved commit before constructing a URL.
            SignedReleaseManifest.Canonical(product,year,channel,release.Tag,approvedCommit,
                release.AssetName,release.AssetSize,release.Digest);
            return StageAsync(release,product,year,channel,approvedCommit,trustedPublicKey,stagingRoot).GetAwaiter().GetResult();
        }

        static string Repo(PublicProduct product)
        {
            switch(product)
            {
                case PublicProduct.Tools: return "Revit_WSAFTools-public";
                case PublicProduct.Calculations: return "Revit_WSAFCalculations-public";
                case PublicProduct.PBCord: return "Revit_PBCord-public";
                default: throw new ArgumentOutOfRangeException(nameof(product));
            }
        }

        static bool Allowed(Uri uri)
        {
            if(uri==null || !uri.IsAbsoluteUri || uri.Scheme!=Uri.UriSchemeHttps || uri.Port!=443 || uri.UserInfo.Length!=0) return false;
            return uri.IdnHost=="github.com" || uri.IdnHost=="release-assets.githubusercontent.com" ||
                uri.IdnHost=="objects.githubusercontent.com" || uri.IdnHost=="github-releases.githubusercontent.com";
        }

        static async Task Fetch(HttpClient http, Uri uri, Stream output, long cap, CancellationToken token)
        {
            for(int hop=0;hop<5;hop++)
            {
                if(!Allowed(uri)) throw new InvalidDataException("Untrusted release download host.");
                using(var request=new HttpRequestMessage(HttpMethod.Get,uri))
                using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                {
                    int code=(int)response.StatusCode;
                    if(code==301 || code==302 || code==303 || code==307 || code==308)
                    {
                        var loc=response.Headers.Location;
                        if(loc==null) throw new InvalidDataException("Missing redirect target.");
                        uri=loc.IsAbsoluteUri?loc:new Uri(uri,loc);
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    long? length=response.Content.Headers.ContentLength;
                    if(length.HasValue && length.Value>cap) throw new InvalidDataException("Download exceeds limit.");
                    using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        byte[] buffer=new byte[81920];
                        int read;long total=0;
                        while((read=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0)
                        {
                            total+=read;
                            if(total>cap) throw new InvalidDataException("Download exceeds limit.");
                            await output.WriteAsync(buffer,0,read,token).ConfigureAwait(false);
                        }
                    }
                    return;
                }
            }
            throw new InvalidDataException("Too many redirects.");
        }

        static async Task<byte[]> Small(HttpClient http,Uri uri,int cap,CancellationToken token)
        {
            using(var memory=new MemoryStream())
            {
                await Fetch(http,uri,memory,cap,token).ConfigureAwait(false);
                return memory.ToArray();
            }
        }

        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((Directory.Exists(p)||File.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Reparse point in staging path.");
        }

        public static bool VerifyPayload(Stream stream,long size,string digest)
        {
            if(stream==null || !stream.CanSeek || stream.Position!=0 || size<=0 || size>100L*1024*1024 || stream.Length!=size ||
                !System.Text.RegularExpressions.Regex.IsMatch(digest??"", @"\Asha256:[0-9a-fA-F]{64}\z"))return false;
            return string.Equals(UpdatePolicy.Sha256(stream),digest.Substring(7),StringComparison.OrdinalIgnoreCase);
        }

        static async Task<string> StageAsync(PublicRelease release,PublicProduct product,string year,
            ReleaseChannel channel,string commit,RSAParameters key,string root)
        {
            string prefix="https://github.com/avdeev-dev/"+Repo(product)+"/releases/download/"+Uri.EscapeDataString(release.Tag)+"/";
            using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2)))
            using(var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false})
            using(var http=new HttpClient(handler))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WFAS-PublicUpdate/1.0");
                await ReleaseProvenance.VerifyGitHubAsync(http,product,channel,release.Tag,commit,timeout.Token).ConfigureAwait(false);
                var manifest=await Small(http,new Uri(prefix+Uri.EscapeDataString(release.AssetName+".manifest")),4096,timeout.Token).ConfigureAwait(false);
                var signature=await Small(http,new Uri(prefix+Uri.EscapeDataString(release.AssetName+".sig")),1024,timeout.Token).ConfigureAwait(false);
                if(!SignedReleaseManifest.Verify(manifest,signature,key,product,year,channel,release.Tag,commit,
                    release.AssetName,release.AssetSize,release.Digest)) throw new InvalidDataException("Invalid publisher signature.");
                root=Path.GetFullPath(root);
                Ordinary(root);Directory.CreateDirectory(root);Ordinary(root);
                string folder=Path.Combine(root,Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);Ordinary(folder);
                string zip=Path.Combine(folder,release.AssetName);
                try
                {
                    using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,true))
                    {
                        await Fetch(http,new Uri(prefix+Uri.EscapeDataString(release.AssetName)),output,release.AssetSize,timeout.Token).ConfigureAwait(false);
                        await output.FlushAsync(timeout.Token).ConfigureAwait(false);
                        output.Position=0;
                        if(!VerifyPayload(output,release.AssetSize,release.Digest))throw new InvalidDataException("Package size or SHA256 mismatch.");
                    }
                    using(var m=new FileStream(zip+".manifest",FileMode.CreateNew,FileAccess.Write,FileShare.None))m.Write(manifest,0,manifest.Length);
                    using(var s=new FileStream(zip+".sig",FileMode.CreateNew,FileAccess.Write,FileShare.None))s.Write(signature,0,signature.Length);
                    // Check again after download, before returning the staged file.
                    await ReleaseProvenance.VerifyGitHubAsync(http,product,channel,release.Tag,commit,timeout.Token).ConfigureAwait(false);
                    return zip;
                }
                catch
                {
                    foreach(string path in new[]{zip,zip+".manifest",zip+".sig"})try{if(File.Exists(path))File.Delete(path);}catch{}
                    try{Directory.Delete(folder,false);}catch{}
                    throw;
                }
            }
        }
    }
}
