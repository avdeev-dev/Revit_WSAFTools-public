using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>«Фильтры видов»: связи и категории, 10 быстрых кнопок, создание фильтров.</summary>
    public class VfForm : Form
    {
        const string Solid = "<Сплошная заливка>";
        readonly UIApplication _app;
        readonly UIDocument _uidoc;
        readonly DB.Document _doc;
        readonly LinkSettings _ls;
        readonly List<LinkInfo> _links;
        readonly List<HlPattern> _patterns;
        readonly VfPreset[] _presets;
        readonly List<(long id, string name)> _allCats;
        readonly List<DB.View> _views;
        readonly HashSet<long> _viewSel = new HashSet<long>();

        DataGridView _gLinks, _gCats, _gPresets;
        ComboBox _cmbAddCat;
        TextBox _tbLog;

        // создание фильтра
        RadioButton _rbByCat, _rbByWs, _rbActive, _rbViews;
        ComboBox _cmbCat, _cmbFam, _cmbType, _cmbParam, _cmbOp, _cmbVal, _cmbWs, _cmbPat, _cmbGroupVal, _cmbSetVal;
        CheckBox _cbParam, _cbHalf, _cbLines, _cbOnly, _cbViewParams, _cbHide;
        NumericUpDown _nTransp;
        TextBox _tbMask, _tbGroupParam, _tbSetParam;
        Button _btnColor, _btnViews;
        CheckedListBox _lbWsCats;
        byte _fr = 255, _fg = 0, _fb = 0;
        SortedDictionary<string, SortedSet<string>> _famTypes = new SortedDictionary<string, SortedSet<string>>();

        public VfForm(UIApplication app, int openPreset = -1)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _app = app;
            _uidoc = app.ActiveUIDocument;
            _doc = _uidoc.Document;
            _ls = LinkSettings.Load();
            _links = LinkService.ReadLinks(_doc, _ls);
            _patterns = FilterGraphicsService.Patterns(_doc);
            _presets = VfStore.Load();
            _views = ViewPicker.GraphicViews(_doc, true);
            _allCats = new List<(long, string)>();
            foreach (DB.Category c in _doc.Settings.Categories)
                if (c.Parent == null && (c.CategoryType == DB.CategoryType.Model || c.CategoryType == DB.CategoryType.Annotation) && !c.IsTagCategory && c.get_AllowsVisibilityControl(_doc.ActiveView))
                    _allCats.Add((c.Id.Value, c.Name));
            _allCats = _allCats.OrderBy(c => c.name, StringComparer.CurrentCultureIgnoreCase).ToList();
            BuildUi(openPreset);
            FluentTheme.Apply(this);
        }

        void BuildUi(int openPreset)
        {
            Text = "Фильтры видов — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1040, 720);

            var tabs = new TabControl { Left = 8, Top = 8, Width = 1024, Height = 600 };
            var t1 = new TabPage("Связи и категории"); var t2 = new TabPage("Быстрые кнопки"); var t3 = new TabPage("Создать фильтр");
            tabs.TabPages.AddRange(new[] { t1, t2, t3 });
            Controls.Add(tabs);
            BuildTab1(t1); BuildTab2(t2); BuildTab3(t3);
            if (openPreset >= 0) { tabs.SelectedTab = t2; _gPresets.CurrentCell = _gPresets.Rows[openPreset].Cells[1]; }

            _tbLog = new TextBox { Left = 8, Top = 614, Width = 924, Height = 98, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
            var close = new Button { Text = "Закрыть", Left = 942, Top = 682, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { _tbLog, close });
            CancelButton = close;
            Log($"Активный вид: «{_doc.ActiveView?.Name}». Связей: {_links.Count}.");
        }

        // ============================================================ вкладка 1: связи и категории

        DataGridView MakeGraphicGrid(int x, int y, int w, int h, string firstCol, string secondCol)
        {
            var g = new DataGridView
            {
                Left = x, Top = y, Width = w, Height = h, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect, EditMode = DataGridViewEditMode.EditOnEnter
            };
            g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "✓", FillWeight = 5 });
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = firstCol, ReadOnly = true, FillWeight = 30 });
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = secondCol, ReadOnly = true, FillWeight = 8, Visible = secondCol != null });
            g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Видна", FillWeight = 7 });
            g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Полутон", FillWeight = 8 });
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Прозр., %", FillWeight = 8 });
            g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Заливка", FillWeight = 7 });
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Цвет", ReadOnly = true, FillWeight = 9 });
            var pc = new DataGridViewComboBoxColumn { HeaderText = "Штриховка", FillWeight = 16, FlatStyle = FlatStyle.Flat };
            pc.Items.Add(Solid);
            foreach (var p in _patterns.Where(p => !p.Solid)) pc.Items.Add(p.Name);
            g.Columns.Add(pc);
            g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Линии", FillWeight = 7 });
            g.DataError += (o, e) => { e.ThrowException = false; };
            g.CurrentCellDirtyStateChanged += (o, e) => { if (g.IsCurrentCellDirty && g.CurrentCell is DataGridViewCheckBoxCell) g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            g.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 7) return;
                var gr = (VfGraphic)g.Rows[e.RowIndex].Tag;
                using (var d = new ColorDialog { Color = Color.FromArgb(gr.R, gr.G, gr.B), FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        gr.R = d.Color.R; gr.G = d.Color.G; gr.B = d.Color.B;
                        g.Rows[e.RowIndex].Cells[6].Value = true;
                        PaintColor(g.Rows[e.RowIndex]);
                    }
            };
            return g;
        }

        void SetRow(DataGridViewRow r, VfGraphic gr, bool use)
        {
            r.Tag = gr;
            r.Cells[0].Value = use;
            r.Cells[3].Value = gr.Visible; r.Cells[4].Value = gr.Halftone; r.Cells[5].Value = gr.Transparency.ToString();
            r.Cells[6].Value = gr.UseColor; r.Cells[8].Value = string.IsNullOrEmpty(gr.Pattern) ? Solid : gr.Pattern; r.Cells[9].Value = gr.Lines;
            PaintColor(r);
        }

        void PaintColor(DataGridViewRow r)
        {
            var gr = (VfGraphic)r.Tag;
            var c = Color.FromArgb(gr.R, gr.G, gr.B);
            r.Cells[7].Style.BackColor = r.Cells[7].Style.SelectionBackColor = c;
            r.Cells[7].Style.ForeColor = r.Cells[7].Style.SelectionForeColor = (gr.R * 299 + gr.G * 587 + gr.B * 114) / 1000 > 140 ? Color.Black : Color.White;
            r.Cells[7].Value = $"{gr.R},{gr.G},{gr.B}";
        }

        static bool B(object v) => v is bool b && b;

        VfGraphic ReadRow(DataGridViewRow r)
        {
            var t = (VfGraphic)r.Tag;
            int tr = int.TryParse(Convert.ToString(r.Cells[5].Value), out int x) ? Math.Max(0, Math.Min(100, x)) : 0;
            string pat = Convert.ToString(r.Cells[8].Value);
            return new VfGraphic
            {
                Visible = B(r.Cells[3].Value), Halftone = B(r.Cells[4].Value), Transparency = tr, UseColor = B(r.Cells[6].Value),
                R = t.R, G = t.G, B = t.B, Pattern = pat == Solid ? "" : pat ?? "", Lines = B(r.Cells[9].Value)
            };
        }

        void BuildTab1(Control page)
        {
            page.Controls.Add(new Label { Left = 10, Top = 8, Width = 990, Text = "Связи целиком (отметьте ✓ строки, которые нужно применить):", Font = new Font(Font, FontStyle.Bold) });
            _gLinks = MakeGraphicGrid(10, 30, 994, 210, "Связь", "Раздел");
            foreach (var l in _links)
            {
                int i = _gLinks.Rows.Add(false, l.TypeName + (l.Loaded ? "" : "  (выгружена)"), l.Group);
                _gLinks.Rows[i].Cells[1].Tag = l;
                SetRow(_gLinks.Rows[i], new VfGraphic(), false);
            }
            page.Controls.Add(_gLinks);

            page.Controls.Add(new Label { Left = 10, Top = 250, Width = 990, Font = new Font(Font, FontStyle.Bold),
                Text = "Категории на виде (оси, стены…): действуют на связи «По основному виду» и на основную модель" });
            _gCats = MakeGraphicGrid(10, 272, 994, 230, "Категория", null);
            page.Controls.Add(_gCats);

            _cmbAddCat = new ComboBox { Left = 10, Top = 510, Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var c in _allCats) _cmbAddCat.Items.Add(c.name);
            var add = new Button { Text = "Добавить категорию", Left = 316, Top = 509, Width = 150, Height = 26 };
            var del = new Button { Text = "Удалить строку", Left = 472, Top = 509, Width = 130, Height = 26 };
            var apply = new Button { Text = "Применить к активному виду", Left = 794, Top = 506, Width = 210, Height = 32 };
            add.Click += (o, e) => { if (_cmbAddCat.SelectedIndex >= 0) AddCatRow(_allCats[_cmbAddCat.SelectedIndex].id, _allCats[_cmbAddCat.SelectedIndex].name, new VfGraphic(), true); };
            del.Click += (o, e) => { if (_gCats.CurrentRow != null) _gCats.Rows.Remove(_gCats.CurrentRow); };
            apply.Click += (o, e) => RunApply(LinkRules(), CatRules());
            page.Controls.AddRange(new Control[] { _cmbAddCat, add, del, apply });
            page.Controls.Add(new Label { Left = 10, Top = 544, Width = 994, Height = 22, ForeColor = SystemColors.GrayText,
                Text = "Категории внутри отдельной связи Revit API не меняет — они переопределяются на виде; связи целиком — графикой экземпляра связи." });
        }

        void AddCatRow(long id, string name, VfGraphic g, bool use)
        {
            int i = _gCats.Rows.Add(use, name, "");
            _gCats.Rows[i].Cells[1].Tag = id;
            SetRow(_gCats.Rows[i], g, use);
        }

        List<VfLinkRule> LinkRules()
        {
            _gLinks.EndEdit();
            return _gLinks.Rows.Cast<DataGridViewRow>().Where(r => B(r.Cells[0].Value)).Select(r =>
            {
                var l = (LinkInfo)r.Cells[1].Tag;
                return new VfLinkRule { TypeName = l.TypeName, Group = l.Group, G = ReadRow(r) };
            }).ToList();
        }

        List<VfCatRule> CatRules()
        {
            _gCats.EndEdit();
            return _gCats.Rows.Cast<DataGridViewRow>().Where(r => B(r.Cells[0].Value)).Select(r => new VfCatRule
            {
                CategoryId = (long)r.Cells[1].Tag, CategoryName = Convert.ToString(r.Cells[1].Value), G = ReadRow(r)
            }).ToList();
        }

        void LoadIntoGrids(VfPreset p)
        {
            foreach (DataGridViewRow r in _gLinks.Rows) SetRow(r, new VfGraphic(), false);
            foreach (var lr in p.Links)
            {
                var rows = _gLinks.Rows.Cast<DataGridViewRow>().Where(r => ((LinkInfo)r.Cells[1].Tag).TypeName == lr.TypeName).ToList();
                if (rows.Count == 0) rows = _gLinks.Rows.Cast<DataGridViewRow>().Where(r => lr.Group.Length > 0 && ((LinkInfo)r.Cells[1].Tag).Group == lr.Group).ToList();
                foreach (var r in rows) SetRow(r, new VfGraphic { Visible = lr.G.Visible, Halftone = lr.G.Halftone, Transparency = lr.G.Transparency, UseColor = lr.G.UseColor, R = lr.G.R, G = lr.G.G, B = lr.G.B, Pattern = lr.G.Pattern, Lines = lr.G.Lines }, true);
            }
            _gCats.Rows.Clear();
            foreach (var c in p.Cats) AddCatRow(c.CategoryId, c.CategoryName, c.G, true);
        }

        void RunApply(List<VfLinkRule> links, List<VfCatRule> cats)
        {
            if (links.Count == 0 && cats.Count == 0) { Log("Отметьте ✓ строки связей или категорий."); return; }
            try { foreach (var l in VfService.Apply(_doc, _doc.ActiveView, links, cats, _ls)) Log(l); }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
        }

        // ============================================================ вкладка 2: быстрые кнопки

        void BuildTab2(Control page)
        {
            page.Controls.Add(new Label { Left = 10, Top = 8, Width = 994, Height = 36, ForeColor = SystemColors.GrayText,
                Text = "10 кнопок на ленте (панель «Фильтры видов»). Настройте таблицы на первой вкладке, выберите строку и нажмите «Сохранить таблицы в кнопку». " +
                       "Нажатие кнопки на ленте сразу применяет её настройки к активному виду. Связи запоминаются по имени, в другом проекте — по разделу." });
            _gPresets = new DataGridView
            {
                Left = 10, Top = 48, Width = 994, Height = 440, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
            };
            _gPresets.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "№", ReadOnly = true, FillWeight = 4 });
            _gPresets.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Название кнопки (двойной щелчок — изменить)", FillWeight = 26 });
            _gPresets.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Настройки", ReadOnly = true, FillWeight = 70 });
            _gPresets.Columns[2].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            for (int i = 0; i < VfStore.Count; i++) _gPresets.Rows.Add(i + 1, _presets[i].Name, _presets[i].Describe());
            _gPresets.CellEndEdit += (o, e) =>
            {
                if (e.ColumnIndex != 1) return;
                string n = (Convert.ToString(_gPresets.Rows[e.RowIndex].Cells[1].Value) ?? "").Trim();
                _presets[e.RowIndex].Name = n.Length > 0 ? n : $"Настройка {e.RowIndex + 1}";
                SavePresets();
            };
            page.Controls.Add(_gPresets);

            int x = 10;
            Button Btn(string text, int w, Action a)
            {
                var b = new Button { Text = text, Left = x, Top = 498, Width = w, Height = 30 };
                b.Click += (o, e) => a();
                page.Controls.Add(b);
                x += w + 8;
                return b;
            }
            Btn("Сохранить таблицы в кнопку", 210, () =>
            {
                int i = Cur(); if (i < 0) return;
                _presets[i].Links = LinkRules(); _presets[i].Cats = CatRules();
                if (_presets[i].Empty) { Log("В таблицах нет отмеченных ✓ строк — сохранять нечего."); return; }
                SavePresets(); Log($"Кнопка {i + 1} «{_presets[i].Name}» сохранена.");
            });
            Btn("Загрузить кнопку в таблицы", 210, () => { int i = Cur(); if (i >= 0) { LoadIntoGrids(_presets[i]); Log($"Кнопка {i + 1} загружена в таблицы (вкладка «Связи и категории»)."); } });
            Btn("Применить к активному виду", 210, () => { int i = Cur(); if (i >= 0) RunApply(_presets[i].Links, _presets[i].Cats); });
            Btn("Очистить кнопку", 140, () =>
            {
                int i = Cur(); if (i < 0) return;
                _presets[i] = new VfPreset { Name = $"Настройка {i + 1}" };
                SavePresets(); Log($"Кнопка {i + 1} очищена.");
            });
        }

        int Cur() => _gPresets.CurrentRow?.Index ?? -1;

        void SavePresets()
        {
            VfStore.Save(_presets);
            VfStore.RenameRibbon(_app, _presets);
            for (int i = 0; i < VfStore.Count; i++) { _gPresets.Rows[i].Cells[1].Value = _presets[i].Name; _gPresets.Rows[i].Cells[2].Value = _presets[i].Describe(); }
        }

        // ============================================================ вкладка 3: создание фильтра

        void BuildTab3(Control page)
        {
            var g1 = Grp(page, "Что фильтруем", 8, 8, 600, 300);
            _rbByCat = new RadioButton { Text = "По категории, семейству и типоразмеру", Left = 10, Top = 22, Width = 290, Checked = true };
            _rbByWs = new RadioButton { Text = "По рабочему набору", Left = 310, Top = 22, Width = 280 };
            g1.Controls.AddRange(new Control[] { _rbByCat, _rbByWs });
            L(g1, "Категория:", 10, 54, 100); _cmbCat = Cmb(g1, 112, 50, 478);
            foreach (var c in FilterGraphicsService.UsedCategories(_doc)) _cmbCat.Items.Add(c);
            L(g1, "Семейство:", 10, 84, 100); _cmbFam = Cmb(g1, 112, 80, 478);
            L(g1, "Типоразмер:", 10, 114, 100); _cmbType = Cmb(g1, 112, 110, 478);
            _cbParam = new CheckBox { Text = "и параметр:", Left = 10, Top = 144, Width = 100 };
            _cmbParam = Cmb(g1, 112, 140, 220); _cmbOp = Cmb(g1, 338, 140, 100); _cmbVal = new ComboBox { Left = 444, Top = 140, Width = 146, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbOp.Items.AddRange(HlAction.OpNames); _cmbOp.SelectedIndex = 0;
            g1.Controls.AddRange(new Control[] { _cbParam, _cmbVal });
            L(g1, "Рабочий набор:", 10, 182, 100); _cmbWs = Cmb(g1, 112, 178, 478);
            if (_doc.IsWorkshared)
                foreach (var w in new DB.FilteredWorksetCollector(_doc).OfKind(DB.WorksetKind.UserWorkset).OrderBy(w => w.Name, NaturalComparer.Instance)) _cmbWs.Items.Add(new WsItem { W = w });
            L(g1, "Категории:", 10, 212, 100);
            _lbWsCats = new CheckedListBox { Left = 112, Top = 210, Width = 478, Height = 80, CheckOnClick = true, IntegralHeight = false };
            g1.Controls.Add(_lbWsCats);
            _cmbCat.SelectedIndexChanged += (o, e) => LoadFamilies();
            _cmbFam.SelectedIndexChanged += (o, e) => LoadTypes();
            _cmbParam.SelectedIndexChanged += (o, e) => LoadValues();
            _rbByCat.CheckedChanged += (o, e) => UpdateMode();
            if (_cmbCat.Items.Count > 0) _cmbCat.SelectedIndex = 0;

            var g2 = Grp(page, "Графика фильтра", 616, 8, 392, 170);
            L(g2, "Цвет:", 10, 26, 80);
            _btnColor = new Button { Left = 92, Top = 21, Width = 110, Height = 26, FlatStyle = FlatStyle.Flat };
            _btnColor.Click += (o, e) =>
            {
                using (var d = new ColorDialog { Color = Color.FromArgb(_fr, _fg, _fb), FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK) { _fr = d.Color.R; _fg = d.Color.G; _fb = d.Color.B; PaintFilterColor(); }
            };
            g2.Controls.Add(_btnColor); PaintFilterColor();
            L(g2, "Штриховка:", 10, 58, 80); _cmbPat = Cmb(g2, 92, 54, 290);
            _cmbPat.Items.Add(Solid); foreach (var p in _patterns.Where(p => !p.Solid)) _cmbPat.Items.Add(p.Name); _cmbPat.SelectedIndex = 0;
            L(g2, "Прозрачность, %:", 10, 90, 110);
            _nTransp = new NumericUpDown { Left = 122, Top = 86, Width = 70, Minimum = 0, Maximum = 100, Increment = 10 };
            _cbHalf = new CheckBox { Text = "Полутон", Left = 210, Top = 88, Width = 90 };
            _cbLines = new CheckBox { Text = "Линии цветом", Left = 10, Top = 118, Width = 140 };
            _cbHide = new CheckBox { Text = "Скрыть эти элементы", Left = 160, Top = 118, Width = 200 };
            g2.Controls.AddRange(new Control[] { _nTransp, _cbHalf, _cbLines, _cbHide });

            var g3 = Grp(page, "Фильтр и вид", 616, 182, 392, 236);
            L(g3, "Маска имени:", 10, 26, 90);
            _tbMask = new TextBox { Left = 102, Top = 22, Width = 280, Text = "{cat}_{family}_{type}" };
            g3.Controls.Add(_tbMask);
            g3.Controls.Add(new Label { Left = 10, Top = 46, Width = 372, ForeColor = SystemColors.GrayText, Text = "Токены: {cat} {family} {type} {param} {value} {workset}" });
            _cbOnly = new CheckBox { Text = "Оставить на виде только отфильтрованные", Left = 10, Top = 70, Width = 372 };
            _cbViewParams = new CheckBox { Text = "Заполнить у вида:", Left = 10, Top = 98, Width = 372, Checked = true };
            _tbGroupParam = new TextBox { Left = 10, Top = 124, Width = 160, Text = "SMNX_Группа вида" };
            _cmbGroupVal = new ComboBox { Left = 176, Top = 124, Width = 206, DropDownStyle = ComboBoxStyle.DropDown };
            _tbSetParam = new TextBox { Left = 10, Top = 154, Width = 160, Text = "SMNX_Комплект" };
            _cmbSetVal = new ComboBox { Left = 176, Top = 154, Width = 206, DropDownStyle = ComboBoxStyle.DropDown };
            g3.Controls.AddRange(new Control[] { _cbOnly, _cbViewParams, _tbGroupParam, _cmbGroupVal, _tbSetParam, _cmbSetVal });
            FillViewParamValues();
            _rbActive = new RadioButton { Text = "Активный вид", Left = 10, Top = 192, Width = 120, Checked = true };
            _rbViews = new RadioButton { Text = "Виды:", Left = 132, Top = 192, Width = 64 };
            _btnViews = new Button { Left = 198, Top = 188, Width = 184, Height = 26, Text = "Выбрать…", TextAlign = ContentAlignment.MiddleLeft };
            _btnViews.Click += (o, e) =>
            {
                if (ViewPicker.Show(this, Font, _views, _viewSel, "Виды для фильтра")) _rbViews.Checked = _viewSel.Count > 0;
                _btnViews.Text = _viewSel.Count == 0 ? "Выбрать…" : $"Выбрано: {_viewSel.Count}";
            };
            g3.Controls.AddRange(new Control[] { _rbActive, _rbViews, _btnViews });

            var create = new Button { Text = "Создать фильтр и применить", Left = 798, Top = 430, Width = 210, Height = 34 };
            create.Click += (o, e) => CreateFilter();
            page.Controls.Add(create);
            UpdateMode();
        }

        class WsItem { public DB.Workset W; public override string ToString() => W.Name; }

        void UpdateMode()
        {
            bool cat = _rbByCat.Checked;
            _cmbCat.Enabled = _cmbFam.Enabled = _cmbType.Enabled = _cbParam.Enabled = _cmbParam.Enabled = _cmbOp.Enabled = _cmbVal.Enabled = cat;
            _cmbWs.Enabled = _lbWsCats.Enabled = !cat;
            if (!cat && _lbWsCats.Items.Count == 0)
            {
                Cursor = Cursors.WaitCursor;
                foreach (var c in VfFilterService.WorksetCategories(_doc)) _lbWsCats.Items.Add(c, true);
                Cursor = Cursors.Default;
                if (_cmbWs.Items.Count > 0 && _cmbWs.SelectedIndex < 0) _cmbWs.SelectedIndex = 0;
            }
        }

        void LoadFamilies()
        {
            _cmbFam.Items.Clear(); _cmbType.Items.Clear(); _cmbParam.Items.Clear(); _cmbVal.Items.Clear();
            if (!(_cmbCat.SelectedItem is HlCategory c)) return;
            Cursor = Cursors.WaitCursor;
            _famTypes = VfFilterService.FamiliesAndTypes(_doc, c.Id);
            _cmbFam.Items.Add("<любое>");
            foreach (var f in _famTypes.Keys) _cmbFam.Items.Add(f);
            _cmbFam.SelectedIndex = 0;
            foreach (var p in FilterGraphicsService.FilterableParams(_doc, c.Id)) _cmbParam.Items.Add(p);
            if (_cmbParam.Items.Count > 0) _cmbParam.SelectedIndex = 0;
            Cursor = Cursors.Default;
        }

        void LoadTypes()
        {
            _cmbType.Items.Clear();
            _cmbType.Items.Add("<любой>");
            if (_cmbFam.SelectedIndex > 0 && _famTypes.TryGetValue((string)_cmbFam.SelectedItem, out var types))
                foreach (var t in types) _cmbType.Items.Add(t);
            _cmbType.SelectedIndex = 0;
        }

        void LoadValues()
        {
            string keep = _cmbVal.Text;
            _cmbVal.Items.Clear();
            if (_cmbCat.SelectedItem is HlCategory c && _cmbParam.SelectedItem is HlParam p)
                try { foreach (var v in FilterGraphicsService.Values(_doc, c.Id, HlCond.Param, p)) _cmbVal.Items.Add(v); } catch { }
            _cmbVal.Text = keep;
        }

        void FillViewParamValues()
        {
            foreach (var (tb, cmb) in new[] { (_tbGroupParam, _cmbGroupVal), (_tbSetParam, _cmbSetVal) })
            {
                var vals = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.View v in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.View)))
                {
                    string s = v.LookupParameter(tb.Text.Trim())?.AsString();
                    if (!string.IsNullOrWhiteSpace(s)) vals.Add(s);
                }
                cmb.Items.Clear();
                foreach (var s in vals) cmb.Items.Add(s);
                cmb.Text = _doc.ActiveView?.LookupParameter(tb.Text.Trim())?.AsString() ?? "";
            }
        }

        void PaintFilterColor()
        {
            _btnColor.BackColor = Color.FromArgb(_fr, _fg, _fb);
            _btnColor.ForeColor = (_fr * 299 + _fg * 587 + _fb * 114) / 1000 > 140 ? Color.Black : Color.White;
            _btnColor.Text = $"{_fr},{_fg},{_fb}";
        }

        void CreateFilter()
        {
            var sp = new VfFilterSpec
            {
                ByWorkset = _rbByWs.Checked, Mask = _tbMask.Text.Trim(), OnlyFiltered = _cbOnly.Checked,
                G = new VfGraphic
                {
                    Visible = !_cbHide.Checked, UseColor = true, R = _fr, G = _fg, B = _fb, Halftone = _cbHalf.Checked,
                    Transparency = (int)_nTransp.Value, Lines = _cbLines.Checked,
                    Pattern = (string)_cmbPat.SelectedItem == Solid ? "" : (string)_cmbPat.SelectedItem ?? ""
                },
                FillViewParams = _cbViewParams.Checked, GroupParam = _tbGroupParam.Text.Trim(), GroupValue = _cmbGroupVal.Text.Trim(),
                SetParam = _tbSetParam.Text.Trim(), SetValue = _cmbSetVal.Text.Trim()
            };
            if (sp.ByWorkset)
            {
                if (!(_cmbWs.SelectedItem is WsItem w)) { Log("Выберите рабочий набор (модель должна быть с рабочими наборами)."); return; }
                sp.Workset = w.W.Id; sp.WorksetName = w.W.Name;
                sp.WorksetCategories = _lbWsCats.CheckedItems.Cast<HlCategory>().Select(c => c.Id.Value).ToList();
                if (sp.WorksetCategories.Count == 0) { Log("Отметьте категории."); return; }
            }
            else
            {
                if (!(_cmbCat.SelectedItem is HlCategory c)) { Log("Выберите категорию."); return; }
                sp.CategoryId = c.Id.Value; sp.CategoryName = c.Name;
                sp.Family = _cmbFam.SelectedIndex > 0 ? (string)_cmbFam.SelectedItem : "";
                sp.Type = _cmbType.SelectedIndex > 0 ? (string)_cmbType.SelectedItem : "";
                if (_cbParam.Checked && _cmbParam.SelectedItem is HlParam p)
                    sp.ParamRule = new HlAction
                    {
                        Cond = HlCond.Param, CategoryId = c.Id.Value, CategoryName = c.Name, ParamId = p.Id.Value, ParamName = p.Name,
                        Op = (HlOp)Math.Max(0, _cmbOp.SelectedIndex), Value = _cmbVal.Text.Trim()
                    };
            }
            var views = _rbViews.Checked && _viewSel.Count > 0 ? _views.Where(v => _viewSel.Contains(v.Id.Value)).ToList() : new List<DB.View> { _doc.ActiveView };
            try { foreach (var l in VfFilterService.Create(_doc, views, sp)) Log(l); }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
        }

        // ============================================================ helpers

        void Log(string t) => _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {t}\r\n");

        static GroupBox Grp(Control p, string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            p.Controls.Add(g);
            return g;
        }

        static void L(Control p, string t, int x, int y, int w) => p.Controls.Add(new Label { Text = t, Left = x, Top = y, Width = w, AutoEllipsis = true });

        static ComboBox Cmb(Control p, int x, int y, int w)
        {
            var c = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
            p.Controls.Add(c);
            return c;
        }
    }
}
