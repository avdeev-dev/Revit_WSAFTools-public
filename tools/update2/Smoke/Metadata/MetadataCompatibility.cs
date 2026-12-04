using System;
using System.Globalization;
using System.IO;
using WFAS.HotUpdate;

namespace WFAS.Update.Metadata
{
    // Validation is over exact private snapshots; no candidate assembly is
    // loaded, no executable helper runs, and no approval receipt is fabricated.
    public sealed class VerifiedHotCandidate
    {
        readonly byte[] bytes;
        public ReleaseIdentity Active { get; }
        public ReleaseIdentity Target { get; }
        public bool IsRollback { get; }
        internal VerifiedHotCandidate(ReleaseIdentity active,ReleaseIdentity target,byte[] bytes,bool rollback)
        {Active=active;Target=target;this.bytes=bytes;IsRollback=rollback;}
        public byte[] CopyCandidate()=> (byte[])bytes.Clone();
    }
    public static class MetadataCompatibility
    {
        static byte[] Snapshot(byte[] bytes,string expected)
        {
            if(bytes==null||bytes.Length==0||bytes.Length>HotContractPeGate.MaxDll)throw new InvalidDataException("DLL size");
            var copy=(byte[])bytes.Clone();
            if(PackageVerifier.Sha256(copy)!=expected)throw new InvalidDataException("Exact DLL hash mismatch");
            return copy;
        }
        static Version AssemblyVersion(Version version)=>new Version(version.Major,version.Minor,version.Build,0);
        // The active identity must represent the actual loaded core, not
        // merely the disk install. Caller must separately prove release
        // authorization, non-core file identities and safe Revit context.
        public static VerifiedHotCandidate VerifyUpgrade(ReleaseIdentity active,ReleaseIdentity target,
            byte[] installedLoader,byte[] activeCore,byte[] candidateCore)
            =>Verify(active,target,installedLoader,activeCore,candidateCore,false);
        // Caller must first establish target is the previously accepted
        // exact release from local history. This gate checks compatibility,
        // not whether rollback has been authorized or is safe in Revit.
        public static VerifiedHotCandidate VerifyRollback(ReleaseIdentity active,ReleaseIdentity target,
            byte[] installedLoader,byte[] activeCore,byte[] candidateCore)
            =>Verify(active,target,installedLoader,activeCore,candidateCore,true);
        static VerifiedHotCandidate Verify(ReleaseIdentity active,ReleaseIdentity target,
            byte[] loaderBytes,byte[] activeBytes,byte[] candidateBytes,bool rollback)
        {
            if(active==null||target==null||!active.SameProduct(target)||active.Product=="WFAS_Calculations"||
                active.Channel!=target.Channel||active.BootstrapHash!=target.BootstrapHash||active.LoaderHash!=target.LoaderHash||
                active.DependencyHash!=target.DependencyHash||active.Contract!=target.Contract||active.CoreHash==target.CoreHash||
                (rollback?target.Version>=active.Version:target.Version<=active.Version))
                throw new InvalidDataException("Hot update identity or direction mismatch");
            var loader=Snapshot(loaderBytes,active.LoaderHash);
            var baseline=Snapshot(activeBytes,active.CoreHash);
            var candidate=Snapshot(candidateBytes,target.CoreHash);
            string product=active.Product,year=active.RevitYear.ToString(CultureInfo.InvariantCulture);
            var l=HotContractPeGate.Read(loader);
            if(l.Name!=(product=="WFAS_Tools"?"VKiPT.Utilities":"PBCord.Loader")||
                l.Year!=year||l.Version.Revision!=0||l.Version<=new Version(0,0,0,0)||
                !HotContractPolicy.Matches(product,l.ContractSchema,l.ContractProduct,l.ContractRevision))
                throw new InvalidDataException("Loader metadata mismatch");
            var prior=HotContractPeGate.InspectCore(baseline,product,year,l.ToolsContract,null,null);
            var next=HotContractPeGate.InspectCore(candidate,product,year,l.ToolsContract,prior,rollback?null:prior.Version);
            if(prior.Version!=AssemblyVersion(active.Version)||next.Version!=AssemblyVersion(target.Version))
                throw new InvalidDataException("Core assembly version differs from release descriptor");
            return new VerifiedHotCandidate(active,target,candidate,rollback);
        }
    }
}
