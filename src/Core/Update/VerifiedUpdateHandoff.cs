using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;

namespace WFAS.HotUpdate
{
    // Immutable in-process evidence, not permission to execute or publish.
    // No source path or writable backing array is exposed.
    public sealed class VerifiedPackageSnapshot
    {
        readonly byte[] bytes, manifest, signature;
        internal VerifiedPackageSnapshot(byte[] ownedBytes, byte[] ownedManifest, byte[] ownedSignature, PublicProduct product, string year,
            ReleaseChannel channel, Version version, string tag, string commit, string asset, string digest)
        {
            bytes=ownedBytes; manifest=ownedManifest; signature=ownedSignature; Product=product; RevitYear=year; Channel=channel;
            Version=version; Tag=tag; Commit=commit; AssetName=asset; Digest=digest;
        }
        public PublicProduct Product { get; }
        public string RevitYear { get; }
        public ReleaseChannel Channel { get; }
        public Version Version { get; }
        public string Tag { get; }
        public string Commit { get; }
        public string AssetName { get; }
        public string Digest { get; }
        public long Size => bytes.LongLength;

        // The adapter must consume this stream, not reopen the original ZIP.
        public Stream OpenRead() => new MemoryStream(bytes,0,bytes.Length,false,false);
        public Stream OpenManifest() => new MemoryStream(manifest,0,manifest.Length,false,false);
        public Stream OpenSignature() => new MemoryStream(signature,0,signature.Length,false,false);
    }

    public enum PublicUpdateRoute
    {
        Reject, WaitForIdle, HotCandidate, CloseRevit, FullCandidate
    }


    public enum PublicUpdatePreparationReason
    {
        Rejected, RevitClosed, FullOnlyProduct, ChannelChange, SessionEvidencePending
    }

    // Immutable diagnostic plan. It retains the exact signed snapshot instead
    // of passing a mutable ZIP path. Neither a route nor an exported directory
    // is an execution capability, and no UI/queue/installation is invoked.
    public sealed class PreparedPublicUpdate
    {
        internal PreparedPublicUpdate(VerifiedPackageSnapshot snapshot, PublicUpdateRoute route,
            PublicUpdatePreparationReason reason)
        { Snapshot=snapshot; Route=route; Reason=reason; }

        public VerifiedPackageSnapshot Snapshot { get; }
        public PublicUpdateRoute Route { get; }
        public PublicUpdatePreparationReason Reason { get; }
        public bool ActivationAuthorized => false;
    }

    // Reverification boundary. Nothing here extracts ZIPs, loads assemblies,
    // publishes queue requests, launches scripts or edits an installation.
    public static class VerifiedUpdateHandoff
    {
        const int MaxPackage=100*1024*1024;

