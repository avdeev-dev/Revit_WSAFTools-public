using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using BIC = Autodesk.Revit.DB.BuiltInCategory;

namespace VKiPT.Utilities
{
    /// <summary>Окно настроек (WinForms без дизайнера — работает на .NET Framework 4.8 и .NET 8/10).</summary>
    public class SettingsForm : Form
    {
        readonly CheckSettings _s;
        readonly Dictionary<string, RoomRule> _rules;

        // «Общие»
        NumericUpDown _nMin, _nStep, _nCluster, _nPad, _nSlope, _nDepth;
        CheckedListBox _lbFloorSrc, _lbMepSrc, _lbFloorCat, _lbMepCat;
        CheckBox _cbDelete, _cbExcel;

        // «Помещения»
        CheckBox _cbUseRooms, _cbOutside;
        ComboBox _cmbRoomSrc, _cmbParam;
        Button _btnLoad, _btnBulk;
        NumericUpDown _nBulk;
        DataGridView _grid;
        Label _lblRooms;

        // «Отображение»
        CheckBox _cbFill, _cbFrames, _cbLegend;
        RadioButton _rbPart, _rbWhole;
        DataGridView _gridDisc, _gridSrc;
        Button _btnOther;
        // «Секущие диапазоны»
        CheckBox _cbCallouts, _cbCopy, _cbCopyRange;
        NumericUpDown _nBottomOff, _nCalloutPad;

        readonly List<DisciplineColor> _discs;
        DisciplineColor _other;
        IList<ModelSource> _sources;
        const string AutoItem = "(авто)";

        public List<ModelSource> FloorSources { get; private set; } = new List<ModelSource>();
        public List<ModelSource> MepSources { get; private set; } = new List<ModelSource>();
        public ModelSource RoomSource { get; private set; }

        class CatItem
        {
            public BIC Cat; public string Name;
            public override string ToString() => Name;
        }

        static readonly (string Caption, string Param)[] Params =
        {
            ("Имя помещения", "ROOM_NAME"),
            ("Назначение", "ROOM_DEPARTMENT"),
            ("Занятость", "ROOM_OCCUPANCY"),
        };

