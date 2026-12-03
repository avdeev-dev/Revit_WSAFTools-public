using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Настройки построения разреза (запоминаются между запусками).</summary>
    public class SectionForm : Form
    {
        readonly DB.Document _doc;
        readonly List<DB.ViewFamilyType> _types;
        readonly List<DB.View> _templates;
        readonly List<LinkInfo> _links;
        readonly List<DB.Workset> _worksets;
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<DB.GraphicsStyle> _lineStyles;

        ComboBox _cmbType, _cmbTemplate, _cmbScale, _cmbGroupVal, _cmbSetVal, _cmbMode, _cmbText, _cmbLine;
        TextBox _tbMask, _tbGroupParam, _tbSetParam, _tbTextMask;
        NumericUpDown _nBottom, _nTop, _nDepth;
        CheckBox _cbFlip, _cbOpen, _cbMarks, _cbMeasure, _cbHost;
        RadioButton _rbFloor, _rbCeiling;
        DataGridView _gridLinks;
        CheckedListBox _lbWorksets;

        public SectionOptions Options { get; private set; }

        public SectionForm(DB.Document doc)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _doc = doc;
            _types = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.ViewFamilyType)).Cast<DB.ViewFamilyType>()
                .Where(t => t.ViewFamily == DB.ViewFamily.Section).OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
            _templates = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v => v.IsTemplate && v.ViewType == DB.ViewType.Section).OrderBy(v => v.Name, NaturalComparer.Instance).ToList();
            _links = LinkService.ReadLinks(doc, LinkSettings.Load());
            _worksets = doc.IsWorkshared
                ? new DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset).OrderBy(w => w.Name, NaturalComparer.Instance).ToList()
                : new List<DB.Workset>();
            _textTypes = SystemLegendService.TextTypes(doc);
            _lineStyles = SystemLegendService.LineStyles(doc);
            BuildUi();
            LoadSettings();
            FluentTheme.Apply(this);
        }

        void BuildUi()
        {
            Text = "Построение разреза — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1000, 690);

            // --- Разрез
            var g1 = Group("Разрез", 8, 6, 488, 222);
            Lbl(g1, "Тип разреза:", 10, 26, 110);
            _cmbType = Combo(g1, 122, 22, 356, false);
            foreach (var t in _types) _cmbType.Items.Add(t.Name);
            Lbl(g1, "Имя по маске:", 10, 56, 110);
            _tbMask = new TextBox { Left = 122, Top = 52, Width = 356, Text = "Разрез {n}" };
            g1.Controls.Add(_tbMask);
            g1.Controls.Add(new Label { Left = 122, Top = 76, Width = 356, ForeColor = SystemColors.GrayText,
                                        Text = "{n} номер, {level} уровень, {view} план, {date} дата" });
            Lbl(g1, "Шаблон вида:", 10, 102, 110);
            _cmbTemplate = Combo(g1, 122, 98, 356, false);
            _cmbTemplate.Items.Add("<без шаблона>");
            foreach (var t in _templates) _cmbTemplate.Items.Add(t.Name);
            Lbl(g1, "Масштаб 1:", 10, 132, 110);
            _cmbScale = Combo(g1, 122, 128, 90, true);
            _cmbScale.Items.AddRange(new object[] { "20", "25", "50", "75", "100", "200" });
            Lbl(g1, "Глубина, мм:", 230, 132, 90);
            _nDepth = Num(g1, 322, 128, 1000, 10, 100000);
            Lbl(g1, "Низ / верх от уровня плана, мм:", 10, 162, 200);
            _nBottom = Num(g1, 212, 158, -500, -50000, 50000);
            _nTop = Num(g1, 322, 158, 4000, -50000, 100000);
            _cbFlip = new CheckBox { Text = "Развернуть направление взгляда", Left = 10, Top = 192, Width = 230 };
            _cbOpen = new CheckBox { Text = "Открыть разрез после создания", Left = 246, Top = 192, Width = 232, Checked = true };
            g1.Controls.AddRange(new Control[] { _cbFlip, _cbOpen });

            // --- Параметры вида
            var g2 = Group("Параметры вида", 504, 6, 488, 104);
            _tbGroupParam = new TextBox { Left = 10, Top = 26, Width = 190, Text = "SMNX_Группа вида" };
            _cmbGroupVal = Combo(g2, 208, 26, 270, true);
            _tbSetParam = new TextBox { Left = 10, Top = 62, Width = 190, Text = "SMNX_Комплект" };
            _cmbSetVal = Combo(g2, 208, 62, 270, true);
            g2.Controls.AddRange(new Control[] { _tbGroupParam, _tbSetParam });
            FillParamValues();
            _tbGroupParam.Leave += (o, e) => FillParamValues();
            _tbSetParam.Leave += (o, e) => FillParamValues();

            // --- Рабочие наборы и марки
            var g3 = Group("Скрыть на разрезе", 504, 114, 488, 114);
            _lbWorksets = new CheckedListBox { Left = 10, Top = 24, Width = 300, Height = 80, CheckOnClick = true, IntegralHeight = false };
            foreach (var w in _worksets) _lbWorksets.Items.Add(w.Name);
            if (_worksets.Count == 0) _lbWorksets.Items.Add("(модель без рабочих наборов)");
            _cbMarks = new CheckBox { Text = "Разрезы, фасады, выноски и высотные отметки", Left = 318, Top = 24, Width = 162, Height = 48 };
            g3.Controls.AddRange(new Control[] { _lbWorksets, _cbMarks });
            g3.Controls.Add(new Label { Left = 318, Top = 74, Width = 162, Height = 34, ForeColor = SystemColors.GrayText, Text = "← рабочие наборы основной модели" });

            // --- Связи
            var g4 = Group("Связанные файлы", 8, 234, 984, 222);
            _gridLinks = new DataGridView
            {
                Left = 10, Top = 24, Width = 964, Height = 188, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect, EditMode = DataGridViewEditMode.EditOnEnter
            };
            _gridLinks.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Связь", ReadOnly = true, FillWeight = 40 });
            _gridLinks.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Раздел", ReadOnly = true, FillWeight = 8 });
            foreach (var h in new[] { "Скрыть", "Полутон", "Скрыть оси и уровни", "АР: пол/потолок", "Инженерия (низ)" })
                _gridLinks.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = h, FillWeight = 10.4f });
            _gridLinks.CurrentCellDirtyStateChanged += (o, e) => { if (_gridLinks.IsCurrentCellDirty) _gridLinks.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            g4.Controls.Add(_gridLinks);

            // --- Расстояние
            var g5 = Group("Расстояние от самого низкого элемента до пола / потолка АР", 8, 462, 984, 140);
            _cbMeasure = new CheckBox { Text = "Проставить на разрезе", Left = 10, Top = 24, Width = 180 };
            _rbFloor = new RadioButton { Text = "до пола", Left = 196, Top = 24, Width = 80, Checked = true };
            _rbCeiling = new RadioButton { Text = "до потолка", Left = 280, Top = 24, Width = 100 };
            _cbHost = new CheckBox { Text = "Учитывать элементы основной модели", Left = 392, Top = 24, Width = 300, Checked = true };
            Lbl(g5, "Как:", 10, 56, 40);
            _cmbMode = Combo(g5, 52, 52, 330, false);
            _cmbMode.Items.AddRange(new object[] { "размер Revit, если возможно, иначе линия с подписью", "всегда линия с подписью" });
            Lbl(g5, "Подпись:", 392, 56, 60);
            _tbTextMask = new TextBox { Left = 454, Top = 52, Width = 120, Text = "{h}" };
            g5.Controls.Add(new Label { Left = 580, Top = 56, Width = 390, ForeColor = SystemColors.GrayText, Text = "{h} — расстояние, мм" });
            Lbl(g5, "Текст:", 10, 88, 40);
            _cmbText = Combo(g5, 52, 84, 330, false);
            foreach (var t in _textTypes) _cmbText.Items.Add($"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)");
            Lbl(g5, "Линия:", 392, 88, 60);
            _cmbLine = Combo(g5, 454, 84, 250, false);
            foreach (var l in _lineStyles) _cmbLine.Items.Add(l.Name);
            g5.Controls.AddRange(new Control[] { _cbMeasure, _rbFloor, _rbCeiling, _cbHost, _tbTextMask });
            g5.Controls.Add(new Label
            {
                Left = 10, Top = 112, Width = 964, Height = 22, ForeColor = SystemColors.GrayText,
                Text = "Элементы — из связей с отметкой «Инженерия»; пол/потолок — из связей «АР». Размер Revit возможен только к плоскому низу (воздуховод, лоток)."
            });

            var ok = new Button { Text = "Продолжить…", Left = 750, Top = 650, Width = 146, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 902, Top = 650, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(new Label { Left = 8, Top = 614, Width = 760, Height = 30, ForeColor = SystemColors.GrayText,
                Text = "Укажите две точки или выберите построение по заранее выделенным элементам. Оси и уровни связей скрываются на открытом разрезе командой Revit «Скрыть элементы» — вернуть их можно в блоке «Связанные файлы» → «Показать скрытые»." });
        }

        void FillParamValues()
        {
            foreach (var (tb, cmb) in new[] { (_tbGroupParam, _cmbGroupVal), (_tbSetParam, _cmbSetVal) })
            {
                string keep = cmb.Text;
                cmb.Items.Clear();
                var vals = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.View v in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.View)))
                {
                    var p = v.LookupParameter(tb.Text.Trim());
                    string s = p?.AsString();
                    if (!string.IsNullOrWhiteSpace(s)) vals.Add(s);
                }
                foreach (var s in vals) cmb.Items.Add(s);
                cmb.Text = keep;
            }
        }

        void OnOk(object sender, EventArgs e)
        {
            if (_cmbType.SelectedIndex < 0) { Warn("В проекте нет типов разрезов."); return; }
            if (!int.TryParse(_cmbScale.Text.Trim(), out int scale) || scale <= 0) { Warn("Неверный масштаб."); return; }
            if (_nTop.Value <= _nBottom.Value) { Warn("Верх разреза должен быть выше низа."); return; }
            _gridLinks.EndEdit();
            var rows = _gridLinks.Rows.Cast<DataGridViewRow>().Select(r => new SectionLinkRow
            {
                TypeName = (string)r.Tag,
                Hide = r.Cells[2].Value is bool a && a, Halftone = r.Cells[3].Value is bool b && b,
                HideGrids = r.Cells[4].Value is bool c && c, Arch = r.Cells[5].Value is bool d && d, Mep = r.Cells[6].Value is bool f && f
            }).ToList();
            if (_cbMeasure.Checked && (!rows.Any(r => r.Arch) || (!rows.Any(r => r.Mep) && !_cbHost.Checked)))
            { Warn("Для расстояния отметьте связь АР и связи с инженерией (или «Учитывать элементы основной модели»)."); return; }
            if (_cbMeasure.Checked && (_cmbText.SelectedIndex < 0 || _cmbLine.SelectedIndex < 0)) { Warn("Выберите тип текста и стиль линии."); return; }

            Options = new SectionOptions
            {
                SectionTypeId = _types[_cmbType.SelectedIndex].Id,
                NameMask = string.IsNullOrWhiteSpace(_tbMask.Text) ? "Разрез {n}" : _tbMask.Text.Trim(),
                TemplateId = _cmbTemplate.SelectedIndex > 0 ? _templates[_cmbTemplate.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                Scale = scale, BottomMm = (double)_nBottom.Value, TopMm = (double)_nTop.Value, DepthMm = (double)_nDepth.Value,
                Flip = _cbFlip.Checked, Open = _cbOpen.Checked,
                GroupParam = _tbGroupParam.Text.Trim(), GroupValue = _cmbGroupVal.Text.Trim(),
                SetParam = _tbSetParam.Text.Trim(), SetValue = _cmbSetVal.Text.Trim(),
                Links = rows,
                HideWorksets = _worksets.Where((w, i) => _lbWorksets.GetItemChecked(i)).Select(w => w.Id).ToList(),
                HideMarks = _cbMarks.Checked,
                Measure = _cbMeasure.Checked, ToCeiling = _rbCeiling.Checked, MeasureHost = _cbHost.Checked,
                MeasureMode = Math.Max(0, _cmbMode.SelectedIndex),
                TextTypeId = _cmbText.SelectedIndex >= 0 ? _textTypes[_cmbText.SelectedIndex].Id : DB.ElementId.InvalidElementId,
                LineStyle = _cmbLine.SelectedIndex >= 0 ? _lineStyles[_cmbLine.SelectedIndex] : null,
                TextMask = string.IsNullOrWhiteSpace(_tbTextMask.Text) ? "{h}" : _tbTextMask.Text.Trim()
            };
            SaveSettings();
            DialogResult = DialogResult.OK;
            Close();
        }

        // ------------------------------------------------------------ настройки

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "section.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            var linkRows = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p[0] == "Link" && p.Length >= 7) linkRows[p[1]] = p;
                        else if (p.Length >= 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            bool B(string k, bool def) => d.TryGetValue(k, out var v) ? v == "1" : def;
            int Idx(ComboBox c, string name, int def) { int i = c.Items.Cast<object>().Select(x => x.ToString()).ToList().FindIndex(x => x == name || x.StartsWith(name + "  (")); return i >= 0 ? i : def; }
            decimal N(string k, NumericUpDown n) => decimal.TryParse(S(k, ""), NumberStyles.Float, Inv, out var v) ? Math.Max(n.Minimum, Math.Min(n.Maximum, v)) : n.Value;

            if (_cmbType.Items.Count > 0) _cmbType.SelectedIndex = Idx(_cmbType, S("Type", ""), 0);
            _tbMask.Text = S("Mask", _tbMask.Text);
            _cmbTemplate.SelectedIndex = Idx(_cmbTemplate, S("Template", ""), 0);
            _cmbScale.Text = S("Scale", "50");
            _nDepth.Value = N("Depth", _nDepth); _nBottom.Value = N("Bottom", _nBottom); _nTop.Value = N("Top", _nTop);
            _cbFlip.Checked = B("Flip", false); _cbOpen.Checked = B("Open", true);
            _tbGroupParam.Text = S("GroupParam", _tbGroupParam.Text); _tbSetParam.Text = S("SetParam", _tbSetParam.Text);
            FillParamValues();
            _cmbGroupVal.Text = S("GroupValue", ""); _cmbSetVal.Text = S("SetValue", "");
            _cbMarks.Checked = B("Marks", false);
            var wsSaved = new HashSet<string>(S("Worksets", "").Split('|').Where(x => x.Length > 0));
            for (int i = 0; i < _worksets.Count; i++) _lbWorksets.SetItemChecked(i, wsSaved.Contains(_worksets[i].Name));
            _cbMeasure.Checked = B("Measure", false);
            (B("Ceiling", false) ? _rbCeiling : _rbFloor).Checked = true;
            _cbHost.Checked = B("Host", true);
            _cmbMode.SelectedIndex = int.TryParse(S("Mode", "0"), out int m) ? Math.Max(0, Math.Min(1, m)) : 0;
            _tbTextMask.Text = S("TextMask", "{h}");
            int bestText = _textTypes.Select((t, i) => (i, dd: Math.Abs(SystemLegendService.TextSizeMm(t) - 2.5))).OrderBy(x => x.dd).Select(x => x.i).DefaultIfEmpty(-1).First();
            if (_cmbText.Items.Count > 0) _cmbText.SelectedIndex = Idx(_cmbText, S("TextType", "\u0001"), Math.Max(0, bestText));
            int thin = _lineStyles.FindIndex(g => g.Name.IndexOf("Тонк", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);
            if (_cmbLine.Items.Count > 0) _cmbLine.SelectedIndex = Idx(_cmbLine, S("LineStyle", "\u0001"), Math.Max(0, thin));

            foreach (var l in _links)
            {
                bool isAr = l.Group == "АР", isKr = l.Group == "КР";
                bool[] v = linkRows.TryGetValue(l.TypeName, out var p)
                    ? p.Skip(2).Take(5).Select(x => x == "1").ToArray()
                    : new[] { false, false, false, isAr, !isAr && !isKr };
                int i = _gridLinks.Rows.Add(l.TypeName + (l.Loaded ? "" : "  (выгружена)"), l.Group, v[0], v[1], v[2], v[3], v[4]);
                _gridLinks.Rows[i].Tag = l.TypeName;
            }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ');
                string Bv(bool b) => b ? "1" : "0";
                var sb = new StringBuilder();
                var o = Options;
                sb.AppendLine("Type\t" + T(_cmbType.Text)); sb.AppendLine("Mask\t" + T(o.NameMask)); sb.AppendLine("Template\t" + T(_cmbTemplate.Text));
                sb.AppendLine("Scale\t" + o.Scale); sb.AppendLine("Depth\t" + o.DepthMm.ToString(Inv));
                sb.AppendLine("Bottom\t" + o.BottomMm.ToString(Inv)); sb.AppendLine("Top\t" + o.TopMm.ToString(Inv));
                sb.AppendLine("Flip\t" + Bv(o.Flip)); sb.AppendLine("Open\t" + Bv(o.Open));
                sb.AppendLine("GroupParam\t" + T(o.GroupParam)); sb.AppendLine("GroupValue\t" + T(o.GroupValue));
                sb.AppendLine("SetParam\t" + T(o.SetParam)); sb.AppendLine("SetValue\t" + T(o.SetValue));
                sb.AppendLine("Marks\t" + Bv(o.HideMarks));
                sb.AppendLine("Worksets\t" + T(string.Join("|", _worksets.Where((w, i) => _lbWorksets.GetItemChecked(i)).Select(w => w.Name))));
                sb.AppendLine("Measure\t" + Bv(o.Measure)); sb.AppendLine("Ceiling\t" + Bv(o.ToCeiling)); sb.AppendLine("Host\t" + Bv(o.MeasureHost));
                sb.AppendLine("Mode\t" + o.MeasureMode); sb.AppendLine("TextMask\t" + T(o.TextMask));
                if (_cmbText.SelectedIndex >= 0) sb.AppendLine("TextType\t" + T(_textTypes[_cmbText.SelectedIndex].Name));
                if (_cmbLine.SelectedIndex >= 0) sb.AppendLine("LineStyle\t" + T(_lineStyles[_cmbLine.SelectedIndex].Name));
                foreach (var r in o.Links)
                    sb.AppendLine($"Link\t{T(r.TypeName)}\t{Bv(r.Hide)}\t{Bv(r.Halftone)}\t{Bv(r.HideGrids)}\t{Bv(r.Arch)}\t{Bv(r.Mep)}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ------------------------------------------------------------ helpers

        void Warn(string t) => MessageBox.Show(this, t, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        GroupBox Group(string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            Controls.Add(g);
            return g;
        }

        static void Lbl(Control p, string text, int x, int y, int w) =>
            p.Controls.Add(new Label { Text = text, Left = x, Top = y, Width = w, AutoEllipsis = true });

        static ComboBox Combo(Control p, int x, int y, int w, bool editable)
        {
            var c = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList };
            p.Controls.Add(c);
            return c;
        }

        static NumericUpDown Num(Control p, int x, int y, double v, int min, int max)
        {
            var n = new NumericUpDown { Left = x, Top = y, Width = 100, Minimum = min, Maximum = max, Increment = 100,
                                        ThousandsSeparator = true, Value = (decimal)Math.Max(min, Math.Min(max, v)) };
            p.Controls.Add(n);
            return n;
        }
    }
}
