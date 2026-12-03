using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Окно «Расстановка отверстий».</summary>
    public class OpeningForm : Form
    {
        readonly OpeningOptions _o;
        readonly List<(long Id, string Text, string Group)> _links = new List<(long, string, string)>();
        readonly CheckedListBox _lbLinks;
        readonly CheckBox _cbPipes, _cbDucts, _cbTrays, _cbConduits, _cbIns, _cbColor, _cbAvoid, _cbAvoidKr, _cbAvoidSlab, _cbForce, _cbKrW, _cbKrF, _cbKrFd, _cbArW, _cbArF, _cbArC, _cbArR,
                          _cbExtra, _cbMerge, _cbShafts, _cbDelete;
        readonly ComboBox _cmbSymbol, _cmbInsert, _cmbExtraMode, _cmbShaftWs, _cmbScope, _cmbView;
        readonly DataGridView _gridFixed;
        readonly List<DB.View> _views;
        public long ChosenViewId { get; private set; }
        readonly TextBox _tbW, _tbH, _tbD;
        readonly NumericUpDown _nClear, _nT1, _nT2, _nE1, _nE2, _nE3, _nProtrude, _nRound, _nMergeE, _nMergeB, _nWallGap, _nSlabGap;
        public OpeningOptions Options => _o;

        public OpeningForm(DB.Document doc, int selectedCount, DB.View activeView)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _o = OpeningOptions.Load();
            _views = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v => !v.IsTemplate && (v is DB.ViewPlan || v is DB.ViewSection || v is DB.View3D))
                .OrderBy(v => v.Name, NaturalComparer.Instance).ToList();
            Text = "Расстановка отверстий — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1240, 600);

            CheckBox Cb(Control p, string t, int x, int y, int w, bool on) { var c = new CheckBox { Text = t, Left = x, Top = y, Width = w, Checked = on }; p.Controls.Add(c); return c; }
            Label Lb(Control p, string t, int x, int y, int w) { var l = new Label { Text = t, Left = x, Top = y + 3, Width = w }; p.Controls.Add(l); return l; }
            NumericUpDown Nm(Control p, int x, int y, int w, double v, int max)
            {
                var n = new NumericUpDown { Left = x, Top = y, Width = w, Minimum = 0, Maximum = max, Value = (decimal)Math.Max(0, Math.Min(max, v)), Increment = 10 };
                p.Controls.Add(n); return n;
            }

            // ---- сети основной модели
            var g1 = new GroupBox { Text = "Сети основной модели", Left = 8, Top = 6, Width = 436, Height = 104 };
            _cbPipes = Cb(g1, "Трубы", 10, 22, 90, _o.Pipes);
            _cbDucts = Cb(g1, "Воздуховоды", 104, 22, 110, _o.Ducts);
            _cbTrays = Cb(g1, "Кабельные лотки", 218, 22, 130, _o.Trays);
            _cbConduits = Cb(g1, "Короба", 352, 22, 76, _o.Conduits);
            _cbIns = Cb(g1, "С учётом изоляции", 10, 48, 200, _o.Insulation);
            Lb(g1, "Где:", 10, 74, 36);
            _cmbScope = new ComboBox { Left = 48, Top = 74, Width = 170, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbScope.Items.AddRange(new object[] { "Вся модель", "Активный вид", "Выбранный вид", $"Выделенные элементы ({selectedCount})" });
            _cmbScope.SelectedIndex = Math.Max(0, Math.Min(3, _o.Scope == 3 && selectedCount == 0 ? 0 : (_o.ViewOnly && _o.Scope == 0 ? 1 : _o.Scope)));
            if (selectedCount > 0 && _o.Scope != 3) _cmbScope.SelectedIndex = 3;           // есть выделение — предложить его
            _cmbView = new ComboBox { Left = 224, Top = 74, Width = 202, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 360 };
            foreach (var v in _views) _cmbView.Items.Add(v.Name);
            int av = activeView == null ? -1 : _views.FindIndex(v => v.Id == activeView.Id);
            if (_cmbView.Items.Count > 0) _cmbView.SelectedIndex = Math.Max(0, av);
            _cmbView.Enabled = _cmbScope.SelectedIndex == 2;
            _cmbScope.SelectedIndexChanged += (s, e) => _cmbView.Enabled = _cmbScope.SelectedIndex == 2;
            g1.Controls.AddRange(new Control[] { _cmbScope, _cmbView });
            Controls.Add(g1);

            // ---- связи и конструкции
            var g2 = new GroupBox { Text = "Связи и конструкции", Left = 8, Top = 116, Width = 436, Height = 300 };
            _lbLinks = new CheckedListBox { Left = 10, Top = 22, Width = 416, Height = 168, CheckOnClick = true, IntegralHeight = false };
            try
            {
                foreach (var li in LinkService.ReadLinks(doc, LinkSettings.Load()).Where(l => l.Loaded))
                    foreach (var inst in li.Instances)
                    {
                        string grp = string.IsNullOrEmpty(li.Group) ? "—" : li.Group;
                        _links.Add((inst.Id.Value, $"{li.TypeName}   [{grp}]", grp));
                    }
            }
            catch { }
            foreach (var l in _links)
                _lbLinks.Items.Add(l.Text, string.Equals(l.Group, "КР", StringComparison.OrdinalIgnoreCase) || string.Equals(l.Group, "АР", StringComparison.OrdinalIgnoreCase));
            g2.Controls.Add(_lbLinks);
            Lb(g2, "КР:", 10, 196, 30);
            _cbKrW = Cb(g2, "стены", 44, 196, 70, _o.KrWalls);
            _cbKrF = Cb(g2, "перекрытия", 118, 196, 100, _o.KrFloors);
            _cbKrFd = Cb(g2, "фундаменты", 222, 196, 110, _o.KrFound);
            Lb(g2, "АР:", 10, 222, 30);
            _cbArW = Cb(g2, "стены", 44, 222, 70, _o.ArWalls);
            _cbArF = Cb(g2, "перекрытия", 118, 222, 100, _o.ArFloors);
            _cbArC = Cb(g2, "потолки", 222, 222, 84, _o.ArCeilings);
            _cbArR = Cb(g2, "крыши", 310, 222, 80, _o.ArRoofs);
            g2.Controls.Add(new Label
            {
                Text = "Раздел связи (КР / АР) задаётся в блоке «Связанные файлы»; связь без раздела проверяется как АР.",
                Left = 10, Top = 252, Width = 416, Height = 40, ForeColor = SystemColors.GrayText
            });
            Controls.Add(g2);

            // ---- шахты и прежние боксы
            var g3 = new GroupBox { Text = "Шахты и прежние боксы", Left = 8, Top = 422, Width = 436, Height = 120 };
            _cbShafts = Cb(g3, "Шахты из рабочего набора:", 10, 22, 200, _o.Shafts);
            _cmbShaftWs = new ComboBox { Left = 214, Top = 21, Width = 212, DropDownStyle = ComboBoxStyle.DropDown, Text = _o.ShaftWorkset };
            try
            {
                if (doc.IsWorkshared)
                    foreach (var w in new DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset).Select(x => x.Name).OrderBy(x => x)) _cmbShaftWs.Items.Add(w);
            }
            catch { }
            _cmbShaftWs.Text = _o.ShaftWorkset;
            g3.Controls.Add(_cmbShaftWs);
            g3.Controls.Add(new Label
            {
                Text = "Сети внутри шахты отдельных отверстий не получают: отверстие — по пересечению шахты с конструкцией, без зазора.",
                Left = 10, Top = 50, Width = 416, Height = 34, ForeColor = SystemColors.GrayText
            });
            _cbDelete = Cb(g3, "Удалить прежние боксы плагина перед расстановкой", 10, 88, 400, _o.DeleteOld);
            Controls.Add(g3);

            // ---- бокс
            var g4 = new GroupBox { Text = "Бокс (семейство обобщённой модели)", Left = 452, Top = 6, Width = 440, Height = 150 };
            _cmbSymbol = new ComboBox { Left = 10, Top = 22, Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var s in new DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_GenericModel).OfClass(typeof(DB.FamilySymbol))
                         .Cast<DB.FamilySymbol>().Select(s => s.FamilyName + " : " + s.Name).OrderBy(x => x, NaturalComparer.Instance))
                _cmbSymbol.Items.Add(s);
            int si = _cmbSymbol.Items.IndexOf(_o.Symbol);
            if (si >= 0) _cmbSymbol.SelectedIndex = si; else if (_cmbSymbol.Items.Count > 0) _cmbSymbol.SelectedIndex = 0;
            g4.Controls.Add(_cmbSymbol);
            Lb(g4, "Параметры: ширина", 10, 54, 120);
            _tbW = new TextBox { Left = 132, Top = 54, Width = 90, Text = _o.PW };
            Lb(g4, "высота", 230, 54, 50);
            _tbH = new TextBox { Left = 282, Top = 54, Width = 148, Text = _o.PH };
            Lb(g4, "глубина", 10, 84, 120);
            _tbD = new TextBox { Left = 132, Top = 84, Width = 90, Text = _o.PD };
            Lb(g4, "вставка", 230, 84, 50);
            _cmbInsert = new ComboBox { Left = 282, Top = 84, Width = 148, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbInsert.Items.AddRange(new object[] { "в центре бокса", "в центре низа" });
            _cmbInsert.SelectedIndex = _o.BottomInsert ? 1 : 0;
            g4.Controls.AddRange(new Control[] { _tbW, _tbH, _tbD, _cmbInsert });
            g4.Controls.Add(new Label
            {
                Text = "Ось X семейства — ширина, Y — глубина, Z — высота. Стена: ширина вдоль стены, глубина — толщина; плита: высота — толщина.",
                Left = 10, Top = 112, Width = 420, Height = 34, ForeColor = SystemColors.GrayText
            });
            Controls.Add(g4);

            // ---- зазоры
            var g5 = new GroupBox { Text = "Зазоры", Left = 452, Top = 162, Width = 440, Height = 228 };
            Lb(g5, "Зазор от грани элемента (с каждой стороны), мм:", 10, 22, 316);
            _nClear = Nm(g5, 330, 22, 100, _o.ClearMm, 1000);
            _cbExtra = Cb(g5, "Дополнительный зазор по ЗнП (по длине отверстия):", 10, 52, 420, _o.Extra);
            Lb(g5, "до", 30, 80, 24); _nT1 = Nm(g5, 56, 80, 70, _o.T1, 10000); Lb(g5, "мм — +", 130, 80, 50); _nE1 = Nm(g5, 182, 80, 60, _o.E1, 1000); Lb(g5, "мм", 246, 80, 30);
            Lb(g5, "до", 30, 108, 24); _nT2 = Nm(g5, 56, 108, 70, _o.T2, 10000); Lb(g5, "мм — +", 130, 108, 50); _nE2 = Nm(g5, 182, 108, 60, _o.E2, 1000); Lb(g5, "мм", 246, 108, 30);
            Lb(g5, "больше — +", 30, 136, 96); _nE3 = Nm(g5, 182, 136, 60, _o.E3, 1000); Lb(g5, "мм", 246, 136, 30);
            _cmbExtraMode = new ComboBox { Left = 282, Top = 80, Width = 148, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbExtraMode.Items.AddRange(new object[] { "с каждой стороны", "к размеру (всего)" });
            _cmbExtraMode.SelectedIndex = _o.ExtraPerSide ? 0 : 1;
            g5.Controls.Add(_cmbExtraMode);
            Lb(g5, "Выступ бокса за грань конструкции, мм:", 10, 166, 300);
            _nProtrude = Nm(g5, 330, 166, 100, _o.ProtrudeMm, 500);
            Lb(g5, "Округлять размеры вверх до, мм:", 10, 194, 300);
            _nRound = Nm(g5, 330, 194, 100, _o.RoundMm, 500);
            Controls.Add(g5);

            // ---- объединение
            var g6 = new GroupBox { Text = "Объединение отверстий (в одной стене / плите)", Left = 452, Top = 396, Width = 440, Height = 110 };
            _cbMerge = Cb(g6, "Объединять, если между элементами меньше, мм:", 10, 22, 316, _o.Merge);
            _nMergeE = Nm(g6, 330, 22, 100, _o.MergeElemMm, 10000);
            Lb(g6, "…или между гранями боксов меньше, мм:", 30, 52, 296);
            _nMergeB = Nm(g6, 330, 52, 100, _o.MergeBoxMm, 10000);
            g6.Controls.Add(new Label { Text = "Объединённый бокс охватывает все отверстия группы.", Left = 10, Top = 82, Width = 420, ForeColor = SystemColors.GrayText });
            Controls.Add(g6);

            // ---- подкраска и стены АР
            var g7 = new GroupBox { Text = "Подкраска, примыкающие стены и перекрытия", Left = 900, Top = 6, Width = 332, Height = 276 };
            _cbColor = Cb(g7, "Подкрасить боксы на виде", 10, 22, 312, _o.Colorize);
            g7.Controls.Add(new Label { Text = "Новый — зелёный, объединённый — синий, смещённый от стены — фиолетовый (фильтры вида).",
                                        Left = 30, Top = 46, Width = 292, Height = 34, ForeColor = SystemColors.GrayText });
            _cbAvoid = Cb(g7, "Смещать боксы в плитах от стен:", 10, 84, 214, _o.AvoidWalls);
            _cbAvoidKr = Cb(g7, "и КР", 226, 84, 96, _o.AvoidKrWalls);
            UiTips.New().SetToolTip(_cbAvoidKr, "Снято — только стены АР; отмечено — стены АР и КР.");
            Lb(g7, "стена у плиты в пределах, мм:", 30, 110, 196);
            _nWallGap = Nm(g7, 230, 110, 92, _o.WallGapMm, 5000);
            g7.Controls.Add(new Label { Text = "По проекции на стену; трубы остаются внутри (иначе зазор подрезается по грани).",
                                        Left = 30, Top = 136, Width = 292, Height = 32, ForeColor = SystemColors.GrayText });
            _cbAvoidSlab = Cb(g7, "Смещать боксы в стенах от перекрытий (по высоте)", 10, 172, 312, _o.AvoidSlabs);
            Lb(g7, "перекрытие за гранью стены в пределах, мм:", 30, 198, 196);
            _nSlabGap = Nm(g7, 230, 198, 92, _o.SlabGapMm, 5000);
            UiTips.New().SetToolTip(_cbAvoidSlab, "Бокс в стене, попадающий на плиту (сверху или снизу, в т.ч. плиту, примыкающую к грани стены), " +
                                                  "сдвигается вверх или вниз; если трубы не дают — подрезается по низу/верху плиты.");
            _cbForce = Cb(g7, "Сдвигать, даже если трубы выйдут из бокса", 10, 226, 312, _o.ForceShift);
            UiTips.New().SetToolTip(_cbForce, "Снято — если при сдвиге от стены/перекрытия трубы вышли бы из бокса, бокс подрезается по грани или помечается для ручной проверки. " +
                                              "Отмечено — бокс всё равно сдвигается (в комментарии — «ТРУБА ВЫХОДИТ ИЗ БОКСА»).");
            _cbAvoidSlab.CheckedChanged += (s1, e1) => _nSlabGap.Enabled = _cbAvoidSlab.Checked;
            _nSlabGap.Enabled = _cbAvoidSlab.Checked;
            _cbAvoid.CheckedChanged += (s0, e0) => { _cbAvoidKr.Enabled = _nWallGap.Enabled = _cbAvoid.Checked; };
            _cbAvoidKr.Enabled = _nWallGap.Enabled = _cbAvoid.Checked;
            Controls.Add(g7);

            // ---- фиксированный габарит
            var g8 = new GroupBox { Text = "Фиксированный габарит бокса для семейств", Left = 900, Top = 288, Width = 332, Height = 254 };
            _gridFixed = new DataGridView
            {
                Left = 10, Top = 22, Width = 312, Height = 150, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter,
                ScrollBars = ScrollBars.Vertical
            };
            var famCol = new DataGridViewComboBoxColumn { HeaderText = "Семейство", FillWeight = 62, FlatStyle = FlatStyle.Flat, DropDownWidth = 320 };
            famCol.Items.Add("");
            foreach (var fn in new DB.FilteredElementCollector(doc).OfClass(typeof(DB.FamilySymbol)).Cast<DB.FamilySymbol>()
                         .Where(fs => fs.Category != null && fs.Category.CategoryType == DB.CategoryType.Model && fs.Category.Id.Value != (long)DB.BuiltInCategory.OST_GenericModel)
                         .Select(fs => fs.FamilyName).Distinct().OrderBy(x => x, NaturalComparer.Instance))
                famCol.Items.Add(fn);
            _gridFixed.Columns.Add(famCol);
            _gridFixed.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Р1, мм", FillWeight = 19 });
            _gridFixed.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Р2, мм", FillWeight = 19 });
            _gridFixed.DataError += (s, e) => { e.ThrowException = false; };
            for (int i = 0; i < 10; i++)
            {
                var fx = i < _o.Fixed.Count ? _o.Fixed[i] : null;
                string fam = fx?.Family ?? "";
                if (fam.Length > 0 && !famCol.Items.Contains(fam)) famCol.Items.Add(fam);
                _gridFixed.Rows.Add(fam, fx == null ? "" : fx.S1.ToString("0.##"), fx == null ? "" : fx.S2.ToString("0.##"));
            }
            g8.Controls.Add(_gridFixed);
            g8.Controls.Add(new Label
            {
                Text = "Пересечение семейства с конструкцией → бокс этого размера по центру пересечения, без зазоров и объединения; трубы внутри него " +
                       "отдельных отверстий не получают. Стена: Р1 — вдоль стены, Р2 — высота; плита: Р1 — вдоль кромки, Р2 — поперёк.",
                Left = 10, Top = 176, Width = 312, Height = 72, ForeColor = SystemColors.GrayText
            });
            Controls.Add(g8);

            var ok = new Button { Text = "Расставить", Left = 1036, Top = 556, Width = 100, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 1142, Top = 556, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += (s, e) => OnOk();
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            FluentTheme.Apply(this);
        }

        void OnOk()
        {
            if (_cmbSymbol.SelectedItem == null) { MessageBox.Show(this, "Загрузите в проект и выберите семейство бокса (обобщённая модель).", Text); return; }
            if (_lbLinks.CheckedIndices.Count == 0) { MessageBox.Show(this, "Отметьте связи, с которыми искать пересечения.", Text); return; }
            _o.Pipes = _cbPipes.Checked; _o.Ducts = _cbDucts.Checked; _o.Trays = _cbTrays.Checked; _o.Conduits = _cbConduits.Checked;
            _o.Insulation = _cbIns.Checked; _o.ViewOnly = false;
            _o.Scope = _cmbScope.SelectedIndex;
            if (_o.Scope == 2)
            {
                if (_cmbView.SelectedIndex < 0) { MessageBox.Show(this, "Выберите вид.", Text); return; }
                ChosenViewId = _views[_cmbView.SelectedIndex].Id.Value;
            }
            _o.Colorize = _cbColor.Checked; _o.AvoidWalls = _cbAvoid.Checked; _o.AvoidKrWalls = _cbAvoidKr.Checked; _o.WallGapMm = (double)_nWallGap.Value; _o.AvoidSlabs = _cbAvoidSlab.Checked; _o.ForceShift = _cbForce.Checked; _o.SlabGapMm = (double)_nSlabGap.Value;
            _gridFixed.EndEdit();
            _o.Fixed = new List<FixedSize>();
            foreach (DataGridViewRow r in _gridFixed.Rows)
            {
                string fam = (r.Cells[0].Value as string ?? "").Trim();
                if (fam.Length == 0) continue;
                double.TryParse((r.Cells[1].Value as string ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s1);
                double.TryParse((r.Cells[2].Value as string ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s2);
                if (s1 <= 0 || s2 <= 0) { MessageBox.Show(this, $"Фиксированный габарит «{fam}»: укажите оба размера.", Text); return; }
                _o.Fixed.Add(new FixedSize { Family = fam, S1 = s1, S2 = s2 });
            }
            _o.KrWalls = _cbKrW.Checked; _o.KrFloors = _cbKrF.Checked; _o.KrFound = _cbKrFd.Checked;
            _o.ArWalls = _cbArW.Checked; _o.ArFloors = _cbArF.Checked; _o.ArCeilings = _cbArC.Checked; _o.ArRoofs = _cbArR.Checked;
            _o.LinkIds = new HashSet<long>(_lbLinks.CheckedIndices.Cast<int>().Select(i => _links[i].Id));
            _o.Symbol = (string)_cmbSymbol.SelectedItem;
            _o.PW = _tbW.Text.Trim(); _o.PH = _tbH.Text.Trim(); _o.PD = _tbD.Text.Trim();
            _o.BottomInsert = _cmbInsert.SelectedIndex == 1;
            _o.ClearMm = (double)_nClear.Value; _o.Extra = _cbExtra.Checked; _o.ExtraPerSide = _cmbExtraMode.SelectedIndex == 0;
            _o.T1 = (double)_nT1.Value; _o.T2 = (double)_nT2.Value; _o.E1 = (double)_nE1.Value; _o.E2 = (double)_nE2.Value; _o.E3 = (double)_nE3.Value;
            _o.ProtrudeMm = (double)_nProtrude.Value; _o.RoundMm = (double)_nRound.Value;
            _o.Merge = _cbMerge.Checked; _o.MergeElemMm = (double)_nMergeE.Value; _o.MergeBoxMm = (double)_nMergeB.Value;
            _o.Shafts = _cbShafts.Checked; _o.ShaftWorkset = _cmbShaftWs.Text.Trim(); _o.DeleteOld = _cbDelete.Checked;
            if (_o.T2 <= _o.T1) { MessageBox.Show(this, "Вторая граница доп. зазора должна быть больше первой.", Text); return; }
            _o.Save();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
