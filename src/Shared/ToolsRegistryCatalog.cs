using System;
using System.Collections.Generic;
using System.Linq;
using WFAS.ToolsRegistry;

namespace VKiPT.Utilities.Shared
{
    /// <summary>WFAS_Tools catalog adapter; IDs remain product-local and stable.</summary>
    internal static class ToolsRegistryCatalog
    {
        private static readonly HashSet<string> Experimental = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LinkSettings", "NetworkAnalysis", "GwsLength", "RiserNumbering", "AutoInsulation", "MultiBuild", "MultiBuildSettings",
            "Opening", "OpeningCheck", "BoxCorrect", "BoxCorrectSettings", "DocumentationAudit", "AutoTag", "AutoDim",
            "TagAlignStack", "TagAlignRow", "TagAlignTogether", "TagAlignUpdate", "TagAlignSettings",
            "ViewsToSheet", "PlanRegionTest", "Measurement3D"
        };

        private static readonly HashSet<string> Retired = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ClearHeight", "ClearMarks", "LowHeight", "AbCeiling", "Fish"
        };

        internal static ToolRegistry Create(IEnumerable<string> registeredTargets)
        {
            var ids = new HashSet<string>(FeatureKeys.Labels.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var id in FeatureKeys.Service) ids.Add(FeatureKeys.Normalize(id));
            foreach (var id in Experimental) ids.Add(id);
            foreach (var id in Retired) ids.Add(id);
            if (registeredTargets != null)
                foreach (var id in registeredTargets)
                    if (!string.IsNullOrWhiteSpace(id)) ids.Add(FeatureKeys.Normalize(id));

            var definitions = ids.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(id => new ToolDefinition(id, ResolveKind(id)));
            return new ToolRegistry(definitions);
        }

        private static ToolKind ResolveKind(string id)
        {
            if (Retired.Contains(id)) return ToolKind.Retired;
            if (FeatureKeys.Service.Contains(id) || id == "Tasks" || id == "VisPane" || id == "MultiStripSettings") return ToolKind.Service;
            if (Experimental.Contains(id)) return ToolKind.Experimental;
            return ToolKind.Stable;
        }
    }
}
