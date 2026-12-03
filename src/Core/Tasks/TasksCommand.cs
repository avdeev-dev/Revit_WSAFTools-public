using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>Кнопка «Задачи»: открывает окно со списком задач.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class TasksCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                TasksHost.Show(data.Application);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "кнопка «Задачи»");
                message = ex.Message;
                TaskDialog.Show("Задачи — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
