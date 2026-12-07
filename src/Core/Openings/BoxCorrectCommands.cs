using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;
using TextBox = System.Windows.Forms.TextBox;
using RadioButton = System.Windows.Forms.RadioButton;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>«Корректировать боксы»: выделили боксы — нажали — выполняется по сохранённым настройкам, без окон.</summary>
    [Transaction(TransactionMode.Manual)]
    public class BoxCorrectCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Корректировка боксов";
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try
            {
                var o = BoxCorrectOptions.Load();
                var boxes = OpeningService.PickBoxes(uidoc, o);
                if (boxes == null) return Result.Cancelled;
                var log = OpeningService.CorrectBoxes(uidoc.Document, boxes, o, out var mainId);
                if (mainId != ElementId.InvalidElementId) uidoc.Selection.SetElementIds(new List<ElementId> { mainId });
                if (boxes.Count < 2 || log.Any(l => l.Contains("не найдены")))                    // окно — только если что-то не так
                    TaskDialog.Show(title, string.Join("\n", log.Where(l => l.Length > 0)));
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show(title + " — ошибка", ex.ToString()); return Result.Failed; }
        }
    }

    /// <summary>«Корректировка боксов…»: настройки (тип бокса, вариант, ЗнП), затем выбор боксов и выполнение; настройки запоминаются для быстрой кнопки.</summary>
    [Transaction(TransactionMode.Manual)]
    public class BoxCorrectSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Корректировка боксов";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var o = BoxCorrectOptions.Load();
                var dialog=new FluentDialog(data.Application.MainWindowHandle,title,720,780,480,450);
                var root=new System.Windows.Controls.DockPanel{LastChildFill=true};
                var actions=new System.Windows.Controls.WrapPanel();
                var run=dialog.MakeButton("Выполнить",true);var save=dialog.MakeButton("Сохранить");var cancel=dialog.MakeButton("Отмена");
                cancel.IsCancel=true;cancel.Click+=(s,e)=>dialog.Close();
                actions.Children.Add(run);actions.Children.Add(save);actions.Children.Add(cancel);
                System.Windows.Controls.DockPanel.SetDock(actions,System.Windows.Controls.Dock.Bottom);root.Children.Add(actions);
                var body=new System.Windows.Controls.StackPanel();
                System.Windows.Controls.StackPanel Section(string name)
                {
                    var p=new System.Windows.Controls.StackPanel();p.Children.Add(dialog.Text(name,15));body.Children.Add(dialog.Panel(p));return p;
                }
                System.Windows.Controls.TextBox Edit(System.Windows.Controls.StackPanel p,string label,string value)
                {p.Children.Add(dialog.Text(label,12,dialog.Muted));var t=dialog.Edit(value,int.MaxValue);p.Children.Add(t);return t;}
                var g1=Section("Бокс");
                g1.Children.Add(dialog.Text("Тип семейства",12,dialog.Muted));
                var names=new[]{"<любые обобщённые модели из выделенного>"}.Concat(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Select(x=>x.FamilyName+" : "+x.Name).OrderBy(x=>x,NaturalComparer.Instance)).ToList();
                var cmbSym=FluentTable.Combo(dialog,names);cmbSym.SelectedIndex=Math.Max(0,names.IndexOf(o.Symbol));g1.Children.Add(cmbSym);
                var tbW=Edit(g1,"Параметр ширины",o.PW);var tbD=Edit(g1,"Параметр глубины",o.PD);var tbH=Edit(g1,"Параметр высоты",o.PH);
                var g2=Section("Что сделать");
                var mode=new FluentChoice(dialog,new[]{"Расширить наибольший бокс","Расширить все боксы"},o.Mode==1?1:0);g2.Children.Add(mode);
                g2.Children.Add(dialog.Text("При расширении наибольшего бокса остальные остаются внутри без изменений.",12,dialog.Muted));
                var cbTag=dialog.Check("Пометить «объединён» (синий в подкраске)",o.Tag);g2.Children.Add(cbTag);
                var g3=Section("Запас");
                var cbZnp=dialog.Check("",o.Znp);cbZnp.Content=dialog.Text("Запас по ЗнП к суммарной длине стороны (ширина и вторая сторона отверстия)");g3.Children.Add(cbZnp);
                var nT1=new FluentNumberField(dialog,g3,"Первая граница, мм",o.T1,0,10000);var nE1=new FluentNumberField(dialog,g3,"Добавка до первой границы, мм",o.E1,0,10000);
                var nT2=new FluentNumberField(dialog,g3,"Вторая граница, мм",o.T2,0,10000);var nE2=new FluentNumberField(dialog,g3,"Добавка до второй границы, мм",o.E2,0,10000);
                var nE3=new FluentNumberField(dialog,g3,"Добавка свыше второй границы, мм",o.E3,0,10000);
                g3.Children.Add(dialog.Text("Сквозь конструкцию (без ЗнП)",12,dialog.Muted));
                var cmbThr=FluentTable.Combo(dialog,new[]{"определить автоматически","глубина — боксы в стене","высота — боксы в перекрытии"});cmbThr.SelectedIndex=Math.Max(0,Math.Min(2,o.Through));g3.Children.Add(cmbThr);
                var nRound=new FluentNumberField(dialog,g3,"Округлять размеры вверх до, мм",o.RoundMm,0,10000);
                body.Children.Add(dialog.Text("После «Выполнить» выберите боксы. «Сохранить» меняет только настройки, без изменения модели.",12,dialog.Muted));
                root.Children.Add(dialog.Scroll(body));dialog.SetBody(root);
                bool onlySave=false;
                void Commit(bool settingsOnly)
                {
                    if(!nT1.Validate(dialog,out var t1)||!nT2.Validate(dialog,out var t2)||!nE1.Validate(dialog,out var e1)||!nE2.Validate(dialog,out var e2)||!nE3.Validate(dialog,out var e3)||!nRound.Validate(dialog,out var round))return;
                    if(t2<=t1){System.Windows.MessageBox.Show(dialog,"Вторая граница ЗнП должна быть больше первой.",title);return;}
                    o.Symbol=cmbSym.SelectedIndex>0?(string)cmbSym.SelectedItem:"";
                    o.PW=tbW.Text.Trim();o.PD=tbD.Text.Trim();o.PH=tbH.Text.Trim();
                    o.Mode=mode.SelectedIndex;o.Tag=cbTag.IsChecked==true;o.Znp=cbZnp.IsChecked==true;
                    o.T1=t1;o.T2=t2;o.E1=e1;o.E2=e2;o.E3=e3;o.Through=cmbThr.SelectedIndex;o.RoundMm=round;
                    onlySave=settingsOnly;dialog.DialogResult=true;
                }
                run.Click+=(s,e)=>Commit(false);save.Click+=(s,e)=>Commit(true);
                if(dialog.ShowDialog()!=true)return Result.Cancelled;
                o.Save();if(onlySave)return Result.Succeeded;

                var boxes = OpeningService.PickBoxes(uidoc, o);
                if (boxes == null) return Result.Cancelled;
                var log = OpeningService.CorrectBoxes(doc, boxes, o, out var mainId);
                if (mainId != ElementId.InvalidElementId) uidoc.Selection.SetElementIds(new List<ElementId> { mainId });
                TaskDialog.Show(title, string.Join("\n", log.Where(l => l.Length > 0)));
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show(title + " — ошибка", ex.ToString()); return Result.Failed; }
        }
    }
}
