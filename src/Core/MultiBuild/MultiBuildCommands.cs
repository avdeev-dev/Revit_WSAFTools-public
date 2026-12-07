using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>Переключатель «Мультипостроение» (как «Наследовать отметку»): включить — выбрать пучок; повторно — выключить.</summary>
    [Transaction(TransactionMode.Manual)]
    public class MultiBuildToggleCommand : IExternalCommand
    {
        class PipeFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Pipe;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Мультипостроение";
            var app = data.Application;
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                if (MultiBuild.Active) { MultiBuild.Stop(app); return Result.Succeeded; }

                var ids = uidoc.Selection.GetElementIds().Where(id => doc.GetElement(id) is Pipe).ToList();
                if (ids.Count < 2)
                    try { ids = uidoc.Selection.PickObjects(ObjectType.Element, new PipeFilter(), "Выберите трубы пучка и нажмите «Готово»").Select(r => r.ElementId).ToList(); }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                string err = MultiBuild.Start(app, doc, ids);
                if (err != null) { TaskDialog.Show(title, err); return Result.Cancelled; }

                var o = MultiBuildOptions.Load();
                if (!o.HideHint)
                {
                    var td = new TaskDialog(title)
                    {
                        MainInstruction = $"Мультипостроение включено: труб в пучке — {MultiBuild.BundleCount}",
                        MainContent = "Начертите продолжение любой трубы пучка — остальные построятся сами: параллельно, с теми же расстояниями между осями, " +
                                      (o.KeepDz ? "с сохранением разницы отметок." : "на отметке нового участка.") +
                                      "\nСледующий участок продолжает пучок. Чтобы выключить — нажмите кнопку ещё раз.",
                        VerificationText = "Больше не показывать",
                        CommonButtons = TaskDialogCommonButtons.Ok
                    };
                    td.Show();
                    if (td.WasVerificationChecked()) { o.HideHint = true; o.Save(); }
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

    /// <summary>Настройки мультипостроения.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class MultiBuildSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var o = MultiBuildOptions.Load();
            var d=new FluentDialog(data.Application.MainWindowHandle,"Мультипостроение — настройки",650,480,440,340);
            var body=new System.Windows.Controls.StackPanel();
            body.Children.Add(d.Text("Отметка достраиваемых труб",12,d.Muted));
            var cmb=FluentTable.Combo(d,new[]{"как у нового участка (все на одной отметке)","сохранять разницу отметок в пучке"});cmb.SelectedIndex=o.KeepDz?1:0;body.Children.Add(cmb);
            var cbCon=d.Check("",o.Connect);cbCon.Content=d.Text("Подключать новые трубы к прежним (отвод; при смене отметки — вертикальный участок)");body.Children.Add(cbCon);
            var num=new FluentNumberField(d,body,"Искать начало нового участка у конца трубы пучка не дальше, мм",o.SearchMm,50,5000);
            var cbHint=d.Check("Показывать подсказку при включении",!o.HideHint);body.Children.Add(cbHint);
            body.Children.Add(d.Text("Включите «Мультипостроение», выберите пучок параллельных труб и чертите продолжение любой из них. Достраиваются горизонтальные участки; после каждого участка пучок переносится на новые трубы. Журнал: %AppData%\\VKiPT_Utilities\\multibuild_log.txt.",12,d.Muted));
            d.SetBody(d.Scroll(body));d.SetActions("Сохранить",()=>{
                if(!num.Validate(d,out var distance))return false;
                o.KeepDz=cmb.SelectedIndex==1;o.Connect=cbCon.IsChecked==true;o.SearchMm=distance;o.HideHint=cbHint.IsChecked!=true;return true;
            });
            if(d.ShowDialog()!=true)return Result.Cancelled;
            o.Save();
            return Result.Succeeded;
        }
    }
}
