using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Network;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class NetworkAnalysisCommand : IExternalCommand
    {
        const string Title = "Анализ сетей";
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application;
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var selected = uidoc.Selection.GetElementIds();
                var ask = new TaskDialog(Title)
                {
                    MainInstruction = "Выберите область анализа",
                    MainContent = "Трубы, гибкие трубы, фитинги и арматура основной модели. Открытый конец не обязательно ошибка. Лимит: 10 000 элементов.",
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                if (selected.Count > 0) ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Выбранные элементы");
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Вся активная модель");
                var choice = ask.Show();
                if (choice != TaskDialogResult.CommandLink1 && choice != TaskDialogResult.CommandLink2) return Result.Cancelled;
                if (choice == TaskDialogResult.CommandLink1 && selected.Count == 0) return Result.Cancelled;
                if(!doc.IsValidObject||!Equals(app.ActiveUIDocument?.Document,doc)||
                    (choice==TaskDialogResult.CommandLink1&&!new HashSet<ElementId>(selected).SetEquals(uidoc.Selection.GetElementIds())))
                {TaskDialog.Show(Title,"Активная модель или выбор изменились. Повторите анализ.");return Result.Cancelled;}
                var snapshot = RevitNetworkReader.Read(doc, choice == TaskDialogResult.CommandLink1 ? selected : null);
                if (snapshot.Nodes.Count == 0) { TaskDialog.Show(Title, "Нет поддерживаемых элементов."); return Result.Cancelled; }
                List<long> pick = null;
                using (var form = new NetworkReportForm(snapshot))
                {
                    if (form.ShowDialog(new WindowWrapper(app.MainWindowHandle)) == System.Windows.Forms.DialogResult.OK)
                        pick = form.Picked.ToList();
                }
                // No Revit API in dialog callbacks. Selection only after dialog disposal.
                if (pick != null && pick.Count > 0 && app.ActiveUIDocument?.Document == doc)
                {
                    try
                    {
                        var ids = pick.Select(id => new ElementId(id)).Where(id => doc.GetElement(id) != null).ToList();
                        if (ids.Count > 0) uidoc.Selection.SetElementIds(ids);
                    }
                    catch (Exception ex) { CrashLog.Write(ex, "анализ сетей: выделение"); TaskDialog.Show(Title, ex.Message); }
                }
                return Result.Succeeded;
            }
            catch (TimeoutException ex) { TaskDialog.Show(Title, ex.Message); return Result.Cancelled; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "анализ сетей");
                TaskDialog.Show(Title, "Анализ не завершён: " + ex.Message);
                return Result.Cancelled;
            }
        }
    }
}
