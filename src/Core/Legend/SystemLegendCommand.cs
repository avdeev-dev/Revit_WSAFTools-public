using System;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using View = Autodesk.Revit.DB.View;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class SystemLegendCommand : IExternalCommand
    {
        const string Title = "Условные обозначения систем";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is ViewSheet sheet))
            {
                TaskDialog.Show(Title, "Откройте лист и запустите команду снова.");
                return Result.Cancelled;
            }

            try
            {
                // 1. Виды на листе: выделенные заранее видовые экраны или выбор нескольких; ничего — все виды листа
                var vps = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<Viewport>().ToList();
                if (vps.Count == 0)
                {
                    try
                    {
                        vps = uidoc.Selection.PickObjects(ObjectType.Element, new ViewportFilter(),
                                "Выберите виды на листе (несколько — щелчками или рамкой) и нажмите «Готово». Ничего не выбрано — все виды листа")
                            .Select(r => doc.GetElement(r) as Viewport).Where(x => x != null).ToList();
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }
                if (vps.Count == 0)
                    vps = sheet.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null).ToList();
                var views = vps.Select(x => doc.GetElement(x.ViewId) as View).Where(v => v != null && !(v is ViewSchedule))
                               .GroupBy(v => v.Id).Select(g => g.First()).ToList();
                if (views.Count == 0)
                {
                    TaskDialog.Show(Title, "На листе нет видов для анализа.");
                    return Result.Cancelled;
                }

                // 2–4. Анализ и выбор систем
                System.Collections.Generic.List<LegendRow> rows;
                LegendStyle style;
                using (var form = new SystemLegendForm(doc, views))
                {
                    if (form.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK)
                        return Result.Cancelled;
                    rows=form.Rows; style=form.Style;
                }

                // 5. Пустая область на листе
                PickedBox box;
                try { box = uidoc.Selection.PickBox(PickBoxStyle.Enclosing, "Выделите рамкой пустую область на листе для условных обозначений"); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

                // 6. Таблица
                var log = SystemLegendService.Build(doc, sheet, box.Min, box.Max, rows, style);
                TaskDialog.Show(Title, string.Join("\n", log));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        class ViewportFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Viewport;
            public bool AllowReference(Reference r, XYZ p) => false;
        }
    }
}
