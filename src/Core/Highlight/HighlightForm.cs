using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>
    /// «Подсветка элементов». Окно остаётся открытым: применили — посмотрели — применили к другим видам.
    /// Работа идёт в обработчиках кнопок (контекст Revit API, окно модальное).
    /// </summary>
    public class HighlightForm : Form
    {
        readonly UIDocument _uidoc;
        readonly DB.Document _doc;
        List<HlAction> _history;
        readonly List<DB.View> _views;
        readonly HashSet<long> _viewSel = new HashSet<long>();

        ComboBox _cmbCat, _cmbCond, _cmbParam, _cmbOp, _cmbValue, _cmbPattern, _cmbScope;
        Label _lblCount, _lblTransp, _lblMaskPreview;
        Button _btnColor, _btnViews;
        TrackBar _trTransp;
        CheckBox _cbSurface, _cbCut, _cbLines, _cbTemplate;
        RadioButton _rbFilter, _rbCategory, _rbElements, _rbActive, _rbViews;
        TextBox _tbMask, _tbLog;
        ListBox _lbHistory;
        byte _r = 255, _g = 0, _b = 0;

        public HighlightForm(UIDocument uidoc)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _uidoc = uidoc;
            _doc = uidoc.Document;
            _history = HlHistory.Load();
            _views = new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v => v.ViewType != DB.ViewType.ProjectBrowser && v.ViewType != DB.ViewType.SystemBrowser &&
                            v.ViewType != DB.ViewType.Internal && v.ViewType != DB.ViewType.Undefined &&
                            v.ViewType != DB.ViewType.DrawingSheet && v.ViewType != DB.ViewType.Schedule &&
                            SafeOverridesAllowed(v))
                .OrderBy(v => v.IsTemplate).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            BuildUi();
            LoadCategories();
            FillHistory();
            if (_history.Count > 0) LoadAction(_history[0], selectCategoryOnly: false);
            FluentTheme.Apply(this);
        }

        static bool SafeOverridesAllowed(DB.View v) { try { return v.AreGraphicsOverridesAllowed(); } catch { return false; } }

        // ------------------------------------------------------------ интерфейс

        void BuildUi()
        {
            Text = "Подсветка элементов — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(964, 648);

            // --- Что подсвечиваем
            var gbWhat = Group("Что подсвечиваем", 8, 6, 544, 172);
            Lbl(gbWhat, "Категория:", 10, 24, 96);
            _cmbCat = Combo(gbWhat, 108, 20, 426, ComboBoxStyle.DropDownList);
            Lbl(gbWhat, "Условие:", 10, 54, 96);
            _cmbCond = Combo(gbWhat, 108, 50, 220, ComboBoxStyle.DropDownList);
            _cmbCond.Items.AddRange(HlAction.CondNames);
            _cmbCond.SelectedIndex = 0;
            Lbl(gbWhat, "Параметр:", 10, 84, 96);
            _cmbParam = Combo(gbWhat, 108, 80, 426, ComboBoxStyle.DropDownList);
            Lbl(gbWhat, "Значение:", 10, 114, 96);
            _cmbOp = Combo(gbWhat, 108, 110, 116, ComboBoxStyle.DropDownList);
            _cmbOp.Items.AddRange(HlAction.OpNames);
            _cmbOp.SelectedIndex = 0;
            _cmbValue = Combo(gbWhat, 230, 110, 304, ComboBoxStyle.DropDown);
            var btnCount = new Button { Text = "Посчитать", Left = 10, Top = 140, Width = 96, Height = 26 };
            _lblCount = new Label { Left = 112, Top = 145, Width = 422, ForeColor = SystemColors.GrayText };
            gbWhat.Controls.AddRange(new Control[] { btnCount, _lblCount });
            btnCount.Click += (o, e) => DoCount();
            _cmbCat.SelectedIndexChanged += (o, e) => { LoadParams(); LoadValues(); UpdateUi(); };
            _cmbCond.SelectedIndexChanged += (o, e) => { LoadValues(); UpdateUi(); };
            _cmbParam.SelectedIndexChanged += (o, e) => { LoadValues(); UpdateUi(); };
            _cmbOp.SelectedIndexChanged += (o, e) => UpdateUi();
            _cmbValue.TextChanged += (o, e) => UpdateUi();

            // --- Как подсвечиваем
            var gbHow = Group("Как подсвечиваем", 8, 182, 544, 114);
            Lbl(gbHow, "Цвет:", 10, 25, 96);
            _btnColor = new Button { Left = 108, Top = 19, Width = 120, Height = 26, FlatStyle = FlatStyle.Flat };
            _btnColor.Click += (o, e) => PickColor();
            Lbl(gbHow, "Штриховка:", 238, 25, 76);
            _cmbPattern = Combo(gbHow, 316, 21, 218, ComboBoxStyle.DropDownList);
            foreach (var p in HighlightService.Patterns(_doc)) _cmbPattern.Items.Add(p);
            if (_cmbPattern.Items.Count > 0) _cmbPattern.SelectedIndex = 0;
            Lbl(gbHow, "Прозрачность:", 10, 58, 96);
            _trTransp = new TrackBar { Left = 104, Top = 52, Width = 330, AutoSize = false, Height = 32, Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10 };
            _lblTransp = new Label { Left = 440, Top = 58, Width = 60, Text = "0 %" };
            _trTransp.ValueChanged += (o, e) => _lblTransp.Text = _trTransp.Value + " %";
            _cbSurface = new CheckBox { Text = "Поверхность", Left = 10, Top = 86, Width = 120, Checked = true };
            _cbCut = new CheckBox { Text = "Разрез", Left = 136, Top = 86, Width = 90, Checked = true };
            _cbLines = new CheckBox { Text = "Линии тем же цветом", Left = 232, Top = 86, Width = 200 };
            gbHow.Controls.AddRange(new Control[] { _btnColor, _trTransp, _lblTransp, _cbSurface, _cbCut, _cbLines });
            PaintColor();

            // --- Действие
            var gbMode = Group("Действие", 8, 300, 544, 124);
            _rbFilter = new RadioButton { Text = "Фильтр вида", Left = 10, Top = 22, Width = 160, Checked = true };
            Lbl(gbMode, "Маска имени:", 176, 24, 88);
            _tbMask = new TextBox { Left = 266, Top = 20, Width = 268, Text = "{cat}_{value}" };
            _lblMaskPreview = new Label { Left = 176, Top = 46, Width = 358, ForeColor = SystemColors.GrayText, AutoEllipsis = true };
            var tokens = new Label { Left = 176, Top = 66, Width = 358, ForeColor = SystemColors.GrayText,
                                     Text = "{cat} {cond} {op} {value} {color} {date}" };
            _rbCategory = new RadioButton { Text = "Вся категория", Left = 10, Top = 70, Width = 160 };
            _rbElements = new RadioButton { Text = "Элементы:", Left = 10, Top = 96, Width = 160 };
            _cmbScope = Combo(gbMode, 176, 93, 358, ComboBoxStyle.DropDownList);
            _cmbScope.Items.AddRange(HlAction.ScopeNames);
            _cmbScope.SelectedIndex = 1;
            gbMode.Controls.AddRange(new Control[] { _rbFilter, _tbMask, _lblMaskPreview, tokens, _rbCategory, _rbElements });
            UiTips.New().SetToolTip(_tbMask, "{cat} — категория, {cond} — параметр/условие, {op} — оператор,\n{value} — значение, {color} — цвет R-G-B, {date} — дата");
            foreach (var rb in new[] { _rbFilter, _rbCategory, _rbElements }) rb.CheckedChanged += (o, e) => UpdateUi();
            _tbMask.TextChanged += (o, e) => UpdateUi();

            // --- Виды
            var gbViews = Group("Виды", 8, 428, 544, 102);
            _rbActive = new RadioButton { Text = "Активный вид: " + _doc.ActiveView?.Name, Left = 10, Top = 22, Width = 524, Checked = true, AutoEllipsis = true };
            _rbViews = new RadioButton { Text = "Выбранные виды:", Left = 10, Top = 48, Width = 136 };
            _btnViews = new Button { Left = 150, Top = 44, Width = 384, Height = 26, TextAlign = ContentAlignment.MiddleLeft };
            _btnViews.Click += (o, e) => { PickViews(); _rbViews.Checked = _viewSel.Count > 0; };
            _cbTemplate = new CheckBox { Text = "Если вид управляется шаблоном — применить к шаблону (фильтр и категория)", Left = 10, Top = 74, Width = 524, Checked = true };
            gbViews.Controls.AddRange(new Control[] { _rbActive, _rbViews, _btnViews, _cbTemplate });
            UpdateViewsButton();

            _tbLog = new TextBox { Left = 8, Top = 536, Width = 544, Height = 66, Multiline = true, ReadOnly = true,
                                   ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
            Controls.Add(_tbLog);

            // --- История
            var gbHist = Group("История (новые сверху)", 560, 6, 396, 596);
            _lbHistory = new ListBox
            {
                Left = 10, Top = 22, Width = 376, Height = 484, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 46,
                IntegralHeight = false, HorizontalScrollbar = false
            };
            _lbHistory.DrawItem += DrawHistoryItem;
            _lbHistory.DoubleClick += (o, e) => { if (_lbHistory.SelectedItem is HlAction a) LoadAction(a, false); };
            var btnHApply = new Button { Text = "Применить к видам", Left = 10, Top = 514, Width = 160, Height = 28 };
            var btnHLoad = new Button { Text = "В форму", Left = 176, Top = 514, Width = 100, Height = 28 };
            var btnHDel = new Button { Text = "Удалить", Left = 282, Top = 514, Width = 104, Height = 28 };
            var hint = new Label { Left = 10, Top = 546, Width = 376, Height = 46, ForeColor = SystemColors.GrayText,
                                   Text = "Применяет выбранную запись к видам из блока «Виды» (по умолчанию — к активному). Двойной щелчок — загрузить в форму." };
            gbHist.Controls.AddRange(new Control[] { _lbHistory, btnHApply, btnHLoad, btnHDel, hint });
            btnHApply.Click += (o, e) => { if (_lbHistory.SelectedItem is HlAction a) Run(a.Clone(), false); };
            btnHLoad.Click += (o, e) => { if (_lbHistory.SelectedItem is HlAction a) LoadAction(a, false); };
            btnHDel.Click += (o, e) =>
            {
                if (!(_lbHistory.SelectedItem is HlAction a)) return;
                _history.Remove(a);
                HlHistory.Save(_history);
                FillHistory();
            };

            // --- Кнопки
            var btnApply = new Button { Text = "Применить", Left = 8, Top = 610, Width = 130, Height = 30 };
            var btnReset = new Button { Text = "Снять подсветку", Left = 144, Top = 610, Width = 130, Height = 30 };
            var btnClose = new Button { Text = "Закрыть", Left = 866, Top = 610, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { btnApply, btnReset, btnClose });
            CancelButton = btnClose;
            btnApply.Click += (o, e) => { var a = Collect(); if (a != null) Run(a, false); };
            btnReset.Click += (o, e) => { var a = Collect(); if (a != null) Run(a, true); };
        }

        // ------------------------------------------------------------ данные

        void LoadCategories()
        {
            Cursor = Cursors.WaitCursor;
            _cmbCat.Items.Clear();
            foreach (var c in HighlightService.UsedCategories(_doc)) _cmbCat.Items.Add(c);
            if (_cmbCat.Items.Count > 0) _cmbCat.SelectedIndex = 0;
            Cursor = Cursors.Default;
        }

        HlCategory Cat => _cmbCat.SelectedItem as HlCategory;
        HlCond Cond => (HlCond)Math.Max(0, _cmbCond.SelectedIndex);
        HlMode Mode => _rbCategory.Checked ? HlMode.Category : _rbElements.Checked ? HlMode.Elements : HlMode.Filter;

        void LoadParams()
        {
            string keep = (_cmbParam.SelectedItem as HlParam)?.Name;
            _cmbParam.Items.Clear();
            if (Cat == null) return;
            foreach (var p in HighlightService.FilterableParams(_doc, Cat.Id)) _cmbParam.Items.Add(p);
            int i = _cmbParam.Items.Cast<HlParam>().ToList().FindIndex(p => p.Name == keep);
            if (_cmbParam.Items.Count > 0) _cmbParam.SelectedIndex = i >= 0 ? i : 0;
        }

        void LoadValues()
        {
            string text = _cmbValue.Text;
            _cmbValue.Items.Clear();
            if (Cat == null || Cond == HlCond.All) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (var v in HighlightService.Values(_doc, Cat.Id, Cond, _cmbParam.SelectedItem as HlParam))
                    _cmbValue.Items.Add(v);
            }
            catch { }
            finally { Cursor = Cursors.Default; }
            _cmbValue.Text = text;
        }

        void UpdateUi()
        {
            bool cond = Cond != HlCond.All && Mode != HlMode.Category;
            _cmbCond.Enabled = Mode != HlMode.Category;
            _cmbParam.Enabled = cond && Cond == HlCond.Param;
            _cmbOp.Enabled = _cmbValue.Enabled = cond;
            _tbMask.Enabled = Mode == HlMode.Filter;
            _cmbScope.Enabled = Mode == HlMode.Elements;
            var a = Collect(silent: true);
            _lblMaskPreview.Text = a != null && Mode == HlMode.Filter ? "→ " + a.FilterName() : "";
        }

        void PaintColor()
        {
            _btnColor.BackColor = Color.FromArgb(_r, _g, _b);
            _btnColor.ForeColor = (_r * 299 + _g * 587 + _b * 114) / 1000 > 140 ? Color.Black : Color.White;
            _btnColor.Text = $"{_r}, {_g}, {_b}";
        }

        void PickColor()
        {
            using (var d = new ColorDialog { Color = Color.FromArgb(_r, _g, _b), FullOpen = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _r = d.Color.R; _g = d.Color.G; _b = d.Color.B;
                PaintColor();
                UpdateUi();
            }
        }

        /// <summary>Собрать действие из полей формы.</summary>
        HlAction Collect(bool silent = false)
        {
            if (Cat == null) { if (!silent) Log("Выберите категорию."); return null; }
            var a = new HlAction
            {
                Mode = Mode, CategoryId = Cat.Id.Value, CategoryName = Cat.Name,
                Cond = Mode == HlMode.Category ? HlCond.All : Cond,
                Op = (HlOp)Math.Max(0, _cmbOp.SelectedIndex), Value = _cmbValue.Text.Trim(),
                Scope = (HlScope)Math.Max(0, _cmbScope.SelectedIndex),
                R = _r, G = _g, B = _b,
                Pattern = _cmbPattern.SelectedItem is HlPattern hp && !hp.Solid ? hp.Name : "",
                Transparency = _trTransp.Value,
                Surface = _cbSurface.Checked, Cut = _cbCut.Checked, Lines = _cbLines.Checked,
                Mask = _tbMask.Text.Trim()
            };
            if (a.Cond == HlCond.Param)
            {
                if (!(_cmbParam.SelectedItem is HlParam p)) { if (!silent) Log("Выберите параметр."); return null; }
                a.ParamId = p.Id.Value; a.ParamName = p.Name;
            }
            if (!silent)
            {
                if (a.Cond != HlCond.All && a.Value.Length == 0 && a.Op != HlOp.Equals && a.Op != HlOp.NotEquals)
                { Log("Укажите значение."); return null; }
                if (!a.Surface && !a.Cut && !a.Lines) { Log("Отметьте, что красить: поверхность, разрез или линии."); return null; }
            }
            return a;
        }

        void LoadAction(HlAction a, bool selectCategoryOnly)
        {
            int ci = _cmbCat.Items.Cast<HlCategory>().ToList().FindIndex(c => c.Id.Value == a.CategoryId);
            if (ci < 0) ci = _cmbCat.Items.Cast<HlCategory>().ToList().FindIndex(c => c.Name == a.CategoryName);
            if (ci >= 0) _cmbCat.SelectedIndex = ci;
            if (selectCategoryOnly) return;
            _cmbCond.SelectedIndex = (int)a.Cond;
            int pi = _cmbParam.Items.Cast<HlParam>().ToList().FindIndex(p => p.Id.Value == a.ParamId || p.Name == a.ParamName);
            if (pi >= 0) _cmbParam.SelectedIndex = pi;
            _cmbOp.SelectedIndex = (int)a.Op;
            _cmbValue.Text = a.Value;
            (a.Mode == HlMode.Category ? _rbCategory : a.Mode == HlMode.Elements ? _rbElements : _rbFilter).Checked = true;
            _cmbScope.SelectedIndex = (int)a.Scope;
            _r = a.R; _g = a.G; _b = a.B; PaintColor();
            int pti = _cmbPattern.Items.Cast<HlPattern>().ToList().FindIndex(p => string.IsNullOrEmpty(a.Pattern) ? p.Solid : p.Name == a.Pattern);
            if (pti >= 0) _cmbPattern.SelectedIndex = pti;
            _trTransp.Value = Math.Max(0, Math.Min(100, a.Transparency));
            _cbSurface.Checked = a.Surface; _cbCut.Checked = a.Cut; _cbLines.Checked = a.Lines;
            if (!string.IsNullOrEmpty(a.Mask)) _tbMask.Text = a.Mask;
            UpdateUi();
        }

        // ------------------------------------------------------------ виды

        List<DB.View> TargetViews()
        {
            if (_rbViews.Checked && _viewSel.Count > 0)
                return _views.Where(v => _viewSel.Contains(v.Id.Value)).ToList();
            return _doc.ActiveView != null ? new List<DB.View> { _doc.ActiveView } : new List<DB.View>();
        }

        void UpdateViewsButton()
        {
            var names = _views.Where(v => _viewSel.Contains(v.Id.Value)).Select(v => v.Name).ToList();
            _btnViews.Text = names.Count == 0 ? "Выбрать виды…" : names.Count <= 2 ? string.Join(", ", names) : $"Выбрано видов: {names.Count}…";
        }

        void PickViews()
        {
            using (var f = new Form
            {
                Text = "Виды для подсветки", Font = Font, FormBorderStyle = FormBorderStyle.Sizable, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 560), ShowInTaskbar = false
            })
            {
                var search = new TextBox { Left = 8, Top = 8, Width = 504, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                var list = new CheckedListBox { Left = 8, Top = 36, Width = 504, Height = 474, CheckOnClick = true, IntegralHeight = false,
                                                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom };
                var shown = new List<DB.View>();
                void Fill()
                {
                    // сохраняем отметки перед перефильтрацией
                    for (int i = 0; i < list.Items.Count; i++)
                        if (list.GetItemChecked(i)) _viewSel.Add(shown[i].Id.Value); else _viewSel.Remove(shown[i].Id.Value);
                    list.Items.Clear(); shown.Clear();
                    string q = search.Text.Trim();
                    foreach (var v in _views.Where(v => q.Length == 0 || v.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))
                    {
                        shown.Add(v);
                        list.Items.Add((v.IsTemplate ? "[шаблон] " : "") + v.Name + "   — " + v.ViewType, _viewSel.Contains(v.Id.Value));
                    }
                }
                bool filling = false;
                search.TextChanged += (o, e) => { filling = true; Fill(); filling = false; };
                var ok = new Button { Text = "ОК", Left = 336, Top = 520, Width = 84, Height = 30, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var cancel = new Button { Text = "Отмена", Left = 428, Top = 520, Width = 84, Height = 30, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var hint = new Label { Left = 8, Top = 526, Width = 320, Text = "Поиск по имени — в строке сверху", ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                f.Controls.AddRange(new Control[] { search, list, ok, cancel, hint });
                f.AcceptButton = ok; f.CancelButton = cancel;
                var backup = new HashSet<long>(_viewSel);
                Fill();
                FluentTheme.Apply(f);
                if (f.ShowDialog(this) == DialogResult.OK) { if (!filling) Fill(); }
                else { _viewSel.Clear(); _viewSel.UnionWith(backup); }
                UpdateViewsButton();
            }
        }

        // ------------------------------------------------------------ выполнение

        void DoCount()
        {
            var a = Collect();
            if (a == null) return;
            try
            {
                Cursor = Cursors.WaitCursor;
                var (m, v) = HighlightService.Count(_uidoc, a);
                _lblCount.Text = $"Подходит: в модели — {m}, на активном виде — {v}";
            }
            catch (Exception ex) { _lblCount.Text = "Ошибка: " + ex.Message; }
            finally { Cursor = Cursors.Default; }
        }

        void Run(HlAction a, bool reset)
        {
            var views = TargetViews();
            if (views.Count == 0) { Log("Нет видов для применения."); return; }
            if (a.Mode == HlMode.Elements && a.Scope == HlScope.Selected && _uidoc.Selection.GetElementIds().Count == 0)
            { Log("Нет выбранных элементов (режим «выбранные на виде»)."); return; }

            Cursor = Cursors.WaitCursor;
            Enabled = false;
            try
            {
                var r = HighlightService.Apply(_uidoc, a, views, _cbTemplate.Checked, reset, null);
                foreach (var line in r.Log) Log(line);
                if (!reset && r.Views > 0)
                {
                    a.Time = DateTime.Now;
                    a.Views = string.Join(", ", r.AppliedViews.Distinct());
                    HlHistory.Add(a);
                    _history = HlHistory.Load();
                    FillHistory();
                }
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally { Enabled = true; Cursor = Cursors.Default; }
        }

        void Log(string text) => _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");

        // ------------------------------------------------------------ история

        void FillHistory()
        {
            _lbHistory.BeginUpdate();
            _lbHistory.Items.Clear();
            foreach (var a in _history) _lbHistory.Items.Add(a);
            _lbHistory.EndUpdate();
            if (_lbHistory.Items.Count > 0) _lbHistory.SelectedIndex = 0;
        }

        void DrawHistoryItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _lbHistory.Items.Count || e.Bounds.Width < 43 || e.Bounds.Height < 1) return;
            var a = (HlAction)_lbHistory.Items[e.Index];
            var pal = FluentTheme.For(this);
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;
            using (var bg = new SolidBrush(sel ? pal.Sel : _lbHistory.BackColor)) e.Graphics.FillRectangle(bg, r);
            using (var br = new SolidBrush(Color.FromArgb(a.R, a.G, a.B)))
                e.Graphics.FillRectangle(br, r.Left + 4, r.Top + 6, 28, 34);
            using (var pen = new Pen(pal.CtlBorder)) e.Graphics.DrawRectangle(pen, r.Left + 4, r.Top + 6, 28, 34);
            Color fore = sel ? pal.SelText : pal.Text;
            Color gray = sel ? pal.SelText : pal.Text2;
            var line1 = new Rectangle(r.Left + 38, r.Top + 3, r.Width - 42, 28);
            var line2 = new Rectangle(r.Left + 38, r.Top + 30, r.Width - 42, 15);
            TextRenderer.DrawText(e.Graphics, a.Describe(), Font, line1, fore,
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (var small = new Font(Font.FontFamily, Font.Size - 1))
                TextRenderer.DrawText(e.Graphics, $"{a.Time:dd.MM HH:mm} · {a.Views}", small, line2, gray,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        // ------------------------------------------------------------ helpers

        GroupBox Group(string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            Controls.Add(g);
            return g;
        }

        static void Lbl(Control parent, string text, int x, int y, int w) =>
            parent.Controls.Add(new Label { Text = text, Left = x, Top = y, Width = w, AutoEllipsis = true });

        static ComboBox Combo(Control parent, int x, int y, int w, ComboBoxStyle style)
        {
            var c = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = style };
            if (style == ComboBoxStyle.DropDown) { c.AutoCompleteMode = AutoCompleteMode.SuggestAppend; c.AutoCompleteSource = AutoCompleteSource.ListItems; }
            parent.Controls.Add(c);
            return c;
        }
    }
}
