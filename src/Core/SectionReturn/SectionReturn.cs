using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using ComboBox = System.Windows.Forms.ComboBox;
using TextBox = System.Windows.Forms.TextBox;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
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
            using (var f = new Form
            {
                Text = "Вернуть разрез — настройки", Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(600, 250)
            })
            {
                FormHandle.Ensure(f);
                f.Controls.Add(new Label { Text = "Подпись кнопки", Left = 10, Top = 10, Width = 200 });
                f.Controls.Add(new Label { Text = "Разрез, который кнопка переносит в точку щелчка", Left = 220, Top = 10, Width = 370 });
                var names = new TextBox[SectionReturnOptions.Count];
                var combos = new ComboBox[SectionReturnOptions.Count];
                for (int i = 0; i < SectionReturnOptions.Count; i++)
                {
                    names[i] = new TextBox { Left = 10, Top = 34 + i * 32, Width = 200, Text = o.Names[i] };
                    combos[i] = new ComboBox { Left = 220, Top = 34 + i * 32, Width = 370, DropDownStyle = ComboBoxStyle.DropDownList };
                    combos[i].Items.Add("<не задан>");
                    foreach (var s in sections) combos[i].Items.Add(s);
                    if (!string.IsNullOrWhiteSpace(o.Sections[i]) && !sections.Contains(o.Sections[i])) combos[i].Items.Add(o.Sections[i]);
                    int si = combos[i].Items.IndexOf(o.Sections[i]);
                    combos[i].SelectedIndex = si > 0 ? si : 0;
                    f.Controls.Add(names[i]); f.Controls.Add(combos[i]);
                }
                f.Controls.Add(new Label
                {
                    Text = "Кнопка → щелчок на плане: разрез переносится из любого места и с любого уровня в точку щелчка и на уровень этого плана.",
                    Left = 10, Top = 166, Width = 580, Height = 34, ForeColor = SystemColors.GrayText
                });
                var ok = new Button { Text = "Сохранить", Left = 406, Top = 208, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Отмена", Left = 500, Top = 208, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                for (int i = 0; i < SectionReturnOptions.Count; i++)
                {
                    o.Names[i] = names[i].Text.Trim().Length > 0 ? names[i].Text.Trim() : "Вернуть разрез " + (i + 1);
                    o.Sections[i] = combos[i].SelectedIndex > 0 ? (string)combos[i].SelectedItem : "";
                }
                o.Save();
                SectionReturnService.UpdateRibbon(data.Application);
            }
            return Result.Succeeded;
        }
    }
}
