using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Кнопка «Фильтры и видимость»: показать закрепляемую панель.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class VisPaneCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                VisApp.Ensure(data.Application).ShowPane(data.Application);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "кнопка «Фильтры и видимость»");
                message = ex.Message;
                TaskDialog.Show("Фильтры и видимость — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
