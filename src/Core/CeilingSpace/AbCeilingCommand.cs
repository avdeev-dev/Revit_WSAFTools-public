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
    /// <summary>Потолки и запотолочное пространство: что не спрятать под потолком и что проходит над ним слишком близко.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AbCeilingCommand : IExternalCommand
    {
        const string Title = "Потолки и запотолочное пространство";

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
                AbCeilingForm f;
                using (f = new AbCeilingForm(doc,data.Application.MainWindowHandle))
                    if (!f.ShowDialog()) return Result.Cancelled;

                if (f.Options.AreaMode)
                {
                    try
                    {
                        var box = uidoc.Selection.PickBox(PickBoxStyle.Enclosing, "Запотолочное пространство: выделите рамкой область проверки на плане");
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
                List<AbCeil> ceils;
                List<AbLabel> labels;
                try
                {
                    progress.Show(owner);
                    ceils = AbCeilingService.Analyze(doc, view, f.Options, f.Sources, f.CeilSource, log, progress);
                    labels = AbCeilingService.MakeLabels(doc, ceils, f.Options, log);
                    if (labels.Count > 0 || f.Options.DeleteOld)
                        AbCeilingService.Draw(doc, view, ceils, labels, f.Options, f.Sources, log);
                }
                catch (OperationCanceledException) { TaskDialog.Show(Title, "Проверка отменена."); return Result.Cancelled; }
                finally { if (!progress.IsDisposed) { progress.Close(); progress.Dispose(); } }

                var byModel = ceils.SelectMany(z => z.Models).GroupBy(m => m).OrderBy(g => g.Key, NaturalComparer.Instance)
                    .Select(g => $"{g.Key}: участков {g.Count()}");
                var td = new TaskDialog(Title)
                {
                    MainInstruction = $"Потолков с элементами: {ceils.Count(c => c.Hit)} из {ceils.Count}",
                    MainContent = string.Join("\n", log) + (byModel.Any() ? "\n\n" + string.Join("\n", byModel) : ""),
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
