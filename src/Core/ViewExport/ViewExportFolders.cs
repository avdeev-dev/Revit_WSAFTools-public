using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Быстрый список избранных папок экспорта на ленте («Папка экспорта»): до 8 пунктов, текущая отмечена «●».</summary>
    public static class ViewExportRibbon
    {
        public const int Slots = 8;
        const string Tab = "ВКиПТ Утилиты";

        public static string Short(string path)
        {
            try
            {
                var p = (path ?? "").TrimEnd('\\', '/');
                var name = Path.GetFileName(p);
                var parent = Path.GetFileName(Path.GetDirectoryName(p) ?? "");
                string s = string.IsNullOrEmpty(parent) ? name : parent + "\\" + name;
                return s.Length > 40 ? "…" + s.Substring(s.Length - 39) : s;
            }
            catch { return path; }
        }

        /// <summary>Обновить подписи пунктов по настройкам (вызывать в контексте Revit API).</summary>
        public static void Update(UIApplication app)
        {
            try
            {
                var o = ViewExportOptions.Load();
                foreach (var panel in app.GetRibbonPanels(Tab))
                    foreach (var item in panel.GetItems())
                    {
                        if (item.Name != "VKiPT_ExpFolders" || !(item is PulldownButton pd)) continue;
                        try { pd.ItemText = "Папка: " + Short(o.Folder); } catch { }
                        try { pd.ToolTip = "Текущая папка экспорта: " + o.Folder + "\nИзбранные папки — в «Настройках экспорта» (★)."; } catch { }
                        foreach (var sub in pd.GetItems())
                        {
                            if (!int.TryParse(sub.Name.Replace("VKiPT_ExpFolder", ""), out int n)) continue;
                            bool has = n <= o.Favorites.Count;
                            string fav = has ? o.Favorites[n - 1] : "";
                            bool current = has && string.Equals(fav.TrimEnd('\\'), (o.Folder ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                            try { sub.ItemText = has ? (current ? "● " : "    ") + Short(fav) : (n == 1 ? "Избранных папок нет — добавьте в настройках (★)" : "—"); } catch { }
                            try { sub.ToolTip = has ? fav : ""; } catch { }
                            try { sub.Enabled = Permissions.ButtonAllowed(sub.Name) && has; } catch { }
                            try { sub.Visible = Permissions.ButtonAllowed(sub.Name) && (has || n == 1); } catch { }
                        }
                    }
            }
            catch { }
        }
    }

    /// <summary>Пункт быстрого списка: сделать избранную папку текущей.</summary>
    public abstract class ExportFolderSlotCommand : IExternalCommand
    {
        protected abstract int Index { get; }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var o = ViewExportOptions.Load();
                if (Index < o.Favorites.Count)
                {
                    o.Folder = o.Favorites[Index];
                    o.Save();
                }
                ViewExportRibbon.Update(data.Application);
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; return Result.Failed; }
        }
    }

    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder1Command : ExportFolderSlotCommand { protected override int Index => 0; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder2Command : ExportFolderSlotCommand { protected override int Index => 1; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder3Command : ExportFolderSlotCommand { protected override int Index => 2; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder4Command : ExportFolderSlotCommand { protected override int Index => 3; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder5Command : ExportFolderSlotCommand { protected override int Index => 4; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder6Command : ExportFolderSlotCommand { protected override int Index => 5; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder7Command : ExportFolderSlotCommand { protected override int Index => 6; }
    [Transaction(TransactionMode.ReadOnly)] public class ExportFolder8Command : ExportFolderSlotCommand { protected override int Index => 7; }
}
