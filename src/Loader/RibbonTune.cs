using System;
using System.Collections;
using System.Linq;
using AW = Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// Подписи кнопок плагина на ленте. Когда вкладка не помещается по ширине, Revit сам убирает текст у мелких кнопок в столбиках —
    /// остаются одни значки. Здесь кнопкам вкладки плагина запрещается менять вид при сжатии (ResizeStyle = NoResize): подписи остаются,
    /// а при нехватке места Revit сворачивает блок целиком в кнопку с его названием. Делается через библиотеку ленты (AdWindows),
    /// свойства задаются по имени — если в какой-то версии Revit их нет, лента просто остаётся как есть.
    /// </summary>
    public static class RibbonTune
    {
        public static void KeepText(string tabName)
        {
            try
            {
                var tab = AW.ComponentManager.Ribbon?.Tabs.FirstOrDefault(t => t.Title == tabName || t.Id == tabName);
                if (tab == null) return;
                foreach (var panel in tab.Panels)
                    try { Walk(panel.Source?.Items); } catch { }
            }
            catch { }
        }

        // Change only our matching item; restore its exact previous brush. Never
        // change Revit's global styles, control templates, or native window tree.
        static readonly System.Collections.Generic.Dictionary<string,(object Item,System.Reflection.PropertyInfo Property,object Original)> Active=
            new System.Collections.Generic.Dictionary<string,(object,System.Reflection.PropertyInfo,object)>();
        public static void SetActiveState(string tabName,string buttonId,bool on,bool dark)
        {
            try
            {
                if(Active.TryGetValue(buttonId,out var previous))
                {
                    previous.Property.SetValue(previous.Item,previous.Original,null);
                    Active.Remove(buttonId);
                }
                if(!on||System.Windows.SystemParameters.HighContrast)return;
                var tab=AW.ComponentManager.Ribbon?.Tabs.FirstOrDefault(t=>t.Title==tabName||t.Id==tabName);
                if(tab==null)return;
                var matches=tab.Panels.SelectMany(p=>Find(p.Source?.Items,buttonId)).Distinct().ToArray();
                if(matches.Length!=1)return;
                var item=matches[0];
                var prop=item.GetType().GetProperty("Background");
                if(prop==null||!prop.CanRead||!prop.CanWrite||
                    !prop.PropertyType.IsAssignableFrom(typeof(System.Windows.Media.SolidColorBrush)))return;
                var old=prop.GetValue(item,null);
                var color=dark?System.Windows.Media.Color.FromRgb(43,83,115):System.Windows.Media.Color.FromRgb(185,222,247);
                var brush=new System.Windows.Media.SolidColorBrush(color);brush.Freeze();
                prop.SetValue(item,brush,null);
                Active[buttonId]=(item,prop,old);
            }
            catch{ /* Filled icon and explicit label remain as the supported fallback. */ }
        }
        static System.Collections.Generic.IEnumerable<AW.RibbonItem> Find(IEnumerable items,string id)
        {
            if(items==null)yield break;
            foreach(var o in items)
            {
                if(!(o is AW.RibbonItem item))continue;
                if(item.Id==id||item.Id?.EndsWith("%"+id,StringComparison.Ordinal)==true)yield return item;
                if(item is AW.RibbonRowPanel row)
                    foreach(var nested in Find(row.Items,id))yield return nested;
            }
        }
        static void Walk(IEnumerable items)
        {
            if (items == null) return;
            foreach (var o in items)
            {
                if (!(o is AW.RibbonItem item)) continue;
                try
                {
                    var p = item.GetType().GetProperty("ResizeStyle");
                    if (p != null && p.CanWrite && p.PropertyType.IsEnum && Enum.IsDefined(p.PropertyType, "NoResize"))
                        p.SetValue(item, Enum.Parse(p.PropertyType, "NoResize"), null);
                    if (!(item is AW.RibbonSeparator) && !string.IsNullOrEmpty(item.Text)) item.ShowText = true;
                }
                catch { }
                // столбики (RibbonRowPanel) и вложенные панели — их элементы
                try
                {
                    if (item is AW.RibbonRowPanel row) Walk(row.Items);
                    else
                    {
                        var src = item.GetType().GetProperty("Source")?.GetValue(item, null);
                        var inner = src?.GetType().GetProperty("Items")?.GetValue(src, null) as IEnumerable;
                        if (inner != null) Walk(inner);
                    }
                }
                catch { }
            }
        }
    }
}
