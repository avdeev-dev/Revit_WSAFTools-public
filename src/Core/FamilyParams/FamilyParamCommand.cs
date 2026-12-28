using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class FamilyParamCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Заполнение параметров семейств";
            UIDocument uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            if (uidoc.Document.IsFamilyDocument)
            {
                TaskDialog.Show(title, "Команда работает в проекте (заполняет параметры расставленных семейств).");
                return Result.Cancelled;
            }
            try
            {
                if (AppDomain.CurrentDomain.GetData(FamilyParamForm.WindowSlot) is System.Windows.Window existing && existing.IsLoaded)
                {
                    if (existing.WindowState==System.Windows.WindowState.Minimized)existing.WindowState=System.Windows.WindowState.Normal;
                    existing.Activate();return Result.Succeeded;
                }
                var f=new FamilyParamForm(uidoc,FamilyParamSettings.Load());
                try { f.Show(data.Application.MainWindowHandle); }
                catch { f.Dispose();throw; }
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
