using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>«Заполнение параметров семейств». Окно остаётся открытым между запусками.</summary>
    public class FamilyParamForm : Form, IProgressSink
    {
        const string NoParam = "";
        static readonly string[] SysParams = { InsulationData.ParamAbbrev, "Имя системы", "Классификация системы" };

        readonly UIDocument _uidoc;
        readonly FamilyParamSettings _s;
        List<FpGroup> _groups = new List<FpGroup>();

        RadioButton _rbProject, _rbView, _rbSelected;
        CheckBox _cbFamily, _cbType, _cbSystem, _cbSysFam, _cbNested, _cbOnlyEmpty;
        ComboBox _cmbSysParam, _cmbBulkParam;
        TextBox _tbBulkValue, _tbLog;
        DataGridView _grid;
        ProgressBar _bar;
        Label _lblStatus, _lblRows;
        Button _btnRun, _btnClose;
        Control[] _lockable;

        bool _running, _cancel;
        readonly Stopwatch _tick = Stopwatch.StartNew();
        long _last = -1000;

        public FamilyParamForm(UIDocument uidoc, FamilyParamSettings s)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _uidoc = uidoc;
            _s = s;
            BuildUi();
            Reload();
            FluentTheme.Apply(this);
        }

        // ------------------------------------------------------------ интерфейс

        void BuildUi()
        {
            Text = "Заполнение параметров семейств — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1000, 700);

            // --- Элементы и деление на строки
            var gb = new GroupBox { Text = "Элементы и строки таблицы", Left = 8, Top = 6, Width = 984, Height = 84 };
            int sel = _uidoc.Selection.GetElementIds().Count;
            _rbProject = new RadioButton { Text = "Весь проект", Left = 12, Top = 22, Width = 110 };
            _rbView = new RadioButton { Text = "Активный вид", Left = 126, Top = 22, Width = 120 };
            _rbSelected = new RadioButton { Text = $"Выбранные ({sel})", Left = 250, Top = 22, Width = 140, Enabled = sel > 0 };
            var sc = (FpScope)_s.Scope;
            if (sc == FpScope.Selected && sel == 0) sc = FpScope.Project;
            (sc == FpScope.ActiveView ? _rbView : sc == FpScope.Selected ? _rbSelected : _rbProject).Checked = true;
            _cbSysFam = new CheckBox { Text = "+ системные (трубы, воздуховоды…)", Left = 400, Top = 22, Width = 250, Checked = _s.IncludeSystemFamilies };
            var btnReload = new Button { Text = "Обновить список", Left = 846, Top = 18, Width = 128, Height = 26 };

            _cbFamily = new CheckBox { Text = "Делить по имени семейства", Left = 12, Top = 52, Width = 196, Checked = _s.ByFamily };
            _cbType = new CheckBox { Text = "по типу", Left = 210, Top = 52, Width = 80, Checked = _s.ByType };
            _cbSystem = new CheckBox { Text = "Поделить по имени системы из параметра:", Left = 300, Top = 52, Width = 290, Checked = _s.BySystem };
            _cmbSysParam = new ComboBox { Left = 592, Top = 49, Width = 244, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbSysParam.Items.AddRange(SysParams);
            _cmbSysParam.Text = _s.SystemParam;
            gb.Controls.AddRange(new Control[] { _rbProject, _rbView, _rbSelected, _cbSysFam, btnReload, _cbFamily, _cbType, _cbSystem, _cmbSysParam });
            Controls.Add(gb);
            btnReload.Click += (o, e) => { SaveRows(); Reload(); };
            foreach (var cb in new[] { _cbFamily, _cbType, _cbSystem, _cbSysFam }) cb.CheckedChanged += (o, e) => { SaveRows(); Reload(); };
            foreach (var rb in new[] { _rbProject, _rbView, _rbSelected }) rb.CheckedChanged += (o, e) => { if (((RadioButton)o).Checked) { SaveRows(); Reload(); } };
            _cbSystem.CheckedChanged += (o, e) => _cmbSysParam.Enabled = _cbSystem.Checked;
            _cmbSysParam.Enabled = _cbSystem.Checked;
            _cmbSysParam.SelectionChangeCommitted += (o, e) => BeginInvoke(new Action(() => { if (_cbSystem.Checked) { SaveRows(); Reload(); } }));

            // --- Массовое назначение
            var bulk = new Panel { Left = 8, Top = 96, Width = 984, Height = 30 };
            bulk.Controls.Add(new Label { Text = "Выделенным: параметр", Left = 0, Top = 6, Width = 196 });
            _cmbBulkParam = new ComboBox { Left = 198, Top = 2, Width = 280, DropDownStyle = ComboBoxStyle.DropDown,
                                           AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
            bulk.Controls.Add(_cmbBulkParam);
            bulk.Controls.Add(new Label { Text = "значение", Left = 486, Top = 6, Width = 62 });
            _tbBulkValue = new TextBox { Left = 550, Top = 3, Width = 180 };
            bulk.Controls.Add(_tbBulkValue);
            var btnBulk = new Button { Text = "Применить", Left = 736, Top = 1, Width = 82, Height = 26 };
            var btnAll = new Button { Text = "Отметить все", Left = 822, Top = 1, Width = 96, Height = 26 };
            var btnNone = new Button { Text = "Снять", Left = 922, Top = 1, Width = 62, Height = 26 };
            bulk.Controls.AddRange(new Control[] { btnBulk, btnAll, btnNone });
            Controls.Add(bulk);
            btnBulk.Click += (o, e) => ApplyBulk();
            btnAll.Click += (o, e) => SetAll(true);
            btnNone.Click += (o, e) => SetAll(false);

            // --- Таблица
            _grid = new DataGridView
            {
                Left = 8, Top = 132, Width = 984, Height = 380,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, MultiSelect = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window,
                EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
            };
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "✓", FillWeight = 4, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Категория", ReadOnly = true, FillWeight = 16 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Семейство", ReadOnly = true, FillWeight = 18 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Тип", ReadOnly = true, FillWeight = 14 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Система", ReadOnly = true, FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Кол-во", ReadOnly = true, FillWeight = 6 });
            _grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Заполняемый параметр", FillWeight = 20, FlatStyle = FlatStyle.Flat });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Значение", FillWeight = 16 });
            _grid.DataError += (o, e) => { e.ThrowException = false; };
            _grid.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                if (e.ColumnIndex == 0)
                {
                    var c = _grid.Rows[e.RowIndex].Cells[0];
                    c.Value = !(c.Value is bool b && b);
                    UpdateCount();
                }
                else if (e.ColumnIndex == 6 || e.ColumnIndex == 7)
                {
                    _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
                    _grid.BeginEdit(true);
                    if (_grid.EditingControl is ComboBox cb) cb.DroppedDown = true;
                }
            };
            // выбор параметра или ввод значения — строка сама отмечается
            _grid.CellEndEdit += (o, e) =>
            {
                if (e.RowIndex < 0 || (e.ColumnIndex != 6 && e.ColumnIndex != 7)) return;
                var row = _grid.Rows[e.RowIndex];
                if (!string.IsNullOrEmpty(row.Cells[6].Value as string)) { row.Cells[0].Value = true; UpdateCount(); }
            };
            _grid.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space || _grid.IsCurrentCellInEditMode) return;
                var rows = _grid.SelectedRows.Cast<DataGridViewRow>().ToList();
                if (rows.Count == 0) return;
                bool on = !rows.All(r => r.Cells[0].Value is bool b && b);
                foreach (var r in rows) r.Cells[0].Value = on;
                UpdateCount();
                e.Handled = true;
            };
            Controls.Add(_grid);

            // --- Параметры заполнения
            _lblRows = new Label { Left = 8, Top = 518, Width = 300, ForeColor = SystemColors.GrayText };
            _cbNested = new CheckBox { Text = "Учитывать вложенные семейства", Left = 320, Top = 516, Width = 230, Checked = _s.Nested };
            _cbOnlyEmpty = new CheckBox { Text = "Только пустые значения (не перезаписывать)", Left = 560, Top = 516, Width = 300, Checked = _s.OnlyEmpty };
            Controls.AddRange(new Control[] { _lblRows, _cbNested, _cbOnlyEmpty });
            Controls.Add(new Label
            {
                Left = 8, Top = 540, Width = 984, Height = 32, ForeColor = SystemColors.GrayText,
                Text = "В значении можно использовать {sys} — система, {family} — семейство, {type} — тип, {cat} — категория. " +
                       "Вложенные: Revit API видит только общие (shared) вложенные семейства — необщие в проекте недоступны. " +
                       "Параметр «[тип]» меняет все экземпляры этого типа."
            });

            _tbLog = new TextBox { Left = 8, Top = 574, Width = 984, Height = 78, Multiline = true, ReadOnly = true,
                                   ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
            Controls.Add(_tbLog);

            _bar = new ProgressBar { Left = 8, Top = 662, Width = 420, Height = 24 };
            _lblStatus = new Label { Left = 436, Top = 667, Width = 300, ForeColor = SystemColors.GrayText };
            _btnRun = new Button { Text = "Заполнить", Left = 796, Top = 660, Width = 100, Height = 30 };
            _btnClose = new Button { Text = "Закрыть", Left = 902, Top = 660, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { _bar, _lblStatus, _btnRun, _btnClose });
            CancelButton = _btnClose;
            _btnRun.Click += (o, e) => OnRun();

            _lockable = new Control[] { gb, bulk, _grid, _cbNested, _cbOnlyEmpty, _btnClose };
            FormClosing += (o, e) =>
            {
                if (_running) { e.Cancel = true; return; }
                SaveRows();
                SaveSettings();
            };
        }

        // ------------------------------------------------------------ данные

        FpOptions Options() => new FpOptions
        {
            Scope = _rbSelected.Checked ? FpScope.Selected : _rbView.Checked ? FpScope.ActiveView : FpScope.Project,
            ByFamily = _cbFamily.Checked, ByType = _cbType.Checked, BySystem = _cbSystem.Checked,
            IncludeSystemFamilies = _cbSysFam.Checked, SystemParam = _cmbSysParam.Text.Trim()
        };

        void Reload()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                _groups = FamilyParamFiller.BuildGroups(_uidoc, Options());
                var o = Options();
                _grid.Columns[2].Visible = o.ByFamily;
                _grid.Columns[3].Visible = o.ByType;
                _grid.Columns[4].Visible = o.BySystem;
                _grid.Rows.Clear();
                var allParams = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);

                foreach (var g in _groups)
                {
                    int i = _grid.Rows.Add(false, g.Category, g.Family, g.Type, g.System.Length > 0 || !o.BySystem ? g.System : "<нет>", g.Ids.Count, NoParam, "");
                    var row = _grid.Rows[i];
                    row.Tag = g;
                    var cell = (DataGridViewComboBoxCell)row.Cells[6];
                    cell.Items.Add(NoParam);
                    foreach (var p in g.Params.Values.OrderBy(p => p.IsType).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        cell.Items.Add(p.Display);
                        allParams.Add(p.Display);
                    }
                    if (_s.Rows.TryGetValue(g.Key, out var mem) && g.Params.ContainsKey(mem.param))
                    {
                        cell.Value = mem.param;
                        row.Cells[7].Value = mem.value;
                    }
                }
                string keep = _cmbBulkParam.Text;
                _cmbBulkParam.Items.Clear();
                foreach (var p in allParams) _cmbBulkParam.Items.Add(p);
                _cmbBulkParam.Text = keep;
                Log($"Строк: {_groups.Count}, элементов: {_groups.Sum(g => g.Ids.Count)}.");
            }
            catch (Exception ex) { Log("Ошибка чтения модели: " + ex.Message); }
            finally { Cursor = Cursors.Default; UpdateCount(); }
        }

        void SaveRows()
        {
            _grid.EndEdit();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                if (!(r.Tag is FpGroup g)) continue;
                string p = r.Cells[6].Value as string;
                if (!string.IsNullOrEmpty(p)) _s.Rows[g.Key] = (p, Convert.ToString(r.Cells[7].Value) ?? "");
            }
        }

        void SaveSettings()
        {
            var o = Options();
            _s.Scope = (int)o.Scope;
            _s.ByFamily = o.ByFamily; _s.ByType = o.ByType; _s.BySystem = o.BySystem;
            _s.IncludeSystemFamilies = o.IncludeSystemFamilies; _s.SystemParam = o.SystemParam;
            _s.Nested = _cbNested.Checked; _s.OnlyEmpty = _cbOnlyEmpty.Checked;
            _s.Save();
        }

        void UpdateCount()
        {
            var rows = _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[0].Value is bool b && b).ToList();
            _lblRows.Text = $"Отмечено строк: {rows.Count}, элементов: {rows.Sum(r => ((FpGroup)r.Tag).Ids.Count)}";
        }

        void ApplyBulk()
        {
            _grid.EndEdit();
            string p = _cmbBulkParam.Text.Trim();
            if (p.Length == 0) { Log("Выберите параметр для массового назначения."); return; }
            int ok = 0, missing = 0;
            foreach (DataGridViewRow r in _grid.SelectedRows)
            {
                var g = (FpGroup)r.Tag;
                if (!g.Params.ContainsKey(p)) { missing++; continue; }
                r.Cells[6].Value = p;
                r.Cells[7].Value = _tbBulkValue.Text;
                r.Cells[0].Value = true;
                ok++;
            }
            Log($"Назначено строкам: {ok}" + (missing > 0 ? $"; у {missing} строк нет параметра «{p}»." : "."));
            UpdateCount();
        }

        void SetAll(bool on)
        {
            foreach (DataGridViewRow r in _grid.Rows) r.Cells[0].Value = on;
            UpdateCount();
        }

        // ------------------------------------------------------------ запуск

        void OnRun()
        {
            if (_running) { _cancel = true; _btnRun.Enabled = false; return; }
            _grid.EndEdit();

            var jobs = new List<FpJob>();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                if (!(r.Cells[0].Value is bool b && b)) continue;
                var g = (FpGroup)r.Tag;
                string p = r.Cells[6].Value as string;
                if (string.IsNullOrEmpty(p)) { Log($"Пропущена строка «{g.Category} {g.Family} {g.Type}»: не выбран параметр."); continue; }
                jobs.Add(new FpJob { Group = g, Param = g.Params[p], Value = Convert.ToString(r.Cells[7].Value) ?? "" });
            }
            if (jobs.Count == 0) { Log("Нет отмеченных строк с выбранным параметром."); return; }

            int empty = jobs.Count(j => j.Value.Length == 0);
            if (empty > 0 && MessageBox.Show(this, $"В {empty} строках значение пустое — параметр будет очищен. Продолжить?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SaveRows();
            SaveSettings();
            SetRunning(true);
            FpResult res = null;
            try
            {
                var doc = _uidoc.Document;
                using (var t = new DB.Transaction(doc, "Заполнение параметров семейств"))
                {
                    t.Start();
                    var fo = t.GetFailureHandlingOptions();
                    fo.SetFailuresPreprocessor(new WarningSwallower());
                    t.SetFailureHandlingOptions(fo);
                    res = FamilyParamFiller.Fill(doc, jobs, _cbNested.Checked, _cbOnlyEmpty.Checked, _cmbSysParam.Text.Trim(), this);
                    t.Commit();
                }
                Log($"Готово: записано {res.Set}" + (res.NestedSet > 0 ? $", во вложенных {res.NestedSet}" : "") +
                    $", без изменений {res.Same}" + (res.SkippedNotEmpty > 0 ? $", пропущено непустых {res.SkippedNotEmpty}" : "") +
                    $", ошибок {res.Errors.Count}.");
            }
            catch (OperationCanceledException) { Log("Остановлено пользователем. Изменения отменены."); }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally { SetRunning(false); }

            if (res != null && res.Errors.Count > 0)
                using (var ef = new FamilyParamErrorsForm(_uidoc, res.Errors)) ef.ShowDialog(this);
        }

        void SetRunning(bool on)
        {
            _running = on;
            _cancel = false;
            foreach (var c in _lockable) c.Enabled = !on;
            _btnRun.Enabled = true;
            _btnRun.Text = on ? "Стоп" : "Заполнить";
            if (!on) { _bar.Value = 0; _lblStatus.Text = ""; }
        }

        void Log(string text) => _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");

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
