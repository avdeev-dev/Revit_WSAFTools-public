using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    public class RiserForm : Form
    {
        readonly UIDocument _uidoc;
        readonly RiserSettings _s;
        readonly List<DB.Level> _levels;

        ComboBox _cmbSysParam, _cmbNumParam, _cmbOrder, _cmbLevelRule;
        Button _btnLevels;
        CheckBox _cbTrunk;
        readonly HashSet<string> _levelSel;
        TextBox _tbFormat, _tbShortFormat;
        CheckBox _cbFittings, _cbLevel, _cbShort;
        RadioButton _rbRewrite, _rbStart, _rbKeep, _rbProject, _rbView, _rbSelected, _rbRiserStart;
        NumericUpDown _nBand, _nMinHeight, _nMaxOffset;
        DataGridView _grid;
        Label _lblSys;

        static readonly string[] SysParams = { InsulationData.ParamAbbrev, "SMNX_Имя системы", "Имя системы", "Классификация системы" };

        public RiserForm(UIDocument uidoc, RiserSettings s)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _uidoc = uidoc;
            _s = s;
            _levels = new DB.FilteredElementCollector(uidoc.Document).OfClass(typeof(DB.Level)).Cast<DB.Level>()
                .OrderBy(l => l.ProjectElevation).ToList();
            _levelSel = new HashSet<string>(s.LevelNames.Where(n => _levels.Any(l => l.Name == n)));
            BuildUi();
            FindSystems();
            UpdateEnabled();
            FluentTheme.Apply(this);
        }

        void BuildUi()
        {
            Text = "Нумерация стояков — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(760, 708);

            // --- Системы
            var gbSys = Group("Системы", 8, 6, 744, 204);
            Lbl(gbSys, "Имя системы из параметра:", 10, 24, 170);
            _cmbSysParam = new ComboBox { Left = 182, Top = 20, Width = 220, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbSysParam.Items.AddRange(SysParams);
            _cmbSysParam.Text = _s.SystemParam;
            var btnFind = new Button { Text = "Найти системы", Left = 410, Top = 19, Width = 130, Height = 26 };
            _lblSys = new Label { Left = 548, Top = 24, Width = 190, ForeColor = SystemColors.GrayText };
            gbSys.Controls.AddRange(new Control[] { _cmbSysParam, btnFind, _lblSys });
            _grid = new DataGridView
            {
                Left = 10, Top = 52, Width = 724, Height = 142,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window, SelectionMode = DataGridViewSelectionMode.CellSelect
            };
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Нумеровать", FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Система", ReadOnly = true, FillWeight = 40 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Вертикальных труб", ReadOnly = true, FillWeight = 22 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Начать с №", FillWeight = 18 });
            _grid.CurrentCellDirtyStateChanged += (o, e) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            gbSys.Controls.Add(_grid);
            btnFind.Click += (o, e) => { SaveGrid(); FindSystems(); };
            _cmbSysParam.SelectionChangeCommitted += (o, e) => BeginInvoke(new Action(() => { SaveGrid(); FindSystems(); }));

            // --- Номер
            var gbNum = Group("Номер", 8, 214, 744, 82);
            Lbl(gbNum, "Записывать в параметр:", 10, 24, 170);
            _cmbNumParam = new ComboBox { Left = 182, Top = 20, Width = 260, DropDownStyle = ComboBoxStyle.DropDown };
            foreach (var nm in TextParams()) _cmbNumParam.Items.Add(nm);
            _cmbNumParam.Text = _s.NumberParam;
            _cbFittings = new CheckBox { Text = "…и в фитинги/арматуру на стояке", Left = 452, Top = 22, Width = 280, Checked = _s.IncludeFittings };
            Lbl(gbNum, "Формат номера:", 10, 52, 170);
            _tbFormat = new TextBox { Left = 182, Top = 49, Width = 120, Text = _s.Format };
            Lbl(gbNum, "{n} — номер стояка (у каждой системы свой счёт). Ответвления: 2 → 2.1, 2.2. Можно добавить {sys}", 310, 52, 428)
                .ForeColor = SystemColors.GrayText;
            gbNum.Controls.AddRange(new Control[] { _cmbNumParam, _cbFittings, _tbFormat });

            // --- Режим
            var gbMode = Group("Режим", 8, 300, 744, 74);
            _rbRewrite = new RadioButton { Text = "Перезапись — пронумеровать заново с 1", Left = 12, Top = 20, Width = 360 };
            _rbStart = new RadioButton { Text = "Новая нумерация с номеров «Начать с №»", Left = 12, Top = 44, Width = 360 };
            _rbKeep = new RadioButton { Text = "С учётом текущих номеров: дополнить новые, исправить заменённые участки", Left = 380, Top = 20, Width = 356, Height = 44 };
            gbMode.Controls.AddRange(new Control[] { _rbRewrite, _rbStart, _rbKeep });
            (_s.Mode == 0 ? _rbRewrite : _s.Mode == 1 ? _rbStart : _rbKeep).Checked = true;
            _rbStart.CheckedChanged += (o, e) => UpdateEnabled();

            // --- Порядок и область
            var gbOrder = Group("Порядок нумерации", 8, 378, 370, 78);
            _cmbOrder = new ComboBox { Left = 10, Top = 20, Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbOrder.Items.AddRange(RiserNumbering.OrderNames);
            _cmbOrder.SelectedIndex = Math.Max(0, Math.Min(_s.Order, RiserNumbering.OrderNames.Length - 1));
            Lbl(gbOrder, "Допуск «в одном ряду», мм:", 10, 52, 190);
            _nBand = Num(gbOrder, 204, 48, _s.BandMm, 0, 20000, 50);
            gbOrder.Controls.Add(_cmbOrder);

            int sel = _uidoc.Selection.GetElementIds().Count;
            var gbScope = Group("Область", 382, 378, 370, 78);
            _rbProject = new RadioButton { Text = "Весь проект", Left = 10, Top = 20, Width = 170 };
            _rbView = new RadioButton { Text = "Активный вид", Left = 186, Top = 20, Width = 170 };
            _rbSelected = new RadioButton { Text = $"Выбранные ({sel})", Left = 10, Top = 46, Width = 170, Enabled = sel > 0 };
            _rbRiserStart = new RadioButton { Text = "Начало стояка (указать)", Left = 186, Top = 46, Width = 178 };
            gbScope.Controls.AddRange(new Control[] { _rbProject, _rbView, _rbSelected, _rbRiserStart });
            var sc = (RiserScope)_s.Scope;
            if (sc == RiserScope.Selected && sel == 0) sc = RiserScope.Project;
            (sc == RiserScope.ActiveView ? _rbView : sc == RiserScope.Selected ? _rbSelected :
             sc == RiserScope.RiserStart ? _rbRiserStart : _rbProject).Checked = true;

            // --- Подъёмы и опуски
            var gbShort = Group("Стояки, подъёмы и опуски", 8, 460, 744, 110);
            Lbl(gbShort, "Стояк — вертикаль высотой не менее, мм (все отрезки друг над другом):", 10, 24, 440);
            _nMinHeight = Num(gbShort, 456, 20, _s.MinRiserHeightMm, 100, 100000, 100);
            _cbLevel = new CheckBox { Text = "…а также подъём/опуск, если:", Left = 10, Top = 50, Width = 206, Checked = _s.UseLevel };
            _cmbLevelRule = new ComboBox { Left = 218, Top = 47, Width = 232, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbLevelRule.Items.AddRange(new object[] { "не пересекает ни один из уровней", "целиком ниже уровня (верхнего из отмеченных)" });
            _cmbLevelRule.SelectedIndex = Math.Max(0, Math.Min(1, _s.LevelRule));
            _btnLevels = new Button { Left = 456, Top = 46, Width = 278, Height = 25, TextAlign = ContentAlignment.MiddleLeft };
            _btnLevels.Click += (o, e) => PickLevels();
            UpdateLevelsButton();
            _cbShort = new CheckBox { Text = "Нумеровать подъёмы и опуски отдельно, формат:", Left = 10, Top = 78, Width = 440, Checked = _s.NumberShort };
            _tbShortFormat = new TextBox { Left = 456, Top = 76, Width = 120, Text = _s.ShortFormat };
            gbShort.Controls.AddRange(new Control[] { _cbLevel, _cmbLevelRule, _btnLevels, _cbShort, _tbShortFormat });
            _cbLevel.CheckedChanged += (o, e) => UpdateEnabled();
            _cbShort.CheckedChanged += (o, e) => UpdateEnabled();

            // --- Дополнительно
            var gbAdv = Group("Дополнительно", 8, 574, 744, 78);
            Lbl(gbAdv, "Макс. длина смещения / разветвления по горизонтали до следующего стояка, мм:", 10, 24, 470);
            _nMaxOffset = Num(gbAdv, 486, 20, _s.MaxOffsetMm, 100, 100000, 100);
            _cbTrunk = new CheckBox
            {
                Text = "Основной стояк, идущий выше ответвления, сохраняет номер (суффиксы .1, .2 — только у ответвлений)",
                Left = 10, Top = 50, Width = 726, Checked = _s.KeepTrunkNumber
            };
            gbAdv.Controls.Add(_cbTrunk);

            var ok = new Button { Text = "Пронумеровать", Left = 534, Top = 666, Width = 120, Height = 30 };
            var cancel = new Button { Text = "Отмена", Left = 662, Top = 666, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
        }

        void UpdateEnabled()
        {
            _grid.Columns[3].ReadOnly = !_rbStart.Checked;
            _grid.Columns[3].DefaultCellStyle.ForeColor = _rbStart.Checked ? SystemColors.ControlText : SystemColors.GrayText;
            _cmbLevelRule.Enabled = _btnLevels.Enabled = _cbLevel.Checked;
            _tbShortFormat.Enabled = _cbShort.Checked;
        }

        void UpdateLevelsButton()
        {
            int n = _levelSel.Count;
            _btnLevels.Text = n == 0 ? "Уровни: не выбраны…"
                : n <= 2 ? "Уровни: " + string.Join(", ", _levels.Where(l => _levelSel.Contains(l.Name)).Select(l => l.Name))
                : $"Уровни: выбрано {n}…";
        }

        void PickLevels()
        {
            using (var f = new Form
            {
                Text = "Уровни для подъёмов и опусков", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(420, 430), ShowInTaskbar = false
            })
            {
                var hint = new Label
                {
                    Left = 8, Top = 6, Width = 404, Height = 52, ForeColor = SystemColors.GrayText,
                    Text = _cmbLevelRule.SelectedIndex == 0
                        ? "Отметьте уровни этажей (можно разных секций): вертикаль, не пересекающая их, — подъём/опуск."
                        : "Вертикаль, целиком лежащая ниже верхнего из отмеченных уровней, — подъём/опуск."
                };
                var list = new CheckedListBox { Left = 8, Top = 60, Width = 404, Height = 316, CheckOnClick = true, IntegralHeight = false };
                foreach (var l in _levels.AsEnumerable().Reverse())   // сверху — верхние уровни, как в Revit
                    list.Items.Add($"{l.Name}   ({U.ToMm(l.ProjectElevation):0} мм)", _levelSel.Contains(l.Name));
                var all = new Button { Text = "Все", Left = 8, Top = 388, Width = 70, Height = 28 };
                var none = new Button { Text = "Снять", Left = 84, Top = 388, Width = 70, Height = 28 };
                var ok = new Button { Text = "ОК", Left = 238, Top = 388, Width = 84, Height = 28, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Отмена", Left = 328, Top = 388, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
                all.Click += (o, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
                none.Click += (o, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
                f.Controls.AddRange(new Control[] { hint, list, all, none, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(this) != DialogResult.OK) return;

                var rev = _levels.AsEnumerable().Reverse().ToList();
                _levelSel.Clear();
                for (int i = 0; i < list.Items.Count; i++)
                    if (list.GetItemChecked(i)) _levelSel.Add(rev[i].Name);
                UpdateLevelsButton();
            }
        }

        IEnumerable<string> TextParams()
        {
            var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var p in new DB.FilteredElementCollector(_uidoc.Document).OfClass(typeof(DB.Plumbing.Pipe)).Take(30))
                foreach (DB.Parameter par in p.Parameters)
                    if (par.StorageType == DB.StorageType.String && !par.IsReadOnly && par.Definition != null)
                        names.Add(par.Definition.Name);
            return names;
        }

        void FindSystems()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                string param = _cmbSysParam.Text.Trim();
                var counts = new Dictionary<string, int>();
                foreach (var p in new DB.FilteredElementCollector(_uidoc.Document).OfClass(typeof(DB.Plumbing.Pipe))
                             .Cast<DB.Plumbing.Pipe>())
                {
                    if (!RiserModel.IsVertical(p, 5, out _)) continue;
                    string sys = RiserModel.SystemOf(p, param);
                    counts[sys] = counts.TryGetValue(sys, out int c) ? c + 1 : 1;
                }
                _grid.Rows.Clear();
                foreach (var kv in counts.OrderBy(k => k.Key, NaturalComparer.Instance))
                {
                    int start = _s.Start.TryGetValue(kv.Key, out int st) ? st : 1;
                    int i = _grid.Rows.Add(!_s.Disabled.Contains(kv.Key), kv.Key.Length > 0 ? kv.Key : "<без системы>",
                                           kv.Value, start.ToString());
                    _grid.Rows[i].Tag = kv.Key;
                }
                _lblSys.Text = $"Систем: {counts.Count}, вертикальных труб: {counts.Values.Sum()}";
            }
            finally { Cursor = Cursors.Default; }
        }

        void SaveGrid()
        {
            _grid.EndEdit();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                string sys = r.Tag as string ?? "";
                if (r.Cells[0].Value is bool on && on) _s.Disabled.Remove(sys); else _s.Disabled.Add(sys);
                if (int.TryParse(Convert.ToString(r.Cells[3].Value), out int st) && st > 0) _s.Start[sys] = st;
            }
        }

        public HashSet<string> SelectedSystems { get; private set; } = new HashSet<string>();
        public List<double> LevelZs { get; private set; } = new List<double>();

        void OnOk(object sender, EventArgs e)
        {
            SaveGrid();
            SelectedSystems = new HashSet<string>(_grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[0].Value is bool b && b).Select(r => r.Tag as string ?? ""));
            if (SelectedSystems.Count == 0) { Warn("Отметьте хотя бы одну систему."); return; }
            if (string.IsNullOrWhiteSpace(_cmbNumParam.Text)) { Warn("Укажите параметр для записи номера."); return; }
            if (!_tbFormat.Text.Contains("{n}")) { Warn("В формате номера должно быть {n}."); return; }
            if (_cbShort.Checked && !_tbShortFormat.Text.Contains("{n}")) { Warn("В формате подъёмов/опусков должно быть {n}."); return; }
            if (_cbLevel.Checked && _levelSel.Count == 0) { Warn("Выберите уровни для определения подъёмов и опусков (или снимите галочку)."); return; }

            _s.SystemParam = _cmbSysParam.Text.Trim();
            _s.NumberParam = _cmbNumParam.Text.Trim();
            _s.Format = _tbFormat.Text.Trim();
            _s.ShortFormat = _tbShortFormat.Text.Trim();
            _s.IncludeFittings = _cbFittings.Checked;
            _s.Mode = _rbRewrite.Checked ? 0 : _rbStart.Checked ? 1 : 2;
            _s.Scope = (int)(_rbView.Checked ? RiserScope.ActiveView : _rbSelected.Checked ? RiserScope.Selected :
                             _rbRiserStart.Checked ? RiserScope.RiserStart : RiserScope.Project);
            _s.Order = _cmbOrder.SelectedIndex;
            _s.BandMm = (double)_nBand.Value;
            _s.MinRiserHeightMm = (double)_nMinHeight.Value;
            _s.UseLevel = _cbLevel.Checked;
            _s.LevelNames = _levels.Where(l => _levelSel.Contains(l.Name)).Select(l => l.Name).ToList();
            _s.LevelRule = _cmbLevelRule.SelectedIndex;
            _s.KeepTrunkNumber = _cbTrunk.Checked;
            _s.NumberShort = _cbShort.Checked;
            _s.MaxOffsetMm = (double)_nMaxOffset.Value;
            LevelZs = _s.UseLevel
                ? _levels.Where(l => _levelSel.Contains(l.Name)).Select(l => l.ProjectElevation).ToList()
                : new List<double>();

            DialogResult = DialogResult.OK;
            Close();
        }

        void Warn(string t) => MessageBox.Show(this, t, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        GroupBox Group(string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            Controls.Add(g);
            return g;
        }

        static Label Lbl(Control parent, string text, int x, int y, int w)
        {
            var l = new Label { Text = text, Left = x, Top = y, Width = w, AutoEllipsis = true };
            parent.Controls.Add(l);
            return l;
        }

        static NumericUpDown Num(Control parent, int x, int y, double v, int min, int max, int inc)
        {
            var n = new NumericUpDown { Left = x, Top = y, Width = 90, Minimum = min, Maximum = max, Increment = inc,
                                        ThousandsSeparator = true, Value = (decimal)Math.Max(min, Math.Min(max, v)) };
            parent.Controls.Add(n);
            return n;
        }
    }
}
