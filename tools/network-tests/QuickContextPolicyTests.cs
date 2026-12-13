using System;
using System.Linq;
using VKiPT.Utilities.Shared;

internal static class QuickContextPolicyTests
{
    internal static void Run(Action<bool,string> check)
    {
        check(QuickContextPolicy.ForSelection(false,false,false,false).Length==0,"context empty selection has no commands");
        var pipes=QuickContextPolicy.ForSelection(true,false,false,false);
        check(pipes.SequenceEqual(new[]{"VKiPT_NetworkAnalysis","VKiPT_Risers"}),"context pipe tools are curated");
        var boxes=QuickContextPolicy.ForSelection(false,true,true,false);
        check(boxes.Contains("VKiPT_BoxCorrect")&&boxes.Contains("VKiPT_BoxCorrectSettings")&&boxes.Contains("VKiPT_OpeningsCheck"),"context box tools");
        var oneBox=QuickContextPolicy.ForSelection(false,true,false,false);
        check(!oneBox.Contains("VKiPT_BoxCorrect")&&oneBox.Contains("VKiPT_BoxCorrectSettings"),"context single box avoids bulk correction");
        var tags=QuickContextPolicy.ForSelection(false,false,false,true);
        check(tags.Length==4&&tags.All(x=>x.StartsWith("VKiPT_Tag",StringComparison.Ordinal)),"context tag tools");
        var combined=QuickContextPolicy.ForSelection(true,true,true,true);
        check(combined.Distinct(StringComparer.Ordinal).Count()==combined.Length&&combined.Length==9,"context combined commands are unique");
        check(QuickContextPolicy.Group("VKiPT_TagStack")=="Оформление"&&
            QuickContextPolicy.Group("VKiPT_BoxCorrect")=="Отверстия"&&
            QuickContextPolicy.Group("VKiPT_NetworkAnalysis")=="Инженерные сети","context command grouping");
    }
}
