using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DialogResult = System.Windows.Forms.DialogResult;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class AutoTagCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Автомаркировка";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan plan) || plan.IsTemplate)
            {
                TaskDialog.Show(title, "Откройте план и запустите команду снова.");
                return Result.Cancelled;
            }
            try
            {
                AtOptions options;
                using (var f = new AutoTagForm(doc, plan, uidoc.Selection.GetElementIds().Count))
                {
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    options = f.Options;
                }
                var log = AutoTagService.Run(uidoc, plan, options);
                TaskDialog.Show(title, string.Join("\n", log));
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex)
            {
                CrashLog.Write(ex,"оформление");
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
