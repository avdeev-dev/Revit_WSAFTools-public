using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class HighlightCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            if (uidoc.Document.IsFamilyDocument)
            {
                TaskDialog.Show("Подсветка элементов", "Команда работает в проекте.");
                return Result.Cancelled;
            }
            try
            {
                using (var f = new HighlightForm(uidoc))
                    f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Подсветка элементов — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }

    /// <summary>Повторить последнее действие из истории на активном виде — одним нажатием.</summary>
    [Transaction(TransactionMode.Manual)]
    public class HighlightRepeatCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Повторить подсветку";
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;

            var last = HlHistory.Load().FirstOrDefault();
            if (last == null)
            {
                TaskDialog.Show(title, "История пуста. Сначала примените подсветку через «Подсветка элементов».");
                return Result.Cancelled;
            }
            try
            {
                var a = last.Clone();
                var r = HighlightService.Apply(uidoc, a, new List<View> { doc.ActiveView }, true, false, null);
                if (r.Views > 0)
                {
                    a.Time = DateTime.Now;
                    a.Views = string.Join(", ", r.AppliedViews);
                    HlHistory.Add(a);
                }
                var td = new TaskDialog(title)
                {
                    MainInstruction = r.Views > 0 ? $"Применено к виду «{doc.ActiveView.Name}»" : "Не удалось применить",
                    MainContent = a.Describe() + "\n\n" + string.Join("\n", r.Log),
                    CommonButtons = TaskDialogCommonButtons.Close
                };
                td.Show();
                return r.Views > 0 ? Result.Succeeded : Result.Failed;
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
