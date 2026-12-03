using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.HotUpdate
{
    // Repository and release branch names are fixed. A protected branch is
    // necessary, but does not prove release/tag protection or publisher trust.
    public static class ReleaseProvenance
    {
        const int MaxResponse = 4 * 1024 * 1024;
        const int MaxTags = 4;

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

        static string Sha(string value)
        {
            if (!Regex.IsMatch(value ?? "", @"\A[0-9a-fA-F]{40}\z", RegexOptions.CultureInvariant) ||
                value == new string('0',40))
                throw new InvalidDataException("Missing or invalid commit/object SHA.");
            return value.ToLowerInvariant();
        }

        static T Parse<T>(byte[] bytes) where T : class
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxResponse)
                throw new InvalidDataException("Invalid provenance response size.");
            try
            {
                using (var stream = new MemoryStream(bytes,false))
                {
                    var value = new DataContractJsonSerializer(typeof(T)).ReadObject(stream) as T;
                    if (value == null) throw new InvalidDataException("Missing provenance response.");
                    return value;
                }
            }
            catch (SerializationException ex) { throw new InvalidDataException("Invalid provenance JSON.",ex); }
        }

        // Deterministic evidence evaluator, also used by offline fixtures.
        // The delegate is NOT a trust boundary. Production staging always uses
        // VerifyGitHubAsync, never caller-supplied responses or endpoints.
        public static async Task<string> VerifyEvidenceAsync(PublicProduct product, ReleaseChannel channel,
            string tag, string approvedCommit, Func<string,Task<byte[]>> read)
        {
            Repository(product);
            if (read == null) throw new ArgumentNullException(nameof(read));
            Version version;
            if (!ReleaseChannelPolicy.TryVersion(tag,false,channel==ReleaseChannel.Alpha,channel,out version))
                throw new InvalidDataException("Tag/channel mismatch.");
            string approved = Sha(approvedCommit);
            string branch = channel==ReleaseChannel.Alpha ? "Alpha" : "Stable";
            string refName = "refs/tags/" + tag;
            var reference = Parse<RefRow>(await read("git/ref/tags/"+Uri.EscapeDataString(tag)).ConfigureAwait(false));
            if (reference.Ref != refName || reference.Object == null)
                throw new InvalidDataException("Unexpected tag reference.");
            var current = reference.Object;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int depth=0; current.Type=="tag"; depth++)
            {
                string objectSha=Sha(current.Sha);
                if (depth>=MaxTags || !seen.Add(objectSha))
                    throw new InvalidDataException("Annotated tag chain exceeds limit or contains a cycle.");
                var annotated=Parse<TagRow>(await read("git/tags/"+objectSha).ConfigureAwait(false));
                if (Sha(annotated.Sha)!=objectSha || annotated.Object==null)
                    throw new InvalidDataException("Annotated tag identity mismatch.");
                current=annotated.Object;
            }
            if (current.Type!="commit" || Sha(current.Sha)!=approved)
                throw new InvalidDataException("Release tag does not resolve to the approved commit.");

            var target=Parse<BranchRow>(await read("branches/"+branch).ConfigureAwait(false));
            if (target.Name!=branch || target.Protected!=true || target.Commit==null)
                throw new InvalidDataException("Required protected release branch is unavailable.");
            string head=Sha(target.Commit.Sha);
            if (head==approved) return approved;

            // Freeze both operands to full SHAs. The branch can advance without
            // changing the identity of the comparison being evaluated.
            var comparison=Parse<CompareRow>(await read("compare/"+approved+"..."+head+"?per_page=1").ConfigureAwait(false));
            if (comparison.Status!="ahead" || comparison.Behind!=0 || !comparison.Ahead.HasValue || comparison.Ahead.Value<=0 ||
                comparison.Base==null || comparison.MergeBase==null ||
                Sha(comparison.Base.Sha)!=approved || Sha(comparison.MergeBase.Sha)!=approved)
                throw new InvalidDataException("Approved commit is not an ancestor of the release branch.");
            return approved;
        }

        internal static async Task<string> VerifyGitHubAsync(HttpClient client, PublicProduct product,
            ReleaseChannel channel, string tag, string approvedCommit, CancellationToken token)
        {
            string root="https://api.github.com/repos/avdeev-dev/"+Repository(product)+"/";
            return await VerifyEvidenceAsync(product,channel,tag,approvedCommit,
                suffix=>ReadAsync(client,root+suffix,token)).ConfigureAwait(false);
        }

        static async Task<byte[]> ReadAsync(HttpClient client,string url,CancellationToken token)
        {
            using (var request=new HttpRequestMessage(HttpMethod.Get,url))
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                {
                    // The staging client disables redirects and credentials.
                    response.EnsureSuccessStatusCode();
                    var length=response.Content.Headers.ContentLength;
                    if (length.HasValue && length.Value>MaxResponse)
                        throw new InvalidDataException("Provenance response exceeds limit.");
                    using (var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output=new MemoryStream())
                    {
                        var buffer=new byte[8192];
                        int count;
                        while ((count=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0)
                        {
                            if (output.Length+count>MaxResponse)
                                throw new InvalidDataException("Provenance response exceeds limit.");
                            output.Write(buffer,0,count);
                        }
                        return output.ToArray();
                    }
                }
            }
        }

        [DataContract] sealed class ObjectRow
        {
            [DataMember(Name="sha")] public string Sha { get; set; }
            [DataMember(Name="type")] public string Type { get; set; }
        }
        [DataContract] sealed class RefRow
        {
            [DataMember(Name="ref")] public string Ref { get; set; }
            [DataMember(Name="object")] public ObjectRow Object { get; set; }
        }
        [DataContract] sealed class TagRow
        {
            [DataMember(Name="sha")] public string Sha { get; set; }
            [DataMember(Name="object")] public ObjectRow Object { get; set; }
        }
        [DataContract] sealed class CommitRow
        {
            [DataMember(Name="sha")] public string Sha { get; set; }
        }
        [DataContract] sealed class BranchRow
        {
            [DataMember(Name="name")] public string Name { get; set; }
            [DataMember(Name="protected")] public bool? Protected { get; set; }
            [DataMember(Name="commit")] public CommitRow Commit { get; set; }
        }
        [DataContract] sealed class CompareRow
        {
            [DataMember(Name="status")] public string Status { get; set; }
            [DataMember(Name="ahead_by")] public int? Ahead { get; set; }
            [DataMember(Name="behind_by")] public int? Behind { get; set; }
            [DataMember(Name="base_commit")] public CommitRow Base { get; set; }
            [DataMember(Name="merge_base_commit")] public CommitRow MergeBase { get; set; }
        }
    }
}
