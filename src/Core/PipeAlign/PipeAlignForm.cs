using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>«Выравнивание труб по связям».</summary>
    public class PipeAlignForm : Form
    {
        static readonly string[] SysParams = { InsulationData.ParamAbbrev, "Имя системы", "Классификация системы" };

        readonly UIDocument _uidoc;
        readonly DB.Document _doc;
        readonly List<DB.RevitLinkInstance> _links;
        List<AlignPair> _pairs = new List<AlignPair>();

        ComboBox _cmbLink, _cmbSys;
        RadioButton _rbView, _rbSel, _rbRun, _rbSingle;
        NumericUpDown _nZone, _nGap, _nTol;
        CheckBox _cbFree, _cbSys, _cbPlan, _cbHeight, _cbGap, _cbShowOk;
        DataGridView _grid;
        TextBox _tbLog;
        Label _lblSummary;

        public PipeAlignForm(UIDocument uidoc)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _uidoc = uidoc;
            _doc = uidoc.Document;
            _links = new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.RevitLinkInstance)).Cast<DB.RevitLinkInstance>()
                .Where(i => i.GetLinkDocument() != null).OrderBy(i => i.Name, NaturalComparer.Instance).ToList();
            BuildUi();
            LoadSettings();
            FluentTheme.Apply(this);
        }

        void BuildUi()
        {
            Text = "Выравнивание труб по связям — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1020, 700);

            // --- Связь и область
            var gb = Group("1. Связанная часть здания и область анализа", 8, 6, 1004, 88);
            Lbl(gb, "Связь (та же дисциплина, другая часть):", 10, 26, 250);
            _cmbLink = new ComboBox { Left = 262, Top = 22, Width = 450, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var l in _links) _cmbLink.Items.Add(l.Name);
            if (_cmbLink.Items.Count > 0) _cmbLink.SelectedIndex = 0;
            int sel = _uidoc.Selection.GetElementIds().Count;
            _rbView = new RadioButton { Text = "Трубы на активном виде", Left = 728, Top = 18, Width = 200, Checked = true };
            _rbSel = new RadioButton { Text = $"Выбранные трубы ({sel})", Left = 728, Top = 42, Width = 200, Enabled = sel > 0 };
            Lbl(gb, "Имя системы из параметра:", 10, 58, 250);
            _cmbSys = new ComboBox { Left = 262, Top = 54, Width = 250, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbSys.Items.AddRange(SysParams);
            _cmbSys.Text = SysParams[0];
            gb.Controls.AddRange(new Control[] { _cmbLink, _rbView, _rbSel, _cmbSys });

            // --- Параметры поиска
            var gp = Group("2. Поиск несовпадений", 8, 98, 1004, 84);
            Lbl(gp, "Диаметр зоны поиска поперёк оси, мм:", 10, 26, 240);
            _nZone = Num(gp, 252, 22, 100, 2, 5000, 10);
            Lbl(gp, "Макс. зазор/нахлёст между торцами, мм:", 360, 26, 250);
            _nGap = Num(gp, 612, 22, 1500, 1, 20000, 50);
            Lbl(gp, "Допуск совпадения, мм:", 720, 26, 150);
            _nTol = Num(gp, 872, 22, 1, 0, 50, 1);
            _cbFree = new CheckBox { Text = "Только свободные (неподключённые) торцы", Left = 10, Top = 54, Width = 300, Checked = true };
            _cbSys = new CheckBox { Text = "Сверять имя системы (выравнивать только совпадающие)", Left = 320, Top = 54, Width = 380, Checked = true };
            var btnFind = new Button { Text = "Найти", Left = 884, Top = 50, Width = 110, Height = 28 };
            btnFind.Click += (o, e) => Analyze();
            gp.Controls.AddRange(new Control[] { _cbFree, _cbSys, btnFind });

            // --- Результаты
            _lblSummary = new Label { Left = 8, Top = 188, Width = 812, Text = "Нажмите «Найти»." };
            _cbShowOk = new CheckBox { Text = "Показывать совпадающие", Left = 826, Top = 186, Width = 190 };
            _cbShowOk.CheckedChanged += (o, e) => FillGrid();
            Controls.AddRange(new Control[] { _lblSummary, _cbShowOk });
            _grid = new DataGridView
            {
                Left = 8, Top = 210, Width = 1004, Height = 300, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ReadOnly = false
            };
            void Col(string h, float w, bool chk = false) => _grid.Columns.Add(chk
                ? (DataGridViewColumn)new DataGridViewCheckBoxColumn { HeaderText = h, FillWeight = w, ReadOnly = true }
                : new DataGridViewTextBoxColumn { HeaderText = h, FillWeight = w, ReadOnly = true });
            Col("✓", 4, true); Col("ID трубы", 8); Col("Тип", 8); Col("Система: модель / связь", 18); Col("Ø: модель / связь", 12);
            Col("В плане, мм", 9); Col("По высоте, мм", 9); Col("Зазор, мм", 9); Col("Проблемы", 23);
            _grid.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
                var c = _grid.Rows[e.RowIndex].Cells[0];
                c.Value = !(c.Value is bool b && b);
            };
            Controls.Add(_grid);

            // --- Выравнивание
            var ga = Group("3. Выравнивание труб основной модели по трубам связи", 8, 516, 1004, 88);
            _cbPlan = new CheckBox { Text = "По оси (в плане)", Left = 10, Top = 24, Width = 150, Checked = true };
            _cbHeight = new CheckBox { Text = "По привязке (по высоте, для горизонтальных)", Left = 166, Top = 24, Width = 310, Checked = true };
            _cbGap = new CheckBox { Text = "Сомкнуть торцы (удлинить / укоротить)", Left = 482, Top = 24, Width = 280, Checked = true };
            _rbRun = new RadioButton { Text = "Сдвигать весь прямой участок (стояк целиком)", Left = 10, Top = 54, Width = 320, Checked = true };
            _rbSingle = new RadioButton { Text = "Сдвигать только крайнюю трубу", Left = 336, Top = 54, Width = 240 };
            var btnSel = new Button { Text = "Выделить в модели", Left = 686, Top = 50, Width = 148, Height = 28 };
            var btnAlign = new Button { Text = "Выровнять отмеченные", Left = 838, Top = 50, Width = 160, Height = 28 };
            btnSel.Click += (o, e) => SelectInModel();
            btnAlign.Click += (o, e) => DoAlign();
            ga.Controls.AddRange(new Control[] { _cbPlan, _cbHeight, _cbGap, _rbRun, _rbSingle, btnSel, btnAlign });

            _tbLog = new TextBox { Left = 8, Top = 610, Width = 904, Height = 82, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
            var close = new Button { Text = "Закрыть", Left = 922, Top = 662, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { _tbLog, close });
            CancelButton = close;
            FormClosing += (o, e) => SaveSettings();
            if (_links.Count == 0) Log("Нет загруженных связанных моделей.");
        }

        AlignOptions Options() => new AlignOptions
        {
            ZoneDiameterMm = (double)_nZone.Value, MaxGapMm = (double)_nGap.Value, TolMm = (double)_nTol.Value,
            FreeEndsOnly = _cbFree.Checked, CheckSystem = _cbSys.Checked, SystemParam = _cmbSys.Text.Trim()
        };

        // ------------------------------------------------------------ анализ

        void Analyze()
        {
            if (_cmbLink.SelectedIndex < 0) { Log("Выберите связь."); return; }
            var link = _links[_cmbLink.SelectedIndex];
            var log = new List<string>();
            Cursor = Cursors.WaitCursor;
            try { _pairs = PipeAlignService.Analyze(_uidoc, link, _rbSel.Checked, Options(), log); }
            catch (Exception ex) { log.Add("ОШИБКА: " + ex.Message); _pairs = new List<AlignPair>(); }
            finally { Cursor = Cursors.Default; }
            foreach (var l in log) Log(l);
            FillGrid();
        }

        void FillGrid()
        {
            var o = Options();
            _grid.Rows.Clear();
            int bad = 0, sys = 0, diam = 0;
            foreach (var p in _pairs.OrderByDescending(p => !p.Aligned(o.TolMm)).ThenBy(p => p.HostSys, NaturalComparer.Instance))
            {
                bool ok = p.Aligned(o.TolMm);
                if (!ok) bad++;
                if (!p.SysOk) sys++;
                if (!p.DiamOk) diam++;
                if (ok && !_cbShowOk.Checked && p.SysOk && p.DiamOk) continue;

                var probs = new List<string>();
                if (p.PlanMm > o.TolMm) probs.Add("ось");
                if (p.HeightMm > o.TolMm) probs.Add("привязка");
                if (Math.Abs(p.GapMm) > o.TolMm) probs.Add(p.GapMm > 0 ? "зазор" : "нахлёст");
                if (!p.SysOk) probs.Add("ДРУГАЯ СИСТЕМА");
                if (!p.DiamOk) probs.Add("другой диаметр");
                bool canAlign = !ok && (p.SysOk || !o.CheckSystem);
                int i = _grid.Rows.Add(canAlign, p.Host.Id.Value, p.Vertical ? "стояк" : "горизонт.",
                    $"{p.HostSys} / {p.LinkSys}", $"{p.HostDmm:0} / {p.LinkDmm:0}",
                    p.PlanMm.ToString("0.#"), p.Vertical ? "—" : p.HeightMm.ToString("0.#"), p.GapMm.ToString("0.#"),
                    probs.Count == 0 ? "совпадает" : string.Join(", ", probs));
                var row = _grid.Rows[i];
                row.Tag = p;
                if (!p.SysOk) row.Cells[3].Style.ForeColor = Color.FromArgb(220, 50, 50);
                if (!p.DiamOk) row.Cells[4].Style.ForeColor = Color.FromArgb(220, 50, 50);
            }
            _lblSummary.Text = _pairs.Count == 0
                ? "Пар «торец в модели — торец в связи» не найдено (проверьте зону поиска, зазор и галку «Только свободные торцы»)."
                : $"Найдено пар: {_pairs.Count}; не совпадают: {bad}; другая система: {sys}; другой диаметр: {diam}.";
        }

        List<AlignPair> Checked() => _grid.Rows.Cast<DataGridViewRow>()
            .Where(r => r.Cells[0].Value is bool b && b && r.Tag is AlignPair).Select(r => (AlignPair)r.Tag).ToList();

        void SelectInModel()
        {
            var rows = _grid.SelectedRows.Cast<DataGridViewRow>().Where(r => r.Tag is AlignPair).ToList();
            var pairs = rows.Count > 0 ? rows.Select(r => (AlignPair)r.Tag).ToList() : Checked();
            if (pairs.Count == 0) pairs = _pairs.Where(p => !p.Aligned(Options().TolMm)).ToList();
            var ids = pairs.Select(p => p.Host.Id).Distinct().ToList();
            if (ids.Count == 0) return;
            try
            {
                _uidoc.Selection.SetElementIds(ids);
                try { _uidoc.ShowElements(ids); } catch { }
                Log($"Выделено труб в модели: {ids.Count}.");
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
        }

        void DoAlign()
        {
            var pairs = Checked();
            if (pairs.Count == 0) { Log("Отметьте строки для выравнивания."); return; }
            if (!_cbPlan.Checked && !_cbHeight.Checked && !_cbGap.Checked) { Log("Выберите, что выравнивать."); return; }
            if (MessageBox.Show(this, $"Выровнять {pairs.Count} труб основной модели по трубам связи?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (var l in PipeAlignService.Align(_doc, pairs, _cbPlan.Checked, _cbHeight.Checked, _cbGap.Checked, _rbRun.Checked, Options()))
                    Log(l);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally { Cursor = Cursors.Default; }
            Analyze();   // пересчитать — что осталось
        }

        // ------------------------------------------------------------ настройки

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "pipe_align.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
                decimal N(string k, NumericUpDown n) => d.TryGetValue(k, out var v) && decimal.TryParse(v, NumberStyles.Float, Inv, out var r)
                    ? Math.Max(n.Minimum, Math.Min(n.Maximum, r)) : n.Value;
                _nZone.Value = N("Zone", _nZone); _nGap.Value = N("Gap", _nGap); _nTol.Value = N("Tol", _nTol);
                if (d.TryGetValue("Sys", out var s)) _cmbSys.Text = s;
                if (d.TryGetValue("Free", out var f)) _cbFree.Checked = f == "1";
                if (d.TryGetValue("CheckSys", out var c)) _cbSys.Checked = c == "1";
                if (d.TryGetValue("Link", out var ln)) { int i = _cmbLink.Items.IndexOf(ln); if (i >= 0) _cmbLink.SelectedIndex = i; }
                if (d.TryGetValue("Plan", out var pl)) _cbPlan.Checked = pl == "1";
                if (d.TryGetValue("Height", out var hg)) _cbHeight.Checked = hg == "1";
                if (d.TryGetValue("CloseGap", out var cg)) _cbGap.Checked = cg == "1";
                if (d.TryGetValue("WholeRun", out var wr)) { _rbRun.Checked = wr == "1"; _rbSingle.Checked = wr != "1"; }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                sb.AppendLine("Zone\t" + _nZone.Value.ToString(Inv));
                sb.AppendLine("Gap\t" + _nGap.Value.ToString(Inv));
                sb.AppendLine("Tol\t" + _nTol.Value.ToString(Inv));
                sb.AppendLine("Sys\t" + _cmbSys.Text);
                sb.AppendLine("Free\t" + (_cbFree.Checked ? 1 : 0));
                sb.AppendLine("CheckSys\t" + (_cbSys.Checked ? 1 : 0));
                if (_cmbLink.SelectedItem is string ln) sb.AppendLine("Link\t" + ln);
                // для быстрой кнопки «Выровнять выделенные»: что выравнивать и как
                sb.AppendLine("Plan\t" + (_cbPlan.Checked ? 1 : 0));
                sb.AppendLine("Height\t" + (_cbHeight.Checked ? 1 : 0));
                sb.AppendLine("CloseGap\t" + (_cbGap.Checked ? 1 : 0));
                sb.AppendLine("WholeRun\t" + (_rbRun.Checked ? 1 : 0));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        void Log(string text) => _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");

        GroupBox Group(string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            Controls.Add(g);
            return g;
        }

        static void Lbl(Control p, string text, int x, int y, int w) =>
            p.Controls.Add(new Label { Text = text, Left = x, Top = y, Width = w, AutoEllipsis = true });

        static NumericUpDown Num(Control p, int x, int y, double v, int min, int max, int inc)
        {
            var n = new NumericUpDown { Left = x, Top = y, Width = 90, Minimum = min, Maximum = max, Increment = inc,
                                        Value = (decimal)Math.Max(min, Math.Min(max, v)), ThousandsSeparator = true };
            p.Controls.Add(n);
            return n;
        }
    }
}
