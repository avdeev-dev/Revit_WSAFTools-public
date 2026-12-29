using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DialogResult = System.Windows.Forms.DialogResult;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class ViewsToSheetCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Разместить на новом листе";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            var views = SheetsService.SelectedViews(uidoc);
            if (views.Count == 0)
            {
                TaskDialog.Show(title, "Выделите виды в диспетчере проекта (Ctrl или Shift для нескольких) и запустите команду снова.");
                return Result.Cancelled;
            }
            try
            {
                var activeView=uidoc.ActiveView.Id;
                var scope=views.Select(v=>(v.UniqueId,v.Name)).ToArray();
                SheetOptions options;
                using(var f=new ViewsToSheetForm(doc,views))
                {
                    if(f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle))!=DialogResult.OK)return Result.Cancelled;
                    options=f.Options;
                }
                SheetsService.RequireScope(data.Application,doc,activeView,scope);
                ViewSheet first;
                List<string> log;
                using(var group=new TransactionGroup(doc,"Компоновка новых листов"))
                {
                    if(group.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать компоновку.");
                    log=SheetsService.Place(doc,views,options,out first);
                    if(first==null)
                    {
                        if(group.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить компоновку.");
                        TaskDialog.Show(title,string.Join("\n",log));
                        return Result.Cancelled;
                    }
                    var preview=new TaskDialog(title){MainInstruction="Проверьте результат компоновки перед сохранением",
                        MainContent=log[0]+"\nОтмена удалит все созданные в этом запуске листы.",
                        ExpandedContent=string.Join("\n",log.Skip(1)),CommonButtons=TaskDialogCommonButtons.Cancel};
                    preview.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Подтвердить создание листов");
                    if(preview.Show()!=TaskDialogResult.CommandLink1)
                    {
                        if(group.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить компоновку.");
                        return Result.Cancelled;
                    }
                    SheetsService.RequireScope(data.Application,doc,activeView,scope);
                    if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил компоновку.");
                }
                if(options.Open&&first!=null)
                    try{uidoc.ActiveView=first;}catch(Exception ex){CrashLog.Write(ex,"листы: открытие");TaskDialog.Show(title,"Листы созданы; открыть первый не удалось: "+ex.Message);}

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

    [Transaction(TransactionMode.Manual)]
    public class RenameViewsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if(data.Application.ActiveUIDocument?.Document==null||data.Application.ActiveUIDocument.Document.IsFamilyDocument)return Result.Cancelled;
            try{ViewNamingWindow.Open(data.Application);return Result.Succeeded;}
            catch(Exception ex){message=ex.Message;CrashLog.Write(ex,"наименование видов: открытие");return Result.Failed;}
        }

        internal static Result Legacy(UIApplication app)
        {
            const string title = "Переименовать виды по маске";
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument || !ExperimentalMode.Enabled) return Result.Cancelled;
            var views = SheetsService.SelectedViews(uidoc, includeSheets: true);
            if (views.Count == 0)
            {
                TaskDialog.Show(title, "Выделите виды (или листы) в диспетчере проекта и запустите команду снова.");
                return Result.Cancelled;
            }
            try
            {
                var activeView=uidoc.ActiveView.Id;
                var scope=views.Select(v=>(v.UniqueId,v.Name)).ToArray();
                List<(View v,string newName,string note)> plan;
                using(var f=new RenameViewsForm(doc,views))
                {
                    if(f.ShowDialog(new WindowWrapper(app.MainWindowHandle))!=DialogResult.OK)return Result.Cancelled;
                    plan=f.Plan.ToList();
                }
                SheetsService.RequireScope(app,doc,activeView,scope,true);
                var log=SheetsService.Rename(doc,plan);
                TaskDialog.Show(title, string.Join("\n", log));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
