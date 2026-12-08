using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.Update3
{
    // Shared bounded GitHub wire transport. No release-channel state.
    internal sealed class GitHubReleaseTransport : IDisposable
    {
        internal const int MaxPages=3,PageSize=30,MaxListBytes=4*1024*1024;
        readonly string repo;
        readonly HttpClient client;
        static long rateLimitUntilUtcTicks;
        static string RateLimitMessage(long ticks)=>"Лимит GitHub API исчерпан. Повторная проверка после "+new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("dd.MM HH:mm:ss")+".";
        static void RequireQuota(){long until=Interlocked.Read(ref rateLimitUntilUtcTicks);if(until>DateTime.UtcNow.Ticks)throw new HttpRequestException(RateLimitMessage(until));}
        static void NoteQuota(HttpResponseMessage response){
            int code=(int)response.StatusCode;if(code!=403&&code!=429)return;
            bool exhausted=response.Headers.TryGetValues("X-RateLimit-Remaining",out var remaining)&&remaining.Contains("0");
            var retry=response.Headers.RetryAfter;
            if(!exhausted&&code!=429&&retry==null)return;
            var now=DateTimeOffset.UtcNow;var until=now.AddMinutes(1);
            if(exhausted&&response.Headers.TryGetValues("X-RateLimit-Reset",out var reset)&&long.TryParse(reset.FirstOrDefault(),out long seconds)&&seconds>=0&&seconds<=253402300799L){var time=DateTimeOffset.FromUnixTimeSeconds(seconds).AddSeconds(seconds<253402300794L?5:0);if(time>until)until=time;}
            if(retry?.Date is DateTimeOffset date&&date>until)until=date;
            if(retry?.Delta is TimeSpan delta&&delta>TimeSpan.Zero&&delta<=TimeSpan.FromDays(7)&&now.Add(delta)>until)until=now.Add(delta);
            if(until>now.AddDays(7))until=now.AddDays(7);
            long value=until.UtcDateTime.Ticks,old;do{old=Interlocked.Read(ref rateLimitUntilUtcTicks);if(old>=value)break;}while(Interlocked.CompareExchange(ref rateLimitUntilUtcTicks,value,old)!=old);
            RequireQuota();
        }
        internal GitHubReleaseTransport(string product,HttpMessageHandler handler)
        {
            switch(product){
                case "WFAS_Tools":repo="Revit_WSAFTools-public";break;
                case "PBCord":repo="Revit_PBCord-public";break;
                case "WFAS_Calculations":repo="Revit_WSAFCalculations-public";break;
                default:throw new ArgumentException(nameof(product));
            }
            client=new HttpClient(handler,true){Timeout=TimeSpan.FromSeconds(30)};
        }
        internal static HttpMessageHandler CreateHandler()
            =>new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null};

        public void Dispose()=>client.Dispose();
        static bool OrdinaryHttps(Uri uri)=>uri!=null&&uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.Port==443&&uri.UserInfo.Length==0&&uri.Fragment.Length==0;
        static bool AssetRedirect(Uri uri)=>OrdinaryHttps(uri)&&
            new[]{"release-assets.githubusercontent.com","objects.githubusercontent.com","github-releases.githubusercontent.com"}.Contains(uri.Host,StringComparer.OrdinalIgnoreCase);
        internal Uri ListUri(int page)=>new Uri("https://api.github.com/repos/avdeev-dev/"+repo+"/releases?per_page="+PageSize+"&page="+page);
        internal Uri AssetUri(string tag,string name)=>new Uri("https://github.com/avdeev-dev/"+repo+"/releases/download/"+tag+"/"+name);
        internal async Task<byte[]> Read(Uri initial,int limit,long? exact,bool asset,CancellationToken token,bool allowMissing=false)
        {
            if(!asset)RequireQuota();
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                deadline.CancelAfter(TimeSpan.FromMinutes(2));
                var ct=deadline.Token;Uri uri=initial;
                for(int redirects=0;redirects<=3;redirects++){
                    using(var request=new HttpRequestMessage(HttpMethod.Get,uri)){
                        request.Headers.UserAgent.ParseAdd("WFAS-Update/2.0");
                        if(!asset){request.Headers.Accept.ParseAdd("application/vnd.github+json");request.Headers.Add("X-GitHub-Api-Version","2022-11-28");}
                        using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false)){
                            int status=(int)response.StatusCode;
                            if(status==301||status==302||status==303||status==307||status==308){
                                Uri next=response.Headers.Location;
                                if(!asset||redirects==3||!AssetRedirect(next))throw new InvalidDataException("Unexpected GitHub redirect");
                                uri=next;continue;
                            }
                            if(!asset&&allowMissing&&response.StatusCode==HttpStatusCode.NotFound)return null;
                            if(response.StatusCode!=HttpStatusCode.OK){if(!asset)NoteQuota(response);throw new HttpRequestException("GitHub HTTP "+status);}
                            long? length=response.Content.Headers.ContentLength;
                            if(length.HasValue&&(length.Value<=0||length.Value>limit||(exact.HasValue&&length.Value!=exact.Value)))
                                throw new InvalidDataException("GitHub response length");
                            using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using(var output=new MemoryStream()){
                                var buffer=new byte[32768];
                                while(true){
                                    int n=await input.ReadAsync(buffer,0,buffer.Length,ct).ConfigureAwait(false);
                                    if(n==0)break;
                                    if(output.Length+n>limit||(exact.HasValue&&output.Length+n>exact.Value))throw new InvalidDataException("GitHub response exceeds limit");
                                    output.Write(buffer,0,n);
                                }
                                if(output.Length==0||(exact.HasValue&&output.Length!=exact.Value))throw new InvalidDataException("Incomplete GitHub response");
                                return output.ToArray();
                            }
                        }
                    }
                }
                throw new InvalidDataException("Redirect limit");
            }
        }
        [DataContract] internal sealed class ReleaseRow
        {
            [DataMember(Name="tag_name",IsRequired=true)] public string Tag { get; set; }
            [DataMember(Name="draft",IsRequired=true)] public bool Draft { get; set; }
            [DataMember(Name="prerelease",IsRequired=true)] public bool Prerelease { get; set; }
            [DataMember(Name="assets",IsRequired=true)] public AssetRow[] Assets { get; set; }
        }
        [DataContract] internal sealed class AssetRow
        {
            [DataMember(Name="name",IsRequired=true)] public string Name { get; set; }
            [DataMember(Name="state",IsRequired=true)] public string State { get; set; }
            [DataMember(Name="size",IsRequired=true)] public long Size { get; set; }
            [DataMember(Name="digest")] public string Digest { get; set; }
        }
        [DataContract] sealed class GitObject
        {
            [DataMember(Name="sha",IsRequired=true)] public string Sha { get; set; }
            [DataMember(Name="type",IsRequired=true)] public string Type { get; set; }
        }
        [DataContract] sealed class GitRef
        {
            [DataMember(Name="ref",IsRequired=true)] public string Ref { get; set; }
            [DataMember(Name="object",IsRequired=true)] public GitObject Object { get; set; }
        }
        [DataContract] sealed class GitTag
        {
            [DataMember(Name="sha",IsRequired=true)] public string Sha { get; set; }
            [DataMember(Name="object",IsRequired=true)] public GitObject Object { get; set; }
        }
        static T ParseObject<T>(byte[] data)
        {
            using(var stream=new MemoryStream(data,false))
                return (T)new DataContractJsonSerializer(typeof(T),new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=512}).ReadObject(stream);
        }
        Uri GitUri(string path)=>new Uri("https://api.github.com/repos/avdeev-dev/"+repo+"/git/"+path);
        static bool CommitSha(string value)=>value!=null&&Regex.IsMatch(value,@"\A[0-9a-f]{40}\z");
        // Resolve lightweight and annotated tags via the same fixed repository.
        // This binds the descriptor to source; it is not independent signature
        // verification and cannot establish an organization's approval alone.
        internal async Task RequireTagCommit(string tag,string commit,CancellationToken token)
        {
            var reference=ParseObject<GitRef>(await Read(GitUri("ref/tags/"+tag),65536,null,false,token).ConfigureAwait(false));
            if(reference==null||reference.Ref!="refs/tags/"+tag)throw new InvalidDataException("Unexpected Git reference");
            var obj=reference.Object;
            for(int depth=0;depth<=3;depth++){
                if(obj==null||!CommitSha(obj.Sha))throw new InvalidDataException("Malformed Git object");
                if(obj.Type=="commit"){
                    if(obj.Sha!=commit)throw new InvalidDataException("Release commit differs from Git tag");
                    return;
                }
                if(obj.Type!="tag"||depth==3)throw new InvalidDataException("Unsupported tag target");
                var annotated=ParseObject<GitTag>(await Read(GitUri("tags/"+obj.Sha),65536,null,false,token).ConfigureAwait(false));
                if(annotated==null||annotated.Sha!=obj.Sha)throw new InvalidDataException("Annotated tag identity");
                obj=annotated.Object;
            }
            throw new InvalidDataException("Tag depth limit");
        }
        internal static ReleaseRow[] Parse(byte[] bytes)
        {
            using(var stream=new MemoryStream(bytes,false)){
                var serializer=new DataContractJsonSerializer(typeof(ReleaseRow[]),new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=12000});
                var rows=(ReleaseRow[])serializer.ReadObject(stream);
                if(rows==null||rows.Length>PageSize||rows.Any(x=>x==null||x.Assets==null||x.Assets.Length>100||x.Assets.Any(a=>a==null)))
                    throw new InvalidDataException("Malformed GitHub release list");
                return rows;
            }
        }
        internal static AssetRow Asset(ReleaseRow row,string name,int limit)
        {
            var matches=row.Assets.Where(a=>string.Equals(a.Name,name,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length!=1||matches[0].Name!=name||matches[0].State!="uploaded"||matches[0].Size<=0||matches[0].Size>limit||
                matches[0].Digest==null||!Regex.IsMatch(matches[0].Digest,@"\Asha256:[0-9a-f]{64}\z"))
                throw new InvalidDataException("Missing, ambiguous or unverified release asset: "+name);
            return matches[0];
        }
        internal async Task<ReleaseRow> LatestAsync(CancellationToken token)
        {
            var uri=new Uri("https://api.github.com/repos/avdeev-dev/"+repo+"/releases/latest");
            var bytes=await Read(uri,MaxListBytes,null,false,token,true).ConfigureAwait(false);
            if(bytes==null)return null;
            using(var stream=new MemoryStream(bytes,false)){
                var serializer=new DataContractJsonSerializer(typeof(ReleaseRow),new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=12000});
                var row=(ReleaseRow)serializer.ReadObject(stream);
                if(row==null||row.Assets==null||row.Assets.Length>100||row.Assets.Any(a=>a==null))
                    throw new InvalidDataException("Malformed GitHub latest release");
                return row;
            }
        }
    }
}
