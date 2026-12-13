using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Shared
{
    // Curated contextual suggestions only; actual command visibility, rights and native Revit availability
    // are rechecked against the current ribbon immediately before PostCommand.
    internal static class QuickContextPolicy
    {
        internal static string[] ForSelection(bool pipeNetwork,bool anyBoxes,bool multipleBoxes,bool pipeTags)
        {
            var ids=new List<string>();
            if(pipeNetwork)
            {
                ids.Add("VKiPT_NetworkAnalysis");
                ids.Add("VKiPT_Risers");
            }
            if(anyBoxes)
            {
                ids.Add("VKiPT_BoxCorrectSettings");
                ids.Add("VKiPT_OpeningsCheck");
            }
            if(multipleBoxes)ids.Add("VKiPT_BoxCorrect");
            if(pipeTags)
            {
                ids.Add("VKiPT_TagStack");
                ids.Add("VKiPT_TagRow");
                ids.Add("VKiPT_TagTogether");
                ids.Add("VKiPT_TagUpdate");
            }
            return ids.Distinct(StringComparer.Ordinal).ToArray();
        }

        internal static string Group(string id)
        {
            if(id!=null&&id.StartsWith("VKiPT_Tag",StringComparison.Ordinal))return "Оформление";
            if(id!=null&&(id.StartsWith("VKiPT_Box",StringComparison.Ordinal)||id=="VKiPT_OpeningsCheck"))return "Отверстия";
            return "Инженерные сети";
        }
    }
}
