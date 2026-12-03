using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using PipeType = Autodesk.Revit.DB.Plumbing.PipeType;
using PipingSystemType = Autodesk.Revit.DB.Plumbing.PipingSystemType;

namespace VKiPT.Utilities
{
    /// <summary>Правила автоизоляции: система · тип трубы · диаметр от–до → тип изоляции и толщина. Первое подходящее правило сверху.</summary>
    public class AutoInsulationForm : Form
    {
        const string AnyType = "<любой>", NoIns = "<без изоляции>";
        readonly DB.Document _doc;
        readonly List<PipeType> _pipeTypes;
        readonly List<string> _insTypes;
        readonly DataGridView _grid;
        readonly CheckBox _cbEnabled, _cbFittings, _cbUpdate;
        readonly ComboBox _cmbSizesType;
        public bool EnabledResult => _cbEnabled.Checked;
        public AutoInsRules Result { get; private set; }
        public bool ApplyExistingRequested { get; private set; }

        public AutoInsulationForm(DB.Document doc, bool enabled, string status)
        {
            _doc = doc;
            var rules = AutoInsRules.Load(doc);
            _pipeTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>().OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
            _insTypes = InsulationData.InsulationTypes(doc).Select(t => t.Name).OrderBy(n => n, NaturalComparer.Instance).ToList();
            var abbrevs = new DB.FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>()
                .Select(s => s.Abbreviation).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct().OrderBy(a => a, NaturalComparer.Instance).ToList();

            Text = "Автоизоляция труб — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(900, 600);

            var g1 = new GroupBox { Text = "Работа", Left = 8, Top = 6, Width = 884, Height = 104 };
            _cbEnabled = new CheckBox { Text = "Автоизоляция включена на этом компьютере", Left = 10, Top = 22, Width = 420, Checked = enabled };
            _cbFittings = new CheckBox { Text = "Также фитинги и арматура (по трубе, к которой подключены)", Left = 10, Top = 48, Width = 430, Checked = rules.Fittings };
            _cbUpdate = new CheckBox { Text = "Пересчитывать при смене диаметра, типа или системы трубы", Left = 450, Top = 48, Width = 420, Checked = rules.Update };
            var st = new Label { Text = status, Left = 450, Top = 24, Width = 424, ForeColor = SystemColors.GrayText };
            g1.Controls.Add(new Label
            {
                Text = "Новая труба получает изоляцию в той же операции, в которой проложена (Ctrl+Z отменяет вместе). Правила хранятся в модели — общие для всех; " +
                       "у коллег без плагина модель открывается без предупреждений.",
                Left = 10, Top = 72, Width = 864, Height = 30, ForeColor = SystemColors.GrayText
            });
            g1.Controls.AddRange(new Control[] { _cbEnabled, st, _cbFittings, _cbUpdate });
            Controls.Add(g1);

            var g2 = new GroupBox { Text = "Правила (срабатывает первое подходящее сверху — частные правила ставьте выше общих)", Left = 8, Top = 116, Width = 884, Height = 420 };
            _grid = new DataGridView
            {
                Left = 10, Top = 22, Width = 760, Height = 388, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Система", FillWeight = 16, ToolTipText = "Сокращения систем через «;»; пусто — любая. В модели: " + string.Join(", ", abbrevs) });
            var cType = new DataGridViewComboBoxColumn { HeaderText = "Тип трубы", FillWeight = 30, FlatStyle = FlatStyle.Flat };
            cType.Items.Add(AnyType); foreach (var t in _pipeTypes) cType.Items.Add(t.Name);
            _grid.Columns.Add(cType);
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ø от, мм", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ø до, мм", FillWeight = 10 });
            var cIns = new DataGridViewComboBoxColumn { HeaderText = "Тип изоляции", FillWeight = 30, FlatStyle = FlatStyle.Flat };
            cIns.Items.Add(NoIns); foreach (var n in _insTypes) cIns.Items.Add(n);
            _grid.Columns.Add(cIns);
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Толщина, мм", FillWeight = 12 });
            _grid.DataError += (o, e) => { e.ThrowException = false; };
            foreach (var r in rules.Rules) AddRow(r);
            g2.Controls.Add(_grid);

