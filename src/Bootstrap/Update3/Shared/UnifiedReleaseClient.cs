using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.Update3
{
    public interface IUnifiedReleaseClient : IDisposable
    {
        Task<UnifiedReleaseOffer> CheckAsync(UnifiedReleaseDescriptor active,CancellationToken token);
        Task<UnifiedVerifiedPackage> DownloadAsync(UnifiedReleaseOffer offer,PackageLayout layout,CancellationToken token);
    }

    public sealed class UnifiedReleaseOffer
    {
        public UnifiedReleaseDescriptor Descriptor { get; }
        internal string ZipName { get; }
        internal long ZipSize { get; }
        internal UnifiedReleaseOffer(UnifiedReleaseDescriptor descriptor,string name,long size)
        { Descriptor=descriptor;ZipName=name;ZipSize=size; }
    }

    internal static class UnifiedReleaseTarget
    {
        internal static void Validate(string product,int year)
        {
            if(product!="WFAS_Tools"&&product!="PBCord"&&product!="WFAS_Calculations")throw new ArgumentException(nameof(product));
            if(year<2024||year>2027)throw new ArgumentOutOfRangeException(nameof(year));
        }
        internal static bool Matches(UnifiedReleaseDescriptor descriptor,string product,int year)
            =>descriptor!=null&&descriptor.Product==product&&descriptor.RevitYear==year;
        internal static string Stem(UnifiedReleaseDescriptor d)=>d.Product+"-v"+d.Version.ToString(3)+"-Revit"+d.RevitYear;
        internal static void RequireSame(UnifiedReleaseDescriptor expected,UnifiedReleaseDescriptor actual)
        {
            if(!expected.Encode().SequenceEqual(actual.Encode()))
                throw new InvalidDataException("Release descriptor changed; check again.");
        }
        internal static bool IsNewer(UnifiedReleaseDescriptor active,UnifiedReleaseDescriptor candidate)
        {
            if(candidate.Version==active.Version)RequireSame(active,candidate);
            return candidate.Version>active.Version;
        }
    }

    // The publisher must mark every accepted monotonically newer release as
    // latest. No scan of older releases, raw catalog branch, or channel fallback.
    public sealed class UnifiedGitHubReleaseClient : IUnifiedReleaseClient
    {
        readonly string product;
        readonly int year;
        readonly GitHubReleaseTransport wire;
        public UnifiedGitHubReleaseClient(string product,int year)
            :this(product,year,GitHubReleaseTransport.CreateHandler()){}
        internal UnifiedGitHubReleaseClient(string product,int year,HttpMessageHandler handler)
        {
            UnifiedReleaseTarget.Validate(product,year);
            this.product=product;this.year=year;
            wire=new GitHubReleaseTransport(product,handler);
        }
        public void Dispose()=>wire.Dispose();
        public async Task<UnifiedReleaseOffer> CheckAsync(UnifiedReleaseDescriptor active,CancellationToken token)
        {
            if(!UnifiedReleaseTarget.Matches(active,product,year))throw new ArgumentException("Active target");
            var row=await wire.LatestAsync(token).ConfigureAwait(false);
            if(row==null)return null; // no normal release published
            if(row.Draft||row.Prerelease||row.Tag==null||!Regex.IsMatch(row.Tag,@"\Av[0-9]+\.[0-9]+\.[0-9]+\z")||
                !Version.TryParse(row.Tag.Substring(1),out var version)||version==new Version(0,0,0)||row.Tag!="v"+version.ToString(3))
                throw new InvalidDataException("Unexpected latest release tag or status");
            if(version<active.Version)return null;
            string stem=product+"-v"+version.ToString(3)+"-Revit"+year;
            var manifest=GitHubReleaseTransport.Asset(row,stem+"-release.txt",4096);
            var zip=GitHubReleaseTransport.Asset(row,stem+".zip",PackageVerifier.MaxArchiveBytes);
            var bytes=await wire.Read(wire.AssetUri(row.Tag,manifest.Name),4096,manifest.Size,true,token).ConfigureAwait(false);
            if("sha256:"+PackageVerifier.Sha256(bytes)!=manifest.Digest)throw new InvalidDataException("Descriptor SHA256");
            var descriptor=UnifiedReleaseDescriptor.Decode(bytes);
            if(!UnifiedReleaseTarget.Matches(descriptor,product,year)||descriptor.Tag!=row.Tag||
                "sha256:"+descriptor.ArchiveHash!=zip.Digest)throw new InvalidDataException("Release identity or asset digest mismatch");
            await wire.RequireTagCommit(descriptor.Tag,descriptor.Commit,token).ConfigureAwait(false);
            return UnifiedReleaseTarget.IsNewer(active,descriptor)?new UnifiedReleaseOffer(descriptor,zip.Name,zip.Size):null;
        }
        public async Task<UnifiedVerifiedPackage> DownloadAsync(UnifiedReleaseOffer offer,PackageLayout layout,CancellationToken token)
        {
            if(offer==null||layout==null)throw new ArgumentNullException();
            var descriptor=offer.Descriptor;
            if(!UnifiedReleaseTarget.Matches(descriptor,product,year)||offer.ZipName!=UnifiedReleaseTarget.Stem(descriptor)+".zip")
                throw new InvalidDataException("Wrong offer target");
            await wire.RequireTagCommit(descriptor.Tag,descriptor.Commit,token).ConfigureAwait(false);
            var bytes=await wire.Read(wire.AssetUri(descriptor.Tag,offer.ZipName),PackageVerifier.MaxArchiveBytes,offer.ZipSize,true,token).ConfigureAwait(false);
            var verified=descriptor.Verify(bytes,layout);
            await wire.RequireTagCommit(descriptor.Tag,descriptor.Commit,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return verified;
        }
    }

    // Administrator-controlled, read-only source: root/product/RevitYYYY.
    // The pointer is published last and checked again after download.
    public sealed class UnifiedFolderReleaseClient : IUnifiedReleaseClient
    {
        readonly string target,product;
        readonly int year;
        readonly FolderReleaseIo io=new FolderReleaseIo();
        public UnifiedFolderReleaseClient(string root,string product,int year)
        {
            UnifiedReleaseTarget.Validate(product,year);
            this.product=product;this.year=year;
            target=Path.Combine(FolderReleaseIo.Root(root),product,"Revit"+year);
        }
        string DirectoryFor(UnifiedReleaseDescriptor d)=>Path.Combine(target,d.Version.ToString(3));
        UnifiedReleaseDescriptor Pointer(CancellationToken token)
        {
            var d=UnifiedReleaseDescriptor.Decode(FolderReleaseIo.Read(Path.Combine(target,"latest.txt"),4096,null,token,true));
            if(!UnifiedReleaseTarget.Matches(d,product,year))throw new InvalidDataException("Wrong folder target");
            return d;
        }
        void RequireDescriptor(UnifiedReleaseDescriptor d,CancellationToken token)
        {
            var path=Path.Combine(DirectoryFor(d),UnifiedReleaseTarget.Stem(d)+"-release.txt");
            UnifiedReleaseTarget.RequireSame(d,UnifiedReleaseDescriptor.Decode(FolderReleaseIo.Read(path,4096,null,token)));
        }
        public Task<UnifiedReleaseOffer> CheckAsync(UnifiedReleaseDescriptor active,CancellationToken token)
        {
            if(!UnifiedReleaseTarget.Matches(active,product,year))throw new ArgumentException("Active target");
            return io.Run(ct=>{
                var d=Pointer(ct);
                if(!UnifiedReleaseTarget.IsNewer(active,d))return null;
                RequireDescriptor(d,ct);
                string name=UnifiedReleaseTarget.Stem(d)+".zip",path=Path.Combine(DirectoryFor(d),name);
                FolderReleaseIo.Ordinary(path,ct);
                long size=new FileInfo(path).Length;
                if(size<=0||size>PackageVerifier.MaxArchiveBytes)throw new InvalidDataException("Invalid ZIP size");
                UnifiedReleaseTarget.RequireSame(d,Pointer(ct));
                return new UnifiedReleaseOffer(d,name,size);
            },token);
        }
        public Task<UnifiedVerifiedPackage> DownloadAsync(UnifiedReleaseOffer offer,PackageLayout layout,CancellationToken token)
        {
            if(offer==null||layout==null)throw new ArgumentNullException();
            return io.Run(ct=>{
                var d=offer.Descriptor;
                if(!UnifiedReleaseTarget.Matches(d,product,year)||offer.ZipName!=UnifiedReleaseTarget.Stem(d)+".zip")
                    throw new InvalidDataException("Wrong offer target");
                UnifiedReleaseTarget.RequireSame(d,Pointer(ct));RequireDescriptor(d,ct);
                var bytes=FolderReleaseIo.Read(Path.Combine(DirectoryFor(d),offer.ZipName),PackageVerifier.MaxArchiveBytes,offer.ZipSize,ct);
                var verified=d.Verify(bytes,layout);
                RequireDescriptor(d,ct);UnifiedReleaseTarget.RequireSame(d,Pointer(ct));
                ct.ThrowIfCancellationRequested();
                return verified;
            },token);
        }
        public void Dispose(){}
    }

    // Independent canonical source settings. No Update 2 codec or channel dependency.
    public sealed class UnifiedUpdateSource
    {
        readonly string mode,folder;
        public string Mode=>mode;
        public string Folder=>folder;
        public UnifiedUpdateSource(string mode,string folder="")
        {
            if(mode!="GitHub"&&mode!="Folder")throw new ArgumentException("Update source mode.",nameof(mode));
            if(mode=="Folder"){
                folder=(folder??"").Trim();
                if(folder.Any(char.IsControl))throw new ArgumentException("Invalid update folder path.",nameof(folder));
                this.folder=FolderReleaseIo.Root(folder);
            }else this.folder="";
            this.mode=mode;
        }
        public IUnifiedReleaseClient Open(string product,int year)
            =>Mode=="Folder"?(IUnifiedReleaseClient)new UnifiedFolderReleaseClient(Folder,product,year):
                new UnifiedGitHubReleaseClient(product,year);
        public byte[] Encode()=>new UTF8Encoding(false,true).GetBytes(Mode+"\n"+Folder+"\n");
        public static UnifiedUpdateSource Decode(byte[] bytes)
        {
            if(bytes==null||bytes.Length>4096)throw new InvalidDataException("Update source settings size.");
            var rows=new UTF8Encoding(false,true).GetString(bytes).Split('\n');
            if(rows.Length!=3||rows[2]!="")throw new InvalidDataException("Update source settings format.");
            var source=new UnifiedUpdateSource(rows[0],rows[1]);
            if(!source.Encode().SequenceEqual(bytes))throw new InvalidDataException("Noncanonical update source settings.");
            return source;
        }
    }
}
