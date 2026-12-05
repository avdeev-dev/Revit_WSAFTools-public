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

namespace WFAS.Update
{
    // Public GitHub Releases only. Repository is fixed by product identity;
    // no user-supplied URL, credentials, arbitrary command or process launch.
    public sealed class ReleaseDescriptor
    {
        public ReleaseIdentity Identity { get; }
        public string Tag { get; }
        public string Commit { get; }
        public ReleaseDescriptor(ReleaseIdentity identity,string tag,string commit)
        {
            Identity=identity??throw new ArgumentNullException(nameof(identity));
            if(tag!=TagFor(identity.Version,identity.Channel)||commit==null||
                !Regex.IsMatch(commit,@"\A[0-9a-f]{40}\z"))throw new ArgumentException("Release tag or commit");
            Tag=tag;Commit=commit;
        }
        public static string TagFor(Version version,Channel channel)
        {
            if(version==null||version.Build<0||version.Revision!=-1||!Enum.IsDefined(typeof(Channel),channel))
                throw new ArgumentException("Release version or channel");
            return "v"+version.ToString(3)+(channel==Channel.Alpha?"-alpha":"");
        }
        public static string AssetStem(string product,int year,Version version)=>product+"-v"+version.ToString(3)+"-Revit"+year;
        public byte[] Encode()=>Encoding.ASCII.GetBytes("WFAS-UPDATE-2-RELEASE-1\n"+Tag+"\n"+Commit+"\n"+StateCodec.Identity(Identity)+"\n");
        public static ReleaseDescriptor Decode(byte[] bytes)
        {
            var rows=StateCodec.Text(bytes,4096).Split('\n');
            if(rows.Length!=5||rows[0]!="WFAS-UPDATE-2-RELEASE-1")throw new InvalidDataException("Release descriptor format");
            var descriptor=new ReleaseDescriptor(StateCodec.ParseIdentity(rows[3]),rows[1],rows[2]);
            if(!descriptor.Encode().SequenceEqual(bytes))throw new InvalidDataException("Noncanonical release descriptor");
            return descriptor;
        }
    }

    public sealed class ReleaseOffer
    {
        public ReleaseDescriptor Descriptor { get; }
        internal string ZipName { get; }
        internal long ZipSize { get; }
        internal ReleaseOffer(ReleaseDescriptor descriptor,string zipName,long size)
        {Descriptor=descriptor;ZipName=zipName;ZipSize=size;}
    }