            int bx = 780, by = 22;
            Button Side(string text, Action a)
            {
                var b = new Button { Text = text, Left = bx, Top = by, Width = 94, Height = 30 };
                b.Click += (o, e) => { try { a(); } catch (Exception ex) { CrashLog.Write(ex, "автоизоляция: окно"); } };
                g2.Controls.Add(b); by += 36;
                return b;
            }
            Side("Добавить", () => AddRow(new AutoInsRule()));
            Side("Удалить", () => { if (_grid.CurrentRow != null) _grid.Rows.Remove(_grid.CurrentRow); });
            Side("▲ Выше", () => MoveRow(-1));
            Side("▼ Ниже", () => MoveRow(1));
            by += 12;
            g2.Controls.Add(new Label { Text = "Строки по диаметрам типа:", Left = bx, Top = by, Width = 96, Height = 32 });
            by += 34;
            _cmbSizesType = new ComboBox { Left = bx, Top = by, Width = 94, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 320 };
            foreach (var t in _pipeTypes) _cmbSizesType.Items.Add(t.Name);
            if (_cmbSizesType.Items.Count > 0) _cmbSizesType.SelectedIndex = 0;
            g2.Controls.Add(_cmbSizesType);
            by += 30;
            Side("Добавить", AddSizes);
            Controls.Add(g2);

            var apply = new Button { Text = "Применить к трубам без изоляции", Left = 8, Top = 552, Width = 250, Height = 32 };
            apply.Click += (o, e) => { if (Collect()) { ApplyExistingRequested = true; DialogResult = DialogResult.OK; Close(); } };
            var ok = new Button { Text = "Сохранить", Left = 706, Top = 552, Width = 90, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 802, Top = 552, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += (o, e) => { if (Collect()) { DialogResult = DialogResult.OK; Close(); } };
            Controls.AddRange(new Control[] { apply, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            FluentTheme.Apply(this);
        }

        static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        void AddRow(AutoInsRule r)
        {
            string type = string.IsNullOrWhiteSpace(r.PipeType) ? AnyType : r.PipeType;
            string ins = r.None ? NoIns : r.Insulation;
            var typeCol = (DataGridViewComboBoxColumn)_grid.Columns[1];
            var insCol = (DataGridViewComboBoxColumn)_grid.Columns[4];
            if (!typeCol.Items.Contains(type)) typeCol.Items.Add(type);       // тип из правил, которого нет в модели
            if (!insCol.Items.Contains(ins)) insCol.Items.Add(ins);
            _grid.Rows.Add(r.System, type, N(r.DMin), r.DMax >= 10000 ? "" : N(r.DMax), ins, r.ThickMm > 0 ? N(r.ThickMm) : "");
        }

        void MoveRow(int dir)
        {
            var row = _grid.CurrentRow;
            if (row == null) return;
            int i = row.Index, j = i + dir;
            if (j < 0 || j >= _grid.Rows.Count) return;
            _grid.Rows.RemoveAt(i);
            _grid.Rows.Insert(j, row);
            _grid.CurrentCell = _grid.Rows[j].Cells[0];
        }

        void AddSizes()
        {
            var pt = _pipeTypes.FirstOrDefault(t => t.Name == (_cmbSizesType.SelectedItem as string));
            if (pt == null) return;
            var sizes = AutoInsulation.PipeTypeSizes(_doc, pt);
            if (sizes.Count == 0) { MessageBox.Show(this, "У этого типа трубы не найдены диаметры в настройках трассировки.", Text); return; }
            foreach (var d in sizes) AddRow(new AutoInsRule { PipeType = pt.Name, DMin = d, DMax = d });
        }

        static double Num(object v, double def)
        {
            var s = (v as string ?? "").Trim().Replace(',', '.');
            return s.Length == 0 ? def : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : double.NaN;
        }

        bool Collect()
        {
            _grid.EndEdit();
            var res = new AutoInsRules { Fittings = _cbFittings.Checked, Update = _cbUpdate.Checked };
            foreach (DataGridViewRow row in _grid.Rows)
            {
                string type = row.Cells[1].Value as string ?? AnyType, ins = row.Cells[4].Value as string ?? NoIns;
                double dmin = Num(row.Cells[2].Value, 0), dmax = Num(row.Cells[3].Value, 10000), th = Num(row.Cells[5].Value, 0);
                if (double.IsNaN(dmin) || double.IsNaN(dmax) || double.IsNaN(th))
                { MessageBox.Show(this, $"Строка {row.Index + 1}: числа введены неверно.", Text); _grid.CurrentCell = row.Cells[2]; return false; }
                if (ins != NoIns && th <= 0)
                { MessageBox.Show(this, $"Строка {row.Index + 1}: укажите толщину изоляции.", Text); _grid.CurrentCell = row.Cells[5]; return false; }
                if (dmax < dmin) { var x = dmin; dmin = dmax; dmax = x; }
                res.Rules.Add(new AutoInsRule
                {
                    System = (row.Cells[0].Value as string ?? "").Trim(), PipeType = type == AnyType ? "" : type,
                    DMin = dmin, DMax = dmax, Insulation = ins == NoIns ? "" : ins, ThickMm = th
                });
            }
            Result = res;
            return true;
        }
    }
}
