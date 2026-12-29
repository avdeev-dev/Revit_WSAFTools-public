using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DialogResult = System.Windows.Forms.DialogResult;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class OpeningCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Расстановка отверстий";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var sel = uidoc.Selection.GetElementIds();
                var originalViewId=uidoc.ActiveView.Id;
                OpeningForm f;
                using (f = new OpeningForm(doc, sel.Count, uidoc.ActiveView))
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                var o = f.Options;
                o.SelectedIds = new System.Collections.Generic.HashSet<long>(System.Linq.Enumerable.Select(sel, id => id.Value));
                // вид: выбранный — для области «выбранный вид»; иначе активный (по нему же подкраска)
                View view = uidoc.ActiveView;
                if(o.Scope==2)
                {
                    if(!(doc.GetElement(new ElementId(f.ChosenViewId)) is View chosen)||!chosen.IsValidObject||chosen.IsTemplate)
                        throw new InvalidOperationException("Выбранный вид больше недоступен. Повторите выбор.");
                    view=chosen;
                }
                if(o.Scope==1&&uidoc.ActiveView.Id!=originalViewId)
                    throw new InvalidOperationException("Активный вид изменился. Запустите расстановку повторно.");
                if(o.Scope==0&&o.DeleteOld)
                {
                    var confirm=new FluentDialog(data.Application.MainWindowHandle,"Замена прежних боксов",640,360,450,300);
                    var body=new System.Windows.Controls.StackPanel();
                    body.Children.Add(confirm.Text("Только один ранее маркированный бокс с совпадающим центром может быть заменён после проверки нового. Неоднозначные пересечения сохраняются. У ранее созданных плагином боксов ручные корректировки пока не отличимы от исходного состояния. Вручную созданные и остальные прежние боксы сохраняются.",14));
                    var approval=confirm.Check("Подтверждаю замену однозначно совпадающих боксов плагина",false);
                    body.Children.Add(approval);confirm.SetBody(confirm.Panel(confirm.Scroll(body)));
                    confirm.SetActions("Продолжить",()=>approval.IsChecked==true);
                    if(confirm.ShowDialog()!=true)return Result.Cancelled;
                }
                if(!doc.IsValidObject||doc.IsReadOnly||doc.IsModifiable||data.Application.ActiveUIDocument?.Document!=doc||!view.IsValidObject)
                    throw new InvalidOperationException("Модель или вид изменились. Запустите расстановку повторно.");
                if(o.Scope==1&&uidoc.ActiveView.Id!=originalViewId)
                    throw new InvalidOperationException("Активный вид изменился. Запустите расстановку повторно.");
                if(o.Scope==3&&!o.SelectedIds.SetEquals(System.Linq.Enumerable.Select(uidoc.Selection.GetElementIds(),id=>id.Value)))
                    throw new InvalidOperationException("Выделение изменилось. Запустите расстановку повторно.");
                var log = OpeningService.Run(doc, view, o);
                TaskDialog.Show(title, string.Join("\n", log));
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
