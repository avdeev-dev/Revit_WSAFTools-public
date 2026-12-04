#if NETFRAMEWORK || REVIT2024 || WFAS_LITE_TEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace WFAS.HotUpdate
{
    // Candidate only: a disposable reflection-only domain is not a process sandbox.
    // No candidate code, Revit API, package write or activation is invoked here.
    [Serializable]
    public sealed class LiteEvidence
    {
        public string Name, Digest, Identity, Year, Schema, Product, Revision, PbContract, ToolsContract;
        public Version Version;
        public string[] References;
    }

    public static class LiteMetadata2024
    {
        public const int MaxDll = 64 * 1024 * 1024;
        public static LiteEvidence Read(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxDll)
                throw new InvalidDataException("DLL size.");
            // Caller must retain its own immutable candidate bytes through activation.
            var copy = (byte[])bytes.Clone();
            var host = typeof(LiteMetadata2024).Assembly;
            if (string.IsNullOrEmpty(host.Location)) throw new InvalidOperationException("Inspection host must be installed on disk.");
            var setup = new AppDomainSetup
            {
                ApplicationBase = Path.GetDirectoryName(host.Location),
                DisallowBindingRedirects = true,
                DisallowCodeDownload = true
            };
            var domain = AppDomain.CreateDomain("WFAS-Lite-" + Guid.NewGuid().ToString("N"), null, setup);
            LiteEvidence result;
            try
            {
                // Use a framework delegate and domain data slots, avoiding a typed
                // transparent proxy across LoadFrom/default assembly contexts.
                domain.SetData("WFAS.Lite.Input", copy);
                domain.DoCallBack(LiteDomainReader.ReadInDomain);
                var fields = domain.GetData("WFAS.Lite.Output") as string[];
                if (fields == null || fields.Length < 10) throw new InvalidDataException("Missing evidence.");
                result = new LiteEvidence { Name=fields[0], Digest=fields[1], Identity=fields[2],
                    Year=fields[3], Schema=fields[4], Product=fields[5], Revision=fields[6],
                    PbContract=fields[7], ToolsContract=fields[8], Version=new Version(fields[9]),
                    References=fields.Skip(10).ToArray() };
            }
            finally
            {
                // An unload failure must not return positive evidence.
                AppDomain.Unload(domain);
            }
            if (result == null || result.Digest != Hash(copy) || result.Digest != Hash(bytes))
                throw new InvalidDataException("Inspection bytes changed.");
            return result;
        }

        internal static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        public static LiteEvidence Require(byte[] bytes, string product, string expectedFingerprint,
            LiteEvidence baseline, Version minimumExclusive)
        {
            if (product != "WFAS_Tools" && product != "PBCord")
                throw new InvalidDataException("Product.");
            var e = Read(bytes);
            if (e.Name != (product == "WFAS_Tools" ? "VKiPT.Utilities.Core" : "PBCord") ||
                e.Year != "2024" || e.Version.Revision != 0 || e.Version <= new Version(0,0,0,0) ||
                (minimumExclusive != null && e.Version <= minimumExclusive) ||
                !HotContractPolicy.Matches(product, e.Schema, e.Product, e.Revision))
                throw new InvalidDataException("Core identity or contract mismatch.");
            if (product == "WFAS_Tools")
            {
                if (string.IsNullOrEmpty(expectedFingerprint) || e.ToolsContract != expectedFingerprint ||
                    expectedFingerprint.Split('\n').Count(x => x.StartsWith("Revit=", StringComparison.Ordinal)) != 1 ||
                    !expectedFingerprint.Split('\n').Contains("Revit=2024", StringComparer.Ordinal))
                    throw new InvalidDataException("Tools contract mismatch.");
            }
            else if (e.PbContract != "2") throw new InvalidDataException("PBCord contract mismatch.");
            if (baseline != null && (baseline.Name != e.Name || baseline.Identity != e.Identity ||
                baseline.Year != e.Year || baseline.Schema != e.Schema || baseline.Product != e.Product ||
                baseline.Revision != e.Revision || baseline.PbContract != e.PbContract ||
                baseline.ToolsContract != e.ToolsContract ||
                !baseline.References.SequenceEqual(e.References, StringComparer.Ordinal)))
                throw new InvalidDataException("Baseline or reference mismatch.");
            return e;
        }
    }

    public sealed class LiteDomainReader : MarshalByRefObject
    {
        public override object InitializeLifetimeService() { return null; }

        public static void ReadInDomain()
        {
            var domain = AppDomain.CurrentDomain;
            var input = domain.GetData("WFAS.Lite.Input") as byte[];
            var e = new LiteDomainReader().Read(input);
            domain.SetData("WFAS.Lite.Output", new[] { e.Name,e.Digest,e.Identity,e.Year,e.Schema,
                e.Product,e.Revision,e.PbContract,e.ToolsContract,e.Version.ToString() }
                .Concat(e.References).ToArray());
        }

        public LiteEvidence Read(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > LiteMetadata2024.MaxDll)
                throw new InvalidDataException("DLL size.");
            // Only the actual framework attribute assembly may be resolved.
            // No arbitrary probing of candidate dependencies.
            var framework = typeof(AssemblyMetadataAttribute).Assembly.GetName();
            ResolveEventHandler resolve = delegate(object sender, ResolveEventArgs args)
            {
                var name = new AssemblyName(args.Name);
                if (name.FullName != framework.FullName) return null;
                return Assembly.ReflectionOnlyLoad(framework.FullName);
            };
            AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += resolve;
            try
            {
                var assembly = Assembly.ReflectionOnlyLoad(bytes);
                if (!assembly.ReflectionOnly) throw new InvalidDataException("Reflection-only required.");
                PortableExecutableKinds kind; ImageFileMachine machine;
                assembly.ManifestModule.GetPEKind(out kind, out machine);
                if ((kind & PortableExecutableKinds.ILOnly) == 0)
                    throw new InvalidDataException("Managed IL required.");
                var name = assembly.GetName();
                var meta = new Dictionary<string,string>(StringComparer.Ordinal);
                var keys = new[] { "RevitVersion", "PBCordHotContract", "WFASHotContractSchema",
                    "WFASHotContractProduct", "WFASHotContractRevision" };
                foreach (var attr in CustomAttributeData.GetCustomAttributes(assembly))
                {
                    var type = attr.Constructor.DeclaringType;
                    if (type.FullName != typeof(AssemblyMetadataAttribute).FullName) continue;
                    if (type.Assembly.GetName().FullName != framework.FullName ||
                        attr.ConstructorArguments.Count != 2 || attr.NamedArguments.Count != 0 ||
                        attr.ConstructorArguments.Any(a => a.ArgumentType.FullName != "System.String"))
                        throw new InvalidDataException("Metadata attribute identity.");
                    var key = attr.ConstructorArguments[0].Value as string;
                    var value = attr.ConstructorArguments[1].Value as string;
                    if (key == null || value == null) throw new InvalidDataException("Metadata format.");
                    if (!keys.Contains(key, StringComparer.Ordinal)) continue;
                    if (meta.ContainsKey(key)) throw new InvalidDataException("Duplicate metadata.");
                    meta.Add(key,value);
                }
                var refs = assembly.GetReferencedAssemblies();
                if (refs.Length > 512 || refs.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != refs.Length)
                    throw new InvalidDataException("Reference count or ambiguity.");
                return new LiteEvidence {
                    Name = name.Name, Version = name.Version, Digest = LiteMetadata2024.Hash(bytes),
                    Identity = (name.CultureName ?? "") + "|" + Hex(name.GetPublicKey()) + "|" + (int)name.Flags,
                    Year = Get(meta,"RevitVersion"), Schema = Get(meta,"WFASHotContractSchema"),
                    Product = Get(meta,"WFASHotContractProduct"), Revision = Get(meta,"WFASHotContractRevision"),
                    PbContract = Get(meta,"PBCordHotContract"), ToolsContract = Contract(assembly),
                    References = refs.Select(x => x.FullName + "|" + (int)x.Flags + "|" +
                        (int)x.ContentType + "|" + Hex(x.GetPublicKey()) + "|" + Hex(x.GetPublicKeyToken()))
                        .OrderBy(x => x,StringComparer.Ordinal).ToArray()
                };
            }
            finally { AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve -= resolve; }
        }

        static string Hex(byte[] value) { return value == null ? "" : BitConverter.ToString(value).Replace("-", ""); }
        static string Get(Dictionary<string,string> meta,string key) { string v; return meta.TryGetValue(key,out v) ? v : null; }
        static string Contract(Assembly assembly)
        {
            const string resource = "VKiPT.HotContract";
            var count = assembly.GetManifestResourceNames().Count(x => x == resource);
            if (count == 0) return null;
            if (count != 1) throw new InvalidDataException("Duplicate contract.");
            var info = assembly.GetManifestResourceInfo(resource);
            if (info == null || info.ReferencedAssembly != null || info.FileName != null ||
                (info.ResourceLocation & ResourceLocation.Embedded) == 0)
                throw new InvalidDataException("External contract.");
            using (var stream = assembly.GetManifestResourceStream(resource))
            {
                if (stream == null || stream.Length <= 0 || stream.Length > 2 * 1024 * 1024)
                    throw new InvalidDataException("Contract size.");
                using (var reader = new StreamReader(stream, new UTF8Encoding(false,true), false))
                {
                    var rows = reader.ReadToEnd().TrimStart('\uFEFF')
                        .Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                        .Select(x=>x.Trim().Replace('\\','/')).Where(x=>x.Length>0)
                        .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                    if (rows.Length < 10 || rows.Distinct(StringComparer.Ordinal).Count() != rows.Length)
                        throw new InvalidDataException("Invalid contract rows.");
                    return string.Join("\n",rows);
                }
            }
        }
    }
}
#endif
