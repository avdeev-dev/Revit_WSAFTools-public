using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WFAS.HotUpdate
{
    // Canonical detached proof. The caller must obtain the trusted public key independently
    // of the release, and verify the expected tag commit against the authorized branch.
    public static class SignedReleaseManifest
    {
        public static byte[] Canonical(PublicProduct product, string year, ReleaseChannel channel,
            string tag, string commit, string asset, long size, string digest)
        {
            Version v;
            if (!ReleaseChannelPolicy.TryVersion(tag,false,channel == ReleaseChannel.Alpha,channel,out v))
                throw new ArgumentException("Invalid release channel/tag.");
            if (year != "2024" && year != "2025" && year != "2026" && year != "2027")
                throw new ArgumentException("Unsupported Revit year.");
            string repo, prefix;
            switch (product)
            {
                case PublicProduct.Tools: repo="Revit_WSAFTools-public"; prefix="VKiPT_Utilities"; break;
                case PublicProduct.Calculations: repo="Revit_WSAFCalculations-public"; prefix="WFAS_Calculations"; break;
                case PublicProduct.PBCord: repo="Revit_PBCord-public"; prefix="PBCord"; break;
                default: throw new ArgumentOutOfRangeException(nameof(product));
            }
            string expected=prefix+"_v"+v.ToString(3)+"_Revit"+year+".zip";
            if (!ReleaseChannelPolicy.AssetMetadataMatches(expected,asset,size,100L*1024*1024,digest) ||
                !Regex.IsMatch(commit??"", @"\A[0-9a-fA-F]{40}\z", RegexOptions.CultureInvariant))
                throw new ArgumentException("Invalid package metadata or commit.");
            return Encoding.ASCII.GetBytes("WFAS-RELEASE-1\n"+
                "repo=avdeev-dev/"+repo+"\n"+
                "tag="+tag+"\n"+
                "channel="+(channel==ReleaseChannel.Alpha?"Alpha":"Stable")+"\n"+
                "year="+year+"\n"+
                "commit="+commit.ToLowerInvariant()+"\n"+
                "asset="+expected+"\n"+
                "size="+size.ToString(CultureInfo.InvariantCulture)+"\n"+
                "digest="+digest.ToLowerInvariant()+"\n");
        }

        public static bool Verify(byte[] manifest, byte[] signature, RSAParameters trustedPublicKey,
            PublicProduct product, string year, ReleaseChannel channel, string tag,
            string commit, string asset, long size, string digest)
        {
            try
            {
                if (manifest==null || manifest.Length==0 || manifest.Length>4096 ||
                    signature==null || signature.Length==0 || signature.Length>1024 ||
                    trustedPublicKey.Modulus==null || trustedPublicKey.Modulus.Length<256 ||
                    trustedPublicKey.Modulus.Length>1024 || trustedPublicKey.Exponent==null ||
                    trustedPublicKey.D!=null || trustedPublicKey.P!=null || trustedPublicKey.Q!=null ||
                    trustedPublicKey.DP!=null || trustedPublicKey.DQ!=null || trustedPublicKey.InverseQ!=null) return false;
                byte[] expected=Canonical(product,year,channel,tag,commit,asset,size,digest);
                if (expected.Length!=manifest.Length) return false;
                int diff=0;
                for (int i=0;i<expected.Length;i++) diff |= expected[i]^manifest[i];
                if (diff!=0) return false;
                using (var rsa=RSA.Create())
                {
                    rsa.ImportParameters(trustedPublicKey);
                    if (rsa.KeySize<2048 || signature.Length!=rsa.KeySize/8) return false;
                    return rsa.VerifyData(manifest,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                }
            }
            catch (ArgumentException) { return false; }
            catch (CryptographicException) { return false; }
            catch (NotSupportedException) { return false; }
        }
    }
}
