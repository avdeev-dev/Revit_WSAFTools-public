using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.HotUpdate
{
    public enum PublicProduct { Tools, Calculations, PBCord }

    public sealed class PublicRelease
    {
        public string Tag { get; internal set; }
        public Version Version { get; internal set; }
        public string Name { get; internal set; }
        public string AssetName { get; internal set; }
        public string Digest { get; internal set; }
        public long AssetSize { get; internal set; }
        public bool Immutable { get; internal set; }
        public string ReleaseUrl { get; internal set; }
        public string AssetUrl { get; internal set; }
    }

    // Discovery only. Metadata is not an installation authorization.
    public static class PublicReleaseCatalog
    {
        const int MaxJson = 4 * 1024 * 1024;
        const long MaxAsset = 100L * 1024 * 1024;

        static string Repository(PublicProduct product)
        {
            switch (product)
            {
                case PublicProduct.Tools: return "Revit_WSAFTools-public";
                case PublicProduct.Calculations: return "Revit_WSAFCalculations-public";
                case PublicProduct.PBCord: return "Revit_PBCord-public";
                default: throw new ArgumentOutOfRangeException(nameof(product));
            }
        }
        static string Prefix(PublicProduct product)
        {
            switch (product)
            {
                case PublicProduct.Tools: return "VKiPT_Utilities";
                case PublicProduct.Calculations: return "WFAS_Calculations";
                case PublicProduct.PBCord: return "PBCord";
                default: throw new ArgumentOutOfRangeException(nameof(product));
            }
        }
        static string ProductId(PublicProduct product) => product == PublicProduct.Tools ? "WFAS_Tools" : Prefix(product);
        static bool ValidYear(string year) => year == "2024" || year == "2025" || year == "2026" || year == "2027";

        public static ReleaseChannel LocalChannel(PublicProduct product, string year)
        {
            if (!ValidYear(year)) throw new ArgumentException("Unsupported Revit year.");
            try
            {
                string marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WFAS", "DeveloperMode", ProductId(product), year, "alpha.enabled");
                var info = new FileInfo(marker);
                if (info.Exists && info.Length == 1 && (info.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    File.ReadAllText(marker) == "1") return ReleaseChannel.Alpha;
            }
            catch { }
            return ReleaseChannel.Stable;
        }

        public static PublicRelease Check(PublicProduct product, string year, ReleaseChannel channel)
        {
            if (!ValidYear(year)) throw new ArgumentException("Unsupported Revit year.");
            return Fetch(product,year,channel).GetAwaiter().GetResult();
        }

        static async Task<PublicRelease> Fetch(PublicProduct product, string year, ReleaseChannel channel)
        {
            string url = "https://api.github.com/repos/avdeev-dev/" + Repository(product) + "/releases?per_page=100";
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false })
            using (var http = new HttpClient(handler))
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.UserAgent.ParseAdd("WFAS-PublicUpdate/1.0");
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    var size = response.Content.Headers.ContentLength;
                    if (size.HasValue && size.Value > MaxJson) throw new InvalidDataException("Release metadata exceeds limit.");
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var buffer = new MemoryStream())
                    {
                        byte[] bytes = new byte[8192];
                        int read;
                        while ((read = await stream.ReadAsync(bytes,0,bytes.Length,timeout.Token).ConfigureAwait(false)) > 0)
                        {
                            if (buffer.Length + read > MaxJson) throw new InvalidDataException("Release metadata exceeds limit.");
                            buffer.Write(bytes,0,read);
                        }
                        return Select(buffer.ToArray(),product,year,channel);
                    }
                }
            }
        }

        public static PublicRelease Select(byte[] json, PublicProduct product, string year, ReleaseChannel channel)
        {
            if (!ValidYear(year)) throw new ArgumentException("Unsupported Revit year.");
            if (json == null || json.Length == 0 || json.Length > MaxJson) throw new InvalidDataException("Invalid metadata length.");
            string repo = Repository(product);
            List<ReleaseRow> rows;
            using (var stream = new MemoryStream(json,false))
                rows = new DataContractJsonSerializer(typeof(List<ReleaseRow>)).ReadObject(stream) as List<ReleaseRow>;
            if (rows == null || rows.Count > 100) throw new InvalidDataException("Invalid release list.");
            Version best = null;
            ReleaseRow selected = null;
            bool ambiguous = false;
            foreach (var row in rows)
            {
                Version version;
                if (row == null || !row.Draft.HasValue || !row.Prerelease.HasValue ||
                    !ReleaseChannelPolicy.TryVersion(row.Tag,row.Draft.Value,row.Prerelease.Value,channel,out version)) continue;
                if (best == null || version > best) { best = version; selected = row; ambiguous = false; }
                else if (version == best) ambiguous = true;
            }
            if (selected == null) return null;
            if (ambiguous) throw new InvalidDataException("Ambiguous release version.");
            string expected = Prefix(product) + "_v" + best.ToString(3) + "_Revit" + year + ".zip";
            var assets = (selected.Assets ?? new List<AssetRow>()).Where(a => a != null && a.Name == expected).ToList();
            if (assets.Count != 1) throw new InvalidDataException("Newest release has no unique package for this Revit year.");
            var asset = assets[0];
            if (!asset.Size.HasValue || !ReleaseChannelPolicy.AssetMetadataMatches(expected,asset.Name,asset.Size.Value,MaxAsset,asset.Digest) ||
                !Regex.IsMatch(asset.Url ?? "", @"\Ahttps://api\.github\.com/repos/avdeev-dev/" + Regex.Escape(repo) + @"/releases/assets/[0-9]+\z", RegexOptions.CultureInvariant))
                throw new InvalidDataException("Invalid release asset metadata.");
            return new PublicRelease { Tag=selected.Tag, Version=best, Name=selected.Name ?? "", AssetName=expected,
                AssetSize=asset.Size.Value, Digest=asset.Digest, Immutable=selected.Immutable == true,
                ReleaseUrl="https://github.com/avdeev-dev/" + repo + "/releases/tag/" + Uri.EscapeDataString(selected.Tag), AssetUrl=asset.Url };
        }

        [DataContract] sealed class ReleaseRow
        {
            [DataMember(Name="tag_name")] public string Tag { get; set; }
            [DataMember(Name="name")] public string Name { get; set; }
            [DataMember(Name="draft")] public bool? Draft { get; set; }
            [DataMember(Name="prerelease")] public bool? Prerelease { get; set; }
            [DataMember(Name="immutable")] public bool? Immutable { get; set; }
            [DataMember(Name="assets")] public List<AssetRow> Assets { get; set; }
        }
        [DataContract] sealed class AssetRow
        {
            [DataMember(Name="name")] public string Name { get; set; }
            [DataMember(Name="url")] public string Url { get; set; }
            [DataMember(Name="size")] public long? Size { get; set; }
            [DataMember(Name="digest")] public string Digest { get; set; }
        }
    }
}
