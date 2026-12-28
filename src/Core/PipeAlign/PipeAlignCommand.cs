using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class PipeAlignCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Выравнивание труб по связям";
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (doc.IsFamilyDocument) { TaskDialog.Show(title, "Команда работает в проекте."); return Result.Cancelled; }
            try
            {
                if(AppDomain.CurrentDomain.GetData(PipeAlignForm.WindowSlot) is System.Windows.Window existing&&existing.IsLoaded)
                {
                    if(existing.WindowState==System.Windows.WindowState.Minimized)existing.WindowState=System.Windows.WindowState.Normal;
                    existing.Activate();return Result.Succeeded;
                }
                var f=new PipeAlignForm(uidoc);
                try{f.Show(new WindowWrapper(data.Application.MainWindowHandle));}
                catch{f.Dispose();throw;}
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
