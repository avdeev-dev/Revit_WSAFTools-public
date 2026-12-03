using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using Pipe = Autodesk.Revit.DB.Plumbing.Pipe;
using PipeType = Autodesk.Revit.DB.Plumbing.PipeType;

namespace VKiPT.Utilities
{
    public class AutoTagForm : Form
    {
        const string None = "<не маркировать>";
        readonly DB.Document _doc;
        readonly List<PipeType> _pipeTypes;
        readonly List<DB.FamilySymbol> _pipeTags, _accTags;
        readonly List<DB.GraphicsStyle> _lineStyles;
        DataGridView _grid;
        ComboBox _cmbAcc, _cmbShelf;
        CheckBox _cbRisers, _cbLifts, _cbHoriz, _cbAcc, _cbOnce, _cbLeader, _cbBundles, _cbSkip, _cbDelete, _cbSelected, _cbAvoid,
                 _cbStack, _cbDimRisers, _cbDimHoriz, _cbDimLinks, _cbDimHost, _cbDimWalls, _cbDimGrids, _cbDimOnly, _cbDimSkip, _cbDimJog;
        NumericUpDown _nCluster, _nDimMax, _nDimOff, _nGridMax, _nJog;
        ComboBox _cmbDimType, _cmbDimPrio;
        readonly List<DB.DimensionType> _dimTypes;
        NumericUpDown _nLift, _nMinLen, _nEvery, _nGap;
        public AtOptions Options { get; private set; }

        static string TagName(DB.FamilySymbol s) => $"{s.FamilyName} : {s.Name}";

        readonly bool _dims;                 // false — окно «Маркировать», true — окно «Размеры на виде»
        NumericUpDown _nDimGap, _nDimRiserGroup;

        public AutoTagForm(DB.Document doc, DB.View view, int selectedCount, bool dimensions = false)
        {
            _dims = dimensions;
            _doc = doc;
            var usedTypes = new HashSet<long>(new DB.FilteredElementCollector(doc, view.Id).OfClass(typeof(Pipe)).Select(p => p.GetTypeId().Value));
            _pipeTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>()
                .OrderByDescending(t => usedTypes.Contains(t.Id.Value)).ThenBy(t => t.Name, NaturalComparer.Instance).ToList();
            List<DB.FamilySymbol> Tags(params DB.BuiltInCategory[] cats) =>
                new DB.FilteredElementCollector(doc).OfClass(typeof(DB.FamilySymbol)).Cast<DB.FamilySymbol>()
                    .Where(s => s.Category != null && cats.Any(c => s.Category.Id.Value == (long)c))
                    .OrderBy(s => TagName(s), NaturalComparer.Instance).ToList();
            _pipeTags = Tags(DB.BuiltInCategory.OST_PipeTags, DB.BuiltInCategory.OST_MultiCategoryTags);
            _accTags = Tags(DB.BuiltInCategory.OST_PipeAccessoryTags, DB.BuiltInCategory.OST_MultiCategoryTags);
            _lineStyles = SystemLegendService.LineStyles(doc);
            _dimTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.DimensionType)).Cast<DB.DimensionType>()
                .Where(t => t.StyleType == DB.DimensionStyleType.Linear).OrderBy(t => t.Name, NaturalComparer.Instance).ToList();

            Text = "Автомаркировка — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(900, 870);

