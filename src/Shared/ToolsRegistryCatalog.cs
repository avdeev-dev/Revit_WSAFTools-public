using System;
using System.Collections.Generic;
using System.Linq;
using WFAS.ToolsRegistry;

namespace VKiPT.Utilities.Shared
{
    /// <summary>WFAS_Tools catalog adapter. Product-owned entries map existing ribbon features to lifecycle statuses.</summary>
    internal static class ToolsRegistryCatalog
    {
        private static readonly HashSet<string> Experimental = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LinkSettings", "NetworkAnalysis", "RiserNumbering", "AutoInsulation", "MultiBuild", "MultiBuildSettings",
            "Opening", "OpeningCheck", "BoxCorrect", "BoxCorrectSettings", "DocumentationAudit", "AutoTag", "AutoDim",
            "TagAlignStack", "TagAlignRow", "TagAlignTogether", "TagAlignUpdate", "TagAlignSettings",
            "ViewsToSheet", "RenameViews", "Fish", "PlanRegionTest"
        };

        private static readonly HashSet<string> Retired = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ClearHeight", "ClearMarks", "LowHeight", "AbCeiling"
        };

        internal static ToolsRegistry Create(IEnumerable<string> registeredTargets)
        {
            var ids = new HashSet<string>(FeatureKeys.Labels.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var id in FeatureKeys.Service) ids.Add(FeatureKeys.Normalize(id));
            if (registeredTargets != null)
                foreach (var id in registeredTargets)
                    if (!string.IsNullOrWhiteSpace(id)) ids.Add(FeatureKeys.Normalize(id));

            var descriptors = ids.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Select(id =>
            {
                string displayName;
                if (!FeatureKeys.Labels.TryGetValue(id, out displayName)) displayName = id;
                return new ToolDescriptor(id, displayName, ResolveStatus(id));
            });
            return new ToolsRegistry(descriptors);
        }

        private static ToolStatus ResolveStatus(string id)
        {
            if (Retired.Contains(id)) return ToolStatus.Retired;
            if (FeatureKeys.Service.Contains(id)) return ToolStatus.Service;
            if (Experimental.Contains(id)) return ToolStatus.Experimental;
            return ToolStatus.Stable;
        }
    }
}
