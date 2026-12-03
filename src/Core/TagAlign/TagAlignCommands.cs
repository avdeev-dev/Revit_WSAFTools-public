using System;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using Control = System.Windows.Forms.Control;
using ComboBox = System.Windows.Forms.ComboBox;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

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
                if (res.StartsWith("Выберите") || res.StartsWith("У выбранных")) TaskDialog.Show(title, res);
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

                using (var f = new Form
                {
                    Text = title, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(470, 196)
                })
                {
                    f.Controls.Add(new Label { Text = $"Выбрано марок: {tags.Count}. После «ОК» укажите марку-образец.", Left = 10, Top = 10, Width = 450 });
                    f.Controls.Add(new Label { Text = "Марки:", Left = 10, Top = 44, Width = 70 });
                    var cTag = new ComboBox { Left = 84, Top = 40, Width = 376, DropDownStyle = ComboBoxStyle.DropDownList };
                    cTag.Items.AddRange(new object[] { "не двигать", "в линию — полки на уровне образца", "в столбец — начала полок на одной вертикали с образцом" });
                    cTag.SelectedIndex = Math.Max(0, Math.Min(2, tagMode));
                    f.Controls.Add(new Label { Text = "Выноски:", Left = 10, Top = 80, Width = 70 });
                    var cLead = new ComboBox { Left = 84, Top = 76, Width = 376, DropDownStyle = ComboBoxStyle.DropDownList };
                    cLead.Items.AddRange(new object[] { "не трогать", "параллельно, под углом 45°", "параллельно, под углом 60°", "вертикально (90° к полке)", "параллельно, как у образца" });
                    cLead.SelectedIndex = Math.Max(0, Math.Min(4, leadMode));
                    f.Controls.Add(new Label
                    {
                        Text = "Выноска идёт из начала полки к элементу под выбранным углом; точка на трубе подбирается так, чтобы угол был точным.",
                        Left = 10, Top = 110, Width = 450, Height = 34, ForeColor = SystemColors.GrayText
                    });
                    var ok = new Button { Text = "ОК", Left = 276, Top = 154, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                    var cancel = new Button { Text = "Отмена", Left = 370, Top = 154, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                    f.Controls.AddRange(new Control[] { cTag, cLead, ok, cancel });
                    f.AcceptButton = ok; f.CancelButton = cancel;
                    FluentTheme.Apply(f);
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    tagMode = cTag.SelectedIndex; leadMode = cLead.SelectedIndex;
                }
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
            using (var f = new Form
            {
                Text = "Выравнивание марок — настройки", Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 250)
            })
            {
                f.Controls.Add(new Label { Text = "Шаг между полками марок, мм (в модели):", Left = 10, Top = 16, Width = 270 });
                var gap = new NumericUpDown { Left = 284, Top = 12, Width = 90, DecimalPlaces = 0, Increment = 50, Minimum = 10, Maximum = 10000, Value = (decimal)Math.Max(10, Math.Min(10000, o.StepMm)) };
                f.Controls.Add(new Label { Text = "расстояние от полки до полки; по образцу — 400", Left = 10, Top = 46, Width = 500, ForeColor = SystemColors.GrayText });
                f.Controls.Add(new Label { Text = "Порядок марок:", Left = 10, Top = 80, Width = 110 });
                var order = new ComboBox { Left = 124, Top = 76, Width = 386, DropDownStyle = ComboBoxStyle.DropDownList };
                order.Items.AddRange(new object[] { "как стоят сейчас", "по положению элементов" });
                order.SelectedIndex = o.SortByElements ? 1 : 0;
                f.Controls.Add(new Label { Text = "Выноски:", Left = 10, Top = 114, Width = 110 });
                var mode = new ComboBox { Left = 124, Top = 110, Width = 386, DropDownStyle = ComboBoxStyle.DropDownList };
                mode.Items.AddRange(new object[] { "линии детализации — как на чертежах (рекомендуется)", "выноски самих марок", "не трогать" });
                mode.SelectedIndex = Math.Max(0, Math.Min(2, o.LeaderMode));
                f.Controls.Add(new Label { Text = "Стиль линий:", Left = 10, Top = 148, Width = 110 });
                var style = new ComboBox { Left = 124, Top = 144, Width = 386, DropDownStyle = ComboBoxStyle.DropDownList };
                style.Items.Add("<по умолчанию>");
                foreach (var g in styles) style.Items.Add(g.Name);
                int si = style.Items.IndexOf(o.LineStyle ?? "");
                style.SelectedIndex = si > 0 ? si : 0;
                mode.SelectedIndexChanged += (s, e) => style.Enabled = mode.SelectedIndex == 0;
                style.Enabled = mode.SelectedIndex == 0;
                f.Controls.Add(new Label
                {
                    Text = "Линии детализации рисуют общую линию точно от дальней трубы до последней полки (не зависят от семейства марки); " +
                           "«Обновить марки» перерисовывает их.", Left = 10, Top = 176, Width = 500, Height = 34, ForeColor = SystemColors.GrayText
                });
                var ok = new Button { Text = "ОК", Left = 326, Top = 212, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Отмена", Left = 422, Top = 212, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { gap, order, mode, style, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                o.StepMm = (double)gap.Value; o.SortByElements = order.SelectedIndex == 1;
                o.LeaderMode = mode.SelectedIndex; o.LineStyle = style.SelectedIndex > 0 ? (string)style.SelectedItem : "";
                o.Save();
            }
            return Result.Succeeded;
        }
    }
}
