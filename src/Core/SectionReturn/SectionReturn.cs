using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using System.Windows;
using System.Windows.Controls;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfGrid = System.Windows.Controls.Grid;
using View = Autodesk.Revit.DB.View;

namespace VKiPT.Utilities
{
    /// <summary>Настройки четырёх кнопок «Вернуть разрез»: подпись кнопки и имя разреза.</summary>
    public class SectionReturnOptions
    {
        public const int Count = 4;
        public string[] Names = { "Вернуть разрез 1", "Вернуть разрез 2", "Вернуть разрез 3", "Вернуть разрез 4" };
        public string[] Sections = { "", "", "", "" };
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "section_return.ini");

        public static SectionReturnOptions Load()
        {
            var o = new SectionReturnOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = l.Split('\t');
                    if (p.Length < 3 || !int.TryParse(p[0], out int i) || i < 0 || i >= Count) continue;
                    if (p[1].Trim().Length > 0) o.Names[i] = p[1].Trim();
                    o.Sections[i] = p[2];
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, Enumerable.Range(0, Count).Select(i => i + "\t" + (Names[i] ?? "").Replace('\t', ' ') + "\t" + (Sections[i] ?? "").Replace('\t', ' ')), Encoding.UTF8);
            }
            catch { }
        }
    }

    public static class SectionReturnService
    {
        const string Tab = "ВКиПТ Утилиты";

        /// <summary>Подписи кнопок на ленте — по настройкам (в контексте Revit API).</summary>
        public static void UpdateRibbon(UIApplication app)
        {
            try
            {
                var o = SectionReturnOptions.Load();
                foreach (var p in app.GetRibbonPanels(Tab))
                    foreach (var it in p.GetItems().SelectMany(x => x is PulldownButton pd ? new RibbonItem[] { x }.Concat(pd.GetItems()) : new[] { x }))
                        for (int i = 0; i < SectionReturnOptions.Count; i++)
                            if (it.Name == "VKiPT_SecBack" + (i + 1))
                            {
                                try { it.ItemText = o.Names[i]; } catch { }
                                try
                                {
                                    it.ToolTip = string.IsNullOrWhiteSpace(o.Sections[i])
                                        ? "Разрез не задан — выберите его в «Настройках разрезов»."
                                        : $"Перенести разрез «{o.Sections[i]}» в точку щелчка на активном плане и на его уровень.";
                                }
                                catch { }
                            }
            }
            catch { }
        }

        /// <summary>Элемент-метка разреза на планах (его перенос двигает сам разрез).</summary>
        static Element Marker(Document doc, View v)
        {
            var cands = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType()
                .Where(e => e.Id != v.Id && e.Name == v.Name).ToList();
            if (cands.Count == 1) return cands[0];
            foreach (var c in cands)
                try { if (c.GetDependentElements(new ElementClassFilter(typeof(View))).Contains(v.Id)) return c; } catch { }
            var prev = doc.GetElement(new ElementId(v.Id.Value - 1));
            if (prev?.Category != null && prev.Category.Id.Value == (long)BuiltInCategory.OST_Viewers) return prev;
            return cands.FirstOrDefault();
        }

        public static Result Run(UIDocument uidoc, int index, ref string message)
        {
            const string title = "Вернуть разрез";
            var doc = uidoc.Document;
            var o = SectionReturnOptions.Load();
            string name = o.Sections[index];
            if (string.IsNullOrWhiteSpace(name)) { TaskDialog.Show(title, "Для этой кнопки разрез не задан. Выберите его в «Настройках разрезов»."); return Result.Cancelled; }
            if (!(doc.ActiveView is ViewPlan plan) || plan.GenLevel == null) { TaskDialog.Show(title, "Откройте план этажа — разрез переносится в точку щелчка на плане и на уровень этого плана."); return Result.Cancelled; }
            var sec = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(v => !v.IsTemplate && v.Name == name);
            if (sec == null) { TaskDialog.Show(title, $"Разрез «{name}» в модели не найден. Проверьте «Настройки разрезов»."); return Result.Cancelled; }
            var marker = Marker(doc, sec);
            if (marker == null) { TaskDialog.Show(title, $"Не удалось найти обозначение разреза «{name}»."); return Result.Failed; }

            XYZ click;
            try { click = uidoc.Selection.PickPoint($"Укажите место для разреза «{name}»"); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

            // середина линии разреза и его высотное положение
            var bb = sec.CropBox;
            var t = bb.Transform;
            XYZ lineMid = t.OfPoint(new XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, bb.Max.Z));
            // уровень, к которому разрез относился: ближайший снизу к середине разреза по высоте
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
            var oldLevel = levels.LastOrDefault(l => l.ProjectElevation <= lineMid.Z + 1e-6) ?? levels.FirstOrDefault();
            double dz = oldLevel == null ? 0 : plan.GenLevel.ProjectElevation - oldLevel.ProjectElevation;
            var delta = new XYZ(click.X - lineMid.X, click.Y - lineMid.Y, dz);
            if (delta.GetLength() < 1e-6) return Result.Succeeded;
            using (var tr = new Transaction(doc, "Вернуть разрез"))
            {
                tr.Start();
                try { ElementTransformUtils.MoveElement(doc, marker.Id, delta); tr.Commit(); }
                catch (Exception ex) { tr.RollBack(); message = ex.Message; TaskDialog.Show(title, "Не удалось перенести разрез: " + ex.Message); return Result.Failed; }
            }
            return Result.Succeeded;
        }
    }

    public abstract class SectionReturnCommand : IExternalCommand
    {
        protected abstract int Index { get; }
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try { return SectionReturnService.Run(uidoc, Index, ref message); }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show("Вернуть разрез — ошибка", ex.ToString()); return Result.Failed; }
        }
    }

    [Transaction(TransactionMode.Manual)] public class SectionReturn1Command : SectionReturnCommand { protected override int Index => 0; }
    [Transaction(TransactionMode.Manual)] public class SectionReturn2Command : SectionReturnCommand { protected override int Index => 1; }
    [Transaction(TransactionMode.Manual)] public class SectionReturn3Command : SectionReturnCommand { protected override int Index => 2; }
    [Transaction(TransactionMode.Manual)] public class SectionReturn4Command : SectionReturnCommand { protected override int Index => 3; }

    /// <summary>Настройки: подпись каждой кнопки и разрез, который она возвращает.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class SectionReturnSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = data.Application.ActiveUIDocument?.Document;
            var o = SectionReturnOptions.Load();
            var sections = doc == null ? new List<string>()
                : new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(v => !v.IsTemplate && v.ViewType == ViewType.Section)
                    .Select(v => v.Name).OrderBy(n => n, NaturalComparer.Instance).ToList();
            var dialog=new FluentDialog(data.Application.MainWindowHandle,"Вернуть разрез — настройки",760,560,580,420);
            var body=new StackPanel();
            body.Children.Add(dialog.Text("Настройте подпись и назначенный разрез для каждой из четырёх кнопок мультиленточной панели.",13,dialog.Muted));
            var names=new WpfTextBox[SectionReturnOptions.Count];
            var combos=new WpfComboBox[SectionReturnOptions.Count];
            for(int i=0;i<SectionReturnOptions.Count;i++)
            {
                var row=new WpfGrid{Margin=new Thickness(3,6,3,6)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
                var left=new StackPanel();left.Children.Add(dialog.Text("Подпись кнопки "+(i+1),12,dialog.Muted));
                names[i]=dialog.Edit(o.Names[i],128);left.Children.Add(names[i]);row.Children.Add(left);
                var right=new StackPanel();right.Children.Add(dialog.Text("Разрез",12,dialog.Muted));
                var choices=new List<string>{"<не задан>"};
                choices.AddRange(sections);
                if(!string.IsNullOrWhiteSpace(o.Sections[i])&&!choices.Contains(o.Sections[i]))choices.Add(o.Sections[i]);
                combos[i]=FluentTable.Combo(dialog,choices);
                int si=choices.IndexOf(o.Sections[i]);combos[i].SelectedIndex=si>=0?si:0;
                right.Children.Add(combos[i]);WpfGrid.SetColumn(right,1);row.Children.Add(right);
                body.Children.Add(dialog.Panel(row));
            }
            body.Children.Add(dialog.Text("При нажатии кнопки разрез переносится в указанную точку на активном плане и на уровень этого плана.",12,dialog.Muted));
            dialog.SetBody(dialog.Scroll(body));
            dialog.SetActions("Сохранить",()=>{
                for(int i=0;i<SectionReturnOptions.Count;i++)
                {
                    o.Names[i]=string.IsNullOrWhiteSpace(names[i].Text)?"Вернуть разрез "+(i+1):names[i].Text.Trim();
                    o.Sections[i]=combos[i].SelectedIndex>0?combos[i].SelectedItem as string:"";
                }
                o.Save();SectionReturnService.UpdateRibbon(data.Application);return true;
            });
            if(dialog.ShowDialog()!=true)return Result.Cancelled;
            return Result.Succeeded;
        }
    }
}
