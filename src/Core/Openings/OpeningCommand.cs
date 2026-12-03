using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DialogResult = System.Windows.Forms.DialogResult;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class OpeningCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Расстановка отверстий";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var sel = uidoc.Selection.GetElementIds();
                OpeningForm f;
                using (f = new OpeningForm(doc, sel.Count, uidoc.ActiveView))
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                var o = f.Options;
                o.SelectedIds = new System.Collections.Generic.HashSet<long>(System.Linq.Enumerable.Select(sel, id => id.Value));
                // вид: выбранный — для области «выбранный вид»; иначе активный (по нему же подкраска)
                View view = uidoc.ActiveView;
                if (o.Scope == 2 && doc.GetElement(new ElementId(f.ChosenViewId)) is View chosen) view = chosen;
                var log = OpeningService.Run(doc, view, o);
                TaskDialog.Show(title, string.Join("\n", log));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
