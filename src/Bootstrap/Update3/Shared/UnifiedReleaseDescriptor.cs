using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WFAS.Update3
{
    // Update 3 wire format has no channel or branch selector. The legacy identity
    // is private and used solely to reuse the existing validated ZIP/hash policy.
    // This bridge does not import legacy stores or allow legacy descriptors.
    public sealed class UnifiedReleaseDescriptor : IEquatable<UnifiedReleaseDescriptor>
    {
        public const string Schema = "WFAS-UPDATE-3-RELEASE-1";
        internal ReleaseIdentity VerificationIdentity { get; }
        public string Product => VerificationIdentity.Product;
        public int RevitYear => VerificationIdentity.RevitYear;
        public Version Version => VerificationIdentity.Version;
        public int Contract => VerificationIdentity.Contract;
        public string ArchiveHash => VerificationIdentity.ArchiveHash;
        public string LoaderHash => VerificationIdentity.LoaderHash;
        public string CoreHash => VerificationIdentity.CoreHash;
        public string DependencyHash => VerificationIdentity.DependencyHash;
        public string BootstrapHash => VerificationIdentity.BootstrapHash;
        public string Tag => "v" + Version.ToString(3);
        public string Commit { get; }
        public string Key => Version.ToString(3) + "-" + ArchiveHash;

        public UnifiedReleaseDescriptor(string product, int year, Version version, string commit,
            string archiveHash, string loaderHash, string coreHash, string dependencyHash,
            string bootstrapHash, int contract)
        {
            if (commit == null || !Regex.IsMatch(commit, @"\A[0-9a-f]{40}\z"))
                throw new ArgumentException("Commit SHA", nameof(commit));
            Commit = commit;
            VerificationIdentity = new ReleaseIdentity(product, year, version, Channel.Stable,
                archiveHash, loaderHash, coreHash, dependencyHash, bootstrapHash, contract);
        }

        public bool SameProduct(UnifiedReleaseDescriptor other)
            =>other!=null&&Product==other.Product&&RevitYear==other.RevitYear;
        public bool Equals(UnifiedReleaseDescriptor other)
            =>SameProduct(other)&&Version==other.Version&&Commit==other.Commit&&
                ArchiveHash==other.ArchiveHash&&LoaderHash==other.LoaderHash&&CoreHash==other.CoreHash&&
                DependencyHash==other.DependencyHash&&BootstrapHash==other.BootstrapHash&&Contract==other.Contract;
        public override bool Equals(object other)=>Equals(other as UnifiedReleaseDescriptor);
        public override int GetHashCode()=>StringComparer.Ordinal.GetHashCode(Key);

        public byte[] Encode()
        {
            var identity = string.Join("|", new[] {
                Product, RevitYear.ToString(CultureInfo.InvariantCulture), Version.ToString(3),
                ArchiveHash, LoaderHash, CoreHash, DependencyHash, BootstrapHash,
                Contract.ToString(CultureInfo.InvariantCulture)
            });
            return Encoding.ASCII.GetBytes(Schema + "\n" + Tag + "\n" + Commit + "\n" + identity + "\n");
        }

        public static UnifiedReleaseDescriptor Decode(byte[] bytes)
        {
            var rows = StateCodec.Text(bytes, 4096).Split('\n');
            if (rows.Length != 5 || rows[0] != Schema || rows[4] != "")
                throw new InvalidDataException("Unified release schema");
            var p = rows[3].Split('|');
            if (p.Length != 9 ||
                !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
                !System.Version.TryParse(p[2], out var version) ||
                !int.TryParse(p[8], NumberStyles.None, CultureInfo.InvariantCulture, out var contract))
                throw new InvalidDataException("Unified release identity");
            var descriptor = new UnifiedReleaseDescriptor(p[0], year, version, rows[2],
                p[3], p[4], p[5], p[6], p[7], contract);
            if (!descriptor.Encode().SequenceEqual(bytes))
                throw new InvalidDataException("Noncanonical unified release descriptor");
            return descriptor;
        }

        public UnifiedVerifiedPackage Verify(byte[] archive, PackageLayout layout)
            => new UnifiedVerifiedPackage(this, PackageVerifier.Verify(archive, VerificationIdentity, layout));
    }

    public sealed class UnifiedVerifiedPackage
    {
        readonly VerifiedPackage verified;
        public UnifiedReleaseDescriptor Descriptor { get; }
        public System.Collections.Generic.IReadOnlyList<string> Paths => verified.Paths;
        internal UnifiedVerifiedPackage(UnifiedReleaseDescriptor descriptor, VerifiedPackage package)
        { Descriptor = descriptor; verified = package; }
        public byte[] CopyFile(string path) => verified.CopyFile(path);
    }

    // Assembly identities are independent of product release numbering for
    // Loader. Exact Loader bytes are bound by the descriptor's SHA256; only
    // the Core assembly version must equal the product release version.
    public static class UnifiedAssemblyIdentity
    {
        public static bool Matches(UnifiedReleaseDescriptor release,
            string loaderName, Version loaderVersion, string coreName, Version coreVersion)
        {
            if (release == null || loaderVersion == null || loaderVersion.Build < 0 ||
                loaderVersion.Revision != 0 || loaderVersion == new Version(0,0,0,0))
                return false;
            string expectedLoader, expectedCore;
            switch (release.Product)
            {
                case "WFAS_Tools": expectedLoader="VKiPT.Utilities"; expectedCore="VKiPT.Utilities.Core"; break;
                case "PBCord": expectedLoader="PBCord.Loader"; expectedCore="PBCord"; break;
                case "WFAS_Calculations": expectedLoader="WFAS.Calculations.Loader"; expectedCore="WFAS.Calculations.Core"; break;
                default: return false;
            }
            var version=release.Version;
            return loaderName==expectedLoader && coreName==expectedCore &&
                coreVersion==new Version(version.Major,version.Minor,version.Build,0);
        }
    }

    public static class UnifiedUpdatePolicy
    {
        // The archive/layout and source evidence must already be verified.
        // Hot ABI contract is independent of the release descriptor schema.
        public static UpdateKind Evaluate(UnifiedReleaseDescriptor active, UnifiedReleaseDescriptor candidate,
            bool verified, bool metadataCompatible)
        {
            if (active == null || candidate == null) return UpdateKind.Reject;
            if (active.Version == candidate.Version && active.Commit != candidate.Commit)
                return UpdateKind.Reject;
            return UpdatePolicy.Evaluate(active.VerificationIdentity, candidate.VerificationIdentity,
                Channel.Stable, verified, metadataCompatible);
        }
    }
}