        static readonly Regex ArName = new Regex(@"(^|[_\-\s\.])(АР|AR)([_\-\s\.\d]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        readonly Autodesk.Revit.DB.Document _doc;
        CheckBox _cbTiles;
        ComboBox _cmbLib;
        NumericUpDown _nDilate;
        Label _lblTiles;

        public SettingsForm(CheckSettings s, IList<ModelSource> sources, Autodesk.Revit.DB.Document doc = null)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _s = s;
            _doc = doc;
            _discs = s.Disciplines.Select(d => d.Clone()).ToList();
            _other = s.OtherDiscipline.Clone();
            _sources = sources;
            _rules = s.RoomRules.ToDictionary(kv => kv.Key,
                kv => new RoomRule { MinMm = kv.Value.MinMm, Check = kv.Value.Check },
                StringComparer.OrdinalIgnoreCase);

            Text = "Проверка высоты в чистоте — " + VersionInfo.Display;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(720, 680);

            var tabs = new TabControl { Left = 8, Top = 8, Width = 704, Height = 622 };
            var tGeneral = new TabPage("Общие");
            var tRooms = new TabPage("Помещения");
            var tView = new TabPage("Отображение");
            var tRange = new TabPage("Секущие диапазоны");
            tabs.TabPages.Add(tGeneral);
            tabs.TabPages.Add(tRooms);
            tabs.TabPages.Add(tView);
            tabs.TabPages.Add(tRange);
            Controls.Add(tabs);

            BuildGeneral(tGeneral, sources);
            BuildRooms(tRooms, sources);
            BuildView(tView);
            BuildRange(tRange);

            var ok = new Button { Text = "Проверить", Left = 496, Top = 640, Width = 104, Height = 30 };
            var cancel = new Button { Text = "Отмена", Left = 608, Top = 640, Width = 104, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;

            UpdateRoomControls();
            if (_s.UseRooms) LoadRooms();
            FluentTheme.Apply(this);
        }

        // ------------------------------------------------------------------ Общие

        void BuildGeneral(Control page, IList<ModelSource> sources)
        {
            int y = 10;
            _nMin = AddNum(page, "Общая минимальная высота в чистоте, мм", _s.MinClearHeightMm, 100, 20000, ref y);
            _nStep = AddNum(page, "Шаг точек замера вдоль элементов, мм", _s.SampleStepMm, 50, 5000, ref y);
            _nCluster = AddNum(page, "Объединять нарушения в зону в пределах, мм", _s.ClusterSizeMm, 100, 20000, ref y);
            _nPad = AddNum(page, "Отступ рамки от зоны, мм", _s.MarkPaddingMm, 0, 5000, ref y);
            _nSlope = AddNum(page, "Пропускать элементы с уклоном более, °", _s.MaxSlopeDeg, 1, 89, ref y, 1);
            _nDepth = AddNum(page, "Искать пол не глубже, мм (от низа элемента)", _s.MaxSearchDepthMm, 500, 50000, ref y);

            y += 4;
            AddLabel(page, "Модели с полами (АР):", 8, y);
            AddLabel(page, "Модели с инженерией (ОВ, ВК, ЭОМ…):", 350, y);
            y += 20;
            _lbFloorSrc = AddList(page, 8, y, 334, 130);
            _lbMepSrc = AddList(page, 350, y, 334, 130);
            y += 138;

            bool anyLinks = sources.Any(x => !x.IsHost);
            foreach (var src in sources)
            {
                bool isAr = !src.IsHost && ArName.IsMatch(src.Key);
                bool floorDef = _s.HasSavedSources ? _s.FloorSourceKeys.Contains(src.Key) : (src.IsHost ? !anyLinks : isAr);
                bool mepDef = _s.HasSavedSources ? _s.MepSourceKeys.Contains(src.Key) : (src.IsHost ? !anyLinks : !isAr);
                _lbFloorSrc.Items.Add(src, floorDef);
                _lbMepSrc.Items.Add(src, mepDef);
            }

            AddLabel(page, "Категории пола:", 8, y);
            AddLabel(page, "Категории инженерии (низ элемента):", 350, y);
            y += 20;
            _lbFloorCat = AddList(page, 8, y, 334, 180);
            _lbMepCat = AddList(page, 350, y, 334, 180);
            foreach (var c in CategoryCatalog.Floor)
                _lbFloorCat.Items.Add(new CatItem { Cat = c.Cat, Name = c.Name }, _s.FloorCategories.Contains(c.Cat));
            foreach (var c in CategoryCatalog.Mep)
                _lbMepCat.Items.Add(new CatItem { Cat = c.Cat, Name = c.Name }, _s.MepCategories.Contains(c.Cat));
            y += 188;

            _cbDelete = new CheckBox { Text = "Удалить прежние метки на виде", Left = 8, Top = y, Width = 330, Checked = _s.DeleteOldMarks };
            _cbExcel = new CheckBox { Text = "Выгрузить отчёт в Excel", Left = 350, Top = y, Width = 330, Checked = _s.ExportExcel };
            page.Controls.Add(_cbDelete); page.Controls.Add(_cbExcel);
        }

        // ------------------------------------------------------------------ Помещения

        void BuildRooms(Control page, IList<ModelSource> sources)
        {
            int y = 10;
            _cbUseRooms = new CheckBox
            {
                Text = "Учитывать помещения: своя минимальная высота для каждого типа помещения",
                Left = 8, Top = y, Width = 680, Checked = _s.UseRooms
            };
            page.Controls.Add(_cbUseRooms);
            y += 32;

            AddLabel(page, "Модель с помещениями:", 8, y + 3, 200);
            _cmbRoomSrc = new ComboBox { Left = 210, Top = y, Width = 474, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var src in sources) _cmbRoomSrc.Items.Add(src);
            int idx = sources.ToList().FindIndex(x => x.Key == _s.RoomSourceKey);
            if (idx < 0) idx = sources.ToList().FindIndex(x => !x.IsHost && ArName.IsMatch(x.Key));
            if (idx < 0) idx = 0;
            if (_cmbRoomSrc.Items.Count > 0) _cmbRoomSrc.SelectedIndex = idx;
            page.Controls.Add(_cmbRoomSrc);
            y += 32;

            AddLabel(page, "Тип помещения — по параметру:", 8, y + 3, 200);
            _cmbParam = new ComboBox { Left = 210, Top = y, Width = 250, DropDownStyle = ComboBoxStyle.DropDown };
            foreach (var p in Params) _cmbParam.Items.Add(p.Caption);
            var known = Params.FirstOrDefault(p => p.Param == _s.RoomParam);
            _cmbParam.Text = known.Caption ?? _s.RoomParam;
            page.Controls.Add(_cmbParam);
            _btnLoad = new Button { Text = "Считать помещения", Left = 470, Top = y - 1, Width = 214, Height = 26 };
            page.Controls.Add(_btnLoad);
            y += 32;

            _lblRooms = new Label { Left = 8, Top = y, Width = 676, ForeColor = SystemColors.GrayText,
                                    Text = "Нажмите «Считать помещения». Можно ввести имя любого текстового параметра помещения." };
            page.Controls.Add(_lblRooms);
            y += 24;

            _grid = new DataGridView
            {
                Left = 8, Top = y, Width = 676, Height = 360,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, MultiSelect = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Тип помещения", ReadOnly = true, FillWeight = 52 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Кол-во", ReadOnly = true, FillWeight = 12 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Мин. высота, мм", FillWeight = 20 });
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Проверять", FillWeight = 16 });
            _grid.CurrentCellDirtyStateChanged += (o, e) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            page.Controls.Add(_grid);
            y += 368;

            AddLabel(page, "Задать высоту выделенным строкам, мм:", 8, y + 3, 260);
            _nBulk = new NumericUpDown { Left = 270, Top = y, Width = 110, Minimum = 100, Maximum = 20000,
                                         Increment = 50, ThousandsSeparator = true, Value = (decimal)Clamp(_s.MinClearHeightMm, 100, 20000) };
            _btnBulk = new Button { Text = "Применить", Left = 390, Top = y - 1, Width = 120, Height = 26 };
            page.Controls.Add(_nBulk); page.Controls.Add(_btnBulk);
            y += 34;

            _cbOutside = new CheckBox
            {
                Text = "Проверять места вне помещений (по общей минимальной высоте)",
                Left = 8, Top = y, Width = 676, Checked = _s.CheckOutsideRooms
            };
            page.Controls.Add(_cbOutside);
            y += 26;

            page.Controls.Add(new Label
            {
                Left = 8, Top = y, Width = 676, Height = 34, ForeColor = SystemColors.GrayText,
                Text = "Отмечаются только места, где расстояние от пола до низа элемента меньше высоты, " +
                       "заданной для типа помещения. Снимите «Проверять», чтобы исключить тип из проверки."
            });

            // события подключаем после инициализации
            _cbUseRooms.CheckedChanged += (o, e) =>
            {
                UpdateRoomControls();
                if (_cbUseRooms.Checked && _grid.Rows.Count == 0) LoadRooms();
            };
            _cmbRoomSrc.SelectedIndexChanged += (o, e) => { if (_cbUseRooms.Checked) LoadRooms(); };
            _cmbParam.SelectionChangeCommitted += (o, e) => BeginInvoke(new Action(() => { if (_cbUseRooms.Checked) LoadRooms(); }));
            _btnLoad.Click += (o, e) => LoadRooms();
            _btnBulk.Click += (o, e) => ApplyBulk();
        }

        void UpdateRoomControls()
        {
            bool on = _cbUseRooms.Checked;
            foreach (Control c in new Control[] { _cmbRoomSrc, _cmbParam, _btnLoad, _grid, _nBulk, _btnBulk, _cbOutside })
                c.Enabled = on;
        }

        string CurrentParam()
        {
            string t = _cmbParam.Text.Trim();
            if (t.Length == 0) return "ROOM_NAME";
            foreach (var p in Params)
                if (string.Equals(p.Caption, t, StringComparison.OrdinalIgnoreCase)) return p.Param;
            return t; // пользовательский параметр
        }

        void LoadRooms()
        {
            SaveGridToRules(out _);
            _grid.Rows.Clear();
            if (!(_cmbRoomSrc.SelectedItem is ModelSource src)) return;

            Cursor = Cursors.WaitCursor;
            try
            {
                var rooms = RoomReader.Read(src, CurrentParam());
                var groups = rooms.GroupBy(r => r.TypeKey, StringComparer.OrdinalIgnoreCase)
                                  .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (var g in groups)
                {
                    _rules.TryGetValue(g.Key, out RoomRule rule);
                    _grid.Rows.Add(g.Key, g.Count(),
                        ((int)(rule?.MinMm ?? (double)_nMin.Value)).ToString(CultureInfo.CurrentCulture),
                        rule?.Check ?? true);
                }
                _lblRooms.Text = rooms.Count == 0
                    ? "В выбранной модели нет размещённых помещений."
                    : $"Помещений: {rooms.Count}, типов: {groups.Count}. Высоту можно править прямо в таблице.";
            }
            catch (Exception ex)
            {
                _lblRooms.Text = "Ошибка чтения помещений: " + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        /// <summary>Переносит значения таблицы в правила. false — если есть некорректная высота.</summary>
        bool SaveGridToRules(out string badType)
        {
            badType = null;
            _grid.EndEdit();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                string key = row.Cells[0].Value as string;
                if (string.IsNullOrEmpty(key)) continue;

                string txt = Convert.ToString(row.Cells[2].Value, CultureInfo.CurrentCulture)?.Replace(" ", "").Replace("\u00A0", "");
                bool okNum = double.TryParse(txt, NumberStyles.Float, CultureInfo.CurrentCulture, out double mm)
                             || double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out mm);
                if (!okNum || mm < 100 || mm > 20000)
                {
                    badType = badType ?? key;
                    continue;
                }
                bool check = row.Cells[3].Value is bool b ? b : true;
                _rules[key] = new RoomRule { MinMm = mm, Check = check };
            }
            return badType == null;
        }

        void ApplyBulk()
        {
            var rows = new HashSet<DataGridViewRow>(_grid.SelectedRows.Cast<DataGridViewRow>());
            foreach (DataGridViewCell c in _grid.SelectedCells) rows.Add(c.OwningRow);
            foreach (var r in rows)
                r.Cells[2].Value = ((int)_nBulk.Value).ToString(CultureInfo.CurrentCulture);
        }


        // ------------------------------------------------------------------ Отображение

        void BuildView(Control page)
        {
            int y = 10;
            _cbFill = new CheckBox { Text = "Закрашивать элементы, нарушающие высоту (цвет по разделу)",
                                     Left = 8, Top = y, Width = 676, Checked = _s.MarkFill };
            page.Controls.Add(_cbFill);
            y += 26;
            _rbPart = new RadioButton { Text = "только нарушающий участок", Left = 28, Top = y, Width = 260, Checked = !_s.FillWholeElement };
            _rbWhole = new RadioButton { Text = "элемент целиком", Left = 300, Top = y, Width = 260, Checked = _s.FillWholeElement };
            page.Controls.Add(_rbPart); page.Controls.Add(_rbWhole);
            y += 26;
            _cbLegend = new CheckBox { Text = "Легенда цветов на виде", Left = 8, Top = y, Width = 330, Checked = _s.DrawLegend };
            _cbFrames = new CheckBox { Text = "Красные рамки и подписи зон", Left = 350, Top = y, Width = 330, Checked = _s.MarkFrames };
            page.Controls.Add(_cbLegend); page.Controls.Add(_cbFrames);
            y += 32;

            AddLabel(page, "Разделы и цвета. Ключевые слова ищутся как отдельные слова в имени файла связи:", 8, y, 676);
            y += 20;
            _gridDisc = new DataGridView
            {
                Left = 8, Top = y, Width = 676, Height = 170,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window
            };
            _gridDisc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Раздел", FillWeight = 16 });
            _gridDisc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ключевые слова (через запятую)", FillWeight = 64 });
            _gridDisc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Цвет (щёлкните)", ReadOnly = true, FillWeight = 20 });
            foreach (var d in _discs) AddDiscRow(d);
            _gridDisc.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 2) return;
                var d = (DisciplineColor)_gridDisc.Rows[e.RowIndex].Tag;
                if (PickColor(d)) PaintDiscRow(_gridDisc.Rows[e.RowIndex]);
            };
            _gridDisc.CellEndEdit += (o, e) => { SyncDiscs(); RefreshSources(); };
            page.Controls.Add(_gridDisc);
            y += 176;

            var btnAdd = new Button { Text = "Добавить раздел", Left = 8, Top = y, Width = 140, Height = 26 };
            var btnDel = new Button { Text = "Удалить раздел", Left = 156, Top = y, Width = 140, Height = 26 };
            AddLabel(page, "Цвет для остальных моделей:", 330, y + 4, 190);
            _btnOther = new Button { Left = 524, Top = y, Width = 160, Height = 26, FlatStyle = FlatStyle.Flat };
            PaintOther();
            page.Controls.Add(btnAdd); page.Controls.Add(btnDel); page.Controls.Add(_btnOther);
            btnAdd.Click += (o, e) =>
            {
                var d = new DisciplineColor { Name = "Новый", Keywords = "", R = 255, G = 0, B = 255 };
                _discs.Add(d);
                AddDiscRow(d);
                RefreshSources();
            };
            btnDel.Click += (o, e) =>
            {
                if (_gridDisc.CurrentCell == null) return;
                var row = _gridDisc.Rows[_gridDisc.CurrentCell.RowIndex];
                _discs.Remove((DisciplineColor)row.Tag);
                _gridDisc.Rows.Remove(row);
                RefreshSources();
            };
            _btnOther.Click += (o, e) => { if (PickColor(_other)) PaintOther(); };
            y += 36;

            AddLabel(page, "Раздел каждой модели (можно назначить вручную):", 8, y, 676);
            y += 20;
            _gridSrc = new DataGridView
            {
                Left = 8, Top = y, Width = 676, Height = 190,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnEnter
            };
            _gridSrc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Модель", ReadOnly = true, FillWeight = 56 });
            _gridSrc.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Определено автоматически", ReadOnly = true, FillWeight = 22 });
            _gridSrc.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Назначить", FillWeight = 22, FlatStyle = FlatStyle.Flat });
            _gridSrc.DataError += (o, e) => { e.ThrowException = false; };
            foreach (var src in _sources)
            {
                int i = _gridSrc.Rows.Add(src.DisplayName, "", AutoItem);
                _gridSrc.Rows[i].Tag = src;
            }
            page.Controls.Add(_gridSrc);
            RefreshSources(initial: true);

            _cbFill.CheckedChanged += (o, e) => { _rbPart.Enabled = _rbWhole.Enabled = _cbLegend.Enabled = _cbFill.Checked; };
            _rbPart.Enabled = _rbWhole.Enabled = _cbLegend.Enabled = _cbFill.Checked;
        }

