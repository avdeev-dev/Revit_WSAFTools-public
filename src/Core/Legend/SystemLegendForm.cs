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
    /// <summary>Системы на виде: что включать, тексты, порядок; оформление таблицы — только существующими типами проекта.</summary>
    public class SystemLegendForm : Form
    {
        readonly DB.Document _doc;
        readonly List<DB.View> _views;
        GroupBox _gs;
        Button _btnViews;
        List<LegendRow> _rows = new List<LegendRow>();
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<DB.GraphicsStyle> _lineStyles;

        ComboBox _cmbDes, _cmbName, _cmbTitleT, _cmbHeadT, _cmbBodyT, _cmbFrame, _cmbSample, _cmbColorMode;
        TextBox _tbTitle, _tbH1, _tbH2, _tbLog;
        NumericUpDown _nC1, _nC2, _nHead, _nRow;
        CheckBox _cbGroup;
        RadioButton _rbFixed, _rbFit;
        DataGridView _grid;

        public List<LegendRow> Rows => _rows.Where(r => r.Use).ToList();
        public LegendStyle Style { get; private set; }

        public SystemLegendForm(DB.Document doc, List<DB.View> views)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _doc = doc;
            _views = views.ToList();
            _textTypes = SystemLegendService.TextTypes(doc);
            _lineStyles = SystemLegendService.LineStyles(doc);
            BuildUi();
            LoadSettings();
            Analyze();
            FluentTheme.Apply(this);
        }

        void BuildUi()
        {
            Text = "Условные обозначения систем — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1000, 680);

            // --- Системы на виде
            var gs = Group(ViewsTitle(), 8, 6, 984, 344);
            _gs = gs;
            Lbl(gs, "Обозначение из:", 10, 26, 110);
            _cmbDes = Combo(gs, 122, 22, 220, true);
            _cmbDes.Items.AddRange(SystemLegendService.DesignationSources);
            Lbl(gs, "Наименование из:", 356, 26, 120);
            _cmbName = Combo(gs, 478, 22, 240, true);
            _cmbName.Items.AddRange(SystemLegendService.NameSources);
            var btnRead = new Button { Text = "Обновить", Left = 728, Top = 21, Width = 100, Height = 26 };
            btnRead.Click += (o, e) => { SaveGrid(); Analyze(); };
            _btnViews = new Button { Text = $"Виды ({_views.Count})…", Left = 834, Top = 21, Width = 144, Height = 26 };
            _btnViews.Click += (o, e) => PickViews();
            gs.Controls.Add(_btnViews);
            gs.Controls.Add(btnRead);

            _grid = new DataGridView
            {
                Left = 10, Top = 54, Width = 892, Height = 280, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter
            };
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "✓", FillWeight = 4 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Обозначение", FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Наименование системы", FillWeight = 52 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Цвет", FillWeight = 10, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Откуда цвет", FillWeight = 16, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Труб", FillWeight = 6, ReadOnly = true });
            _grid.Columns[2].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.CurrentCellDirtyStateChanged += (o, e) => { if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            gs.Controls.Add(_grid);
            var up = new Button { Text = "▲ Выше", Left = 908, Top = 54, Width = 68, Height = 30 };
            var down = new Button { Text = "▼ Ниже", Left = 908, Top = 90, Width = 68, Height = 30 };
            var sort = new Button { Text = "А→Я", Left = 908, Top = 126, Width = 68, Height = 30 };
            up.Click += (o, e) => MoveRow(-1);
            down.Click += (o, e) => MoveRow(1);
            sort.Click += (o, e) => { SaveGrid(); _rows = _rows.OrderBy(r => r.Designation, NaturalComparer.Instance).ToList(); FillGrid(); };
            gs.Controls.AddRange(new Control[] { up, down, sort });

            // --- Оформление
            var gf = Group("Оформление таблицы (только существующие стили линий и типы текста проекта)", 8, 356, 984, 226);
            Lbl(gf, "Заголовок:", 10, 26, 90);
            _tbTitle = new TextBox { Left = 102, Top = 22, Width = 240, Text = "Условные обозначения" };
            Lbl(gf, "Шапка:", 356, 26, 50);
            _tbH1 = new TextBox { Left = 408, Top = 22, Width = 130, Text = "Обозначение" };
            _tbH2 = new TextBox { Left = 544, Top = 22, Width = 200, Text = "Наименование системы" };
            gf.Controls.AddRange(new Control[] { _tbTitle, _tbH1, _tbH2 });

            Lbl(gf, "Текст заголовка:", 10, 60, 110);
            _cmbTitleT = Combo(gf, 122, 56, 220, false);
            Lbl(gf, "Текст шапки:", 356, 60, 90);
            _cmbHeadT = Combo(gf, 448, 56, 200, false);
            Lbl(gf, "Текст строк:", 660, 60, 86);
            _cmbBodyT = Combo(gf, 748, 56, 226, false);
            foreach (var c in new[] { _cmbTitleT, _cmbHeadT, _cmbBodyT })
                foreach (var t in _textTypes) c.Items.Add($"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)");

            Lbl(gf, "Линии таблицы:", 10, 94, 110);
            _cmbFrame = Combo(gf, 122, 90, 220, false);
            Lbl(gf, "Линия-образец:", 356, 94, 100);
            _cmbSample = Combo(gf, 458, 90, 190, false);
            foreach (var c in new[] { _cmbFrame, _cmbSample }) foreach (var g in _lineStyles) c.Items.Add(g.Name);
            Lbl(gf, "Цвет образца:", 660, 94, 86);
            _cmbColorMode = Combo(gf, 748, 90, 226, false);
            _cmbColorMode.Items.AddRange(new object[] { "стиль того же цвета, иначе переопределить", "всегда переопределять на листе", "только существующий стиль" });

            Lbl(gf, "Ширина колонок, мм:", 10, 130, 130);
            _nC1 = Num(gf, 142, 126, 60, 10, 500);
            _nC2 = Num(gf, 236, 126, 125, 20, 1000);
            Lbl(gf, "Высота шапки, мм:", 356, 130, 120);
            _nHead = Num(gf, 478, 126, 15, 4, 100);
            Lbl(gf, "Мин. высота строки, мм:", 600, 130, 150);
            _nRow = Num(gf, 752, 126, 10, 4, 100);
            var widthPanel = new Panel { Left = 10, Top = 158, Width = 524, Height = 26 };
            widthPanel.Controls.Add(new Label { Text = "Ширина колонок:", Left = 0, Top = 5, Width = 110 });
            _rbFixed = new RadioButton { Text = "как задано (фиксированная)", Left = 112, Top = 2, Width = 196, Checked = true };
            _rbFit = new RadioButton { Text = "вписать в выделенную область", Left = 310, Top = 2, Width = 210 };
            widthPanel.Controls.AddRange(new Control[] { _rbFixed, _rbFit });
            _cbGroup = new CheckBox { Text = "Сгруппировать таблицу (создаётся группа узлов)", Left = 540, Top = 162, Width = 430 };
            gf.Controls.AddRange(new Control[] { widthPanel, _cbGroup });
            gf.Controls.Add(new Label
            {
                Left = 10, Top = 188, Width = 964, Height = 34, ForeColor = SystemColors.GrayText,
                Text = "Таблица — из линий детализации и текстов на листе; длинный текст переносится по ширине колонки, высота строки подстраивается. " +
                       "Цвет линии-образца — существующий стиль того же цвета, иначе переопределение графики линии на листе (новые типы не создаются)."
            });

            _tbLog = new TextBox { Left = 8, Top = 588, Width = 730, Height = 84, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
            var ok = new Button { Text = "Разместить на листе…", Left = 746, Top = 640, Width = 150, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 902, Top = 640, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { _tbLog, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
        }

        // ------------------------------------------------------------ данные

        void Analyze()
        {
            var log = new List<string>();
            Cursor = Cursors.WaitCursor;
            // правки пользователя (галочки, наименования) сохраняются при пересчёте — по обозначению
            var prev = _rows.GroupBy(r => r.Designation, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            try
            {
                _rows = SystemLegendService.AnalyzeMany(_doc, _views, _cmbDes.Text.Trim(), _cmbName.Text.Trim(), log);
                foreach (var r in _rows)
                    if (prev.TryGetValue(r.Designation, out var old)) { r.Use = old.Use; if (old.Name.Length > 0) r.Name = old.Name; }
            }
            catch (Exception ex) { log.Add("ОШИБКА: " + ex.Message); _rows = new List<LegendRow>(); }
            finally { Cursor = Cursors.Default; }
            foreach (var l in log) Log(l);
            Log($"Найдено систем: {_rows.Count}.");
            FillGrid();
        }

        void FillGrid()
        {
            _grid.Rows.Clear();
            foreach (var r in _rows)
            {
                int i = _grid.Rows.Add(r.Use, r.Designation, r.Name, $"{r.Color.Red},{r.Color.Green},{r.Color.Blue}", r.ColorSource, r.Pipes);
                var c = System.Drawing.Color.FromArgb(r.Color.Red, r.Color.Green, r.Color.Blue);
                var cell = _grid.Rows[i].Cells[3];
                cell.Style.BackColor = cell.Style.SelectionBackColor = c;
                cell.Style.ForeColor = cell.Style.SelectionForeColor = (r.Color.Red * 299 + r.Color.Green * 587 + r.Color.Blue * 114) / 1000 > 140 ? System.Drawing.Color.Black : System.Drawing.Color.White;
                _grid.Rows[i].Tag = r;
            }
        }

        void SaveGrid()
        {
            _grid.EndEdit();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (!(row.Tag is LegendRow r)) continue;
                r.Use = row.Cells[0].Value is bool b && b;
                r.Designation = Convert.ToString(row.Cells[1].Value)?.Trim() ?? "";
                r.Name = Convert.ToString(row.Cells[2].Value)?.Trim() ?? "";
            }
        }

        void MoveRow(int d)
        {
            SaveGrid();
            if (_grid.CurrentRow == null) return;
            int i = _grid.CurrentRow.Index, j = i + d;
            if (j < 0 || j >= _rows.Count) return;
            var t = _rows[i]; _rows[i] = _rows[j]; _rows[j] = t;
            FillGrid();
            _grid.CurrentCell = _grid.Rows[j].Cells[1];
        }

        string ViewsTitle() => _views.Count == 1 ? $"Системы на виде «{_views[0].Name}»" : $"Системы на видах ({_views.Count}): " +
            string.Join(", ", _views.Take(3).Select(v => $"«{v.Name}»")) + (_views.Count > 3 ? " …" : "");

        void PickViews()
        {
            SaveGrid();
            var all = ViewPicker.GraphicViews(_doc, false);
            var sel = new HashSet<long>(_views.Select(v => v.Id.Value));
            if (!ViewPicker.Show(this, Font, all, sel, "Виды для условных обозначений")) return;
            if (sel.Count == 0) { Log("Нужен хотя бы один вид."); return; }
            _views.Clear();
            _views.AddRange(all.Where(v => sel.Contains(v.Id.Value)));
            _gs.Text = ViewsTitle();
            _btnViews.Text = $"Виды ({_views.Count})…";
            Analyze();
        }

        void OnOk(object sender, EventArgs e)
        {
            SaveGrid();
            if (Rows.Count == 0) { Log("Отметьте хотя бы одну систему."); return; }
            if (_cmbBodyT.SelectedIndex < 0 || _cmbHeadT.SelectedIndex < 0 || _cmbTitleT.SelectedIndex < 0) { Log("Выберите типы текста."); return; }
            if (_cmbFrame.SelectedIndex < 0 || _cmbSample.SelectedIndex < 0) { Log("Выберите стили линий."); return; }
            Style = new LegendStyle
            {
                Title = _tbTitle.Text.Trim(), HeaderDesignation = _tbH1.Text.Trim(), HeaderName = _tbH2.Text.Trim(),
                TitleTextType = _textTypes[_cmbTitleT.SelectedIndex].Id, HeaderTextType = _textTypes[_cmbHeadT.SelectedIndex].Id,
                BodyTextType = _textTypes[_cmbBodyT.SelectedIndex].Id,
                FrameStyle = _lineStyles[_cmbFrame.SelectedIndex], SampleStyle = _lineStyles[_cmbSample.SelectedIndex],
                ColorMode = Math.Max(0, _cmbColorMode.SelectedIndex),
                Col1Mm = (double)_nC1.Value, Col2Mm = (double)_nC2.Value, HeaderMm = (double)_nHead.Value, RowMinMm = (double)_nRow.Value,
                FitWidth = _rbFit.Checked, Group = _cbGroup.Checked
            };
            SaveSettings();
            DialogResult = DialogResult.OK;
            Close();
        }

        // ------------------------------------------------------------ настройки

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "system_legend.ini");

        int TextIndexBySize(double mm)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < _textTypes.Count; i++)
            {
                double d = Math.Abs(SystemLegendService.TextSizeMm(_textTypes[i]) - mm);
                if (d < bd) { bd = d; best = i; }
            }
            return _textTypes.Count > 0 ? best : -1;
        }

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(FilePath))
                    d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2)
                         .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            void Pick(ComboBox c, string savedName, int fallback)
            {
                int i = -1;
                for (int k = 0; k < c.Items.Count; k++)
                    if (c.Items[k].ToString() == savedName || c.Items[k].ToString().StartsWith(savedName + "  (")) { i = k; break; }
                if (i < 0) i = fallback;
                if (i >= 0 && i < c.Items.Count) c.SelectedIndex = i;
            }
            int thin = _lineStyles.FindIndex(g => g.Name.IndexOf("Тонк", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);

            _cmbDes.Text = S("Des", SystemLegendService.DesignationSources[0]);
            _cmbName.Text = S("Name", SystemLegendService.NameSources[0]);
            _tbTitle.Text = S("Title", _tbTitle.Text);
            _tbH1.Text = S("H1", _tbH1.Text);
            _tbH2.Text = S("H2", _tbH2.Text);
            // стандартные высоты: заголовок «Условные обозначения» — 3,5 мм, шапка и строки — 2,5 мм.
            // Сохранённые типы текста из прошлых версий (до смены стандартов) не используем.
            bool newDefaults = S("DefaultsV", "1") == "2";
            Pick(_cmbTitleT, newDefaults ? S("TitleT", "\u0001") : "\u0001", TextIndexBySize(3.5));
            Pick(_cmbHeadT, newDefaults ? S("HeadT", "\u0001") : "\u0001", TextIndexBySize(2.5));
            Pick(_cmbBodyT, newDefaults ? S("BodyT", "\u0001") : "\u0001", TextIndexBySize(2.5));
            Pick(_cmbFrame, S("Frame", "\u0001"), thin >= 0 ? thin : 0);
            Pick(_cmbSample, S("Sample", "\u0001"), thin >= 0 ? thin : 0);
            _cmbColorMode.SelectedIndex = int.TryParse(S("ColorMode", "0"), out int cm) ? Math.Max(0, Math.Min(2, cm)) : 0;
            decimal N(string k, NumericUpDown n) => decimal.TryParse(S(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(n.Minimum, Math.Min(n.Maximum, v)) : n.Value;
            _nC1.Value = N("C1", _nC1); _nC2.Value = N("C2", _nC2); _nHead.Value = N("Head", _nHead); _nRow.Value = N("Row", _nRow);
            (S("WidthMode", "fixed") == "fit" ? _rbFit : _rbFixed).Checked = true;
            _cbGroup.Checked = S("Group", "0") == "1";
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string Name(ComboBox c, bool text) => c.SelectedIndex < 0 ? "" : text ? _textTypes[c.SelectedIndex].Name : _lineStyles[c.SelectedIndex].Name;
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendLine("DefaultsV\t2");
                sb.AppendLine("Des\t" + _cmbDes.Text); sb.AppendLine("Name\t" + _cmbName.Text);
                sb.AppendLine("Title\t" + _tbTitle.Text); sb.AppendLine("H1\t" + _tbH1.Text); sb.AppendLine("H2\t" + _tbH2.Text);
                sb.AppendLine("TitleT\t" + Name(_cmbTitleT, true)); sb.AppendLine("HeadT\t" + Name(_cmbHeadT, true)); sb.AppendLine("BodyT\t" + Name(_cmbBodyT, true));
                sb.AppendLine("Frame\t" + Name(_cmbFrame, false)); sb.AppendLine("Sample\t" + Name(_cmbSample, false));
                sb.AppendLine("ColorMode\t" + _cmbColorMode.SelectedIndex);
                sb.AppendLine("C1\t" + _nC1.Value.ToString(inv)); sb.AppendLine("C2\t" + _nC2.Value.ToString(inv));
                sb.AppendLine("Head\t" + _nHead.Value.ToString(inv)); sb.AppendLine("Row\t" + _nRow.Value.ToString(inv));
                sb.AppendLine("WidthMode\t" + (_rbFit.Checked ? "fit" : "fixed")); sb.AppendLine("Group\t" + (_cbGroup.Checked ? 1 : 0));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ------------------------------------------------------------ helpers

        void Log(string text) => _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");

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
            var n = new NumericUpDown { Left = x, Top = y, Width = 86, Minimum = min, Maximum = max, DecimalPlaces = 1,
                                        Increment = 1, Value = (decimal)Math.Max(min, Math.Min(max, v)) };
            p.Controls.Add(n);
            return n;
        }
    }
}
