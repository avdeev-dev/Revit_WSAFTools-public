using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.Update
{
    // Discovery from one bounded raw descriptor. No REST request for routine
    // checks. Installation still requires the existing GitHub Releases and
    // tag verification; a catalog alone never authorizes activation.
    public sealed class GitHubCatalogClient : IReleaseClient
    {
        readonly string product;
        readonly int year;
        readonly Channel channel;
        readonly Uri catalog;
        readonly HttpClient http;
        readonly IReleaseClient releases;
        ReleaseIdentity baseline;
        ReleaseDescriptor offered;
        bool switching;
        public GitHubCatalogClient(string product,int year,Channel channel)
            :this(product,year,channel,new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null},
                  new GitHubReleaseClient(product,year,channel)){}
        internal GitHubCatalogClient(string product,int year,Channel channel,HttpMessageHandler handler,IReleaseClient releases)
        {
            string repo;
            switch(product){
                case "WFAS_Tools":repo="Revit_WSAFTools-public";break;
                case "PBCord":repo="Revit_PBCord-public";break;
                case "WFAS_Calculations":repo="Revit_WSAFCalculations-public";break;
                default:throw new ArgumentException(nameof(product));
            }
            if(year<2024||year>2027||!Enum.IsDefined(typeof(Channel),channel))throw new ArgumentException("Target or channel");
            this.product=product;this.year=year;this.channel=channel;this.releases=releases??throw new ArgumentNullException(nameof(releases));
            catalog=new Uri("https://raw.githubusercontent.com/avdeev-dev/"+repo+"/wfas-update-catalog/catalog/"+channel+"/Revit"+year+"/latest.txt");
            http=new HttpClient(handler,true){Timeout=TimeSpan.FromSeconds(30)};
        }
        async Task<ReleaseDescriptor> Read(CancellationToken token)
        {
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
                timeout.CancelAfter(TimeSpan.FromSeconds(45));var ct=timeout.Token;
                using(var request=new HttpRequestMessage(HttpMethod.Get,catalog)){
                    request.Headers.UserAgent.ParseAdd("WFAS-Update/2.1");
                    using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false)){
                        if(response.StatusCode==HttpStatusCode.NotFound)throw new IOException("Каталог GitHub для этого канала и года ещё не опубликован.");
                        if(response.StatusCode!=HttpStatusCode.OK)throw new HttpRequestException("Каталог GitHub HTTP "+(int)response.StatusCode);
                        long? n=response.Content.Headers.ContentLength;
                        if(n.HasValue&&(n.Value<=0||n.Value>4096))throw new InvalidDataException("Размер каталога.");
                        using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var result=new MemoryStream()){
                            var bytes=new byte[1024];int read;
                            while((read=await stream.ReadAsync(bytes,0,bytes.Length,ct).ConfigureAwait(false))!=0){
                                if(result.Length+read>4096)throw new InvalidDataException("Размер каталога.");
                                result.Write(bytes,0,read);
                            }
                            if(n.HasValue&&n.Value!=result.Length)throw new InvalidDataException("Неполный каталог.");
                            var d=ReleaseDescriptor.Decode(result.ToArray());var id=d.Identity;
                            if(id.Product!=product||id.RevitYear!=year||id.Channel!=channel)throw new InvalidDataException("Каталог другого продукта, канала или года.");
                            return d;
                        }
                    }
                }
            }
        }
        async Task<ReleaseOffer> Check(ReleaseIdentity active,bool change,CancellationToken token)
        {
            offered=null;baseline=null;
            if(active==null||active.Product!=product||active.RevitYear!=year||(active.Channel!=channel)!=change)throw new ArgumentException("Active target or channel");
            var d=await Read(token).ConfigureAwait(false);var id=d.Identity;
            if(!change&&id.Version<=active.Version){
                if(id.Version==active.Version&&!id.Equals(active))throw new InvalidDataException("Версия совпадает, но SHA256 отличается.");
                return null;
            }
            baseline=active;switching=change;offered=d;
            return new ReleaseOffer(d,ReleaseDescriptor.AssetStem(product,year,id.Version)+".zip",0);
        }
        public Task<ReleaseOffer> CheckAsync(ReleaseIdentity active,CancellationToken token)=>Check(active,false,token);
        public Task<ReleaseOffer> CheckChannelSwitchAsync(ReleaseIdentity active,CancellationToken token)=>Check(active,true,token);
        static void Same(ReleaseDescriptor a,ReleaseDescriptor b)
        {
            if(a==null||b==null||!a.Encode().SequenceEqual(b.Encode()))throw new InvalidDataException("Каталог или релиз изменился. Повторите проверку.");
        }
        public async Task<VerifiedPackage> DownloadAsync(ReleaseOffer offer,PackageLayout layout,CancellationToken token)
        {
            if(offer==null||layout==null||baseline==null)throw new InvalidOperationException("Сначала проверьте каталог.");
            Same(offered,offer.Descriptor);
            Same(offered,await Read(token).ConfigureAwait(false));
            // No fallback or trust downgrade: REST is needed only for explicit installation.
            var confirmed=await (switching?releases.CheckChannelSwitchAsync(baseline,token):releases.CheckAsync(baseline,token)).ConfigureAwait(false);
            Same(offered,confirmed?.Descriptor);
            var package=await releases.DownloadAsync(confirmed,layout,token).ConfigureAwait(false);
            if(!package.Identity.Equals(offered.Identity))throw new InvalidDataException("Пакет отличается от каталога.");
            Same(offered,await Read(token).ConfigureAwait(false));
            return package;
        }
        public void Dispose(){http.Dispose();releases.Dispose();}
    }
}
