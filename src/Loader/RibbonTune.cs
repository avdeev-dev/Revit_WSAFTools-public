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
