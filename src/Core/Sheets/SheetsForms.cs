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
    /// <summary>Окно «Разместить на новом листе».</summary>
    public class ViewsToSheetForm : Form
    {
        readonly DB.Document _doc;
        readonly List<DB.View> _views;
        readonly List<DB.FamilySymbol> _tbs;
        readonly List<DB.ElementType> _vpTypes;
        ComboBox _cmbFamily, _cmbType, _cmbVp, _cmbGroupVal, _cmbSetVal;
        TextBox _tbNumber, _tbName, _tbGroup, _tbSet;
        RadioButton _rbOne, _rbEach, _rbAuto;
        CheckBox _cbOpen;
        NumericUpDown _nL, _nR, _nT, _nB, _nGap;
        public SheetOptions Options { get; private set; }

        public ViewsToSheetForm(DB.Document doc, List<DB.View> views)
        {
            _doc = doc; _views = views;
            _tbs = new DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).OfClass(typeof(DB.FamilySymbol))
                .Cast<DB.FamilySymbol>().OrderBy(t => t.FamilyName, NaturalComparer.Instance).ThenBy(t => t.Name, NaturalComparer.Instance).ToList();
            _vpTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.ElementType)).Cast<DB.ElementType>()
                .Where(t => t.FamilyName == "Видовой экран" || t.FamilyName == "Viewport").OrderBy(t => t.Name, NaturalComparer.Instance).ToList();

            Text = "Разместить виды на новом листе — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(620, 592);

            var gv = new GroupBox { Text = $"Виды ({views.Count})", Left = 8, Top = 6, Width = 604, Height = 120 };
            var lb = new ListBox { Left = 10, Top = 22, Width = 584, Height = 88, IntegralHeight = false };
            foreach (var v in views) lb.Items.Add(v.Name + (v is DB.ViewSchedule ? "   (спецификация)" : ""));
            gv.Controls.Add(lb);
            Controls.Add(gv);

            var gs = new GroupBox { Text = "Лист", Left = 8, Top = 132, Width = 604, Height = 270 };
            L(gs, "Рамка (семейство):", 10, 26, 130); _cmbFamily = C(gs, 142, 22, 452);
            foreach (var f in _tbs.Select(t => t.FamilyName).Distinct()) _cmbFamily.Items.Add(f);
            L(gs, "Формат (типоразмер):", 10, 58, 130); _cmbType = C(gs, 142, 54, 452);
            _cmbFamily.SelectedIndexChanged += (o, e) => FillTypes(null);
            _rbOne = new RadioButton { Text = "Все виды на один лист", Left = 10, Top = 88, Width = 220, Checked = true };
            _rbEach = new RadioButton { Text = "Каждый вид на свой лист", Left = 236, Top = 88, Width = 250 };
            _rbAuto = new RadioButton { Text = "Автоматически по нескольким листам", Left = 10, Top = 110, Width = 320 };
            gs.Controls.AddRange(new Control[] { _rbOne, _rbEach, _rbAuto });
            L(gs, "Номер листа (первого):", 10, 146, 150); _tbNumber = new TextBox { Left = 162, Top = 142, Width = 120, Text = SheetsService.SuggestStart(doc) };
            L(gs, "Имя листа:", 296, 146, 70); _tbName = new TextBox { Left = 368, Top = 142, Width = 226, Text = views.Count == 1 ? "{view}" : views[0].Name };
            gs.Controls.Add(new Label { Left = 368, Top = 166, Width = 226, ForeColor = SystemColors.GrayText, Text = "{view} — имя вида, {n} — номер" });
            gs.Controls.AddRange(new Control[] { _tbNumber, _tbName });
            _tbGroup = new TextBox { Left = 10, Top = 192, Width = 170, Text = "SMNX_Группа вида" }; _cmbGroupVal = new ComboBox { Left = 186, Top = 192, Width = 408 };
            _tbSet = new TextBox { Left = 10, Top = 222, Width = 170, Text = "SMNX_Комплект" }; _cmbSetVal = new ComboBox { Left = 186, Top = 222, Width = 408 };
            gs.Controls.AddRange(new Control[] { _tbGroup, _cmbGroupVal, _tbSet, _cmbSetVal });
            FillValues();
            _tbGroup.Leave += (o, e) => FillValues(); _tbSet.Leave += (o, e) => FillValues();
            Controls.Add(gs);

            var gl = new GroupBox { Text = "Раскладка видов", Left = 8, Top = 408, Width = 604, Height = 128 };
            L(gl, "Тип видового экрана:", 10, 26, 140); _cmbVp = C(gl, 152, 22, 442);
            _cmbVp.Items.Add("<по умолчанию>"); foreach (var t in _vpTypes) _cmbVp.Items.Add(t.Name); _cmbVp.SelectedIndex = 0;
            L(gl, "Отступы, мм: слева / справа / сверху / снизу / зазор", 10, 58, 584);
            _nL = N(gl, 10, 80, 25); _nR = N(gl, 100, 80, 10); _nT = N(gl, 190, 80, 10); _nB = N(gl, 280, 80, 60); _nGap = N(gl, 370, 80, 10);
            _cbOpen = new CheckBox { Text = "Открыть лист", Left = 460, Top = 82, Width = 130, Checked = true };
            gl.Controls.Add(_cbOpen);
            Controls.Add(gl);

            var ok = new Button { Text = "Проверить", Left = 426, Top = 548, Width = 90, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 522, Top = 548, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            LoadSettings();
            FluentTheme.Apply(this);
        }

        void FillTypes(string prefer)
        {
            _cmbType.Items.Clear();
            string fam = _cmbFamily.SelectedItem as string;
            foreach (var t in _tbs.Where(t => t.FamilyName == fam)) _cmbType.Items.Add(t.Name);
            int i = prefer != null ? _cmbType.Items.IndexOf(prefer) : -1;
            if (_cmbType.Items.Count > 0) _cmbType.SelectedIndex = Math.Max(0, i);
        }

        void FillValues()
        {
            foreach (var (tb, cmb) in new[] { (_tbGroup, _cmbGroupVal), (_tbSet, _cmbSetVal) })
            {
                string keep = cmb.Text;
                var vals = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.ViewSheet s in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.ViewSheet)))
                {
                    string v = s.LookupParameter(tb.Text.Trim())?.AsString();
                    if (!string.IsNullOrWhiteSpace(v)) vals.Add(v);
                }
                cmb.Items.Clear();
                foreach (var v in vals) cmb.Items.Add(v);
                cmb.Text = keep;
            }
        }

        void OnOk(object sender, EventArgs e)
        {
            var tb = _tbs.FirstOrDefault(t => t.FamilyName == (_cmbFamily.SelectedItem as string) && t.Name == (_cmbType.SelectedItem as string));
            if (tb == null) { MessageBox.Show(this, "Выберите рамку и формат.", Text); return; }
            Options = new SheetOptions
            {
                TitleBlockTypeId = tb.Id, NumberStart = _tbNumber.Text.Trim(), NameMask = _tbName.Text.Trim(), OnePerView = _rbEach.Checked, AutoSplit = _rbAuto.Checked, Gap = (double)_nGap.Value,
                GroupParam = _tbGroup.Text.Trim(), GroupValue = _cmbGroupVal.Text.Trim(), SetParam = _tbSet.Text.Trim(), SetValue = _cmbSetVal.Text.Trim(),
                ViewportTypeId = _cmbVp.SelectedIndex > 0 ? _vpTypes[_cmbVp.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                Open = _cbOpen.Checked,
                MarginLeft = (double)_nL.Value, MarginRight = (double)_nR.Value, MarginTop = (double)_nT.Value, MarginBottom = (double)_nB.Value
            };
            SaveSettings();
            DialogResult = DialogResult.OK;
            Close();
        }

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "views_to_sheet.ini");

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try { if (File.Exists(FilePath)) foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8)) { var p = l.Split(new[] { '\t' }, 2); if (p.Length == 2) d[p[0]] = p[1]; } } catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            int fi = _cmbFamily.Items.IndexOf(S("Family", "\u0001"));
            if (_cmbFamily.Items.Count > 0) _cmbFamily.SelectedIndex = Math.Max(0, fi);
            FillTypes(S("Type", null));
            _rbEach.Checked = S("Each", "0") == "1";
            _rbAuto.Checked = S("AutoSplit", "0") == "1";
            _rbOne.Checked = !_rbEach.Checked && !_rbAuto.Checked;
            _tbGroup.Text = S("GroupParam", _tbGroup.Text); _tbSet.Text = S("SetParam", _tbSet.Text);
            FillValues();
            _cmbGroupVal.Text = S("GroupValue", ""); _cmbSetVal.Text = S("SetValue", "");
            int vi = _cmbVp.Items.IndexOf(S("Viewport", "\u0001")); if (vi > 0) _cmbVp.SelectedIndex = vi;
            decimal Nm(string k, NumericUpDown n) => decimal.TryParse(S(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(n.Minimum, Math.Min(n.Maximum, v)) : n.Value;
            _nL.Value = Nm("ML", _nL); _nR.Value = Nm("MR", _nR); _nT.Value = Nm("MT", _nT); _nB.Value = Nm("MB", _nB); _nGap.Value = Nm("Gap", _nGap);
            _cbOpen.Checked = S("Open", "1") == "1";
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var inv = CultureInfo.InvariantCulture;
                File.WriteAllLines(FilePath, new[]
                {
                    "Family\t" + _cmbFamily.SelectedItem, "Type\t" + _cmbType.SelectedItem, "Each\t" + (_rbEach.Checked ? 1 : 0), "AutoSplit\t" + (_rbAuto.Checked ? 1 : 0), "Gap\t" + _nGap.Value.ToString(inv),
                    "GroupParam\t" + _tbGroup.Text, "GroupValue\t" + _cmbGroupVal.Text, "SetParam\t" + _tbSet.Text, "SetValue\t" + _cmbSetVal.Text,
                    "Viewport\t" + _cmbVp.SelectedItem, "ML\t" + _nL.Value.ToString(inv), "MR\t" + _nR.Value.ToString(inv),
                    "MT\t" + _nT.Value.ToString(inv), "MB\t" + _nB.Value.ToString(inv), "Open\t" + (_cbOpen.Checked ? 1 : 0)
                }, Encoding.UTF8);
            }
            catch { }
        }

        static void L(Control p, string t, int x, int y, int w) => p.Controls.Add(new Label { Text = t, Left = x, Top = y, Width = w, AutoEllipsis = true });
        static ComboBox C(Control p, int x, int y, int w) { var c = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = ComboBoxStyle.DropDownList }; p.Controls.Add(c); return c; }
        static NumericUpDown N(Control p, int x, int y, int v) { var n = new NumericUpDown { Left = x, Top = y, Width = 80, Minimum = 0, Maximum = 300, Value = v }; p.Controls.Add(n); return n; }
    }

    /// <summary>Окно «Переименовать виды по маске» с предпросмотром.</summary>
    public class RenameViewsForm : Form
    {
        readonly DB.Document _doc;
        readonly List<DB.View> _views;
        TextBox _tbMask, _tbFind, _tbRepl;
        NumericUpDown _nStart, _nDigits;
        ComboBox _cmbSort;
        DataGridView _grid;
        List<(DB.View v, string newName, string note)> _plan = new List<(DB.View, string, string)>();
        public List<(DB.View v, string newName, string note)> Plan => _plan;

        public RenameViewsForm(DB.Document doc, List<DB.View> views)
        {
            _doc = doc; _views = views;
            Text = "Переименовать виды по маске — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(820, 600);

            var gm = new GroupBox { Text = "Маска", Left = 8, Top = 6, Width = 804, Height = 132 };
            gm.Controls.Add(new Label { Text = "Новое имя:", Left = 10, Top = 26, Width = 90 });
            _tbMask = new TextBox { Left = 102, Top = 22, Width = 692, Text = "{name}" };
            gm.Controls.Add(new Label
            {
                Left = 102, Top = 48, Width = 692, Height = 18, ForeColor = SystemColors.GrayText,
                Text = "{name} имя  ·  {n} номер  ·  {level} уровень  ·  {type} тип  ·  {scale} масштаб  ·  {sheet} лист  ·  {p:Параметр}"
            });
            gm.Controls.Add(new Label { Text = "Найти:", Left = 10, Top = 76, Width = 90 });
            _tbFind = new TextBox { Left = 102, Top = 72, Width = 250 };
            gm.Controls.Add(new Label { Text = "Заменить на:", Left = 366, Top = 76, Width = 90 });
            _tbRepl = new TextBox { Left = 458, Top = 72, Width = 336 };
            gm.Controls.Add(new Label { Text = "{n} с:", Left = 10, Top = 104, Width = 50 });
            _nStart = new NumericUpDown { Left = 62, Top = 100, Width = 70, Minimum = 0, Maximum = 100000, Value = 1 };
            gm.Controls.Add(new Label { Text = "цифр:", Left = 146, Top = 104, Width = 44 });
            _nDigits = new NumericUpDown { Left = 192, Top = 100, Width = 60, Minimum = 1, Maximum = 6, Value = 2 };
            gm.Controls.Add(new Label { Text = "Порядок нумерации:", Left = 270, Top = 104, Width = 130 });
            _cmbSort = new ComboBox { Left = 402, Top = 100, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbSort.Items.AddRange(new object[] { "по имени", "по уровню (снизу вверх)", "по номеру листа" });
            _cmbSort.SelectedIndex = 0;
            gm.Controls.AddRange(new Control[] { _tbMask, _tbFind, _tbRepl, _nStart, _nDigits, _cmbSort });
            Controls.Add(gm);

            _grid = new DataGridView
            {
                Left = 8, Top = 144, Width = 804, Height = 406, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            _grid.Columns.Add("old", "Было"); _grid.Columns.Add("new", "Станет"); _grid.Columns.Add("note", "Примечание");
            _grid.Columns[2].FillWeight = 50;
            Controls.Add(_grid);

            var ok = new Button { Text = "Переименовать", Left = 594, Top = 558, Width = 120, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 722, Top = 558, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += (o, e) => { Preview(); if(_plan.Count!=_views.Count){MessageBox.Show(this,"Предпросмотр не сформирован.",Text);return;} DialogResult = DialogResult.OK; Close(); };
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;

            foreach (var c in new Control[] { _tbMask, _tbFind, _tbRepl }) c.TextChanged += (o, e) => Preview();
            _nStart.ValueChanged += (o, e) => Preview(); _nDigits.ValueChanged += (o, e) => Preview();
            _cmbSort.SelectedIndexChanged += (o, e) => Preview();
            LoadSettings();
            Preview();
            FluentTheme.Apply(this);
            FormClosing += (o, e) => SaveSettings();
        }

        void Preview()
        {
            try
            {
                _plan = SheetsService.Preview(_doc, _views, new SheetsService.RenameRule
                {
                    Mask = _tbMask.Text, Find = _tbFind.Text, Replace = _tbRepl.Text,
                    Start = (int)_nStart.Value, Digits = (int)_nDigits.Value, Sort = _cmbSort.SelectedIndex
                });
            }
            catch { _plan.Clear(); _grid.Rows.Clear(); return; }
            _grid.Rows.Clear();
            foreach (var (v, nn, note) in _plan)
            {
                int i = _grid.Rows.Add(v.Name, nn, note);
                if (v.Name == nn) _grid.Rows[i].DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
        }

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "rename_views.ini");

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
                if (d.TryGetValue("Mask", out var m)) _tbMask.Text = m;
                if (d.TryGetValue("Find", out var f)) _tbFind.Text = f;
                if (d.TryGetValue("Repl", out var r)) _tbRepl.Text = r;
                if (d.TryGetValue("Digits", out var g) && int.TryParse(g, out int gi)) _nDigits.Value = Math.Max(1, Math.Min(6, gi));
                if (d.TryGetValue("Sort", out var s) && int.TryParse(s, out int si)) _cmbSort.SelectedIndex = Math.Max(0, Math.Min(2, si));
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[] { "Mask\t" + _tbMask.Text, "Find\t" + _tbFind.Text, "Repl\t" + _tbRepl.Text,
                    "Digits\t" + _nDigits.Value, "Sort\t" + _cmbSort.SelectedIndex }, Encoding.UTF8);
            }
            catch { }
        }
    }
}