        void AddDiscRow(DisciplineColor d)
        {
            int i = _gridDisc.Rows.Add(d.Name, d.Keywords, "");
            _gridDisc.Rows[i].Tag = d;
            PaintDiscRow(_gridDisc.Rows[i]);
        }

        void PaintDiscRow(DataGridViewRow row)
        {
            var d = (DisciplineColor)row.Tag;
            var c = Color.FromArgb(d.R, d.G, d.B);
            row.Cells[2].Style.BackColor = c;
            row.Cells[2].Style.SelectionBackColor = c;
            row.Cells[2].Value = $"{d.R}, {d.G}, {d.B}";
            row.Cells[2].Style.ForeColor = row.Cells[2].Style.SelectionForeColor =
                (d.R * 299 + d.G * 587 + d.B * 114) / 1000 > 140 ? Color.Black : Color.White;
        }

        void PaintOther()
        {
            var c = Color.FromArgb(_other.R, _other.G, _other.B);
            _btnOther.BackColor = c;
            _btnOther.ForeColor = (_other.R * 299 + _other.G * 587 + _other.B * 114) / 1000 > 140 ? Color.Black : Color.White;
            _btnOther.Text = _other.Name;
        }

        bool PickColor(DisciplineColor d)
        {
            using (var dlg = new ColorDialog { Color = Color.FromArgb(d.R, d.G, d.B), FullOpen = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                d.R = dlg.Color.R; d.G = dlg.Color.G; d.B = dlg.Color.B;
                return true;
            }
        }

        void SyncDiscs()
        {
            foreach (DataGridViewRow row in _gridDisc.Rows)
            {
                var d = (DisciplineColor)row.Tag;
                d.Name = (Convert.ToString(row.Cells[0].Value) ?? "").Trim();
                d.Keywords = (Convert.ToString(row.Cells[1].Value) ?? "").Trim();
            }
        }

        /// <summary>Пересчитывает «авто»-раздел моделей и список для ручного выбора.</summary>
        void RefreshSources(bool initial = false)
        {
            if (_gridSrc == null) return;
            var tmp = new CheckSettings { Disciplines = _discs, OtherDiscipline = _other };
            var names = new List<string> { AutoItem };
            names.AddRange(_discs.Select(d => d.Name).Where(nm => nm.Length > 0).Distinct());
            names.Add(_other.Name);

            var col = (DataGridViewComboBoxColumn)_gridSrc.Columns[2];
            col.Items.Clear();
            foreach (var nm in names) col.Items.Add(nm);

            foreach (DataGridViewRow row in _gridSrc.Rows)
            {
                var src = (ModelSource)row.Tag;
                row.Cells[1].Value = tmp.AutoDiscipline(src.Doc?.Title ?? src.DisplayName).Name;
                string current = initial
                    ? (_s.DisciplineOverrides.TryGetValue(src.Key, out var ov) ? ov : AutoItem)
                    : Convert.ToString(row.Cells[2].Value);
                row.Cells[2].Value = names.Contains(current) ? current : AutoItem;
            }
        }


        // ------------------------------------------------------------------ Секущие диапазоны

        void BuildRange(Control page)
        {
            int y = 10;
            page.Controls.Add(new Label
            {
                Left = 8, Top = y, Width = 676, Height = 48, ForeColor = SystemColors.GrayText,
                Text = "Выносной вид на каждую зону: секущая плоскость = пол + требуемая высота, низ — чуть выше пола. " +
                       "Элементы выше секущей плоскости не отображаются — видны только нарушающие требование."
            });
            y += 52;

            _cbCallouts = new CheckBox { Text = "Создавать выносные виды с локальным секущим диапазоном для каждой зоны",
                                         Left = 8, Top = y, Width = 676, Checked = _s.MakeCallouts };
            page.Controls.Add(_cbCallouts);
            y += 32;
            _nBottomOff = AddNum(page, "Низ секущего диапазона выше пола, мм", _s.CalloutBottomOffsetMm, 0, 2000, ref y, 10);
            _nCalloutPad = AddNum(page, "Запас вида вокруг зоны, мм", _s.CalloutPadMm, 0, 10000, ref y);
            y += 4;

            _cbCopy = new CheckBox { Text = "Размещать все результаты на копии текущего вида (исходный вид не меняется)",
                                     Left = 8, Top = y, Width = 676, Checked = _s.TargetCopyView };
            page.Controls.Add(_cbCopy);
            y += 26;
            _cbCopyRange = new CheckBox { Text = "Задать копии вида секущий диапазон по общей минимальной высоте " +
                                                 "(весь план показывает только элементы ниже нормы)",
                                          Left = 28, Top = y, Width = 656, Height = 36, Checked = _s.CopyViewRange };
            page.Controls.Add(_cbCopyRange);
            y += 40;

            // --- Фрагменты плана плиткой
            page.Controls.Add(new Label { Left = 8, Top = y, Width = 676, Height = 2, BorderStyle = BorderStyle.Fixed3D });
            y += 10;
            _cbTiles = new CheckBox { Text = "Фрагменты плана на самом плане: копировать шаблонные квадраты в клетки с нарушениями",
                                      Left = 8, Top = y, Width = 676, Checked = _s.UsePlanRegionTiles };
            page.Controls.Add(_cbTiles);
            y += 28;
            AddLabel(page, "Вид с шаблонами фрагментов:", 28, y + 3, 200);
            _cmbLib = new ComboBox { Left = 230, Top = y, Width = 454, DropDownStyle = ComboBoxStyle.DropDownList };
            page.Controls.Add(_cmbLib);
            y += 30;
            _nDilate = AddNum(page, "Расширить покрытие вокруг нарушений, клеток", _s.TileDilate, 0, 3, ref y, 1);
            var btnCheck = new Button { Text = "Проверить шаблоны", Left = 28, Top = y, Width = 160, Height = 26 };
            _lblTiles = new Label { Left = 196, Top = y + 4, Width = 488, Height = 34, ForeColor = SystemColors.GrayText };
            page.Controls.Add(btnCheck); page.Controls.Add(_lblTiles);
            y += 42;
            page.Controls.Add(new Label
            {
                Left = 8, Top = y, Width = 676, Height = 74, ForeColor = SystemColors.GrayText,
                Text = "Подготовка (один раз): на плане того же уровня нарисуйте несколько одинаковых квадратных " +
                       "фрагментов плана (например 1000×1000), каждому задайте секущий диапазон и поставьте внутрь текст " +
                       "с высотой секущей плоскости от уровня, мм (например 2500). В каждую клетку сетки с нарушением " +
                       "копируется ближайший шаблон не ниже требуемой высоты. Границы фрагментов можно скрыть в «Видимости»."
            });

            if (_doc != null)
            {
                var views = new Autodesk.Revit.DB.FilteredElementCollector(_doc)
                    .OfClass(typeof(Autodesk.Revit.DB.ViewPlan)).Cast<Autodesk.Revit.DB.ViewPlan>()
                    .Where(v => !v.IsTemplate && (v.ViewType == Autodesk.Revit.DB.ViewType.FloorPlan ||
                                                  v.ViewType == Autodesk.Revit.DB.ViewType.EngineeringPlan))
                    .Select(v => v.Name).OrderBy(nm => nm).ToList();
                foreach (var nm in views) _cmbLib.Items.Add(nm);
                int i = views.IndexOf(_s.TileLibraryView);
                if (i < 0) i = views.FindIndex(nm => nm.IndexOf("шаблон", StringComparison.OrdinalIgnoreCase) >= 0);
                if (i < 0 && _doc.ActiveView != null) i = views.IndexOf(_doc.ActiveView.Name);
                if (i >= 0) _cmbLib.SelectedIndex = i;
            }
            btnCheck.Click += (o, e) =>
            {
                var lib = FindLibView();
                if (lib == null) { _lblTiles.Text = "Выберите вид с шаблонами."; return; }
                var notes = new List<string>();
                var t = PlanRegionTiles.ReadTemplates(_doc, lib, notes);
                _lblTiles.Text = PlanRegionTiles.Describe(t) + (notes.Count > 0 ? " " + string.Join(" ", notes) : "");
            };

            void Upd()
            {
                _nBottomOff.Enabled = _nCalloutPad.Enabled = _cbCallouts.Checked;
                _cbCopyRange.Enabled = _cbCopy.Checked;
                _cmbLib.Enabled = _nDilate.Enabled = btnCheck.Enabled = _cbTiles.Checked && _doc != null;
            }
            _cbCallouts.CheckedChanged += (o, e) => Upd();
            _cbCopy.CheckedChanged += (o, e) => Upd();
            _cbTiles.CheckedChanged += (o, e) => Upd();
            Upd();
        }

        public Autodesk.Revit.DB.ViewPlan LibraryView { get; private set; }

        Autodesk.Revit.DB.ViewPlan FindLibView()
        {
            string nm = _cmbLib.SelectedItem as string;
            if (_doc == null || string.IsNullOrEmpty(nm)) return null;
            return new Autodesk.Revit.DB.FilteredElementCollector(_doc)
                .OfClass(typeof(Autodesk.Revit.DB.ViewPlan)).Cast<Autodesk.Revit.DB.ViewPlan>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name == nm);
        }

