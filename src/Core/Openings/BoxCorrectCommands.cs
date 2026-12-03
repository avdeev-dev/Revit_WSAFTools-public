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
                using (var f = new Form
                {
                    Text = title, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 470)
                })
                {
                    FormHandle.Ensure(f);
                    Label L(Control p, string t, int x, int y, int w) { var l = new Label { Text = t, Left = x, Top = y + 3, Width = w }; p.Controls.Add(l); return l; }
                    NumericUpDown N(Control p, int x, int y, int w, double v) { var n = new NumericUpDown { Left = x, Top = y, Width = w, Minimum = 0, Maximum = 10000, Increment = 10, Value = (decimal)Math.Max(0, Math.Min(10000, v)) }; p.Controls.Add(n); return n; }

                    var g1 = new GroupBox { Text = "Бокс", Left = 8, Top = 6, Width = 544, Height = 98 };
                    L(g1, "Тип семейства:", 10, 22, 100);
                    var cmbSym = new ComboBox { Left = 114, Top = 22, Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
                    cmbSym.Items.Add("<любые обобщённые модели из выделенного>");
                    foreach (var s in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                                 .Select(x => x.FamilyName + " : " + x.Name).OrderBy(x => x, NaturalComparer.Instance))
                        cmbSym.Items.Add(s);
                    int si = cmbSym.Items.IndexOf(o.Symbol); cmbSym.SelectedIndex = si > 0 ? si : 0;
                    g1.Controls.Add(cmbSym);
                    L(g1, "Параметры: ширина", 10, 58, 118);
                    var tbW = new TextBox { Left = 130, Top = 58, Width = 100, Text = o.PW };
                    L(g1, "глубина", 238, 58, 56);
                    var tbD = new TextBox { Left = 296, Top = 58, Width = 100, Text = o.PD };
                    L(g1, "высота", 404, 58, 50);
                    var tbH = new TextBox { Left = 456, Top = 58, Width = 78, Text = o.PH };
                    g1.Controls.AddRange(new Control[] { tbW, tbD, tbH });
                    f.Controls.Add(g1);

                    var g2 = new GroupBox { Text = "Что сделать", Left = 8, Top = 110, Width = 544, Height = 92 };
                    var rb1 = new RadioButton { Text = "Расширить один бокс (наибольший) до общего габарита — остальные остаются внутри нетронутыми", Left = 10, Top = 22, Width = 524, Checked = o.Mode == 0 };
                    var rb2 = new RadioButton { Text = "Расширить все боксы до общего габарита", Left = 10, Top = 48, Width = 524, Checked = o.Mode == 1 };
                    var cbTag = new CheckBox { Text = "Пометить «объединён» (синий в подкраске)", Left = 10, Top = 70, Width = 400, Height = 20, Checked = o.Tag };
                    g2.Controls.AddRange(new Control[] { rb1, rb2, cbTag });
                    f.Controls.Add(g2);

                    var g3 = new GroupBox { Text = "Запас", Left = 8, Top = 208, Width = 544, Height = 196 };
                    var cbZnp = new CheckBox { Text = "Запас по ЗнП к суммарной длине стороны (ширина и вторая сторона отверстия):", Left = 10, Top = 22, Width = 524, Checked = o.Znp };
                    g3.Controls.Add(cbZnp);
                    L(g3, "до", 30, 50, 24); var nT1 = N(g3, 56, 50, 70, o.T1); L(g3, "мм — +", 130, 50, 50); var nE1 = N(g3, 182, 50, 60, o.E1); L(g3, "мм", 246, 50, 30);
                    L(g3, "до", 30, 78, 24); var nT2 = N(g3, 56, 78, 70, o.T2); L(g3, "мм — +", 130, 78, 50); var nE2 = N(g3, 182, 78, 60, o.E2); L(g3, "мм", 246, 78, 30);
                    L(g3, "больше — +", 30, 106, 96); var nE3 = N(g3, 182, 106, 60, o.E3); L(g3, "мм", 246, 106, 30);
                    L(g3, "Сквозь конструкцию (без ЗнП):", 10, 136, 196);
                    var cmbThr = new ComboBox { Left = 208, Top = 136, Width = 326, DropDownStyle = ComboBoxStyle.DropDownList };
                    cmbThr.Items.AddRange(new object[] { "определить автоматически", "глубина — боксы в стене", "высота — боксы в перекрытии" });
                    cmbThr.SelectedIndex = Math.Max(0, Math.Min(2, o.Through));
                    L(g3, "Округлять размеры вверх до, мм:", 10, 166, 196);
                    var nRound = N(g3, 208, 166, 70, o.RoundMm);
                    g3.Controls.Add(cmbThr);
                    f.Controls.Add(g3);

                    f.Controls.Add(new Label
                    {
                        Text = "После «Выполнить» выберите боксы (или выделите их заранее). Кнопка «Корректировать боксы» на ленте делает то же по этим настройкам, без окна.",
                        Left = 10, Top = 408, Width = 540, Height = 32, ForeColor = SystemColors.GrayText
                    });
                    var ok = new Button { Text = "Выполнить", Left = 366, Top = 436, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                    var save = new Button { Text = "Сохранить", Left = 270, Top = 436, Width = 90, Height = 30, DialogResult = DialogResult.Yes };
                    var cancel = new Button { Text = "Отмена", Left = 462, Top = 436, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                    f.Controls.AddRange(new Control[] { save, ok, cancel });
                    f.AcceptButton = ok; f.CancelButton = cancel;
                    FluentTheme.Apply(f);
                    var res = f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle));
                    if (res != DialogResult.OK && res != DialogResult.Yes) return Result.Cancelled;
                    if ((double)nT2.Value <= (double)nT1.Value) { TaskDialog.Show(title, "Вторая граница ЗнП должна быть больше первой."); return Result.Cancelled; }
                    o.Symbol = cmbSym.SelectedIndex > 0 ? (string)cmbSym.SelectedItem : "";
                    o.PW = tbW.Text.Trim(); o.PD = tbD.Text.Trim(); o.PH = tbH.Text.Trim();
                    o.Mode = rb2.Checked ? 1 : 0; o.Tag = cbTag.Checked;
                    o.Znp = cbZnp.Checked; o.T1 = (double)nT1.Value; o.T2 = (double)nT2.Value; o.E1 = (double)nE1.Value; o.E2 = (double)nE2.Value; o.E3 = (double)nE3.Value;
                    o.Through = cmbThr.SelectedIndex; o.RoundMm = (double)nRound.Value;
                    o.Save();
                    if (res == DialogResult.Yes) return Result.Succeeded;                    // только сохранить настройки
                }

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
