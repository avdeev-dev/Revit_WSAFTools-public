using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    internal static class RibbonSettingsPolicy
    {
        internal static void Migrate(HashSet<string> panels,HashSet<string> items,bool mergedViews=false)
        {
            bool legacyMulti = panels.Remove("Мультилента");
            legacyMulti |= items.Remove("VKiPT_MultiStrip");
            if(legacyMulti)items.UnionWith(new[]{"VKiPT_Tasks","VKiPT_VisPane","VKiPT_MultiStripSettings"});
            if(panels.Remove("Найти выбранное"))items.Add("VKiPT_FindSelected");
            if(panels.Remove("Поворот элемента по оси"))items.Add("VKiPT_RotateAxis");
            if(mergedViews)
            {
                if(panels.Remove("Вид"))items.Add("VKiPT_SectionMenu");
                if(panels.Remove("Условные обозначения"))items.Add("VKiPT_SystemLegend");
                // The old dedicated rename panel was always visible in Work.
                // Keep that guarantee after merging, regardless of stale settings.
                panels.Remove("Виды");items.Remove("VKiPT_ViewNamingV2");
            }
        }
        // Preserve the user's explicit opt-out from the old Test panel,
        // without hiding the other Work tools now sharing a native panel.
        internal static void MigrateMeasurement(HashSet<string> panels,HashSet<string> items)
        {
            if(panels.Remove("Измерения — тест"))items.Add("VKiPT_Measurement3D");
        }
        internal static string[] Updated(IEnumerable<string> oldHidden,IEnumerable<KeyValuePair<string,bool>> displayed)
        {
            var hidden=new HashSet<string>(oldHidden,StringComparer.Ordinal);
            foreach(var pair in displayed)
                if(pair.Value)hidden.Remove(pair.Key);else hidden.Add(pair.Key);
            return hidden.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        }
        internal static bool TipsEnabled(IEnumerable<string> lines)
        {
            foreach(var l in lines)
                if(l.StartsWith("Tooltips\t",StringComparison.Ordinal))return !l.EndsWith("0",StringComparison.Ordinal);
            return true;
        }
        internal static bool CompactTabEnabled(IEnumerable<string> lines)
        {
            // Fail closed on malformed or duplicate preference values.
            var values=lines.Where(l=>l.StartsWith("CompactTab\t",StringComparison.Ordinal)).ToArray();
            return values.Length==1&&values[0]=="CompactTab\t1";
        }
        internal static string[] UpdateCompactTab(IEnumerable<string> lines,bool enabled)=>lines.Where(l=>!l.StartsWith("CompactTab\t",StringComparison.Ordinal)).Concat(new[]{"CompactTab\t"+(enabled?"1":"0")}).ToArray();
        internal static string[] UpdateTips(IEnumerable<string> lines,bool enabled) =>
            lines.Where(l=>!l.StartsWith("Tooltips\t",StringComparison.Ordinal)).Concat(new[]{"Tooltips\t"+(enabled?"1":"0")}).ToArray();
    }
}
