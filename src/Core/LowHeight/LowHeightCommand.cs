using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class LowHeightCommand : IExternalCommand
    {
        const string Title = "Отображение занижения высот";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan view) || view.IsTemplate)
            {
                TaskDialog.Show(Title, "Откройте план этажа и запустите команду снова.");
                return Result.Cancelled;
            }
            var owner = new WindowWrapper(data.Application.MainWindowHandle);
            try
            {
                LowHeightForm f;
                using (f = new LowHeightForm(doc,data.Application.MainWindowHandle))
                    if (!f.ShowDialog()) return Result.Cancelled;

                // область проверки — рамкой на плане
                if (f.Options.AreaMode)
                {
                    try
                    {
                        var box = uidoc.Selection.PickBox(PickBoxStyle.Enclosing, "Занижение высот: выделите рамкой область проверки на плане");
                        f.Options.Area = new Box
                        {
                            MinX = Math.Min(box.Min.X, box.Max.X), MaxX = Math.Max(box.Min.X, box.Max.X),
                            MinY = Math.Min(box.Min.Y, box.Max.Y), MaxY = Math.Max(box.Min.Y, box.Max.Y),
                            MinZ = double.MinValue, MaxZ = double.MaxValue
                        };
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }

                var log = new List<string>();
                var progress = new ProgressForm();
                List<LhZone> zones;
                try
                {
                    progress.Show(owner);
                    zones = LowHeightService.Analyze(doc, view, f.Options, f.Sources, f.Target, log, progress, f.Target2);
                    if (zones.Any(z => z.Hit) || f.Options.DeleteOld)
                        LowHeightService.Draw(doc, view, zones, f.Options, f.Sources, LowHeightService.Levels(doc, f.LevelsSource, f.Options.LevelNames), log);
                }
                catch (OperationCanceledException) { TaskDialog.Show(Title, "Проверка отменена."); return Result.Cancelled; }
                finally { if (!progress.IsDisposed) { progress.Close(); progress.Dispose(); } }

                var byModel = zones.SelectMany(z => z.Models).GroupBy(m => m).OrderBy(g => g.Key, NaturalComparer.Instance)
                    .Select(g => $"{g.Key}: зон {g.Count()}");
                var td = new TaskDialog(Title)
                {
                    MainInstruction = $"Зон с занижением: {zones.Count(z => z.Hit)} из {zones.Count}",
                    MainContent = string.Join("\n", log) + (zones.Any(z => z.Hit) ? "\n\n" + string.Join("\n", byModel) : ""),
                    CommonButtons = TaskDialogCommonButtons.Close
                };
                td.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
