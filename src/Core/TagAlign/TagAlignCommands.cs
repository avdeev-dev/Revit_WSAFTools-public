using System;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    public abstract class TagAlignCommandBase : IExternalCommand
    {
        protected abstract bool Stacked { get; }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            string title = Stacked ? "Марки друг под другом" : "Марки друг за другом";
            try
            {
                var tags = TagAlignService.PickTags(uidoc);
                if (tags.Count == 0) return Result.Cancelled;
                string res = TagAlignService.Align(uidoc.Document, uidoc.ActiveView, tags, Stacked, TagAlignOptions.Load());
                if (res.StartsWith("Выберите") || res.StartsWith("У выбранных") || res.Contains("полка в семействе не найдена") || res.Contains("не удалось")) TaskDialog.Show(title, res);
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
    public class TagAlignStackCommand : TagAlignCommandBase { protected override bool Stacked => true; }

    [Transaction(TransactionMode.Manual)]
    public class TagAlignRowCommand : TagAlignCommandBase { protected override bool Stacked => false; }

    /// <summary>«Выровнять между собой»: марки — в линию / в столбец по марке-образцу; выноски — параллельно под одним углом.</summary>
    [Transaction(TransactionMode.Manual)]
    public class TagAlignTogetherCommand : IExternalCommand
    {
        static string FilePath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "align_together.ini");

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Выровнять марки и выноски";
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try
            {
                var tags = TagAlignService.PickTags(uidoc);
                if (tags.Count == 0) return Result.Cancelled;

                int tagMode = 1, leadMode = 1;
                try
                {
                    var p = System.IO.File.Exists(FilePath) ? System.IO.File.ReadAllText(FilePath).Split('|') : new string[0];
                    if (p.Length >= 2) { int.TryParse(p[0], out tagMode); int.TryParse(p[1], out leadMode); }
                }
                catch { }

                var dialog=new FluentDialog(data.Application.MainWindowHandle,title,720,520,560,390);
                var body=new StackPanel();
                body.Children.Add(dialog.Text($"Выбрано марок: {tags.Count}. После подтверждения укажите марку-образец.",13,dialog.Muted));
                body.Children.Add(dialog.Text("Марки",13));
                var cTag=FluentTable.Combo(dialog,new[]{"не двигать","в линию — полки на уровне образца","в столбец — начала полок на одной вертикали с образцом"});
                cTag.SelectedIndex=Math.Max(0,Math.Min(2,tagMode));body.Children.Add(cTag);
                body.Children.Add(dialog.Text("Выноски",13));
                var cLead=FluentTable.Combo(dialog,new[]{"не трогать","параллельно, под углом 45°","параллельно, под углом 60°","вертикально (90° к полке)","параллельно, как у образца"});
                cLead.SelectedIndex=Math.Max(0,Math.Min(4,leadMode));body.Children.Add(cLead);
                body.Children.Add(dialog.Panel(dialog.Text("Начало полки определяется с левой или правой стороны марки, со стороны выноски. Если линия полки не доступна, используется габарит без выноски; угол подбирается по геометрии элемента.",12,dialog.Muted)));
                dialog.SetBody(dialog.Scroll(body));dialog.SetActions("Продолжить",()=>{tagMode=cTag.SelectedIndex;leadMode=cLead.SelectedIndex;return true;});
                if(dialog.ShowDialog()!=true)return Result.Cancelled;
                try { System.IO.File.WriteAllText(FilePath, tagMode + "|" + leadMode); } catch { }

                IndependentTag reference = null;
                if (tagMode != 0 || leadMode == 4)
                {
                    try
                    {
                        var r = uidoc.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element, new TagOnly(), "Укажите марку-образец");
                        reference = uidoc.Document.GetElement(r) as IndependentTag;
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }
                double angle = leadMode == 1 ? 45 : leadMode == 2 ? 60 : leadMode == 3 ? 90 : -1;
                string res = TagAlignService.AlignTogether(uidoc.Document, uidoc.ActiveView, tags, reference, tagMode, leadMode == 0 ? 0 : 1, angle);
                if (res.Contains("не удалось") || res.Contains("не найдена")) TaskDialog.Show(title, res);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        class TagOnly : Autodesk.Revit.UI.Selection.ISelectionFilter
        {
            public bool AllowElement(Element e) => e is IndependentTag;
            public bool AllowReference(Reference r, XYZ p) => false;
        }
    }

    /// <summary>Обновить выровненные марки после сдвига элементов (выделенные группы или все на виде).</summary>
    [Transaction(TransactionMode.Manual)]
    public class TagAlignUpdateCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try
            {
                TaskDialog.Show("Обновить марки", TagAlignService.Update(uidoc));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Обновить марки — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }

    /// <summary>Настройки выравнивания марок.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class TagAlignSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var o = TagAlignOptions.Load();
            var doc = data.Application.ActiveUIDocument?.Document;
            var styles = doc == null ? new System.Collections.Generic.List<GraphicsStyle>() : SystemLegendService.LineStyles(doc);
            var dialog=new FluentDialog(data.Application.MainWindowHandle,"Выравнивание марок — настройки",720,600,560,440);
            var body=new StackPanel();
            var gap=new FluentNumberField(dialog,body,"Шаг между полками марок, мм (в модели; по образцу — 400)",o.StepMm,10,10000);
            body.Children.Add(dialog.Text("Порядок марок",12,dialog.Muted));
            var order=FluentTable.Combo(dialog,new[]{"как стоят сейчас","по положению элементов"});order.SelectedIndex=o.SortByElements?1:0;body.Children.Add(order);
            body.Children.Add(dialog.Text("Выноски",12,dialog.Muted));
            var mode=FluentTable.Combo(dialog,new[]{"линии детализации — как на чертежах (рекомендуется)","выноски самих марок","не трогать"});mode.SelectedIndex=Math.Max(0,Math.Min(2,o.LeaderMode));body.Children.Add(mode);
            body.Children.Add(dialog.Text("Стиль линий",12,dialog.Muted));
            var styleItems=new System.Collections.Generic.List<string>{"<по умолчанию>"};styleItems.AddRange(styles.Select(g=>g.Name));
            var style=FluentTable.Combo(dialog,styleItems);int si=styleItems.IndexOf(o.LineStyle??"");style.SelectedIndex=si>0?si:0;style.IsEnabled=mode.SelectedIndex==0;
            mode.SelectionChanged+=(s,e)=>style.IsEnabled=mode.SelectedIndex==0;body.Children.Add(style);
            body.Children.Add(dialog.Text("Линии детализации рисуют общую линию точно от дальней трубы до последней полки (не зависят от семейства марки); «Обновить марки» перерисовывает их.",12,dialog.Muted));
            dialog.SetBody(dialog.Scroll(body));dialog.SetActions("Сохранить",()=>{
                if(!gap.Validate(dialog,out var gapValue))return false;
                o.StepMm=gapValue;o.SortByElements=order.SelectedIndex==1;o.LeaderMode=mode.SelectedIndex;o.LineStyle=style.SelectedIndex>0?style.SelectedItem as string:"";o.Save();return true;
            });
            if(dialog.ShowDialog()!=true)return Result.Cancelled;
            return Result.Succeeded;
        }
    }
}
