using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using VKiPT.Utilities.Network;

namespace VKiPT.Utilities
{
    internal sealed class NetworkReportForm : Form
    {
        readonly NetworkSnapshot _snapshot;
        readonly DataGridView _grid;
        readonly CheckBox _filter;
        List<NetworkNode> _shown = new List<NetworkNode>();
        internal List<long> Picked { get; private set; } = new List<long>();
        static readonly string[] Headers = { "Группа", "ID элемента", "Категория", "Имя", "Порты", "Открытые", "Границы", "Не определено" };

        internal NetworkReportForm(NetworkSnapshot s)
        {
            _snapshot = s;
            Text = "Анализ сетей — Alpha";
            Font = new Font("Segoe UI", 9f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(980, 580);
            MinimumSize = new Size(420, 360);
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            var summary = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TabStop = false,
                Text = s.Scope + "\r\nЭлементов: " + s.Nodes.Count + "; групп: " + s.Groups +
                    "; связей: " + s.Edges + "; открытых концов: " + s.Nodes.Sum(n => n.Open) +
                    "; границ: " + s.Nodes.Sum(n => n.Boundary) + ".\r\n" +
                    (s.Incomplete ? "Неполные данные: группы предварительные. " : "") +
                    "Граф соседства, не расчёт потоков. Открытый конец может быть допустимым."
            };
            layout.Controls.Add(summary, 0, 0);
            _filter = new CheckBox { AutoSize = true, Text = "Только наблюдения", Margin = new Padding(4, 6, 4, 6) };
            layout.Controls.Add(_filter, 0, 1);
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill, ReadOnly = true, VirtualMode = true, RowHeadersVisible = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
            };
            int[] widths = { 70, 116, 150, 240, 76, 90, 84, 120 };
            for (int i = 0; i < Headers.Length; i++)
                _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Headers[i], Width = widths[i], SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.CellValueNeeded += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.RowIndex < _shown.Count && args.ColumnIndex >= 0 && args.ColumnIndex < Headers.Length)
                    args.Value = Cells(_shown[args.RowIndex])[args.ColumnIndex];
            };
            _grid.CellToolTipTextNeeded += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.RowIndex < _shown.Count && args.ColumnIndex >= 0 && args.ColumnIndex < Headers.Length)
                    args.ToolTipText = Convert.ToString(Cells(_shown[args.RowIndex])[args.ColumnIndex], CultureInfo.CurrentCulture);
            };
            layout.Controls.Add(_grid, 0, 2);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            var close = new Button { AutoSize = true, Text = "Закрыть", DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 32) };
            buttons.Controls.AddRange(new Control[] { MakeButton("Выделить элемент", () => Choose(false)),
                MakeButton("Выделить группу", () => Choose(true)), MakeButton("Возможные разрывы…", ShowGaps), MakeButton("Выгрузить Excel…", Export), close });
            layout.Controls.Add(buttons, 0, 3);
            CancelButton = close;
            _filter.CheckedChanged += (sender, args) => RefreshRows();
            RefreshRows();
            FluentTheme.Apply(this);
        }

        Button MakeButton(string title, Action action)
        {
            var b = new Button { AutoSize = true, Text = title, MinimumSize = new Size(100, 32) };
            b.Click += (sender, args) =>
            {
                try { action(); }
                catch (Exception ex) { CrashLog.Write(ex, "анализ сетей: окно"); MessageBox.Show(this, ex.Message, Text); }
            };
            return b;
        }

        static object[] Cells(NetworkNode n) => new object[] {
            n.Group, n.Id.ToString(CultureInfo.InvariantCulture), n.Category, n.Name, n.Ports, n.Open, n.Boundary, n.Unknown
        };

        void RefreshRows()
        {
            _grid.RowCount = 0;
            _shown = _snapshot.Nodes.Where(n => !_filter.Checked || n.Observation).OrderBy(n => n.Group).ThenBy(n => n.Id).ToList();
            _grid.RowCount = _shown.Count;
            _grid.ClearSelection();
        }

        void Choose(bool group)
        {
            int index = _grid.CurrentCell?.RowIndex ?? -1;
            if (index < 0 || index >= _shown.Count || _grid.SelectedRows.Count == 0)
            { MessageBox.Show(this, "Выберите строку.", Text); return; }
            var n = _shown[index];
            Picked = group ? _snapshot.Nodes.Where(x => x.Group == n.Group).Select(x => x.Id).ToList() : new List<long> { n.Id };
            DialogResult = DialogResult.OK;
            Close();
        }

        void ShowGaps()
        {
            if (_snapshot.Gaps == null) return;
            using (var dialog = new NetworkGapForm(_snapshot.Gaps, _snapshot.GapExcluded))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                Picked = dialog.Picked.ToList();
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        void Export()
        {
            using (var dialog = new SaveFileDialog { Filter = "Книга Excel (*.xlsx)|*.xlsx", FileName = "Анализ сетей.xlsx" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var summary = new XSheet { Name = "Сводка", Widths = new[] { 35.0, 100.0 } };
                summary.Add("Показатель", "Значение");
                summary.Add("Область", _snapshot.Scope);
                summary.Add("Элементов", _snapshot.Nodes.Count);
                summary.Add("Групп", _snapshot.Groups);
                summary.Add("Уникальных пар соседей", _snapshot.Edges);
                summary.Add("Открытых концов", _snapshot.Nodes.Sum(n => n.Open));
                summary.Add("Границ области", _snapshot.Nodes.Sum(n => n.Boundary));
                summary.Add("Неполные данные", _snapshot.Incomplete ? "Да" : "Нет");
                summary.Add("Ограничение", "Граф соседства, не гидравлическая связность. Открытые концы — наблюдения.");
                var nodes = new XSheet { Name = "Элементы", Widths = new[] { 10.0, 24, 25, 45, 12, 12, 12, 16 } };
                nodes.Add(Headers.Cast<object>().ToArray());
                foreach (var n in _snapshot.Nodes.OrderBy(n => n.Group).ThenBy(n => n.Id))
                {
                    var cells = Cells(n);
                    cells[1] = new XCell(cells[1], XlsxWriter.Text);
                    nodes.Add(cells);
                }
                var notes = new XSheet { Name = "Коннекторы", Widths = new[] { 24.0, 24, 80, 16, 16, 16 } };
                notes.Add("ID элемента", "Статус", "Описание", "X, мм (внутр.)", "Y, мм (внутр.)", "Z, мм (внутр.)");
                foreach (var n in _snapshot.Notes)
                    notes.Add(new XCell(n.Id.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text), n.State, n.Detail, n.X, n.Y, n.Z);
                var edges = new XSheet { Name = "Связи", Widths = new[] { 24.0, 24.0 } };
                edges.Add("ID A", "ID B");
                var ids = new HashSet<long>(_snapshot.Nodes.Select(n => n.Id));
                var pairs = new HashSet<Tuple<long, long>>();
                foreach (var n in _snapshot.Nodes)
                    foreach (long other in n.Links)
                        if (other != n.Id && ids.Contains(other)) pairs.Add(Tuple.Create(Math.Min(n.Id, other), Math.Max(n.Id, other)));
                foreach (var pair in pairs.OrderBy(p => p.Item1).ThenBy(p => p.Item2))
                    edges.Add(new XCell(pair.Item1.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text), new XCell(pair.Item2.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text));
                var gaps = new XSheet { Name = "Возможные разрывы", Widths = new[] {24.0,12,24,12,16,16,16,16,16} };
                gaps.Add("ID A","Порт A","ID B","Порт B","Зазор, мм","Смещение, мм","Угол, °","Варианты A","Варианты B");
                var result = _snapshot.Gaps;
                if (result != null)
                {
                    summary.Add("Поиск разрывов", result.Limited ? "Лимит превышен; список не сформирован" : "Кандидатов: " + result.Pairs.Count);
                    summary.Add("Торцов для поиска", result.Eligible);
                    summary.Add("Исключено из поиска", _snapshot.GapExcluded + result.Skipped);
                    summary.Add("Допуски поиска", "100 мм / 3 мм / 1 мм / 5°; только один тип системы, прямые трубы");
                    foreach (var p in result.Pairs)
                        gaps.Add(new XCell(p.A.Id.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text),p.A.Port,
                            new XCell(p.B.Id.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text),p.B.Port,
                            p.Distance,p.Offset,p.Angle,p.AlternativesA,p.AlternativesB);
                }
                XlsxWriter.Save(dialog.FileName, new List<XSheet> { summary, nodes, notes, edges, gaps });
            }
        }
    }
}
