using System;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>«Рыба для схем»: принципиальная схема ВК — контур здания по этажам и кубики помещений из связей АР на чертёжном виде.</summary>
    [Transaction(TransactionMode.Manual)]
    public class FishCommand : IExternalCommand
    {
        const string Title = "Рыба для схем";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            // Retain the public command type for older Loader compatibility, but
            // never open the dialog or change the model while the tool is retired.
            TaskDialog.Show(Title, "Инструмент временно отключён.");
            return Result.Cancelled;
        }

        // Preserved implementation for a future, explicitly approved reactivation.
        private Result ExecuteEnabled(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) { TaskDialog.Show(Title, "Откройте проект."); return Result.Cancelled; }
            try
            {
                FishForm f;
                using (f = new FishForm(doc))
                {
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    var o = f.Options;
                    var sym = f.Symbol;
                    var r = FishService.Build(doc, f.Rooms, o, sym, f.LineStyle);
                    if (r.View != null) try { uidoc.ActiveView = r.View; } catch { }
                    var td = new TaskDialog(Title)
                    {
                        MainInstruction = r.View != null ? $"Создан чертёжный вид «{r.View.Name}»" : "Схема не создана",
                        MainContent = (r.View != null
                                          ? $"Корпусов: {Math.Max(1, r.Groups)}; линий контура: {r.Lines}; помещений на схеме: {r.Boxes}." +
                                            (sym == null ? "\nСемейство помещения не выбрано — построен только контур (загрузите SMNX_DC_ВК_т_Помещение)." : "")
                                          : "") +
                                      (r.Log.Count > 0 ? "\n\n" + string.Join("\n", r.Log.Distinct().Take(15)) : ""),
                        CommonButtons = TaskDialogCommonButtons.Close
                    };
                    td.Show();
                }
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
