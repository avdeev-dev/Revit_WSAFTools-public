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
    /// <summary>Окно проверки запотолочного пространства: потолки из связи, элементы над и под ними.</summary>
    public class AbCeilingForm : Form
    {
        class CatItem { public long Id; public string Name; public int Count; public override string ToString() => $"{Name}  ({Count})"; }

        readonly DB.Document _doc;
        readonly List<AbSource> _sources;          // [0] — основная модель
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<HlPattern> _patterns;

        ComboBox _cmbCeilLink, _cmbCeilCat, _cmbCeilWs, _cmbText, _cmbPattern, _cmbLabelMode, _cmbHeightFrom, _cmbFloorWs;
        NumericUpDown _nGap, _nCluster, _nDedupe, _nVertDeg;
        DataGridView _gridSrc;
        CheckedListBox _lbCats, _lbWs;
        TextBox _tbMask;
        Button _btnCeilColor, _btnCeilLevels;
        CheckBox _cbBelow, _cbAbove, _cbPaint, _cbPaintCeil, _cbDelete, _cbSkipVert, _cbVisible, _cbSpread, _cbLight;
        RadioButton _rbWholeView, _rbArea;
        readonly HashSet<string> _ceilLevelSel = new HashSet<string>();
        byte _cr = 150, _cg = 150, _cb = 150;

        public AbOptions Options { get; private set; }
        public List<AbSource> Sources => _sources;
        public AbSource CeilSource { get; private set; }

        public AbCeilingForm(DB.Document doc)
        {
            _doc = doc;
            _textTypes = SystemLegendService.TextTypes(doc);
            _patterns = FilterGraphicsService.Patterns(doc);
            var ls = LinkSettings.Load();
            _sources = new List<AbSource>
            {
                new AbSource { Key = ModelSource.HostKey, Name = "Основная модель — " + doc.Title, IsHost = true, Doc = doc,
                               Group = ls.AutoGroup(doc.Title) == LinkSettings.NoGroup ? "" : ls.AutoGroup(doc.Title),
                               Transforms = new List<DB.Transform> { DB.Transform.Identity } }
            };
            foreach (var li in LinkService.ReadLinks(doc, ls).Where(l => l.Loaded))
            {
                var d = li.Instances.Select(i => i.GetLinkDocument()).FirstOrDefault(x => x != null);
                _sources.Add(new AbSource
                {
                    Key = li.TypeName, Name = li.TypeName, Doc = d, Group = li.Group == LinkSettings.NoGroup ? "" : li.Group,
                    Transforms = li.Instances.Where(i => i.GetLinkDocument() != null).Select(i => i.GetTotalTransform()).ToList(),
                    InstanceIds = li.Instances.Where(i => i.GetLinkDocument() != null).Select(i => i.Id).ToList()
                });
            }
            var palette = CheckSettings.DefaultDisciplines();
            foreach (var s in _sources)
            {
                var p = palette.FirstOrDefault(x => x.Name == s.Group);
                (s.R, s.G, s.B) = p != null ? (p.R, p.G, p.B) : ((byte)255, (byte)128, (byte)0);
            }
            BuildUi();
            LoadSettings();
            FluentTheme.Apply(this);
        }

        // ============================================================ интерфейс

        void BuildUi()
        {
            Text = "Потолки и запотолочное пространство — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1000, 796);

            // --- 1. потолки
            var g1 = Group("1. Потолки: что считать потолком", 8, 6, 640, 150);
            Lbl(g1, "Связь:", 10, 26, 50);
            _cmbCeilLink = Combo(g1, 62, 22, 208);
            foreach (var s in _sources.Skip(1)) _cmbCeilLink.Items.Add(s.Name);
            Lbl(g1, "Категория:", 280, 26, 76);
            _cmbCeilCat = Combo(g1, 358, 22, 272);
            Lbl(g1, "Рабочий набор:", 10, 60, 100);
            _cmbCeilWs = Combo(g1, 112, 56, 340);
            _btnCeilLevels = new Button { Left = 466, Top = 55, Width = 164, Height = 26, Text = "Уровни: все…" };
            _btnCeilLevels.Click += (o, e) => PickCeilingLevels();
            g1.Controls.Add(_btnCeilLevels);
            g1.Controls.Add(new Label
            {
                Left = 10, Top = 92, Width = 620, Height = 46, ForeColor = SystemColors.GrayText,
                Text = "Потолки берутся из связи АР (категория — «Потолки» или «Перекрытия», если потолок сделан перекрытием). " +
                       "«Под потолком» — элемент ниже НИЖНЕЙ грани потолка там, где потолок сверху есть; " +
                       "«над потолком» — элемент выше него с зазором меньше заданного."
            });
            _cmbCeilLink.SelectedIndexChanged += (o, e) => LoadCeilCategories();
            _cmbCeilCat.SelectedIndexChanged += (o, e) => LoadCeilWorksets(null);

            // --- 2. что отмечать
            var g2 = Group("2. Что отмечать", 656, 6, 336, 150);
            _cbBelow = new CheckBox { Text = "Элементы ниже нижней грани потолка (под потолком)", Left = 10, Top = 22, Width = 316, Checked = true };
            _cbAbove = new CheckBox { Text = "Элементы над потолком с зазором меньше, мм:", Left = 10, Top = 48, Width = 240 };
            _nGap = new NumericUpDown { Left = 254, Top = 46, Width = 72, Minimum = 0, Maximum = 2000, Increment = 10, Value = 50 };
            g2.Controls.AddRange(new Control[] { _cbBelow, _cbAbove, _nGap });
            UiTips.New().SetToolTip(_nGap, "Элемент проходит над потолком: от верхней грани потолка до низа элемента. " +
                                           "0 — только элементы, которые потолок задевают.");
            _nGap.Enabled = false;
            _cbAbove.CheckedChanged += (o, e) => _nGap.Enabled = _cbAbove.Checked;
            g2.Controls.Add(new Label
            {
                Left = 10, Top = 78, Width = 316, Height = 62, ForeColor = SystemColors.GrayText,
                Text = "Элемент, который проходит над одним потолком и заходит под другой (коридор без потолка), " +
                       "показывается как «под потолком» — это и есть место, где трубу не спрятать."
            });

            // --- 3. источники
            var g3 = Group("3. Элементы: что проверяем и их цвет", 8, 164, 640, 266);
            _gridSrc = new DataGridView
            {
                Left = 10, Top = 24, Width = 620, Height = 200, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect, EditMode = DataGridViewEditMode.EditOnEnter
            };
            _gridSrc.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "✓", FillWeight = 7 });
            _gridSrc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Модель", ReadOnly = true, FillWeight = 55 });
            _gridSrc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Подпись (раздел)", FillWeight = 20 });
            _gridSrc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Цвет", ReadOnly = true, FillWeight = 18 });
            _gridSrc.CurrentCellDirtyStateChanged += (o, e) => { if (_gridSrc.IsCurrentCellDirty && _gridSrc.CurrentCell is DataGridViewCheckBoxCell) _gridSrc.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _gridSrc.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 3) return;
                var s = (AbSource)_gridSrc.Rows[e.RowIndex].Tag;
                using (var d = new ColorDialog { Color = Color.FromArgb(s.R, s.G, s.B), FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK) { s.R = d.Color.R; s.G = d.Color.G; s.B = d.Color.B; PaintRow(_gridSrc.Rows[e.RowIndex]); }
            };
            g3.Controls.Add(_gridSrc);
            _cbVisible = new CheckBox
            {
                Text = "Только элементы, видимые на этом виде (фильтры, категории, скрытые элементы, режим связей)",
                Left = 10, Top = 232, Width = 620, Checked = true
            };
            g3.Controls.Add(_cbVisible);

            var g4 = Group("Категории элементов", 656, 164, 336, 266);
            _lbCats = new CheckedListBox { Left = 10, Top = 24, Width = 316, Height = 194, CheckOnClick = true, IntegralHeight = false };
            foreach (var c in CategoryCatalog.Mep) _lbCats.Items.Add(c.Name, c.Default);
            g4.Controls.Add(_lbCats);
            _cbSkipVert = new CheckBox { Text = "Без вертикальных: наклон более, °", Left = 10, Top = 228, Width = 240 };
            _nVertDeg = new NumericUpDown { Left = 254, Top = 226, Width = 72, Minimum = 5, Maximum = 89, Value = 45 };
            g4.Controls.AddRange(new Control[] { _cbSkipVert, _nVertDeg });
            _cbSkipVert.CheckedChanged += (o, e) => _nVertDeg.Enabled = _cbSkipVert.Checked;

            // --- 4. рабочие наборы
            var g5 = Group("4. Рабочие наборы проверяемых элементов", 8, 438, 480, 180);
            _lbWs = new CheckedListBox { Left = 10, Top = 24, Width = 460, Height = 118, CheckOnClick = true, IntegralHeight = false };
            var all = new Button { Text = "Все", Left = 10, Top = 146, Width = 70, Height = 26 };
            var none = new Button { Text = "Снять", Left = 86, Top = 146, Width = 70, Height = 26 };
            all.Click += (o, e) => { for (int i = 0; i < _lbWs.Items.Count; i++) _lbWs.SetItemChecked(i, true); };
            none.Click += (o, e) => { for (int i = 0; i < _lbWs.Items.Count; i++) _lbWs.SetItemChecked(i, false); };
            g5.Controls.AddRange(new Control[] { _lbWs, all, none });

            // --- 5. марки
            var g6 = Group("5. Марки и отображение", 496, 438, 496, 180);
            Lbl(g6, "Подпись:", 10, 26, 100);
            _tbMask = new TextBox { Left = 112, Top = 22, Width = 170, Text = "{models} — {h} м" };
            g6.Controls.Add(_tbMask);
            g6.Controls.Add(new Label { Left = 288, Top = 26, Width = 200, ForeColor = SystemColors.GrayText, Text = "{models} {h} {cat} {id}" });
            Lbl(g6, "Текст:", 10, 58, 100);
            _cmbText = Combo(g6, 112, 54, 374);
            foreach (var t in _textTypes) _cmbText.Items.Add($"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)");
            Lbl(g6, "Марки:", 10, 90, 100);
            _cmbLabelMode = Combo(g6, 112, 86, 160);
            _cmbLabelMode.Items.AddRange(new object[] { "общая на группу", "по разделам", "по элементам" });
            _cmbLabelMode.SelectedIndex = 0;
            g6.Controls.Add(new Label { Left = 282, Top = 90, Width = 74, Text = "группа, мм:" });
            _nCluster = new NumericUpDown { Left = 358, Top = 86, Width = 64, Minimum = 0, Maximum = 100000, Increment = 500, Value = 2000, ThousandsSeparator = true };
            UiTips.New().SetToolTip(_nCluster, "Участки элементов ближе этого расстояния подписываются вместе; 0 — одна марка на потолок.");
            g6.Controls.Add(_nCluster);
            g6.Controls.Add(new Label { Left = 10, Top = 122, Width = 200, Text = "Не повторять марки ближе, мм:" });
            _nDedupe = new NumericUpDown { Left = 214, Top = 118, Width = 74, Minimum = 0, Maximum = 100000, Increment = 500, Value = 5000 };
            g6.Controls.Add(_nDedupe);
            _cbSpread = new CheckBox { Text = "Раздвигать марки", Left = 300, Top = 119, Width = 186, Checked = true };
            g6.Controls.Add(_cbSpread);
            _cbLight = new CheckBox { Text = "Облегчённая графика для печати и DWG", Left = 10, Top = 150, Width = 320, Checked = true };
            g6.Controls.Add(_cbLight);

            // --- 6. потолок на плане и отметки
            var g7 = Group("6. Потолок на плане, отметки элементов", 8, 626, 984, 116);
            Lbl(g7, "Цвет потолка / штриховка:", 10, 26, 160);
            _btnCeilColor = new Button { Left = 174, Top = 21, Width = 90, Height = 26, FlatStyle = FlatStyle.Flat };
            _btnCeilColor.Click += (o, e) =>
            {
                using (var d = new ColorDialog { Color = Color.FromArgb(_cr, _cg, _cb), FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK) { _cr = d.Color.R; _cg = d.Color.G; _cb = d.Color.B; PaintCeilButton(); }
            };
            _cmbPattern = Combo(g7, 270, 22, 220);
            foreach (var p in _patterns) _cmbPattern.Items.Add(p.ToString());
            g7.Controls.Add(_btnCeilColor);
            _cbPaintCeil = new CheckBox { Text = "Закрашивать потолок", Left = 500, Top = 24, Width = 170, Checked = true };
            _cbPaint = new CheckBox { Text = "Подкрашивать участки цветами моделей", Left = 674, Top = 24, Width = 300, Checked = true };
            g7.Controls.AddRange(new Control[] { _cbPaintCeil, _cbPaint });
            Lbl(g7, "Отметка элементов:", 10, 60, 130);
            _cmbHeightFrom = new ComboBox { Left = 142, Top = 56, Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbHeightFrom.Items.AddRange(new object[] { "от уровня", "от перекрытия АР под элементом (нет перекрытия — от уровня)", "только от перекрытия АР (нет перекрытия — «?»)" });
            _cmbHeightFrom.SelectedIndex = 0;
            _cmbFloorWs = new ComboBox { Left = 744, Top = 56, Width = 230, DropDownStyle = ComboBoxStyle.DropDown, Text = "2_Архитектуры" };
            try
            {
                var wsNames = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.RevitLinkInstance li in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.RevitLinkInstance)))
                {
                    var ld = li.GetLinkDocument();
                    if (ld == null || !ld.IsWorkshared) continue;
                    foreach (var w in new DB.FilteredWorksetCollector(ld).OfKind(DB.WorksetKind.UserWorkset)) wsNames.Add(w.Name);
                }
                foreach (var w in wsNames) _cmbFloorWs.Items.Add(w);
            }
            catch { }
            g7.Controls.Add(new Label { Left = 572, Top = 60, Width = 170, Text = "рабочий набор перекрытий:" });
            _cmbFloorWs.Enabled = false;
            _cmbHeightFrom.SelectedIndexChanged += (o, e) => _cmbFloorWs.Enabled = _cmbHeightFrom.SelectedIndex > 0;
            _cbDelete = new CheckBox { Text = "Удалить прежние метки", Left = 674, Top = 58, Width = 200, Checked = true };
            g7.Controls.AddRange(new Control[] { _cmbHeightFrom, _cmbFloorWs, _cbDelete });

            var areaPanel = new Panel { Left = 10, Top = 84, Width = 660, Height = 24 };
            areaPanel.Controls.Add(new Label { Text = "Область проверки:", Left = 0, Top = 4, Width = 110 });
            _rbWholeView = new RadioButton { Text = "весь вид", Left = 112, Top = 2, Width = 90, Checked = true };
            _rbArea = new RadioButton { Text = "рамкой на плане", Left = 206, Top = 2, Width = 160 };
            areaPanel.Controls.AddRange(new Control[] { _rbWholeView, _rbArea });
            g7.Controls.Add(areaPanel);
            UiTips.New().SetToolTip(_rbArea, "После «Проверить» выделите прямоугольник на плане: проверяются потолки, задeтые рамкой; " +
                                           "прежние метки удаляются только внутри рамки.");
            g7.Controls.Add(new Label
            {
                Left = 700, Top = 84, Width = 274, Height = 20, ForeColor = SystemColors.GrayText,
                Text = "Марки — на текущем виде."
            });
            PaintCeilButton();

            var ok = new Button { Text = "Проверить", Left = 776, Top = 752, Width = 120, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 902, Top = 752, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(new Label
            {
                Left = 8, Top = 748, Width = 756, Height = 40, ForeColor = SystemColors.GrayText,
                Text = "Элементы связей нельзя перекрасить через API, поэтому на плане рисуются области: потолок — её цветом, " +
                       "участки под потолком — цветом модели, над потолком — красным. Марки ставятся на текущем виде."
            });

            foreach (var s in _sources)
            {
                int i = _gridSrc.Rows.Add(true, s.Name, s.Group, "");
                _gridSrc.Rows[i].Tag = s;
                PaintRow(_gridSrc.Rows[i]);
            }
        }

        void PaintRow(DataGridViewRow r)
        {
            var s = (AbSource)r.Tag;
            var c = Color.FromArgb(s.R, s.G, s.B);
            r.Cells[3].Style.BackColor = r.Cells[3].Style.SelectionBackColor = c;
            r.Cells[3].Value = $"{s.R},{s.G},{s.B}";
            r.Cells[3].Style.ForeColor = r.Cells[3].Style.SelectionForeColor = (s.R * 299 + s.G * 587 + s.B * 114) / 1000 > 140 ? Color.Black : Color.White;
        }

        void PaintCeilButton()
        {
            _btnCeilColor.BackColor = Color.FromArgb(_cr, _cg, _cb);
            _btnCeilColor.ForeColor = (_cr * 299 + _cg * 587 + _cb * 114) / 1000 > 140 ? Color.Black : Color.White;
            _btnCeilColor.Text = $"{_cr},{_cg},{_cb}";
        }

        // ============================================================ потолки

        AbSource CeilSourceSel => _cmbCeilLink.SelectedIndex >= 0 ? _sources[_cmbCeilLink.SelectedIndex + 1] : null;

        const string AllWs = "<все рабочие наборы>";

        void LoadCeilCategories(string preferName = null)
        {
            _cmbCeilCat.Items.Clear();
            var t = CeilSourceSel;
            if (t?.Doc == null) { LoadCeilWorksets(null); return; }
            Cursor = Cursors.WaitCursor;
            var list = AbCeilingService.CeilingCategories(t.Doc);
            Cursor = Cursors.Default;
            foreach (var c in list) _cmbCeilCat.Items.Add(new CatItem { Id = c.id, Name = c.name, Count = c.count });
            int i = preferName != null ? list.FindIndex(c => c.name == preferName) : -1;
            if (i < 0) i = list.FindIndex(c => c.id == (long)DB.BuiltInCategory.OST_Ceilings);
            if (i < 0) i = list.FindIndex(c => c.id == (long)DB.BuiltInCategory.OST_Floors);
            if (list.Count > 0) _cmbCeilCat.SelectedIndex = Math.Max(0, i);
            LoadCeilWorksets(null);
        }

        static string WsName(ComboBox c)
        {
            if (c.SelectedIndex <= 0) return "";
            string it = (string)c.SelectedItem;
            int p = it.LastIndexOf("  (", StringComparison.Ordinal);
            return p > 0 ? it.Substring(0, p) : it;
        }

        void LoadCeilWorksets(string prefer)
        {
            string keep = prefer ?? (_cmbCeilWs.SelectedItem as string);
            _cmbCeilWs.Items.Clear();
            _cmbCeilWs.Items.Add(AllWs);
            if (CeilSourceSel?.Doc != null && _cmbCeilCat.SelectedItem is CatItem cat)
                foreach (var (name, count) in AbCeilingService.TargetWorksets(CeilSourceSel.Doc, cat.Id))
                    _cmbCeilWs.Items.Add($"{name}  ({count})");
            int i = -1;
            if (!string.IsNullOrEmpty(keep))
                for (int k = 1; k < _cmbCeilWs.Items.Count; k++)
                {
                    string it = (string)_cmbCeilWs.Items[k];
                    if (it == keep || it.StartsWith(keep + "  (")) { i = k; break; }
                }
            _cmbCeilWs.SelectedIndex = Math.Max(0, i);
        }

        void UpdateCeilLevelsButton() =>
            _btnCeilLevels.Text = _ceilLevelSel.Count == 0 ? "Уровни: все…" : $"Уровней: {_ceilLevelSel.Count}…";

        void PickCeilingLevels()
        {
            var levels = AbCeilingService.LevelList(CeilSourceSel?.Doc);
            if (levels.Count == 0) { MessageBox.Show(this, "В выбранной связи нет уровней.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var f = new Form
            {
                Text = "Уровни потолков", Font = Font, FormBorderStyle = FormBorderStyle.Sizable, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(440, 460), ShowInTaskbar = false
            })
            {
                var hint = new Label { Left = 8, Top = 8, Width = 424, Height = 36, ForeColor = SystemColors.GrayText,
                    Text = "Проверяются только потолки отмеченных уровней. Ничего не отмечено — все уровни.",
                    Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                var list = new CheckedListBox { Left = 8, Top = 48, Width = 424, Height = 362, CheckOnClick = true, IntegralHeight = false,
                    Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom };
                var rev = levels.AsEnumerable().Reverse().ToList();
                foreach (var (name, mm) in rev) list.Items.Add($"{name}   ({mm:0} мм)", _ceilLevelSel.Contains(name));
                var all = new Button { Text = "Все", Left = 8, Top = 420, Width = 70, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var none = new Button { Text = "Снять", Left = 84, Top = 420, Width = 70, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var ok = new Button { Text = "ОК", Left = 256, Top = 420, Width = 84, Height = 30, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var cancel = new Button { Text = "Отмена", Left = 348, Top = 420, Width = 84, Height = 30, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                all.Click += (o, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
                none.Click += (o, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
                f.Controls.AddRange(new Control[] { hint, list, all, none, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(this) != DialogResult.OK) return;
                _ceilLevelSel.Clear();
                for (int i = 0; i < list.Items.Count; i++) if (list.GetItemChecked(i)) _ceilLevelSel.Add(rev[i].name);
                if (_ceilLevelSel.Count == rev.Count) _ceilLevelSel.Clear();
                UpdateCeilLevelsButton();
            }
        }

        // ============================================================ рабочие наборы элементов

        void LoadWorksets(HashSet<string> excluded)
        {
            var keep = excluded ?? new HashSet<string>(_lbWs.Items.Cast<string>().Where((x, i) => !_lbWs.GetItemChecked(i)));
            var docs = _sources.Select(s => s.Doc).ToList();
            _lbWs.Items.Clear();
            foreach (var n in AbCeilingService.WorksetNames(docs)) _lbWs.Items.Add(n, !keep.Contains(n));
            if (_lbWs.Items.Count == 0) _lbWs.Items.Add("(модели без рабочих наборов)", true);
        }

        // ============================================================ готово

        void OnOk(object sender, EventArgs e)
        {
            _gridSrc.EndEdit();
            if (CeilSourceSel == null || !(_cmbCeilCat.SelectedItem is CatItem cat))
            { Warn("Выберите связь и категорию потолков."); return; }
            if (!_cbBelow.Checked && !_cbAbove.Checked)
            { Warn("Отметьте, что искать: элементы под потолком и/или над потолком."); return; }
            foreach (DataGridViewRow r in _gridSrc.Rows)
            {
                var s = (AbSource)r.Tag;
                s.Use = r.Cells[0].Value is bool b && b;
                s.Group = (Convert.ToString(r.Cells[2].Value) ?? "").Trim();
            }
            if (!_sources.Any(s => s.Use)) { Warn("Отметьте модели с проверяемыми элементами."); return; }
            var cats = CategoryCatalog.Mep.Where((c, i) => _lbCats.GetItemChecked(i)).Select(c => c.Cat).ToList();
            if (cats.Count == 0) { Warn("Отметьте категории элементов."); return; }
            if (_cmbText.SelectedIndex < 0) { Warn("Выберите тип текста для марок."); return; }

            CeilSource = CeilSourceSel;
            Options = new AbOptions
            {
                CeilingLink = CeilSource.Key, CeilingCategoryId = cat.Id, CeilingWorkset = WsName(_cmbCeilWs),
                CeilingLevels = new HashSet<string>(_ceilLevelSel),
                ShowBelow = _cbBelow.Checked, ShowAbove = _cbAbove.Checked, GapMm = (double)_nGap.Value,
                Categories = cats,
                ExcludedWorksets = new HashSet<string>(_lbWs.Items.Cast<string>().Where((x, i) => !_lbWs.GetItemChecked(i))),
                SkipVertical = _cbSkipVert.Checked, VerticalDeg = (double)_nVertDeg.Value,
                VisibleOnly = _cbVisible.Checked,
                LabelMask = _tbMask.Text.Trim(), TextTypeId = _textTypes[_cmbText.SelectedIndex].Id,
                PaintElements = _cbPaint.Checked, PaintCeiling = _cbPaintCeil.Checked, DeleteOld = _cbDelete.Checked,
                CeilR = _cr, CeilG = _cg, CeilB = _cb,
                CeilPattern = _cmbPattern.SelectedIndex >= 0 && !_patterns[_cmbPattern.SelectedIndex].Solid ? _patterns[_cmbPattern.SelectedIndex].Name : "",
                LabelMode = Math.Max(0, _cmbLabelMode.SelectedIndex),
                ClusterMm = (double)_nCluster.Value, DedupeMm = (double)_nDedupe.Value,
                SpreadLabels = _cbSpread.Checked, LightGraphics = _cbLight.Checked,
                HeightFrom = Math.Max(0, _cmbHeightFrom.SelectedIndex), FloorWorkset = _cmbFloorWs.Text.Trim(),
                AreaMode = _rbArea.Checked
            };
            SaveSettings(cat.Name);
            DialogResult = DialogResult.OK;
            Close();
        }

        // ============================================================ настройки

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                               "VKiPT_Utilities", "above_ceiling.ini");

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            var src = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p[0] == "Src" && p.Length >= 7) src[p[1]] = p;
                        else if (p.Length >= 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;

            foreach (DataGridViewRow r in _gridSrc.Rows)
            {
                var s = (AbSource)r.Tag;
                if (!src.TryGetValue(s.Key, out var p)) continue;
                r.Cells[0].Value = p[2] == "1";
                if (p[3].Length > 0) r.Cells[2].Value = p[3];
                if (byte.TryParse(p[4], out var R) && byte.TryParse(p[5], out var G) && byte.TryParse(p[6], out var B)) { s.R = R; s.G = G; s.B = B; PaintRow(r); }
            }
            // потолки: сохранённая связь или первая связь АР
            int ti = _sources.Skip(1).ToList().FindIndex(s => s.Key == S("CeilLink", ""));
            if (ti < 0) ti = _sources.Skip(1).ToList().FindIndex(s => s.Group == "АР");
            if (_cmbCeilLink.Items.Count > 0) { _cmbCeilLink.SelectedIndex = Math.Max(0, ti); LoadCeilCategories(S("CeilCat", null)); }
            _ceilLevelSel.Clear();
            foreach (var n in S("CeilLevels", "").Split('|').Where(x => x.Length > 0)) _ceilLevelSel.Add(n);
            UpdateCeilLevelsButton();
            LoadCeilWorksets(S("CeilWs", ""));

            _cbBelow.Checked = S("Below", "1") == "1";
            _cbAbove.Checked = S("Above", "0") == "1";
            _nGap.Enabled = _cbAbove.Checked;
            if (decimal.TryParse(S("Gap", "50"), NumberStyles.Float, CultureInfo.InvariantCulture, out var gap))
                _nGap.Value = Math.Max(_nGap.Minimum, Math.Min(_nGap.Maximum, gap));

            var catsSaved = S("Cats", null);
            if (catsSaved != null)
            {
                var set = new HashSet<string>(catsSaved.Split('|'));
                for (int i = 0; i < CategoryCatalog.Mep.Length; i++) _lbCats.SetItemChecked(i, set.Contains(CategoryCatalog.Mep[i].Cat.ToString()));
            }
            LoadWorksets(new HashSet<string>(S("WsOff", "").Split('|').Where(x => x.Length > 0)));
            _cbSkipVert.Checked = S("SkipVert", "0") == "1";
            _nVertDeg.Enabled = _cbSkipVert.Checked;
            if (decimal.TryParse(S("VertDeg", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var vd))
                _nVertDeg.Value = Math.Max(_nVertDeg.Minimum, Math.Min(_nVertDeg.Maximum, vd));
            _cbVisible.Checked = S("VisibleOnly", "1") == "1";
            _tbMask.Text = S("Mask", _tbMask.Text);
            int bestText = _textTypes.Select((t, i) => (i, dd: Math.Abs(SystemLegendService.TextSizeMm(t) - 2.5))).OrderBy(x => x.dd).Select(x => x.i).DefaultIfEmpty(-1).First();
            int savedText = _textTypes.FindIndex(t => t.Name == S("Text", "\u0001"));
            if (_cmbText.Items.Count > 0) _cmbText.SelectedIndex = savedText >= 0 ? savedText : Math.Max(0, bestText);
            _cmbLabelMode.SelectedIndex = int.TryParse(S("LabelMode", "0"), out int lm) ? Math.Max(0, Math.Min(2, lm)) : 0;
            if (decimal.TryParse(S("Cluster", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var cm))
                _nCluster.Value = Math.Max(_nCluster.Minimum, Math.Min(_nCluster.Maximum, cm));
            if (decimal.TryParse(S("Dedupe", "5000"), NumberStyles.Float, CultureInfo.InvariantCulture, out var dd))
                _nDedupe.Value = Math.Max(_nDedupe.Minimum, Math.Min(_nDedupe.Maximum, dd));
            _cbSpread.Checked = S("Spread", "1") == "1";
            _cbLight.Checked = S("Light", "1") == "1";
            _cbPaint.Checked = S("Paint", "1") == "1";
            _cbPaintCeil.Checked = S("PaintCeil", "1") == "1";
            _cbDelete.Checked = S("Delete", "1") == "1";
            var cc = S("CeilColor", "150,150,150").Split(',');
            if (cc.Length == 3 && byte.TryParse(cc[0], out _cr) && byte.TryParse(cc[1], out _cg) && byte.TryParse(cc[2], out _cb)) PaintCeilButton();
            int pi = _patterns.FindIndex(p => !p.Solid && p.Name == S("CeilPattern", "\u0001"));
            if (pi < 0) pi = _patterns.FindIndex(p => !p.Solid && !p.Model);
            if (_cmbPattern.Items.Count > 0) _cmbPattern.SelectedIndex = Math.Max(0, pi);
            int.TryParse(S("HeightFrom", "0"), out int hf);
            _cmbHeightFrom.SelectedIndex = Math.Max(0, Math.Min(2, hf));
            _cmbFloorWs.Text = S("FloorWs", "2_Архитектуры");
            (S("AreaMode", "0") == "1" ? _rbArea : _rbWholeView).Checked = true;
        }

        void SaveSettings(string catName)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ');
                var o = Options;
                var sb = new StringBuilder();
                sb.AppendLine("CeilLink\t" + T(o.CeilingLink));
                sb.AppendLine("CeilCat\t" + T(catName));
                sb.AppendLine("CeilWs\t" + T(o.CeilingWorkset));
                sb.AppendLine("CeilLevels\t" + T(string.Join("|", o.CeilingLevels)));
                sb.AppendLine("Below\t" + (o.ShowBelow ? 1 : 0));
                sb.AppendLine("Above\t" + (o.ShowAbove ? 1 : 0));
                sb.AppendLine("Gap\t" + o.GapMm.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Cats\t" + string.Join("|", o.Categories));
                sb.AppendLine("WsOff\t" + T(string.Join("|", o.ExcludedWorksets)));
                sb.AppendLine("SkipVert\t" + (o.SkipVertical ? 1 : 0));
                sb.AppendLine("VertDeg\t" + o.VerticalDeg.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("VisibleOnly\t" + (o.VisibleOnly ? 1 : 0));
                sb.AppendLine("Mask\t" + T(o.LabelMask));
                sb.AppendLine("Text\t" + T(_textTypes[_cmbText.SelectedIndex].Name));
                sb.AppendLine("LabelMode\t" + o.LabelMode);
                sb.AppendLine("Cluster\t" + o.ClusterMm.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Dedupe\t" + o.DedupeMm.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Spread\t" + (o.SpreadLabels ? 1 : 0));
                sb.AppendLine("Light\t" + (o.LightGraphics ? 1 : 0));
                sb.AppendLine("Paint\t" + (o.PaintElements ? 1 : 0));
                sb.AppendLine("PaintCeil\t" + (o.PaintCeiling ? 1 : 0));
                sb.AppendLine("Delete\t" + (o.DeleteOld ? 1 : 0));
                sb.AppendLine($"CeilColor\t{o.CeilR},{o.CeilG},{o.CeilB}");
                sb.AppendLine("CeilPattern\t" + T(o.CeilPattern));
                sb.AppendLine("HeightFrom\t" + o.HeightFrom);
                sb.AppendLine("FloorWs\t" + T(o.FloorWorkset));
                sb.AppendLine("AreaMode\t" + (o.AreaMode ? 1 : 0));
                foreach (var s in _sources) sb.AppendLine($"Src\t{T(s.Key)}\t{(s.Use ? 1 : 0)}\t{T(s.Group)}\t{s.R}\t{s.G}\t{s.B}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ============================================================ вспомогательное

        void Warn(string t) => MessageBox.Show(this, t, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        GroupBox Group(string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            Controls.Add(g);
            return g;
        }

        static void Lbl(Control p, string text, int x, int y, int w) =>
            p.Controls.Add(new Label { Text = text, Left = x, Top = y, Width = w, AutoEllipsis = true });

        static ComboBox Combo(Control p, int x, int y, int w)
        {
            var c = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
            p.Controls.Add(c);
            return c;
        }
    }
}