            var g1 = new GroupBox { Text = "Марки по типам труб (типы, есть на виде, — вверху)", Left = 8, Top = 6, Width = 884, Height = 300 };
            _grid = new DataGridView
            {
                Left = 10, Top = 22, Width = 864, Height = 236, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter,
                SelectionMode = DataGridViewSelectionMode.CellSelect
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Тип трубы", ReadOnly = true, FillWeight = 22 });
            foreach (var h in new[] { "Стояк", "Подъём / опуск", "Горизонталь" })
            {
                var c = new DataGridViewComboBoxColumn { HeaderText = h, FillWeight = 26, FlatStyle = FlatStyle.Flat };
                c.Items.Add(None);
                foreach (var t in _pipeTags) c.Items.Add(TagName(t));
                _grid.Columns.Add(c);
            }
            _grid.DataError += (o, e) => { e.ThrowException = false; };
            string def = _pipeTags.Count > 0 ? TagName(_pipeTags[0]) : None;
            foreach (var t in _pipeTypes)
            {
                int i = _grid.Rows.Add(t.Name + (usedTypes.Contains(t.Id.Value) ? "" : "   (нет на виде)"), def, def, def);
                _grid.Rows[i].Tag = t;
            }
            g1.Controls.Add(_grid);
            var all = new Button { Text = "Как в первой строке — всем", Left = 10, Top = 264, Width = 210, Height = 28 };
            all.Click += (o, e) =>
            {
                _grid.EndEdit();
                if (_grid.Rows.Count == 0) return;
                foreach (DataGridViewRow r in _grid.Rows) for (int c = 1; c <= 3; c++) r.Cells[c].Value = _grid.Rows[0].Cells[c].Value;
            };
            g1.Controls.Add(all);
            g1.Controls.Add(new Label { Text = "Арматура:", Left = 240, Top = 270, Width = 70 });
            _cmbAcc = new ComboBox { Left = 312, Top = 266, Width = 562, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbAcc.Items.Add(None); foreach (var t in _accTags) _cmbAcc.Items.Add(TagName(t));
            _cmbAcc.SelectedIndex = _accTags.Count > 0 ? 1 : 0;
            g1.Controls.Add(_cmbAcc);
            Controls.Add(g1);

            var g2 = new GroupBox { Text = "Что маркировать", Left = 8, Top = 312, Width = 436, Height = 250 };
            _cbRisers = Cb(g2, "Стояки", 10, 24, true); _cbLifts = Cb(g2, "Подъёмы / опуски", 160, 24, true);
            _cbRisers.Width = 140; _cbLifts.Width = 260;              // не перекрывать соседний флажок
            g2.Controls.Add(new Label { Text = "Подъём/опуск — пересекает уровней не более:", Left = 10, Top = 54, Width = 300 });
            _nLift = Num(g2, 312, 50, 1, 0, 10);
            _cbHoriz = Cb(g2, "Горизонтальные трубы", 10, 84, true);
            g2.Controls.Add(new Label { Text = "длиной не менее, мм:", Left = 30, Top = 112, Width = 150 });
            _nMinLen = Num(g2, 182, 108, 1000, 0, 100000); _nMinLen.Increment = 250;
            g2.Controls.Add(new Label { Text = "каждый N-й участок линии, N:", Left = 30, Top = 142, Width = 200 });
            _nEvery = Num(g2, 232, 138, 1, 1, 50);
            _cbOnce = Cb(g2, "один раз на прямую линию (самый длинный участок)", 30, 168, false); _cbOnce.Width = 396;
            _cbAcc = Cb(g2, "Арматура", 10, 194, true);
            _cbOnce.CheckedChanged += (o, e) => _nEvery.Enabled = !_cbOnce.Checked;
            _cbStack = Cb(g2, "Группы стояков — стопкой, ближе, мм:", 10, 220, true);
            _cbStack.Width = 270;
            _nCluster = Num(g2, 284, 218, 500, 50, 5000); _nCluster.Increment = 50;
            Controls.Add(g2);

            var g3 = new GroupBox { Text = "Размещение", Left = 452, Top = 312, Width = 440, Height = 250 };
            _cbLeader = Cb(g3, "Выноска у одиночных марок", 10, 24, true);
            _cbBundles = Cb(g3, "Пучки параллельных труб — «этажеркой»", 10, 50, true);
            g3.Controls.Add(new Label { Text = "трубы в пучке не дальше друг от друга, мм:", Left = 30, Top = 80, Width = 290 });
            _nGap = Num(g3, 322, 76, 600, 50, 5000); _nGap.Increment = 50;
            g3.Controls.Add(new Label { Text = "Линии выноски и полок:", Left = 30, Top = 110, Width = 160 });
            _cmbShelf = new ComboBox { Left = 192, Top = 106, Width = 236, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var l in _lineStyles) _cmbShelf.Items.Add(l.Name);
            int thin = _lineStyles.FindIndex(x => x.Name.IndexOf("Тонк", StringComparison.OrdinalIgnoreCase) >= 0 || x.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);
            if (_cmbShelf.Items.Count > 0) _cmbShelf.SelectedIndex = Math.Max(0, thin);
            g3.Controls.Add(_cmbShelf);
            _cbSkip = Cb(g3, "Пропускать элементы, у которых уже есть марка на виде", 10, 140, true);
            _cbDelete = Cb(g3, "Удалить прежние марки и размеры плагина на этом виде", 10, 164, true);
            _cbSelected = Cb(g3, $"Только выделенные элементы ({selectedCount})", 10, 188, false);
            _cbSelected.Enabled = selectedCount > 0;
            _cbAvoid = Cb(g3, "Не накладывать марки на элементы модели", 10, 216, true);
            UiTips.New().SetToolTip(_cbAvoid, "Трубы, воздуховоды, лотки — по реальной ширине с изоляцией; фитинги, арматура, оборудование — по габариту.");
            Controls.Add(g3);

            var g4 = new GroupBox { Text = "Размеры (до стен, колонн и осей — как на рабочих планах)", Left = 8, Top = 568, Width = 884, Height = 180 };
            _cbDimRisers = Cb(g4, "Стояки — до ближайших опор (группы — цепочкой)", 10, 22, true); _cbDimRisers.Width = 360;
            _cbDimHoriz = Cb(g4, "Горизонтальные трубы — от опоры (пучки — цепочкой)", 380, 22, true); _cbDimHoriz.Width = 360;
            g4.Controls.Add(new Label { Text = "Опоры:", Left = 10, Top = 50, Width = 50 });
            _cbDimWalls = Cb(g4, "стены и колонны", 62, 48, true); _cbDimWalls.Width = 130;
            _cbDimGrids = Cb(g4, "оси", 196, 48, true); _cbDimGrids.Width = 60;
            g4.Controls.Add(new Label { Text = "из:", Left = 262, Top = 50, Width = 26 });
            _cbDimLinks = Cb(g4, "связей АР/КР", 290, 48, true); _cbDimLinks.Width = 120;
            _cbDimHost = Cb(g4, "основной модели", 412, 48, true); _cbDimHost.Width = 140;
            g4.Controls.Add(new Label { Text = "Приоритет:", Left = 560, Top = 50, Width = 76 });
            _cmbDimPrio = new ComboBox { Left = 638, Top = 46, Width = 236, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbDimPrio.Items.AddRange(new object[] { "ближайшая опора", "сначала оси", "сначала стены и колонны" });
            _cmbDimPrio.SelectedIndex = 0;
            g4.Controls.Add(_cmbDimPrio);
            g4.Controls.Add(new Label { Text = "до стены не дальше, мм:", Left = 10, Top = 80, Width = 158 });
            _nDimMax = Num(g4, 170, 76, 3000, 100, 20000); _nDimMax.Increment = 250;
            g4.Controls.Add(new Label { Text = "до оси не дальше, мм:", Left = 286, Top = 80, Width = 148 });
            _nGridMax = Num(g4, 436, 76, 8000, 100, 50000); _nGridMax.Increment = 500;
            g4.Controls.Add(new Label { Text = "отступ линии, мм:", Left = 552, Top = 80, Width = 118 });
            _nDimOff = Num(g4, 672, 76, 8, 2, 50); _nDimOff.Width = 70;
            g4.Controls.Add(new Label { Text = "Тип размера:", Left = 10, Top = 104, Width = 90 });
            _cmbDimType = new ComboBox { Left = 102, Top = 100, Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbDimType.Items.Add("<по умолчанию>"); foreach (var t in _dimTypes) _cmbDimType.Items.Add(t.Name); _cmbDimType.SelectedIndex = 0;
            g4.Controls.Add(_cmbDimType);
            _cbDimOnly = Cb(g4, "Только размеры, без марок (марки и стопки не ставятся, прежние марки не удаляются)", 10, 128, false);
            _cbDimOnly.Width = 520;
            _cbDimSkip = Cb(g4, "Не повторять размер, если на трубе уже есть", 536, 128, true);
            _cbDimSkip.Width = 340;
            _cbDimJog = Cb(g4, "Не ставить размер подъёма (стояка) поперёк трубы, если его уже задаёт участок; расстояние до участка, мм:", 10, 154, true);
            _cbDimJog.Width = 760;
            _nJog = Num(g4, 774, 150, 1500, 100, 10000); _nJog.Increment = 100; _nJog.Width = 100;
            UiTips.New().SetToolTip(_cbDimJog, "Труба идёт вдоль оси А, делает небольшой подъём и идёт дальше вдоль оси А: у горизонтальных участков уже есть размер " +
                                                 "до параллельной оси, в месте подъёма второй такой же размер не нужен. Размер вдоль трубы остаётся.");
            g4.Controls.Add(new Label { Text = "Пучок горизонтальных труб — не дальше, мм:", Left = 10, Top = 184, Width = 300 });
            _nDimGap = Num(g4, 312, 180, 600, 50, 5000); _nDimGap.Increment = 50; _nDimGap.Width = 90;
            g4.Controls.Add(new Label { Text = "Группа стояков — не дальше, мм:", Left = 440, Top = 184, Width = 230 });
            _nDimRiserGroup = Num(g4, 672, 180, 600, 50, 5000); _nDimRiserGroup.Increment = 50; _nDimRiserGroup.Width = 90;
            void SyncPrio() => _cmbDimPrio.Enabled = _cbDimWalls.Checked && _cbDimGrids.Checked;
            _cbDimWalls.CheckedChanged += (o, e) => SyncPrio(); _cbDimGrids.CheckedChanged += (o, e) => SyncPrio();
            Controls.Add(g4);

            var hint = new Label { Left = 8, Top = 752, Width = 884, Height = 60, ForeColor = SystemColors.GrayText,
                Text = "Стояки и подъёмы определяются по всей модели (сколько уровней пересекает вертикальная колонна), маркируется участок на плане. " +
                       "Горизонтальные участки, соединённые соосно через фитинги, считаются одной линией. Соединительные детали не маркируются. " +
                       "Плагин ищет свободное место; при неудаче группы переходят к одиночным маркам. Неразмещённые без наложений отмечаются в отчёте." };
            Controls.Add(hint);
            var ok = new Button { Text = "Маркировать", Left = 696, Top = 826, Width = 100, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 802, Top = 826, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;

            // одно окно — два режима: марки и размеры настраиваются и запускаются раздельно
            _cbDimOnly.Visible = false;
            if (_dims)
            {
                Text = "Размеры на виде — " + VersionInfo.Full;
                g1.Visible = g2.Visible = g3.Visible = false;
                g4.Text = "Размеры до стен, колонн и осей — как на рабочих планах";
                g4.Top = 6; g4.Height = 240;
                _cbSelected.Parent = g4; _cbSelected.Left = 10; _cbSelected.Top = 210; _cbSelected.Width = 360;
                _cbDelete.Parent = g4; _cbDelete.Left = 380; _cbDelete.Top = 210; _cbDelete.Width = 460;
                _cbDelete.Text = "Удалить прежние размеры плагина на этом виде";
                hint.Text = "Стояки, стоящие рядом, образмериваются одной цепочкой в каждом направлении; пучок горизонтальных труб — одной цепочкой " +
                            "от опоры. Горизонтальные участки — первыми, размер подъёма на линии трубы не дублируется. Марки этим окном не меняются.";
                hint.Top = g4.Bottom + 6;
                ok.Text = "Образмерить";
            }
            else
            {
                g4.Visible = false;
                _cbDelete.Text = "Удалить прежние марки плагина на этом виде";
                hint.Text += " Размеры — отдельной кнопкой «Размеры на виде»; это окно их не меняет.";
                hint.Top = g3.Bottom + 6;
            }
            ok.Top = cancel.Top = hint.Bottom + 8;
            ClientSize = new Size(900, ok.Bottom + 10);
            LoadSettings();
            void UpdateDeletion()
            {
                _cbDelete.Enabled = !_cbSelected.Checked;
                _cbDelete.Text = _cbSelected.Checked ? "Прежнее оформление сохраняется" :
                    (_dims ? "Удалить прежние размеры плагина на этом виде" : "Удалить прежние марки плагина на этом виде");
            }
            _cbSelected.CheckedChanged += (s,e) => UpdateDeletion();
            UpdateDeletion();
            FluentTheme.Apply(this);
        }

        DB.ElementId Sym(object cellValue, List<DB.FamilySymbol> list)
        {
            string s = cellValue as string;
            return list.FirstOrDefault(t => TagName(t) == s)?.Id ?? DB.ElementId.InvalidElementId;
        }

        void OnOk(object sender, EventArgs e)
        {
            _grid.EndEdit();
            if (_dims && !_cbDimRisers.Checked && !_cbDimHoriz.Checked)
            { MessageBox.Show(this, "Отметьте, что образмеривать: стояки и/или горизонтальные трубы.", Text); return; }
            if (_dims && !_cbDimWalls.Checked && !_cbDimGrids.Checked)
            { MessageBox.Show(this, "Для размеров отметьте опоры: стены и колонны и/или оси.", Text); return; }
            if (_dims && !_cbDimLinks.Checked && !_cbDimHost.Checked)
            { MessageBox.Show(this, "Для размеров отметьте, откуда брать опоры: из связей АР/КР и/или из основной модели.", Text); return; }
            var o = new AtOptions
            {
                AccessoryTag = _cmbAcc.SelectedIndex > 0 ? _accTags[_cmbAcc.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                Risers = _cbRisers.Checked, Lifts = _cbLifts.Checked, Horiz = _cbHoriz.Checked, Accessories = _cbAcc.Checked,
                LiftMaxLevels = (int)_nLift.Value, HorizMinLenMm = (double)_nMinLen.Value, HorizEveryN = (int)_nEvery.Value,
                HorizOncePerRun = _cbOnce.Checked, Leader = _cbLeader.Checked, Bundles = _cbBundles.Checked, BundleGapMm = (double)_nGap.Value,
                SkipTagged = _cbSkip.Checked, DeleteOld = _cbDelete.Checked && !_cbSelected.Checked, SelectedOnly = _cbSelected.Checked, AvoidModel = _cbAvoid.Checked,
                RiserStacks = _cbStack.Checked, RiserClusterMm = (double)_nCluster.Value,
                DimRisers = _dims && _cbDimRisers.Checked, DimHoriz = _dims && _cbDimHoriz.Checked,
                DimBundleGapMm = (double)_nDimGap.Value, DimRiserGroupMm = (double)_nDimRiserGroup.Value, DimFromLinks = _cbDimLinks.Checked, DimFromHost = _cbDimHost.Checked,
                DimMaxMm = (double)_nDimMax.Value, DimOffsetMm = (double)_nDimOff.Value,
                DimToWalls = _cbDimWalls.Checked, DimToGrids = _cbDimGrids.Checked, DimPriority = Math.Max(0, _cmbDimPrio.SelectedIndex),
                DimGridMaxMm = (double)_nGridMax.Value, DimOnly = _dims, DimSkipExisting = _cbDimSkip.Checked,
                DimSkipJog = _cbDimJog.Checked, DimJogMm = (double)_nJog.Value,
                DimTypeId = _cmbDimType.SelectedIndex > 0 ? _dimTypes[_cmbDimType.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                ShelfStyle = _cmbShelf.SelectedIndex >= 0 ? _lineStyles[_cmbShelf.SelectedIndex] : null
            };
            foreach (DataGridViewRow r in _grid.Rows)
            {
                var t = (PipeType)r.Tag;
                o.ByPipeType[t.Id.Value] = new AtPipeTags { Riser = Sym(r.Cells[1].Value, _pipeTags), Lift = Sym(r.Cells[2].Value, _pipeTags), Horiz = Sym(r.Cells[3].Value, _pipeTags) };
            }
            Options = o;
            SaveSettings();
            DialogResult = DialogResult.OK;
            Close();
        }

        // ------------------------------------------------------------ настройки

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "autotag.ini");

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            var rows = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var p = l.Split('\t');
                        if (p[0] == "Type" && p.Length >= 5) rows[p[1]] = p;
                        else if (p.Length >= 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            bool B(string k, bool def) => d.TryGetValue(k, out var v) ? v == "1" : def;
            decimal Nm(string k, NumericUpDown n) => decimal.TryParse(S(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(n.Minimum, Math.Min(n.Maximum, v)) : n.Value;
            foreach (DataGridViewRow r in _grid.Rows)
            {
                var t = (PipeType)r.Tag;
                if (!rows.TryGetValue(t.Name, out var p)) continue;
                for (int c = 1; c <= 3; c++)
                    if (((DataGridViewComboBoxCell)r.Cells[c]).Items.Contains(p[c + 1])) r.Cells[c].Value = p[c + 1];
            }
            int ai = _cmbAcc.Items.IndexOf(S("Acc", "\u0001")); if (ai >= 0) _cmbAcc.SelectedIndex = ai;
            int si = _cmbShelf.Items.IndexOf(S("Shelf", "\u0001")); if (si >= 0) _cmbShelf.SelectedIndex = si;
            _cbRisers.Checked = B("Risers", true); _cbLifts.Checked = B("Lifts", true); _cbHoriz.Checked = B("Horiz", true); _cbAcc.Checked = B("AccOn", true);
            _nLift.Value = Nm("LiftMax", _nLift); _nMinLen.Value = Nm("MinLen", _nMinLen); _nEvery.Value = Nm("Every", _nEvery); _nGap.Value = Nm("Gap", _nGap);
            _cbOnce.Checked = B("Once", false); _cbLeader.Checked = B("Leader", true); _cbBundles.Checked = B("Bundles", true);
            _cbSkip.Checked = B("Skip", true); _cbDelete.Checked = B("Delete", true); _cbAvoid.Checked = B("Avoid", true);
            _cbStack.Checked = B("Stack", true); _nCluster.Value = Nm("Cluster", _nCluster);
            _cbDimLinks.Checked = B("DimLinks", true); _cbDimHost.Checked = B("DimHost", true);
            _nDimMax.Value = Nm("DimMax", _nDimMax); _nDimOff.Value = Nm("DimOff", _nDimOff); _nGridMax.Value = Nm("GridMax", _nGridMax);
            _cbDimWalls.Checked = B("DimWalls", true); _cbDimGrids.Checked = B("DimGrids", true);
            _cbDimSkip.Checked = B("DimSkip", true);
            _nDimGap.Value = Nm("DimGap", _nDimGap); _nDimRiserGroup.Value = Nm("DimRiserGroup", _nDimRiserGroup);
            _cbDimRisers.Checked = B("DimRisers2", true); _cbDimHoriz.Checked = B("DimHoriz2", true);
            _cbDimJog.Checked = B("DimJog", true); _nJog.Value = Nm("DimJogMm", _nJog);
            int pr = int.TryParse(S("DimPrio", "0"), out int pv) ? pv : 0; _cmbDimPrio.SelectedIndex = Math.Max(0, Math.Min(2, pr));
            _cmbDimPrio.Enabled = _cbDimWalls.Checked && _cbDimGrids.Checked;
            int dti = _cmbDimType.Items.IndexOf(S("DimType", "\u0001")); if (dti > 0) _cmbDimType.SelectedIndex = dti;
            _nEvery.Enabled = !_cbOnce.Checked;
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string Bv(bool b) => b ? "1" : "0";
                var inv = CultureInfo.InvariantCulture;
                var lines = new List<string>
                {
                    "Acc\t" + _cmbAcc.SelectedItem, "Shelf\t" + _cmbShelf.SelectedItem,
                    "Risers\t" + Bv(_cbRisers.Checked), "Lifts\t" + Bv(_cbLifts.Checked), "Horiz\t" + Bv(_cbHoriz.Checked), "AccOn\t" + Bv(_cbAcc.Checked),
                    "LiftMax\t" + _nLift.Value.ToString(inv), "MinLen\t" + _nMinLen.Value.ToString(inv), "Every\t" + _nEvery.Value.ToString(inv),
                    "Gap\t" + _nGap.Value.ToString(inv), "Once\t" + Bv(_cbOnce.Checked), "Leader\t" + Bv(_cbLeader.Checked),
                    "Bundles\t" + Bv(_cbBundles.Checked), "Skip\t" + Bv(_cbSkip.Checked), "Delete\t" + Bv(_cbDelete.Checked), "Avoid\t" + Bv(_cbAvoid.Checked),
                    "Stack\t" + Bv(_cbStack.Checked), "Cluster\t" + _nCluster.Value.ToString(inv),
                    "DimRisers\t" + Bv(_cbDimRisers.Checked), "DimHoriz\t" + Bv(_cbDimHoriz.Checked),
                    "DimLinks\t" + Bv(_cbDimLinks.Checked), "DimHost\t" + Bv(_cbDimHost.Checked),
                    "DimMax\t" + _nDimMax.Value.ToString(inv), "DimOff\t" + _nDimOff.Value.ToString(inv),
                    "GridMax\t" + _nGridMax.Value.ToString(inv), "DimWalls\t" + Bv(_cbDimWalls.Checked), "DimGrids\t" + Bv(_cbDimGrids.Checked),
                    "DimPrio\t" + _cmbDimPrio.SelectedIndex, "DimSkip\t" + Bv(_cbDimSkip.Checked),
                    "DimGap\t" + _nDimGap.Value.ToString(inv), "DimRiserGroup\t" + _nDimRiserGroup.Value.ToString(inv),
                    "DimRisers2\t" + Bv(_cbDimRisers.Checked), "DimHoriz2\t" + Bv(_cbDimHoriz.Checked),
                    "DimJog\t" + Bv(_cbDimJog.Checked), "DimJogMm\t" + _nJog.Value.ToString(inv), "DimType\t" + _cmbDimType.SelectedItem
                };
                foreach (DataGridViewRow r in _grid.Rows)
                    lines.Add($"Type\t{((PipeType)r.Tag).Name}\t{r.Cells[1].Value}\t{r.Cells[2].Value}\t{r.Cells[3].Value}");
                File.WriteAllLines(FilePath, lines, Encoding.UTF8);
            }
            catch { }
        }

        static CheckBox Cb(Control p, string t, int x, int y, bool on) { var c = new CheckBox { Text = t, Left = x, Top = y, Width = 410, Checked = on }; p.Controls.Add(c); return c; }
        static NumericUpDown Num(Control p, int x, int y, decimal v, decimal min, decimal max)
        { var n = new NumericUpDown { Left = x, Top = y, Width = 100, Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, v)), ThousandsSeparator = true }; p.Controls.Add(n); return n; }
    }
}