        // ------------------------------------------------------------------ OK

        void OnOk(object sender, EventArgs e)
        {
            FloorSources = _lbFloorSrc.CheckedItems.Cast<ModelSource>().ToList();
            MepSources = _lbMepSrc.CheckedItems.Cast<ModelSource>().ToList();
            var floorCats = _lbFloorCat.CheckedItems.Cast<CatItem>().Select(c => c.Cat).ToList();
            var mepCats = _lbMepCat.CheckedItems.Cast<CatItem>().Select(c => c.Cat).ToList();

            if (FloorSources.Count == 0 || MepSources.Count == 0 || floorCats.Count == 0 || mepCats.Count == 0)
            {
                Warn("Выберите хотя бы одну модель и категорию для пола и для инженерии (вкладка «Общие»).");
                return;
            }

            bool gridOk = SaveGridToRules(out string bad);
            if (_cbUseRooms.Checked)
            {
                RoomSource = _cmbRoomSrc.SelectedItem as ModelSource;
                if (RoomSource == null) { Warn("Выберите модель с помещениями."); return; }
                if (!gridOk) { Warn($"Некорректная высота для типа «{bad}» (допустимо 100–20000 мм)."); return; }
                if (_grid.Rows.Count == 0) { Warn("Нажмите «Считать помещения» — в таблице нет типов помещений."); return; }
            }

            _s.MinClearHeightMm = (double)_nMin.Value;
            _s.SampleStepMm = (double)_nStep.Value;
            _s.ClusterSizeMm = (double)_nCluster.Value;
            _s.MarkPaddingMm = (double)_nPad.Value;
            _s.MaxSlopeDeg = (double)_nSlope.Value;
            _s.MaxSearchDepthMm = (double)_nDepth.Value;
            _s.DeleteOldMarks = _cbDelete.Checked;
            _s.ExportExcel = _cbExcel.Checked;
            _s.HasSavedSources = true;
            _s.FloorSourceKeys = FloorSources.Select(x => x.Key).Distinct().ToList();
            _s.MepSourceKeys = MepSources.Select(x => x.Key).Distinct().ToList();
            _s.FloorCategories = floorCats;
            _s.MepCategories = mepCats;

            _s.UseRooms = _cbUseRooms.Checked;
            if (_cmbRoomSrc.SelectedItem is ModelSource rs) _s.RoomSourceKey = rs.Key;
            _s.RoomParam = CurrentParam();
            _s.CheckOutsideRooms = _cbOutside.Checked;
            _s.RoomRules = _rules;

            _gridDisc.EndEdit();
            _gridSrc.EndEdit();
            SyncDiscs();
            if (_discs.Any(d => d.Name.Length == 0)) { Warn("У каждого раздела должно быть название (вкладка «Отображение»)."); return; }
            _s.MarkFill = _cbFill.Checked;
            _s.FillWholeElement = _rbWhole.Checked;
            _s.DrawLegend = _cbLegend.Checked;
            _s.MarkFrames = _cbFrames.Checked;
            _s.MakeCallouts = _cbCallouts.Checked;
            _s.CalloutBottomOffsetMm = (double)_nBottomOff.Value;
            _s.CalloutPadMm = (double)_nCalloutPad.Value;
            _s.TargetCopyView = _cbCopy.Checked;
            _s.CopyViewRange = _cbCopy.Checked && _cbCopyRange.Checked;
            _s.UsePlanRegionTiles = _cbTiles.Checked;
            _s.TileDilate = (int)_nDilate.Value;
            if (_cmbLib.SelectedItem is string libName) _s.TileLibraryView = libName;
            if (_s.UsePlanRegionTiles)
            {
                LibraryView = FindLibView();
                if (LibraryView == null) { Warn("Выберите вид с шаблонами фрагментов плана (вкладка «Секущие диапазоны»)."); return; }
            }
            if (!_s.MarkFill && !_s.MarkFrames && !_s.MakeCallouts && !_s.CopyViewRange && !_s.UsePlanRegionTiles)
            {
                Warn("Выберите хотя бы один способ показа нарушений: закраску, рамки или секущие диапазоны.");
                return;
            }
            _s.Disciplines = _discs;
            _s.OtherDiscipline = _other;
            _s.DisciplineOverrides.Clear();
            foreach (DataGridViewRow row in _gridSrc.Rows)
            {
                string v = Convert.ToString(row.Cells[2].Value);
                if (!string.IsNullOrEmpty(v) && v != AutoItem) _s.DisciplineOverrides[((ModelSource)row.Tag).Key] = v;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        void Warn(string text) => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        // ------------------------------------------------------------------ helpers

        static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(max, v));

        static NumericUpDown AddNum(Control page, string caption, double value, int min, int max, ref int y, int inc = 50)
        {
            AddLabel(page, caption, 8, y + 3, 440);
            var n = new NumericUpDown
            {
                Left = 484, Top = y, Width = 200, Minimum = min, Maximum = max,
                Value = (decimal)Clamp(value, min, max), Increment = inc, ThousandsSeparator = true
            };
            page.Controls.Add(n);
            y += 30;
            return n;
        }

        static void AddLabel(Control page, string text, int x, int y, int width = 334) =>
            page.Controls.Add(new Label { Text = text, Left = x, Top = y, Width = width, AutoEllipsis = true });

        static CheckedListBox AddList(Control page, int x, int y, int w, int h)
        {
            var lb = new CheckedListBox { Left = x, Top = y, Width = w, Height = h, CheckOnClick = true, HorizontalScrollbar = true };
            page.Controls.Add(lb);
            return lb;
        }
    }
}
