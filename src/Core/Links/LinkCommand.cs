using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class LinkSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Настройки связанных файлов";
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (doc.IsFamilyDocument) { TaskDialog.Show(title, "Команда работает в проекте."); return Result.Cancelled; }
            if (new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).GetElementCount() == 0)
            {
                TaskDialog.Show(title, "В проекте нет связанных файлов Revit.");
                return Result.Cancelled;
            }
            try
            {
                LinkForm.PendingAction pending;
                int count;
                using (var f = new LinkForm(uidoc, LinkSettings.Load()))
                {
                    f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle));
                    pending = f.Pending;
                    count = f.PendingCount;
                }

                if (pending == LinkForm.PendingAction.HideInLinks)
                {
                    // элементы связей выделены — Revit скроет их сразу после завершения команды
                    data.Application.PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.HideElements));
                }
                else if (pending == LinkForm.PendingAction.Reveal)
                {
                    TaskDialog.Show(title,
                        $"Включён режим «Показать скрытые элементы», выделено элементов связей: {count}.\n\n" +
                        "Чтобы вернуть их видимость: щёлкните правой кнопкой по выделенному → «Показать в виде» → «Элементы».\n" +
                        "Затем выключите режим значком лампочки внизу окна вида (или откройте плагин — он предложит выключить).\n\n" +
                        "Revit API не умеет показывать элементы связей сам, поэтому этот шаг — вручную.");
                }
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
