using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class DocumentationAuditCommand : IExternalCommand
    {
        const string Title="Проверка оформления";
        const int Limit=5000;
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            var app=data.Application;
            var uidoc=app.ActiveUIDocument;
            var doc=uidoc?.Document;
            if(doc==null || doc.IsFamilyDocument) return Result.Cancelled;
            var view=doc.ActiveView as ViewPlan;
            if(view==null || view.IsTemplate)
            { TaskDialog.Show(Title,"Откройте рабочий план."); return Result.Cancelled; }
            try
            {
                var watch=Stopwatch.StartNew();
                var items=new List<AnnotationItem>();
                var selected=new HashSet<ElementId>(uidoc.Selection.GetElementIds());
                var ask=new TaskDialog(Title) { MainInstruction="Проверить марки и текстовые примечания",
                    MainContent="Проверяются только аннотации основной модели, принадлежащие активному плану. Габариты могут включать выноски. Это список кандидатов, не автоматическое исправление.",
                    CommonButtons=TaskDialogCommonButtons.Cancel };
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Весь активный план");
                if(selected.Count>0) ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Только выделенные аннотации");
                var choice=ask.Show();
                if(choice!=TaskDialogResult.CommandLink1 && choice!=TaskDialogResult.CommandLink2) return Result.Cancelled;
                var current=app.ActiveUIDocument;
                if(current==null||!Equals(current.Document,doc)||!view.IsValidObject||current.ActiveView?.Id!=view.Id||
                    (choice==TaskDialogResult.CommandLink2&&(selected.Count==0||!selected.SetEquals(current.Selection.GetElementIds()))))
                {TaskDialog.Show(Title,"Документ, план или выделение изменились. Повторите проверку.");return Result.Cancelled;}
                watch.Restart();
                var filter=new LogicalOrFilter(new ElementClassFilter(typeof(IndependentTag)),new ElementClassFilter(typeof(TextNote)));
                var right=view.RightDirection;
                var up=view.UpDirection;
                using(var collector=new FilteredElementCollector(doc,view.Id))
                {
                    collector.WhereElementIsNotElementType().WherePasses(filter);
                    if(choice==TaskDialogResult.CommandLink2)
                        collector.WherePasses(new ElementIdSetFilter(selected.ToList()));
                    foreach(var e in collector)
                    {
                        if(watch.Elapsed.TotalSeconds>25) throw new TimeoutException("Лимит времени. Выберите меньшую область.");
                        if(e.OwnerViewId!=view.Id || (choice==TaskDialogResult.CommandLink2 && !selected.Contains(e.Id))) continue;
                        if(items.Count>=Limit) throw new InvalidOperationException("Более 5000 аннотаций. Выберите меньшую область.");
                        var a=new AnnotationItem { Id=e.Id.Value,Kind=e is IndependentTag?"Марка":"Текст" };
                        if(e is IndependentTag tag)
                        {
                            try
                            {
                                var refs=tag.GetTaggedReferences();
                                var ids=tag.GetTaggedLocalElementIds();
                                if(!tag.IsOrphaned && refs.Count==1 && ids.Count==1)
                                { a.Type=tag.GetTypeId().Value; a.Target=ids.First().Value; }
                            }
                            catch { /* A failed reference read is not evidence of a duplicate. */ }
                        }
                        try { Project(e,view,right,up,a); }
                        catch { a.HasBounds=false; }
                        items.Add(a);
                    }
                }
                if(items.Count==0) { TaskDialog.Show(Title,"В области нет поддерживаемых аннотаций."); return Result.Cancelled; }
                var report=AnnotationAudit.Run(items);
                List<long> picked=null;
                using(var form=new DocumentationAuditForm(report,view.Name))
                    if(form.ShowDialog(new WindowWrapper(app.MainWindowHandle))==System.Windows.Forms.DialogResult.OK)
                        picked=form.Picked.ToList();
                if(picked!=null && app.ActiveUIDocument?.Document==doc && doc.ActiveView.Id==view.Id)
                {
                    var ids=picked.Select(id=>new ElementId(id)).Where(id=>doc.GetElement(id)!=null).ToList();
                    if(ids.Count>0) uidoc.Selection.SetElementIds(ids);
                }
                return Result.Succeeded;
            }
            catch(Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch(Exception ex)
            {
                CrashLog.Write(ex,"проверка оформления");
                TaskDialog.Show(Title,"Проверка не завершена: "+ex.Message);
                return Result.Cancelled;
            }
        }

        static void Project(Element e,View view,XYZ right,XYZ up,AnnotationItem a)
        {
            var box=e.get_BoundingBox(view);
            if(box==null)return;
            var tr=box.Transform;
            a.X0=a.Y0=double.PositiveInfinity;
            a.X1=a.Y1=double.NegativeInfinity;
            foreach(double x in new[]{box.Min.X,box.Max.X})
                foreach(double y in new[]{box.Min.Y,box.Max.Y})
                    foreach(double z in new[]{box.Min.Z,box.Max.Z})
                    {
                        var p=tr.OfPoint(new XYZ(x,y,z));
                        double u=p.DotProduct(right),v=p.DotProduct(up);
                        a.X0=Math.Min(a.X0,u);a.X1=Math.Max(a.X1,u);
                        a.Y0=Math.Min(a.Y0,v);a.Y1=Math.Max(a.Y1,v);
                    }
            a.HasBounds=true;
        }
    }
}
