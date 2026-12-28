using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>Изоляция систем: добавление, замена и удаление изоляции трубопроводов по системам и размерам.</summary>
    [Transaction(TransactionMode.Manual)]
    public class InsulationCommand : IExternalCommand
    {
        static readonly string Title = "Изоляция систем " + VersionInfo.Short;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (doc.IsFamilyDocument)
            {
                TaskDialog.Show(Title, "Команда работает в проекте, а не в семействе.");
                return Result.Cancelled;
            }

            try
            {
                if(AppDomain.CurrentDomain.GetData(InsulationForm.WindowSlot) is System.Windows.Window existing&&existing.IsLoaded)
                {
                    if(existing.WindowState==System.Windows.WindowState.Minimized)existing.WindowState=System.Windows.WindowState.Normal;
                    existing.Activate();return Result.Succeeded;
                }
                var types = InsulationData.InsulationTypes(doc);
                if (types.Count == 0)
                {
                    TaskDialog.Show(Title, "В проекте нет типов изоляции трубопроводов.\n" +
                                           "Добавьте их через «Системы → Изоляция» или загрузите из шаблона.");
                    return Result.Cancelled;
                }

                var settings = InsulationSettings.Load();
                var form = new InsulationForm(uidoc, settings, types, data.Application.MainWindowHandle);
                form.Show();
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
