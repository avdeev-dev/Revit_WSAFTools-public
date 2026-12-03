using System;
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
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>«Проверить боксы»: уже расставленные боксы — на стены АР (в плитах) и на перекрытия (в стенах), без повторной расстановки.</summary>
    [Transaction(TransactionMode.Manual)]
    public class OpeningCheckCommand : IExternalCommand
    {
        static readonly string Ini = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "openings_check.ini");

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Проверка боксов";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var c = new BoxCheckOptions();
                try
                {
                    if (System.IO.File.Exists(Ini))
                    {
                        var p = System.IO.File.ReadAllText(Ini).Split('|');
                        if (p.Length >= 6)
                        {
                            c.SlabBoxes = p[0] == "1"; c.WallBoxes = p[1] == "1"; c.AutoShift = p[2] == "1"; c.Colorize = p[3] == "1"; c.IncludeManual = p[4] == "1";
                            double.TryParse(p[5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c.TolMm);
                        }
                        if (p.Length >= 7) c.Family = p[6];
                        if (p.Length >= 8) c.KrWalls = p[7] == "1";
                        if (p.Length >= 9) double.TryParse(p[8], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c.WallGapMm);
                        if (p.Length >= 10) c.ForceShift = p[9] == "1";
                    }
                }
                catch { }
                var sel = uidoc.Selection.GetElementIds();
                bool IsBox(ElementId id) => doc.GetElement(id) is FamilyInstance gm && gm.Category != null && gm.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel;
                var preBoxes = sel.Where(IsBox).ToList();

                // боксы уже выделены — проверка сразу, без окна и без сдвига (только налезание; подкраска — по настройке)
                if (preBoxes.Count > 0)
                {
                    c.Scope = 2; c.AutoShift = false;
                    c.SelectedIds = new System.Collections.Generic.HashSet<long>(preBoxes.Select(id => id.Value));
                    var quick = OpeningService.CheckBoxes(doc, uidoc.ActiveView, c);
                    if (c.UnknownIds.Count > 0)
                        try { uidoc.Selection.SetElementIds(c.UnknownIds.Select(x => new ElementId(x)).ToList()); } catch { }
                    TaskDialog.Show(title, string.Join("\n", quick));
                    return Result.Succeeded;
                }

                using (var f = new Form
                {
                    Text = title, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(500, 390)
                })
                {
                    FormHandle.Ensure(f);
                    f.Controls.Add(new Label { Text = "Где:", Left = 10, Top = 15, Width = 40 });
                    var scope = new ComboBox { Left = 54, Top = 12, Width = 436, DropDownStyle = ComboBoxStyle.DropDownList };
                    scope.Items.AddRange(new object[] { "Вся модель", "Активный вид", "Выбрать боксы (после «Проверить»)" });
                    scope.SelectedIndex = Math.Max(0, Math.Min(1, c.Scope));
                    var cbSlab = new CheckBox { Text = "Боксы в перекрытиях — на стены снизу и сверху плиты (сдвиг в плане):", Left = 10, Top = 48, Width = 330, Checked = c.SlabBoxes };
                    var cbKrW = new CheckBox { Text = "АР и КР", Left = 344, Top = 48, Width = 146, Checked = c.KrWalls };
                    UiTips.New().SetToolTip(cbKrW, "Снято — только стены АР; отмечено — стены АР и КР (монолитные стены под плитой).");
                    f.Controls.Add(new Label { Text = "по проекции: стена у плиты в пределах, мм:", Left = 30, Top = 79, Width = 250 });
                    var gap = new NumericUpDown { Left = 284, Top = 76, Width = 80, Minimum = 0, Maximum = 5000, Increment = 50, Value = (decimal)Math.Max(0, Math.Min(5000, c.WallGapMm)) };
                    UiTips.New().SetToolTip(gap, "Бокс в плите проверяется по проекции на стену: верх стены снизу (или низ стены сверху) не дальше этого от плиты — " +
                                                 "бокс может не касаться стены физически, но в плане попадать на неё.");
                    var cbWall = new CheckBox { Text = "Боксы в стенах — на перекрытия по сторонам стены (сдвиг по высоте)", Left = 10, Top = 104, Width = 480, Checked = c.WallBoxes };
                    f.Controls.Add(new Label { Text = "искать перекрытия за гранью стены, мм:", Left = 30, Top = 135, Width = 250 });
                    var tol = new NumericUpDown { Left = 284, Top = 132, Width = 80, Minimum = 0, Maximum = 2000, Increment = 10, Value = (decimal)Math.Max(0, Math.Min(2000, c.TolMm)) };
                    var cbShift = new CheckBox { Text = "Сдвигать автоматически (если трубы остаются внутри бокса)", Left = 10, Top = 166, Width = 480, Checked = c.AutoShift };
                    var cbForce = new CheckBox { Text = "…даже если трубы выйдут из бокса (или в боксе нет труб)", Left = 30, Top = 192, Width = 460, Checked = c.ForceShift };
                    cbForce.Enabled = cbShift.Checked;
                    cbShift.CheckedChanged += (s4, e4) => cbForce.Enabled = cbShift.Checked;
                    var cbColor = new CheckBox { Text = "Подкрасить на активном виде (смещён — фиолетовый, попадает — красный)", Left = 10, Top = 222, Width = 480, Checked = c.Colorize };
                    var cbManual = new CheckBox { Text = "Также боксы, поставленные вручную (то же семейство, что в настройках расстановки)", Left = 10, Top = 284, Width = 480, Checked = c.IncludeManual };
                    var lblFam = new Label { Text = "Семейство боксов:", Left = 10, Top = 255, Width = 120 };
                    f.Controls.Add(lblFam);
                    var cmbFam = new ComboBox { Left = 134, Top = 252, Width = 356, DropDownStyle = ComboBoxStyle.DropDownList };
                    cmbFam.Items.Add("<боксы, поставленные плагином>");
                    foreach (var fn in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilySymbol))
                                 .Cast<FamilySymbol>().Select(x => x.FamilyName).Distinct().OrderBy(x => x, NaturalComparer.Instance))
                        cmbFam.Items.Add(fn);
                    int fi0 = string.IsNullOrEmpty(c.Family) ? 0 : cmbFam.Items.IndexOf(c.Family);
                    cmbFam.SelectedIndex = Math.Max(0, fi0);
                    cbManual.Enabled = cmbFam.SelectedIndex == 0;
                    cmbFam.SelectedIndexChanged += (s2, e2) => cbManual.Enabled = cmbFam.SelectedIndex == 0;
                    // «Выбрать боксы» — семейство определяется по самим выбранным боксам: выбор семейства не нужен
                    void SyncScope() { bool pick = scope.SelectedIndex == 2; lblFam.Visible = cmbFam.Visible = cbManual.Visible = !pick; }
                    scope.SelectedIndexChanged += (s3, e3) => SyncScope();
                    SyncScope();
                    UiTips.New().SetToolTip(cmbFam, "Выбранное семейство — проверяются все его экземпляры (поставленные плагином и вручную). Размеры — по параметрам из настроек расстановки, иначе по геометрии бокса.");
                    f.Controls.Add(new Label
                    {
                        Text = "Без сдвига боксы только помечаются. Трубы внутри бокса плагин находит сам — по пересечению с телом бокса.",
                        Left = 10, Top = 312, Width = 480, Height = 32, ForeColor = SystemColors.GrayText
                    });
                    var ok = new Button { Text = "Проверить", Left = 300, Top = 350, Width = 94, Height = 30, DialogResult = DialogResult.OK };
                    var cancel = new Button { Text = "Отмена", Left = 400, Top = 350, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                    f.Controls.AddRange(new Control[] { scope, cbSlab, cbKrW, gap, cbWall, tol, cbShift, cbForce, cbColor, cmbFam, cbManual, ok, cancel });
                    f.AcceptButton = ok; f.CancelButton = cancel;
                    FluentTheme.Apply(f);
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    c.Scope = scope.SelectedIndex; c.SlabBoxes = cbSlab.Checked; c.WallBoxes = cbWall.Checked; c.AutoShift = cbShift.Checked; c.ForceShift = cbForce.Checked;
                    c.Colorize = cbColor.Checked; c.IncludeManual = cbManual.Checked; c.TolMm = (double)tol.Value;
                    c.Family = cmbFam.SelectedIndex > 0 ? (string)cmbFam.SelectedItem : "";
                    c.KrWalls = cbKrW.Checked; c.WallGapMm = (double)gap.Value;
                }
                try
                {
                    System.IO.File.WriteAllText(Ini, string.Join("|", c.SlabBoxes ? "1" : "0", c.WallBoxes ? "1" : "0", c.AutoShift ? "1" : "0", c.Colorize ? "1" : "0",
                        c.IncludeManual ? "1" : "0", c.TolMm.ToString(System.Globalization.CultureInfo.InvariantCulture), (c.Family ?? "").Replace("|", " "), c.KrWalls ? "1" : "0", c.WallGapMm.ToString(System.Globalization.CultureInfo.InvariantCulture), c.ForceShift ? "1" : "0"));
                }
                catch { }
                if (c.Scope == 2)
                {
                    // выбор боксов (обобщённые модели любого семейства — семейство определяется по ним)
                    try
                    {
                        var picked = uidoc.Selection.PickObjects(Autodesk.Revit.UI.Selection.ObjectType.Element, new GenericModelFilter(), "Выберите боксы и нажмите «Готово»");
                        c.SelectedIds = new System.Collections.Generic.HashSet<long>(picked.Select(r => r.ElementId.Value));
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                    if (c.SelectedIds.Count == 0) return Result.Cancelled;
                }
                var log = OpeningService.CheckBoxes(doc, uidoc.ActiveView, c);
                if (c.UnknownIds.Count > 0)
                    try { uidoc.Selection.SetElementIds(c.UnknownIds.Select(x => new ElementId(x)).ToList()); } catch { }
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

    class GenericModelFilter : Autodesk.Revit.UI.Selection.ISelectionFilter
    {
        public bool AllowElement(Element e) => e is FamilyInstance fi && fi.Category != null && fi.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel;
        public bool AllowReference(Reference r, XYZ p) => false;
    }
}