        static void OrdinaryPath(string path)
        {
            for (string p=Path.GetFullPath(path); !string.IsNullOrEmpty(p); p=Path.GetDirectoryName(p))
            {
                if ((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Reparse point in staged package path.");
            }
        }

        static byte[] ReadBounded(string path,int limit)
        {
            OrdinaryPath(path);
            using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                long length=file.Length;
                if (length<=0 || length>limit) throw new InvalidDataException("Staged file exceeds permitted size.");
                var data=new byte[(int)length];
                int offset=0;
                while (offset<data.Length)
                {
                    int count=file.Read(data,offset,data.Length-offset);
                    if (count==0) throw new InvalidDataException("Truncated staged file.");
                    offset+=count;
                }
                if (file.ReadByte()!=-1) throw new InvalidDataException("Staged file changed during read.");
                return data;
            }
        }

        // Offline evidence for inspection and fixtures. Not sufficient to install:
        // approvedCommit and trustedPublicKey must be independently provisioned.
        public static VerifiedPackageSnapshot InspectStaged(string zipPath,PublicRelease release,
            PublicProduct product,string year,ReleaseChannel channel,string approvedCommit,RSAParameters trustedPublicKey)
        {
            if (release==null || !release.Immutable || string.IsNullOrEmpty(zipPath) ||
                string.IsNullOrEmpty(approvedCommit) || approvedCommit==new string('0',40))
                throw new InvalidDataException("Missing release evidence.");
            Version version;
            if (!ReleaseChannelPolicy.TryVersion(release.Tag,false,channel==ReleaseChannel.Alpha,channel,out version) ||
                release.Version!=version || !string.Equals(Path.GetFileName(zipPath),release.AssetName,StringComparison.Ordinal))
                throw new InvalidDataException("Staged package identity mismatch.");

            // Validate signed metadata shape before opening any sidecar or ZIP.
            try
            {
                SignedReleaseManifest.Canonical(product,year,channel,release.Tag,approvedCommit,
                    release.AssetName,release.AssetSize,release.Digest);
            }
            catch (ArgumentException ex) { throw new InvalidDataException("Invalid release metadata.",ex); }

            string path=Path.GetFullPath(zipPath);
            var manifest=ReadBounded(path+".manifest",4096);
            var signature=ReadBounded(path+".sig",1024);
            if (!SignedReleaseManifest.Verify(manifest,signature,trustedPublicKey,product,year,channel,
                release.Tag,approvedCommit,release.AssetName,release.AssetSize,release.Digest))
                throw new InvalidDataException("Staged release signature is invalid.");

            // A private, bounded snapshot avoids trusting a mutable source path
            // after verification. Only one package should be retained per operation.
            var payload=ReadBounded(path,MaxPackage);
            using (var stream=new MemoryStream(payload,false))
                if (!PublicPackageDownloader.VerifyPayload(stream,release.AssetSize,release.Digest))
                    throw new InvalidDataException("Staged package size or digest mismatch.");

            return new VerifiedPackageSnapshot(payload,manifest,signature,product,year,channel,version,release.Tag,
                approvedCommit.ToLowerInvariant(),release.AssetName,release.Digest.ToLowerInvariant());
        }

        // Candidate production handoff: recheck fixed GitHub provenance, then
        // verify local bytes/signature, then recheck provenance once more.
        // Caller must still obtain authoritative release metadata and approved SHA
        // and perform product-specific layout validation and install acceptance.
        public static VerifiedPackageSnapshot ReverifyForHandoff(string zipPath,PublicRelease release,
            PublicProduct product,string year,ReleaseChannel channel,string approvedCommit,RSAParameters trustedPublicKey)
        {
            if (release==null || !release.Immutable) throw new InvalidDataException("Immutable release required.");
            using (var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            using (var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false})
            using (var http=new HttpClient(handler))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WFAS-PublicUpdate/1.0");
                ReleaseProvenance.VerifyGitHubAsync(http,product,channel,release.Tag,approvedCommit,timeout.Token).GetAwaiter().GetResult();
                var snapshot=InspectStaged(zipPath,release,product,year,channel,approvedCommit,trustedPublicKey);
                ReleaseProvenance.VerifyGitHubAsync(http,product,channel,snapshot.Tag,snapshot.Commit,timeout.Token).GetAwaiter().GetResult();
                return snapshot;
            }
        }

        // Product adapter has validated the exact snapshot with its own layout
        // validator. Until a verified session adapter is accepted, a public
        // package never becomes a hot candidate on disk evidence alone.
        public static PreparedPublicUpdate PrepareDiagnostic(VerifiedPackageSnapshot package,
            PublicProduct installedProduct,string installedYear,ReleaseChannel installedChannel,
            Version installedVersion,bool layoutValidated,bool revitOpen)
        {
            var route=Recommend(package,installedProduct,installedYear,installedChannel,installedVersion,
                layoutValidated,false,false,false,false,false,revitOpen,false);
            var reason=route==PublicUpdateRoute.Reject?PublicUpdatePreparationReason.Rejected:
                !revitOpen?PublicUpdatePreparationReason.RevitClosed:
                installedProduct==PublicProduct.Calculations?PublicUpdatePreparationReason.FullOnlyProduct:
                package.Channel!=installedChannel?PublicUpdatePreparationReason.ChannelChange:
                PublicUpdatePreparationReason.SessionEvidencePending;
            return new PreparedPublicUpdate(package,route,reason);
        }

        static void CopyProof(Stream source,string target)
        {
            using(source)
            using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { source.CopyTo(output); output.Flush(true); }
        }

