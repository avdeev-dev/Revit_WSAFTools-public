using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DialogResult = System.Windows.Forms.DialogResult;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>«Размеры на виде» — отдельно от марок: стояки группами и пучки горизонтальных труб — цепочками до стен, колонн и осей.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AutoDimCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Размеры на виде";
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
                var initialSelection = new HashSet<ElementId>(uidoc.Selection.GetElementIds());
                var viewId = plan.Id;
                var viewUniqueId = plan.UniqueId;
                AtOptions options;
                using (var f = new AutoTagForm(doc, plan, initialSelection.Count, dimensions: true))
                {
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    options = f.Options;
                }
                var current = AutoTagService.RequireContext(data.Application, doc, viewId, viewUniqueId,
                    options.SelectedOnly ? initialSelection : null);
                var log = AutoTagService.Run(current, (ViewPlan)current.ActiveView, options, out bool committed);
                TaskDialog.Show(title, string.Join("\n", log));
                return committed ? Result.Succeeded : Result.Cancelled;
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
