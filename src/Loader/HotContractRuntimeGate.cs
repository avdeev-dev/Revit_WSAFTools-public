using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace WFAS.HotUpdate
{
    // Inspect already loaded assemblies without instantiating their attributes.
    // This is an activation gate, not pre-load PE inspection or signature verification.
    public static class HotContractRuntimeGate
    {
        static readonly string[] Keys = { "WFASHotContractSchema", "WFASHotContractProduct", "WFASHotContractRevision", "RevitVersion" };

        public static bool MatchesAssembly(Assembly assembly, string expectedProduct, string year)
        {
            if (assembly == null || (year != "2024" && year != "2025" && year != "2026" && year != "2027")) return false;
            try
            {
                var values = new Dictionary<string,string>(StringComparer.Ordinal);
                foreach (var attr in assembly.GetCustomAttributesData())
                {
                    if (attr.AttributeType != typeof(AssemblyMetadataAttribute)) continue;
                    var args = attr.ConstructorArguments;
                    if (args.Count != 2 || args[0].ArgumentType != typeof(string) || args[1].ArgumentType != typeof(string)) return false;
                    var key = args[0].Value as string;
                    if (!Keys.Contains(key, StringComparer.Ordinal)) continue;
                    var value = args[1].Value as string;
                    if (value == null || attr.NamedArguments.Count != 0 || values.ContainsKey(key)) return false;
                    values.Add(key,value);
                }
                return values.Count == Keys.Length && values["RevitVersion"] == year &&
                    HotContractPolicy.Matches(expectedProduct,values["WFASHotContractSchema"],values["WFASHotContractProduct"],values["WFASHotContractRevision"]);
            }
            catch (Exception) { return false; }
        }

        // Direct reference identities only. Does not prove resolved/transitive dependency identity.
        public static bool SameDirectReferences(Assembly current, Assembly candidate)
        {
            if (current == null || candidate == null) return false;
            try
            {
                return ReferenceKeys(current).SequenceEqual(ReferenceKeys(candidate),StringComparer.Ordinal);
            }
            catch (Exception) { return false; }
        }

        static string[] ReferenceKeys(Assembly a)
        {
            var refs = a.GetReferencedAssemblies();
            if (refs.Length > 512 || refs.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=refs.Length)
                throw new InvalidOperationException("Ambiguous reference list.");
            return refs.Select(x=>x.FullName+"|"+(int)x.Flags+"|"+(int)x.ContentType)
                .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        }
    }
}
