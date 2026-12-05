#if !REVIT2024 || WFAS_METADATA_WORKER
#nullable enable
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace WFAS.HotUpdate
{
internal static class HotContractPeGate
{
    internal const int MaxDll = 64 * 1024 * 1024;
    const int MaxContract = 2 * 1024 * 1024;
    const int MaxReferences = 512;
    internal sealed record Reference(string Name, Version Version, string Culture, int Flags, string Key, string Hash);
    internal sealed record Evidence(string Name, Version Version, string Culture, string Key, string Digest,
        string Year, string? PbContract, string? ToolsContract, string? ContractSchema, string? ContractProduct, string? ContractRevision, Reference[] References);
    internal static Evidence Read(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxDll) throw new InvalidDataException("DLL size.");
        using var pe = new PEReader(new MemoryStream(bytes,false));
        if (!pe.HasMetadata || pe.PEHeaders.CorHeader == null ||
            (pe.PEHeaders.CorHeader.Flags & CorFlags.ILOnly) == 0)
            throw new InvalidDataException("Managed IL assembly required.");
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly) throw new InvalidDataException("Assembly required.");
        var assembly = md.GetAssemblyDefinition();
        var meta = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attr = md.GetCustomAttribute(handle);
            // SDK emits a MemberReference to the framework attribute. Do not
            // accept a candidate-defined type with the same spelling.
            if (attr.Constructor.Kind != HandleKind.MemberReference) continue;
            var ctor = md.GetMemberReference((MemberReferenceHandle)attr.Constructor);
            if (ctor.Parent.Kind != HandleKind.TypeReference) continue;
            var type = md.GetTypeReference((TypeReferenceHandle)ctor.Parent);
            if (md.GetString(type.Namespace) != "System.Reflection" ||
                md.GetString(type.Name) != "AssemblyMetadataAttribute") continue;
            if (type.ResolutionScope.Kind != HandleKind.AssemblyReference ||
                !new[]{"mscorlib","System.Runtime","System.Reflection","System.Private.CoreLib"}.Contains(
                    md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name), StringComparer.Ordinal) ||
                md.GetString(ctor.Name) != ".ctor" ||
                !md.GetBlobBytes(ctor.Signature).SequenceEqual(new byte[]{0x20,0x02,0x01,0x0e,0x0e}))
                throw new InvalidDataException("Unexpected metadata attribute identity.");
            var reader = md.GetBlobReader(attr.Value);
            if (reader.ReadUInt16() != 1) throw new InvalidDataException("Attribute prolog.");
            string? key = reader.ReadSerializedString(), value = reader.ReadSerializedString();
            if (reader.ReadUInt16() != 0 || reader.RemainingBytes != 0 || key == null || value == null)
                throw new InvalidDataException("Metadata attribute format.");
            if (key is "RevitVersion" or "PBCordHotContract" or "WFASHotContractSchema" or "WFASHotContractProduct" or "WFASHotContractRevision")
            {
                if (meta.ContainsKey(key)) throw new InvalidDataException("Ambiguous metadata attribute.");
                meta.Add(key,value);
            }
        }
        if (md.AssemblyReferences.Count > MaxReferences) throw new InvalidDataException("Reference count.");
        var refs = new List<Reference>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var handle in md.AssemblyReferences)
        {
            var reference = md.GetAssemblyReference(handle);
            string name = md.GetString(reference.Name);
            if (!names.Add(name)) throw new InvalidDataException("Ambiguous assembly reference.");
            refs.Add(new Reference(name, reference.Version, md.GetString(reference.Culture),
                (int)reference.Flags, Hex(md.GetBlobBytes(reference.PublicKeyOrToken)),
                Hex(md.GetBlobBytes(reference.HashValue))));
        }
        return new Evidence(md.GetString(assembly.Name), assembly.Version, md.GetString(assembly.Culture),
            Hex(md.GetBlobBytes(assembly.PublicKey)), Digest(bytes),
            Get(meta,"RevitVersion") ?? "", Get(meta,"PBCordHotContract"),
            ReadContract(pe,md), Get(meta,"WFASHotContractSchema"), Get(meta,"WFASHotContractProduct"), Get(meta,"WFASHotContractRevision"), refs.OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray());
    }

    static string? Get(Dictionary<string,string> values,string key) =>
        values.TryGetValue(key,out var value) ? value : null;

    internal static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-","");
    internal static string Digest(byte[] bytes)
    {
        using var sha=SHA256.Create();
        return Hex(sha.ComputeHash(bytes));
    }

    static string? ReadContract(PEReader pe, MetadataReader md)
    {
        var resources = md.ManifestResources.Select(md.GetManifestResource)
            .Where(x=>md.GetString(x.Name)=="VKiPT.HotContract").ToArray();
        if (resources.Length == 0) return null;
        if (resources.Length != 1 || !resources[0].Implementation.IsNil)
            throw new InvalidDataException("Ambiguous or external contract resource.");
        var directory = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        long offset = resources[0].Offset;
        if (directory.RelativeVirtualAddress <= 0 || offset < 0 || offset > directory.Size - 4L)
            throw new InvalidDataException("Resource bounds.");
        var data = pe.GetSectionData(directory.RelativeVirtualAddress);
        if (directory.Size > data.Length) throw new InvalidDataException("Resource section bounds.");
        var reader = data.GetReader((int)offset,directory.Size-(int)offset);
        int size = reader.ReadInt32();
        if (size <= 0 || size > MaxContract || size > reader.RemainingBytes)
            throw new InvalidDataException("Contract size.");
        return NormalizeContract(new UTF8Encoding(false,true).GetString(reader.ReadBytes(size)).TrimStart('\uFEFF'));
    }

    internal static string NormalizeContract(string text)
    {
        // Preserve existing Tools loader comparison semantics.
        var rows = text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>x.Trim().Replace('\\','/')).Where(x=>x.Length>0)
            .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        if (rows.Length < 10 || rows.Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new InvalidDataException("Missing or duplicate contract rows.");
        return string.Join("\n",rows);
    }

    // Exact private candidate bytes; the loader must pass the same array to Assembly.Load.
    // This does not resolve dependencies, validate method bodies or authorize public installation.
    internal static Evidence InspectCore(byte[] bytes,string product,string year,string? expectedFingerprint,
        Evidence? baseline,Version? minimumExclusive)
    {
        if (product is not ("WFAS_Tools" or "PBCord") || year is not ("2024" or "2025" or "2026" or "2027"))
            throw new InvalidDataException("Unsupported product or year.");
        return CheckCoreEvidence(Read(bytes),product,year,expectedFingerprint,baseline,minimumExclusive);
    }

    internal static Evidence CheckCoreEvidence(Evidence value,string product,string year,string? expectedFingerprint,
        Evidence? baseline,Version? minimumExclusive)
    {
        if (product is not ("WFAS_Tools" or "PBCord") || year is not ("2024" or "2025" or "2026" or "2027"))
            throw new InvalidDataException("Unsupported product or year.");
        string name=product=="WFAS_Tools"?"VKiPT.Utilities.Core":"PBCord";
        if(value.Name!=name || value.Year!=year || value.Version.Revision!=0 ||
            value.Version<=new Version(0,0,0,0) || (minimumExclusive!=null && value.Version<=minimumExclusive) ||
            !HotContractPolicy.Matches(product,value.ContractSchema,value.ContractProduct,value.ContractRevision))
            throw new InvalidDataException("Core identity, version or unified contract mismatch.");
        if(product=="WFAS_Tools")
        {
            string fingerprint=expectedFingerprint ?? string.Empty;
            if(fingerprint.Length==0 || value.ToolsContract!=fingerprint ||
                fingerprint.Split('\n').Count(x=>x.StartsWith("Revit=",StringComparison.Ordinal))!=1 ||
                !fingerprint.Split('\n').Contains("Revit="+year,StringComparer.Ordinal))
                throw new InvalidDataException("Tools fingerprint mismatch.");
        }
        else if(value.PbContract!="2") throw new InvalidDataException("PBCord protocol mismatch.");
        if(baseline!=null && (baseline.Name!=value.Name || baseline.Year!=value.Year ||
            baseline.Culture!=value.Culture || baseline.Key!=value.Key ||
            baseline.ContractSchema!=value.ContractSchema || baseline.ContractProduct!=value.ContractProduct ||
            baseline.ContractRevision!=value.ContractRevision || baseline.ToolsContract!=value.ToolsContract ||
            baseline.PbContract!=value.PbContract || !baseline.References.SequenceEqual(value.References)))
            throw new InvalidDataException("Core baseline or direct AssemblyRef mismatch.");
        return value;
    }
}
}
#nullable restore
#endif