    public sealed class GitHubReleaseClient : IReleaseClient
    {
        const int MaxPages=3,PageSize=30,MaxListBytes=4*1024*1024;
        readonly string product,repo;
        readonly int year;
        readonly Channel channel;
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
        public GitHubReleaseClient(string product,int year,Channel channel)
            :this(product,year,channel,new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null}){}
        internal GitHubReleaseClient(string product,int year,Channel channel,HttpMessageHandler handler)
        {
            switch(product){
                case "WFAS_Tools":repo="Revit_WSAFTools-public";break;
                case "PBCord":repo="Revit_PBCord-public";break;
                case "WFAS_Calculations":repo="Revit_WSAFCalculations-public";break;
                default:throw new ArgumentException(nameof(product));
            }
            if(year<2024||year>2027||!Enum.IsDefined(typeof(Channel),channel))throw new ArgumentException("Target or channel");
            this.product=product;this.year=year;this.channel=channel;
            client=new HttpClient(handler,true){Timeout=TimeSpan.FromSeconds(30)};
        }
        public void Dispose()=>client.Dispose();
        static bool OrdinaryHttps(Uri uri)=>uri!=null&&uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.Port==443&&uri.UserInfo.Length==0&&uri.Fragment.Length==0;
        static bool AssetRedirect(Uri uri)=>OrdinaryHttps(uri)&&
            new[]{"release-assets.githubusercontent.com","objects.githubusercontent.com","github-releases.githubusercontent.com"}.Contains(uri.Host,StringComparer.OrdinalIgnoreCase);
        Uri ListUri(int page)=>new Uri("https://api.github.com/repos/avdeev-dev/"+repo+"/releases?per_page="+PageSize+"&page="+page);
        Uri AssetUri(string tag,string name)=>new Uri("https://github.com/avdeev-dev/"+repo+"/releases/download/"+tag+"/"+name);
        async Task<byte[]> Read(Uri initial,int limit,long? exact,bool asset,CancellationToken token)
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
        [DataContract] sealed class ReleaseRow
        {
            [DataMember(Name="tag_name",IsRequired=true)] public string Tag { get; set; }
            [DataMember(Name="draft",IsRequired=true)] public bool Draft { get; set; }
            [DataMember(Name="prerelease",IsRequired=true)] public bool Prerelease { get; set; }
            [DataMember(Name="assets",IsRequired=true)] public AssetRow[] Assets { get; set; }
        }
        [DataContract] sealed class AssetRow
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
        async Task RequireTagCommit(ReleaseDescriptor descriptor,CancellationToken token)
        {
            var reference=ParseObject<GitRef>(await Read(GitUri("ref/tags/"+descriptor.Tag),65536,null,false,token).ConfigureAwait(false));
            if(reference==null||reference.Ref!="refs/tags/"+descriptor.Tag)throw new InvalidDataException("Unexpected Git reference");
            var obj=reference.Object;
            for(int depth=0;depth<=3;depth++){
                if(obj==null||!CommitSha(obj.Sha))throw new InvalidDataException("Malformed Git object");
                if(obj.Type=="commit"){
                    if(obj.Sha!=descriptor.Commit)throw new InvalidDataException("Release commit differs from Git tag");
                    return;
                }
                if(obj.Type!="tag"||depth==3)throw new InvalidDataException("Unsupported tag target");
                var annotated=ParseObject<GitTag>(await Read(GitUri("tags/"+obj.Sha),65536,null,false,token).ConfigureAwait(false));
                if(annotated==null||annotated.Sha!=obj.Sha)throw new InvalidDataException("Annotated tag identity");
                obj=annotated.Object;
            }
            throw new InvalidDataException("Tag depth limit");
        }
        static ReleaseRow[] Parse(byte[] bytes)
        {
            using(var stream=new MemoryStream(bytes,false)){
                var serializer=new DataContractJsonSerializer(typeof(ReleaseRow[]),new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=12000});
                var rows=(ReleaseRow[])serializer.ReadObject(stream);
                if(rows==null||rows.Length>PageSize||rows.Any(x=>x==null||x.Assets==null||x.Assets.Length>100||x.Assets.Any(a=>a==null)))
                    throw new InvalidDataException("Malformed GitHub release list");
                return rows;
            }
        }
        bool TryVersion(ReleaseRow row,out Version version)
        {
            version=null;
            if(row.Draft||row.Prerelease!=(channel==Channel.Alpha)||row.Tag==null||
                !Regex.IsMatch(row.Tag,channel==Channel.Alpha?@"\Av[0-9]+\.[0-9]+\.[0-9]+-alpha\z":@"\Av[0-9]+\.[0-9]+\.[0-9]+\z"))return false;
            string text=row.Tag.Substring(1);
            if(channel==Channel.Alpha)text=text.Substring(0,text.Length-6);
            return Version.TryParse(text,out version)&&version!=new Version(0,0,0)&&ReleaseDescriptor.TagFor(version,channel)==row.Tag;
        }
        static AssetRow Asset(ReleaseRow row,string name,int limit)
        {
            var matches=row.Assets.Where(a=>string.Equals(a.Name,name,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(matches.Length!=1||matches[0].Name!=name||matches[0].State!="uploaded"||matches[0].Size<=0||matches[0].Size>limit||
                matches[0].Digest==null||!Regex.IsMatch(matches[0].Digest,@"\Asha256:[0-9a-f]{64}\z"))
                throw new InvalidDataException("Missing, ambiguous or unverified release asset: "+name);
            return matches[0];
        }
        // Select highest numeric version in the requested channel, never
        // fall back silently to a lower version with an incomplete asset set.
        // A bounded listing that cannot be exhausted fails closed.
        public Task<ReleaseOffer> CheckAsync(ReleaseIdentity active,CancellationToken token)=>CheckInternal(active,false,token);
        public Task<ReleaseOffer> CheckChannelSwitchAsync(ReleaseIdentity active,CancellationToken token)=>CheckInternal(active,true,token);
        async Task<ReleaseOffer> CheckInternal(ReleaseIdentity active,bool switchChannel,CancellationToken token)
        {
            if(active==null||active.Product!=product||active.RevitYear!=year||(active.Channel!=channel)!=switchChannel)throw new ArgumentException("Active target or channel");
            var matches=new List<KeyValuePair<Version,ReleaseRow>>();
            bool ended=false;
            for(int page=1;page<=MaxPages;page++){
                var rows=Parse(await Read(ListUri(page),MaxListBytes,null,false,token).ConfigureAwait(false));
                foreach(var row in rows)if(TryVersion(row,out var version))matches.Add(new KeyValuePair<Version,ReleaseRow>(version,row));
                if(rows.Length<PageSize){ended=true;break;}
            }
            if(!ended)throw new InvalidDataException("Release listing exceeds bounded scan");
            if(matches.GroupBy(x=>x.Key).Any(g=>g.Count()!=1))throw new InvalidDataException("Duplicate release version");
            var newest=matches.OrderByDescending(x=>x.Key).FirstOrDefault();
            if(newest.Key==null||(!switchChannel&&newest.Key<=active.Version))return null;
            string stem=ReleaseDescriptor.AssetStem(product,year,newest.Key);
            var rowNew=newest.Value;
            var descriptorAsset=Asset(rowNew,stem+"-release.txt",4096);
            var zip=Asset(rowNew,stem+".zip",PackageVerifier.MaxArchiveBytes);
            var bytes=await Read(AssetUri(rowNew.Tag,descriptorAsset.Name),4096,descriptorAsset.Size,true,token).ConfigureAwait(false);
            if("sha256:"+PackageVerifier.Sha256(bytes)!=descriptorAsset.Digest)throw new InvalidDataException("Descriptor asset SHA256");
            var descriptor=ReleaseDescriptor.Decode(bytes);
            var id=descriptor.Identity;
            if(descriptor.Tag!=rowNew.Tag||id.Version!=newest.Key||id.Product!=product||id.RevitYear!=year||
                id.Channel!=channel||"sha256:"+id.ArchiveHash!=zip.Digest)
                throw new InvalidDataException("Release identity differs from GitHub asset");
            await RequireTagCommit(descriptor,token).ConfigureAwait(false);
            return new ReleaseOffer(descriptor,zip.Name,zip.Size);
        }
        // HTTPS/repository binding plus digest integrity are not independent
        // publisher authentication. Release approval and IT signature rules
        // must be applied by the integration before staging/loading.
        public async Task<VerifiedPackage> DownloadAsync(ReleaseOffer offer,PackageLayout layout,CancellationToken token)
        {
            if(offer==null||layout==null)throw new ArgumentNullException();
            var id=offer.Descriptor.Identity;
            if(id.Product!=product||id.RevitYear!=year||id.Channel!=channel||
                offer.ZipName!=ReleaseDescriptor.AssetStem(product,year,id.Version)+".zip")
                throw new InvalidDataException("Wrong offer target");
            await RequireTagCommit(offer.Descriptor,token).ConfigureAwait(false);
            var bytes=await Read(AssetUri(offer.Descriptor.Tag,offer.ZipName),PackageVerifier.MaxArchiveBytes,offer.ZipSize,true,token).ConfigureAwait(false);
            var verified=PackageVerifier.Verify(bytes,id,layout);
            // Detect a tag moved during the transfer, not just before it.
            await RequireTagCommit(offer.Descriptor,token).ConfigureAwait(false);
            return verified;
        }
    }
}
