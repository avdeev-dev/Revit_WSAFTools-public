using System;
using VKiPT.Utilities.Shared;
using WFAS.ToolsRegistry;

internal static class RetiredFishTests
{
    internal static void Run(Action<bool,string> check)
    {
        var registry = ToolsRegistryCatalog.Create(new[] {"VKiPT.Utilities.FishCommand", "SystemLegend", "ViewsToSheet"});
        foreach (var target in new[] {"Fish", "fish", "FishCommand", "VKiPT.Utilities.FishCommand"})
        {
            string key = FeatureKeys.Normalize(target);
            check(registry.TryGetKind(key, out var kind) && kind == ToolKind.Retired, "fish retired: " + target);
            foreach (var mode in new[] {ToolMode.Work, ToolMode.Test})
            {
                check(!registry.IsVisible(key, mode), "fish absent from " + mode + ": " + target);
                check(!registry.CanExecute(key, mode, true), "fish blocked in " + mode + ": " + target);
            }
        }
        check(!FeatureKeys.Labels.ContainsKey("Fish"), "fish omitted from feature settings");
        check(registry.IsVisible("SystemLegend", ToolMode.Work), "legend remains in Work");
        check(registry.CanExecute("ViewsToSheet", ToolMode.Test, true), "sheets remain available in Test");
    }
}