        // Review-only handoff. Caller provides an existing private local staging
        // root, not an installed add-in directory or the legacy hot queue.
        // No trusted marker/route file is written. Receiver MUST independently
        // verify product/year/channel, approved commit, publisher key, live
        // provenance and package layout again before using these bytes.
        public static string ExportReviewBundle(PreparedPublicUpdate plan,string stagingRoot)
        {
            if(plan==null||plan.Snapshot==null||plan.Route==PublicUpdateRoute.Reject)
                throw new InvalidDataException("Rejected update cannot be exported.");
            string root=Path.GetFullPath(stagingRoot);
            OrdinaryPath(root);
            if(!Directory.Exists(root))throw new DirectoryNotFoundException("Review staging root missing.");
            var snapshot=plan.Snapshot;
            // Canonical validates the fixed asset name and identity; no paths
            // from manifest contents or user-provided filenames are extracted.
            SignedReleaseManifest.Canonical(snapshot.Product,snapshot.RevitYear,snapshot.Channel,
                snapshot.Tag,snapshot.Commit,snapshot.AssetName,snapshot.Size,snapshot.Digest);
            string id=Guid.NewGuid().ToString("N");
            string work=Path.Combine(root,"review-writing-"+id), ready=Path.Combine(root,"review-"+id);
            if(Directory.Exists(work)||File.Exists(work)||Directory.Exists(ready)||File.Exists(ready))
                throw new IOException("Review staging collision.");
            Directory.CreateDirectory(work);
            string zip=Path.Combine(work,snapshot.AssetName);
            try
            {
                OrdinaryPath(work);
                CopyProof(snapshot.OpenRead(),zip);
                CopyProof(snapshot.OpenManifest(),zip+".manifest");
                CopyProof(snapshot.OpenSignature(),zip+".sig");
                OrdinaryPath(zip);
                using(var input=new FileStream(zip,FileMode.Open,FileAccess.Read,FileShare.Read))
                    if(!PublicPackageDownloader.VerifyPayload(input,snapshot.Size,snapshot.Digest))
                        throw new InvalidDataException("Review bundle copy mismatch.");
                OrdinaryPath(work);
                Directory.Move(work,ready);
                return Path.Combine(ready,snapshot.AssetName);
            }
            catch
            {
                // Only operation-owned names; never recursively delete unknown data.
                try
                {
                    OrdinaryPath(work);
                    foreach(string path in new[]{zip,zip+".manifest",zip+".sig"})
                    {
                        if(File.Exists(path)){OrdinaryPath(path);File.Delete(path);}
                    }
                    Directory.Delete(work,false);
                }
                catch { }
                throw;
            }
        }

        // Advisory routing only. All facts must come from a product adapter
        // which inspected the snapshot and installed loader/dependencies.
        // Neither this method nor its result grants execution authorization.
        public static PublicUpdateRoute Recommend(VerifiedPackageSnapshot package,PublicProduct installedProduct,
            string installedYear,ReleaseChannel installedChannel,Version installedVersion,
            bool layoutValidated,bool contractMatches,bool loaderUnchanged,bool dependenciesUnchanged,
            bool reviewedCoreOnly,bool hotSupported,bool revitOpen,bool idle)
        {
            if (package==null || package.Product!=installedProduct || package.RevitYear!=installedYear ||
                (installedChannel!=ReleaseChannel.Stable && installedChannel!=ReleaseChannel.Alpha) ||
                !layoutValidated || !ReleaseChannelPolicy.IsNewer(package.Version,installedVersion))
                return PublicUpdateRoute.Reject;

            // Switching channels always uses a full installation. A downgrade,
            // including Alpha -> older Stable, is a separate manual workflow.
            bool canHot=installedProduct!=PublicProduct.Calculations && package.Channel==installedChannel &&
                contractMatches && loaderUnchanged && dependenciesUnchanged && reviewedCoreOnly && hotSupported;
            if (!revitOpen) return PublicUpdateRoute.FullCandidate;
            if (!canHot) return PublicUpdateRoute.CloseRevit;
            return idle?PublicUpdateRoute.HotCandidate:PublicUpdateRoute.WaitForIdle;
        }
    }
}
