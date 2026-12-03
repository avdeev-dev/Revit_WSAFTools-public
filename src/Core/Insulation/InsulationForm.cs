using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB.Plumbing;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Окно «Изоляция систем». Остаётся открытым между запусками: выполнили — посмотрели журнал —
    /// поправили — выполнили снова. Сама работа идёт внутри обработчика кнопки (это контекст Revit API).
    /// </summary>
    public class InsulationForm : Form, IProgressSink
    {
        const string NoIns = "<без изоляции>";
        const string NoValue = "<нет>";

        readonly UIDocument _uidoc;
        readonly InsulationSettings _s;
        readonly List<PipeInsulationType> _types;
        readonly Dictionary<string, PipeInsulationType> _typeByName;
        readonly List<(string Abbrev, string Size)>[] _withSize = new List<(string, string)>[3];
        readonly List<(string Abbrev, string Size)>[] _noSize = new List<(string, string)>[3];
        readonly Dictionary<string, bool> _checkedMem = new Dictionary<string, bool>();

        RadioButton _rbAdd, _rbRemove, _rbProject, _rbView, _rbSelected;
        CheckBox _cbBySize;
        ComboBox _cmbBulkType;
        TextBox _tbBulkThick, _tbLog;
        TabControl _tabs;
        readonly DataGridView[] _grids = new DataGridView[3];
        ProgressBar _bar;
        Label _lblStatus;
        Button _btnRun, _btnClose;
        GroupBox _gbAction, _gbScope;
        Panel _bulk;

        bool _running, _cancel, _bySizeShown;
        readonly Stopwatch _tick = Stopwatch.StartNew();
        long _last = -1000;

        public InsulationForm(UIDocument uidoc, InsulationSettings s, List<PipeInsulationType> types)
        {
            _uidoc = uidoc;
            _s = s;
            _types = types;
            _typeByName = types.GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.First());

            Cursor.Current = Cursors.WaitCursor;
            for (int g = 0; g < 3; g++)
            {
                _withSize[g] = InsulationData.SystemSizeList(uidoc.Document, g, true);
                _noSize[g] = InsulationData.SystemSizeList(uidoc.Document, g, false);
            }
            Cursor.Current = Cursors.Default;

            BuildUi();
            Log($"Типов изоляции трубопроводов в проекте: {_types.Count}.");
            FillGrids();
            FluentTheme.Apply(this);
        }

        // ------------------------------------------------------------ интерфейс

        void BuildUi()
        {
            Text = "Изоляция систем — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(780, 712);

            _gbAction = new GroupBox { Text = "Действие", Left = 8, Top = 6, Width = 380, Height = 50 };
            _rbAdd = new RadioButton { Text = "Добавить / заменить", Left = 12, Top = 20, Width = 170, Checked = true };
            _rbRemove = new RadioButton { Text = "Удалить изоляцию", Left = 196, Top = 20, Width = 170 };
            _gbAction.Controls.AddRange(new Control[] { _rbAdd, _rbRemove });
            _cbBySize = new CheckBox { Text = "Группировать по размеру", Left = 404, Top = 26, Width = 220, Checked = _s.BySize };
            Controls.AddRange(new Control[] { _gbAction, _cbBySize });

            Controls.Add(new Label
            {
                Left = 8, Top = 62, Width = 764, ForeColor = SystemColors.GrayText,
                Text = "Отметьте галочкой строки, которые нужно обработать. Системы — по параметру «" + InsulationData.ParamAbbrev + "»."
            });

            _bulk = new Panel { Left = 8, Top = 84, Width = 764, Height = 30 };
            _bulk.Controls.Add(new Label { Text = "Выделенным:", Left = 0, Top = 6, Width = 130 });
            _cmbBulkType = new ComboBox { Left = 132, Top = 2, Width = 230, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbBulkType.Items.Add(NoIns);
            foreach (var t in _types) _cmbBulkType.Items.Add(t.Name);
            _cmbBulkType.SelectedIndex = _types.Count > 0 ? 1 : 0;
            _bulk.Controls.Add(_cmbBulkType);
            _bulk.Controls.Add(new Label { Text = "толщина, мм:", Left = 368, Top = 6, Width = 90 });
            _tbBulkThick = new TextBox { Left = 458, Top = 3, Width = 50 };
            _bulk.Controls.Add(_tbBulkThick);
            var btnBulk = new Button { Text = "Применить", Left = 514, Top = 1, Width = 86, Height = 26 };
            var btnAll = new Button { Text = "Все ✓", Left = 606, Top = 1, Width = 70, Height = 26 };
            var btnNone = new Button { Text = "Снять все", Left = 680, Top = 1, Width = 84, Height = 26 };
            _bulk.Controls.AddRange(new Control[] { btnBulk, btnAll, btnNone });
            Controls.Add(_bulk);
            btnBulk.Click += (o, e) => ApplyBulk();
            btnAll.Click += (o, e) => SetAllChecked(true);
            btnNone.Click += (o, e) => SetAllChecked(false);

            _tabs = new TabControl { Left = 8, Top = 120, Width = 764, Height = 380 };
            for (int g = 0; g < 3; g++)
            {
                var page = new TabPage(InsulationData.GroupNames[g]);
                _grids[g] = MakeGrid();
                page.Controls.Add(_grids[g]);
                _tabs.TabPages.Add(page);
            }
            Controls.Add(_tabs);

            _gbScope = new GroupBox { Text = "Область", Left = 8, Top = 506, Width = 764, Height = 50 };
            int selCount = _uidoc.Selection.GetElementIds().Count;
            _rbProject = new RadioButton { Text = "Весь проект", Left = 12, Top = 20, Width = 150 };
            _rbView = new RadioButton { Text = "Активный вид", Left = 176, Top = 20, Width = 150 };
            _rbSelected = new RadioButton { Text = $"Выбранные ({selCount})", Left = 340, Top = 20, Width = 180, Enabled = selCount > 0 };
            _gbScope.Controls.AddRange(new Control[] { _rbProject, _rbView, _rbSelected });
            var scope = (InsScope)_s.Scope;
            if (scope == InsScope.Selected && selCount == 0) scope = InsScope.Project;
            (scope == InsScope.ActiveView ? _rbView : scope == InsScope.Selected ? _rbSelected : _rbProject).Checked = true;
            Controls.Add(_gbScope);

            _tbLog = new TextBox
            {
                Left = 8, Top = 562, Width = 764, Height = 100, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window
            };
            Controls.Add(_tbLog);

            _bar = new ProgressBar { Left = 8, Top = 674, Width = 330, Height = 22 };
            _lblStatus = new Label { Left = 344, Top = 678, Width = 220, ForeColor = SystemColors.GrayText };
            _btnRun = new Button { Text = "Выполнить", Left = 576, Top = 670, Width = 100, Height = 30 };
            _btnClose = new Button { Text = "Закрыть", Left = 682, Top = 670, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { _bar, _lblStatus, _btnRun, _btnClose });
            CancelButton = _btnClose;

            _btnRun.Click += (o, e) => OnRun();
            _cbBySize.CheckedChanged += (o, e) => { SaveGridsToMemory(); FillGrids(); };
            _rbRemove.CheckedChanged += (o, e) => UpdateMode();
            FormClosing += (o, e) =>
            {
                if (_running) { e.Cancel = true; return; }
                SaveGridsToMemory();
                SaveSettings();
            };
        }

        DataGridView MakeGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, MultiSelect = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window,
                EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
            };
            g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "✓", FillWeight = 7, ReadOnly = true });
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Система", ReadOnly = true, FillWeight = 22 });
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Размер", ReadOnly = true, FillWeight = 18 });
            var typeCol = new DataGridViewComboBoxColumn { HeaderText = "Тип изоляции", FillWeight = 38, FlatStyle = FlatStyle.Flat };
            typeCol.Items.Add(NoIns);
            foreach (var t in _types) typeCol.Items.Add(t.Name);
            g.Columns.Add(typeCol);
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Толщина, мм", FillWeight = 15 });

            // галочка и выпадающий список — с первого щелчка
            g.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                if (e.ColumnIndex == 0)
                {
                    if (g.Rows[e.RowIndex].Tag == null) return;
                    var c = g.Rows[e.RowIndex].Cells[0];
                    c.Value = !(c.Value is bool b && b);
                    UpdateTabTitles();
                }
                else if (e.ColumnIndex == 3 || e.ColumnIndex == 4)
                {
                    g.CurrentCell = g.Rows[e.RowIndex].Cells[e.ColumnIndex];
                    g.BeginEdit(true);
                    if (g.EditingControl is ComboBox cb) cb.DroppedDown = true;
                }
            };
            // пробел — переключить галочки у выделенных строк
            g.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space || g.IsCurrentCellInEditMode) return;
                var rows = g.SelectedRows.Cast<DataGridViewRow>().Where(r => r.Tag != null).ToList();
                if (rows.Count == 0) return;
                bool on = !rows.All(r => r.Cells[0].Value is bool b && b);
                foreach (var r in rows) r.Cells[0].Value = on;
                UpdateTabTitles();
                e.Handled = true;
            };
            g.DataError += (o, e) => { e.ThrowException = false; };
            return g;
        }

        void UpdateMode()
        {
            bool remove = _rbRemove.Checked;
            foreach (var g in _grids) { g.Columns[3].Visible = !remove; g.Columns[4].Visible = !remove; }
            _bulk.Enabled = !_running;
            _cmbBulkType.Enabled = _tbBulkThick.Enabled = !remove;
            _btnRun.Text = _running ? "Стоп" : remove ? "Удалить" : "Выполнить";
        }

        // ------------------------------------------------------------ данные таблиц

        static string Key(int g, string a, string s) => $"{g}|{a}|{s ?? ""}";
        static string KeyAny(int g, string a) => $"{g}|{a}|*";

        void FillGrids()
        {
            _bySizeShown = _cbBySize.Checked;
            for (int g = 0; g < 3; g++)
            {
                var grid = _grids[g];
                grid.Rows.Clear();
                grid.Columns[2].Visible = _bySizeShown;
                foreach (var (a, sz) in _bySizeShown ? _withSize[g] : _noSize[g])
                {
                    _s.Rows.TryGetValue(Key(g, a, sz), out var mem);
                    if (mem == null) _s.Rows.TryGetValue(KeyAny(g, a), out mem);
                    string type = mem != null && _typeByName.ContainsKey(mem.TypeName ?? "") ? mem.TypeName : NoIns;
                    _checkedMem.TryGetValue(Key(g, a, sz), out bool chk);
                    int i = grid.Rows.Add(chk, a, sz ?? NoValue, type, mem?.Thickness ?? "");
                    grid.Rows[i].Tag = (a, sz);
                }
                if (grid.Rows.Count == 0)
                {
                    int i = grid.Rows.Add(false, "Нет элементов с параметром «" + InsulationData.ParamAbbrev + "»", "", NoIns, "");
                    grid.Rows[i].ReadOnly = true;
                    grid.Rows[i].Tag = null;
                }
            }
            UpdateTabTitles();
            UpdateMode();
        }

        void SaveGridsToMemory()
        {
            for (int g = 0; g < 3; g++)
            {
                _grids[g].EndEdit();
                foreach (DataGridViewRow row in _grids[g].Rows)
                {
                    if (!(row.Tag is ValueTuple<string, string> tag)) continue;
                    var (a, sz) = tag;
                    string k = Key(g, a, sz);
                    _checkedMem[k] = row.Cells[0].Value is bool b && b;
                    string type = row.Cells[3].Value as string;
                    string thick = Convert.ToString(row.Cells[4].Value)?.Trim() ?? "";
                    if (string.IsNullOrEmpty(type) || type == NoIns) continue;
                    var mem = new InsRowMemory { TypeName = type, Thickness = thick };
                    _s.Rows[k] = mem;
                    _s.Rows[KeyAny(g, a)] = mem; // для другого режима группировки
                }
            }
        }

        void SaveSettings()
        {
            _s.BySize = _cbBySize.Checked;
            _s.Scope = (int)CurrentScope();
            _s.Save();
        }

        void UpdateTabTitles()
        {
            for (int g = 0; g < 3; g++)
            {
                var rows = _grids[g].Rows.Cast<DataGridViewRow>().Where(r => r.Tag != null).ToList();
                int chk = rows.Count(r => r.Cells[0].Value is bool b && b);
                _tabs.TabPages[g].Text = $"{InsulationData.GroupNames[g]} ({chk}/{rows.Count})";
            }
        }

        DataGridView CurrentGrid => _grids[_tabs.SelectedIndex < 0 ? 0 : _tabs.SelectedIndex];

        void ApplyBulk()
        {
            var g = CurrentGrid;
            g.EndEdit();
            string type = _cmbBulkType.SelectedItem as string ?? NoIns;
            string thick = _tbBulkThick.Text.Trim();
            var rows = new HashSet<DataGridViewRow>(g.SelectedRows.Cast<DataGridViewRow>());
            foreach (DataGridViewCell c in g.SelectedCells) rows.Add(c.OwningRow);
            foreach (var r in rows.Where(r => r.Tag != null))
            {
                r.Cells[3].Value = type;
                if (thick.Length > 0) r.Cells[4].Value = thick;
                r.Cells[0].Value = true;
            }
            UpdateTabTitles();
        }

        void SetAllChecked(bool on)
        {
            var g = CurrentGrid;
            g.EndEdit();
            foreach (DataGridViewRow r in g.Rows) if (r.Tag != null) r.Cells[0].Value = on;
            UpdateTabTitles();
        }

        InsScope CurrentScope() =>
            _rbSelected.Checked ? InsScope.Selected : _rbView.Checked ? InsScope.ActiveView : InsScope.Project;

        // ------------------------------------------------------------ запуск

        void OnRun()
        {
            if (_running) { _cancel = true; _btnRun.Enabled = false; return; }

            bool remove = _rbRemove.Checked;
            bool bySize = _bySizeShown;
            var maps = new Dictionary<(string, string), InsRule>[3];
            int rowsTotal = 0;

            for (int g = 0; g < 3; g++)
            {
                maps[g] = new Dictionary<(string, string), InsRule>();
                _grids[g].EndEdit();
                foreach (DataGridViewRow row in _grids[g].Rows)
                {
                    if (!(row.Tag is ValueTuple<string, string> tag) || !(row.Cells[0].Value is bool b && b)) continue;
                    var (a, sz) = tag;
                    var key = (a, bySize ? sz : null);
                    string label = sz != null ? $"{a} {sz}" : a;

                    if (remove) { maps[g][key] = new InsRule(); rowsTotal++; continue; }

                    string typeName = row.Cells[3].Value as string;
                    if (string.IsNullOrEmpty(typeName) || typeName == NoIns || !_typeByName.TryGetValue(typeName, out var type))
                    { Log($"Пропущена {label}: не выбран тип изоляции."); continue; }

                    string txt = Convert.ToString(row.Cells[4].Value)?.Trim().Replace(',', '.') ?? "";
                    if (txt.Length == 0) { Log($"Пропущена {label}: не указана толщина."); continue; }
                    if (!double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out double mm))
                    { Log($"Пропущена {label}: неверная толщина «{txt}»."); continue; }
                    if (mm <= 0) { Log($"Пропущена {label}: толщина должна быть больше нуля."); continue; }

                    maps[g][key] = new InsRule { Type = type, ThicknessMm = mm };
                    rowsTotal++;
                }
            }

            if (rowsTotal == 0) { Log("Ошибка: не отмечена ни одна подходящая строка."); return; }

            if (remove && MessageBox.Show(this,
                    $"Удалить изоляцию у элементов отмеченных систем ({rowsTotal} строк)?\nОбласть: {ScopeText()}.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            SaveGridsToMemory();
            SaveSettings();
            SetRunning(true);
            try
            {
                var r = InsulationService.Run(_uidoc, remove, bySize, maps, CurrentScope(), this);
                foreach (var line in r.Log) Log(line);
            }
            catch (OperationCanceledException)
            {
                Log("Остановлено пользователем. Изменения отменены.");
            }
            catch (Exception ex)
            {
                Log("ОШИБКА: " + ex.Message);
            }
            finally
            {
                SetRunning(false);
            }
        }

        string ScopeText() => _rbSelected.Checked ? "выбранные элементы" : _rbView.Checked ? "активный вид" : "весь проект";

        void SetRunning(bool on)
        {
            _running = on;
            _cancel = false;
            foreach (Control c in new Control[] { _gbAction, _cbBySize, _tabs, _gbScope, _btnClose }) c.Enabled = !on;
            _btnRun.Enabled = true;
            if (!on) { _bar.Value = 0; _lblStatus.Text = ""; }
            UpdateMode();
        }

        void Log(string text)
        {
            _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");
        }

        // ------------------------------------------------------------ прогресс (IProgressSink)

        public void Phase(string text, int total)
        {
            _bar.Maximum = Math.Max(1, total);
            _bar.Value = 0;
            _lblStatus.Text = text;
            _last = -1000;
            Pump(0);
        }

        public void Report(int current)
        {
            long t = _tick.ElapsedMilliseconds;
            if (t - _last < 100 && current < _bar.Maximum) return;
            _last = t;
            Pump(current);
        }

        void Pump(int current)
        {
            _bar.Value = Math.Max(0, Math.Min(current, _bar.Maximum));
            _lblStatus.Text = $"{_bar.Value} из {_bar.Maximum}";
            Application.DoEvents();
            if (_cancel) throw new OperationCanceledException();
        }
    }
}
