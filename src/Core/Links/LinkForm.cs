using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>«Настройки связанных файлов»: разделы связей, видимость на видах, рабочие наборы.</summary>
    public class LinkForm : Form, IProgressSink
    {
        readonly UIDocument _uidoc;
        readonly DB.Document _doc;
        readonly LinkSettings _s;
        List<LinkInfo> _links;
        readonly List<DB.View> _views;
        readonly HashSet<long> _viewSel = new HashSet<long>();

        // разделы
        DataGridView _gridGroups, _gridLinks;
        // виды
        RadioButton _rbActive, _rbViews;
        Button _btnViews;
        CheckedListBox _lbGroups, _lbCats, _lbWsGroups, _lbWorksets;
        TextBox _tbPattern, _tbLog;
        Label _lblHidden;

        /// <summary>Что сделать после закрытия окна (команды Revit выполняются только после выхода из плагина).</summary>
        public enum PendingAction { None, HideInLinks, Reveal }
        public PendingAction Pending { get; private set; } = PendingAction.None;
        public int PendingCount { get; private set; }
        ProgressBar _bar;
        bool _applyingWorksets;
        Label _lblWs;

        public LinkForm(UIDocument uidoc, LinkSettings s)
        {
            _uidoc = uidoc;
            _doc = uidoc.Document;
            _s = s;
            _views = ViewPicker.GraphicViews(_doc, true);
            _links = LinkService.ReadLinks(_doc, _s);
            BuildUi();
            FillGroups();
            FillLinks();
            FillGroupLists();
            FluentTheme.Apply(this);
            Shown += (o, e) => OfferExitReveal();
        }

        void OfferExitReveal()
        {
            var v = _doc.ActiveView;
            bool reveal = false;
            try { reveal = v.IsInTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements); } catch { }
            if (!reveal) return;
            if (MessageBox.Show(this, "На виде включён режим «Показать скрытые элементы». Выключить его?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { v.DisableTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements); }
            catch
            {
                try
                {
                    using (var t = new DB.Transaction(_doc, "Выключить показ скрытых"))
                    { t.Start(); v.DisableTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements); t.Commit(); }
                }
                catch (Exception ex) { Log("Не удалось выключить режим: " + ex.Message); }
            }
        }

        void BuildUi()
        {
            Text = "Настройки связанных файлов — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(900, 660);

            var tabs = new FluentTabControl { Left = 8, Top = 8, Width = 884, Height = 520 };
            var tView = new TabPage("Видимость на видах");
            var tWs = new TabPage("Рабочие наборы");
            var tGroups = new TabPage("Разделы связей");
            tabs.TabPages.AddRange(new[] { tView, tWs, tGroups });
            Controls.Add(tabs);
            BuildViewTab(tView);
            BuildWsTab(tWs);
            BuildGroupsTab(tGroups);
            tabs.SelectedIndexChanged += (o, e) => { if (tabs.SelectedTab != tGroups) { SyncGroups(); FillGroupLists(); } };

            _tbLog = new TextBox { Left = 8, Top = 534, Width = 884, Height = 84, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
            Controls.Add(_tbLog);
            _bar = new ProgressBar { Left = 8, Top = 626, Width = 400, Height = 24 };
            var close = new Button { Text = "Закрыть", Left = 802, Top = 624, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { _bar, close });
            CancelButton = close;
            FormClosing += (o, e) => { if (_applyingWorksets) { e.Cancel = true; return; } SaveSettings(); };
            Log($"Связанных файлов: {_links.Count}" + (_links.Any(l => !l.Loaded) ? $" (выгружено: {_links.Count(l => !l.Loaded)})" : "") + ".");
        }

        // ------------------------------------------------------------ вкладка «Видимость на видах»

        void BuildViewTab(Control page)
        {
            var gbWhere = Group(page, "Виды", 8, 8, 420, 104);
            _rbActive = new RadioButton { Text = "Активный вид: " + _doc.ActiveView?.Name, Left = 10, Top = 24, Width = 400, Checked = true, AutoEllipsis = true };
            _rbViews = new RadioButton { Text = "Выбранные:", Left = 10, Top = 52, Width = 100 };
            _btnViews = new Button { Left = 112, Top = 48, Width = 298, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Text = "Выбрать виды…" };
            _btnViews.Click += (o, e) =>
            {
                if (ViewPicker.Show(this, Font, _views, _viewSel, "Виды для настройки связей")) _rbViews.Checked = _viewSel.Count > 0;
                var n = _views.Where(v => _viewSel.Contains(v.Id.Value)).Select(v => v.Name).ToList();
                _btnViews.Text = n.Count == 0 ? "Выбрать виды…" : n.Count <= 2 ? string.Join(", ", n) : $"Выбрано видов: {n.Count}…";
            };
            var btnCheck = new Button { Text = "Проверить виды", Left = 10, Top = 76, Width = 140, Height = 24 };
            btnCheck.Click += (o, e) => ShowWarnings(LinkService.Check(_doc, TargetViews(), Chosen(), _links, LinkOp.ByHost), false);
            gbWhere.Controls.AddRange(new Control[] { _rbActive, _rbViews, _btnViews, btnCheck });

            var gbGroups = Group(page, "Связи каких разделов", 8, 118, 420, 368);
            _lbGroups = new CheckedListBox { Left = 10, Top = 24, Width = 400, Height = 334, CheckOnClick = true, IntegralHeight = false };
            gbGroups.Controls.Add(_lbGroups);

            var gbAct = Group(page, "Действия (для связей отмеченных разделов на выбранных видах)", 436, 8, 432, 478);
            int y = 26;
            Row(gbAct, ref y, "Связь целиком:", ("Скрыть", () => Run(LinkOp.Hide)), ("Показать", () => Run(LinkOp.Show)));
            Row(gbAct, ref y, "Полутона:", ("Включить", () => Run(LinkOp.HalftoneOn)), ("Выключить", () => Run(LinkOp.HalftoneOff)));
            Row(gbAct, ref y, "Режим:", ("По основному виду", () => Run(LinkOp.ByHost)), ("Сбросить всё", () => Run(LinkOp.Reset)));
            gbAct.Controls.Add(new Label { Left = 10, Top = y + 4, Width = 170, Text = "По связанному виду, имя содержит:" });
            _tbPattern = new TextBox { Left = 184, Top = y, Width = 110, Text = _s.LinkedViewPattern };
            var btnLv = new Button { Text = "Применить", Left = 300, Top = y - 1, Width = 122, Height = 26 };
            btnLv.Click += (o, e) => Run(LinkOp.ByLinkView);
            gbAct.Controls.AddRange(new Control[] { _tbPattern, btnLv });
            y += 36;

            gbAct.Controls.Add(new Label { Left = 10, Top = y, Width = 412, Text = "Категории в связях (оси, уровни, линии согласования…):", Font = new Font(Font, FontStyle.Bold) });
            y += 22;
            _lbCats = new CheckedListBox { Left = 10, Top = y, Width = 412, Height = 150, CheckOnClick = true, IntegralHeight = false };
            foreach (var c in LinkService.Categories(_doc)) _lbCats.Items.Add(c, _s.CheckedCategories.Contains(c.Name));
            gbAct.Controls.Add(_lbCats);
            y += 156;
            Row(gbAct, ref y, "Элементы:", ("Скрыть в связях", () => HideInLinks()), ("Показать скрытые", () => RevealHidden()));
            _lblHidden = new Label { Left = 10, Top = y, Width = 300, ForeColor = SystemColors.GrayText };
            var forget = new Button { Text = "Забыть список", Left = 322, Top = y - 4, Width = 100, Height = 24 };
            forget.Click += (o, e) => ForgetHidden();
            gbAct.Controls.AddRange(new Control[] { _lblHidden, forget });
            y += 22;
            gbAct.Controls.Add(new Label
            {
                Left = 10, Top = y, Width = 412, Height = 58, ForeColor = SystemColors.GrayText,
                Text = "Только активный вид. Скрываются элементы связей отмеченных разделов — основная модель не затрагивается. " +
                       "Окно закроется, и Revit выполнит «Скрыть в виде → Элементы». Видны только те элементы, что показаны на виде " +
                       "(марки и тексты связи видны лишь в режиме «По связанному виду»)."
            });
            UpdateHiddenLabel();
        }

        void Row(Control parent, ref int y, string caption, params (string text, Action act)[] buttons)
        {
            parent.Controls.Add(new Label { Left = 10, Top = y + 4, Width = 110, Text = caption });
            int x = 124;
            foreach (var (text, act) in buttons)
            {
                var b = new Button { Text = text, Left = x, Top = y - 1, Width = 146, Height = 26 };
                b.Click += (o, e) => act();
                parent.Controls.Add(b);
                x += 152;
            }
            y += 34;
        }

        // ------------------------------------------------------------ вкладка «Рабочие наборы»

        void BuildWsTab(Control page)
        {
            page.Controls.Add(new Label
            {
                Left = 10, Top = 8, Width = 860, Height = 36, ForeColor = SystemColors.GrayText,
                Text = "Revit API не управляет рабочими наборами связи на отдельном виде. Здесь они открываются/закрываются во всём проекте " +
                       "(как «Управление связями → Рабочие наборы») — связи перезагружаются, это может занять время."
            });
            var gbG = Group(page, "Связи каких разделов", 8, 48, 300, 438);
            _lbWsGroups = new CheckedListBox { Left = 10, Top = 24, Width = 280, Height = 360, CheckOnClick = true, IntegralHeight = false };
            var btnRead = new Button { Text = "Прочитать рабочие наборы", Left = 10, Top = 396, Width = 280, Height = 30 };
            btnRead.Click += (o, e) => ReadWorksets();
            gbG.Controls.AddRange(new Control[] { _lbWsGroups, btnRead });

            var gbW = Group(page, "Рабочие наборы (отмечено — открыт)", 316, 48, 552, 438);
            _lbWorksets = new CheckedListBox { Left = 10, Top = 24, Width = 532, Height = 330, CheckOnClick = true, IntegralHeight = false };
            _lblWs = new Label { Left = 10, Top = 360, Width = 532, ForeColor = SystemColors.GrayText, Text = "Отметьте разделы и нажмите «Прочитать рабочие наборы»." };
            var all = new Button { Text = "Все", Left = 10, Top = 396, Width = 70, Height = 30 };
            var none = new Button { Text = "Снять", Left = 86, Top = 396, Width = 70, Height = 30 };
            var apply = new Button { Text = "Применить (перезагрузить связи)", Left = 302, Top = 396, Width = 240, Height = 30 };
            all.Click += (o, e) => { for (int i = 0; i < _lbWorksets.Items.Count; i++) _lbWorksets.SetItemChecked(i, true); };
            none.Click += (o, e) => { for (int i = 0; i < _lbWorksets.Items.Count; i++) _lbWorksets.SetItemChecked(i, false); };
            apply.Click += (o, e) => ApplyWorksets();
            gbW.Controls.AddRange(new Control[] { _lbWorksets, _lblWs, all, none, apply });
        }

        List<LinkService.WsInfo> _ws = new List<LinkService.WsInfo>();

        List<LinkInfo> WsLinks()
        {
            var g = new HashSet<string>(_lbWsGroups.CheckedItems.Cast<string>().Select(x => x.Split(new[] { "  (" }, StringSplitOptions.None)[0]));
            return _links.Where(l => g.Contains(l.Group)).ToList();
        }

        void ReadWorksets()
        {
            var links = WsLinks();
            if (links.Count == 0) { Log("Отметьте разделы со связями."); return; }
            Cursor = Cursors.WaitCursor;
            var log = new List<string>();
            _ws = LinkService.ReadWorksets(links, log);
            Cursor = Cursors.Default;
            foreach (var l in log) Log(l);
            _lbWorksets.Items.Clear();
            foreach (var w in _ws)
                _lbWorksets.Items.Add($"{w.Name}   (в связях: {w.Links}, открыт: {w.Open})", w.Open > 0);
            _lblWs.Text = $"Связей: {links.Count}, рабочих наборов: {_ws.Count}. Совпадающие имена объединены.";
        }

        void ApplyWorksets()
        {
            if (_applyingWorksets) return;
            var links = WsLinks();
            if (links.Count == 0 || _ws.Count == 0) { Log("Сначала прочитайте рабочие наборы."); return; }
            var open = new HashSet<string>();
            for (int i = 0; i < _lbWorksets.Items.Count; i++) if (_lbWorksets.GetItemChecked(i)) open.Add(_ws[i].Name);
            if (MessageBox.Show(this, $"Перезагрузить {links.Count} связей, оставив открытыми {open.Count} рабочих наборов?\n" +
                                      "Изменение действует во всём проекте.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            _applyingWorksets = true;
            try
            {
                Enabled = false; Cursor = Cursors.WaitCursor;
                foreach (var l in LinkService.ApplyWorksets(links, open, this)) Log(l);
                _links = LinkService.ReadLinks(_doc, _s);
                ReadWorksets();
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally
            {
                _applyingWorksets = false;
                if (!IsDisposed && !Disposing) { Enabled = true; Cursor = Cursors.Default; _bar.Value = 0; }
            }
        }

        // ------------------------------------------------------------ вкладка «Разделы связей»

        void BuildGroupsTab(Control page)
        {
            var gbG = Group(page, "Разделы и ключевые слова (ищутся как отдельные слова в имени файла)", 8, 8, 420, 478);
            _gridGroups = Grid(10, 24, 400, 404);
            _gridGroups.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Раздел", FillWeight = 26 });
            _gridGroups.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ключевые слова", FillWeight = 74 });
            _gridGroups.CellEndEdit += (o, e) => { SyncGroups(); FillLinks(); };
            var add = new Button { Text = "Добавить раздел", Left = 10, Top = 436, Width = 140, Height = 30 };
            var del = new Button { Text = "Удалить", Left = 156, Top = 436, Width = 100, Height = 30 };
            add.Click += (o, e) => { _gridGroups.Rows.Add("Новый", ""); SyncGroups(); FillLinks(); };
            del.Click += (o, e) => { if (_gridGroups.CurrentRow != null) { _gridGroups.Rows.Remove(_gridGroups.CurrentRow); SyncGroups(); FillLinks(); } };
            gbG.Controls.AddRange(new Control[] { _gridGroups, add, del });

            var gbL = Group(page, "Связанные файлы — к какому разделу относятся", 436, 8, 432, 478);
            _gridLinks = Grid(10, 24, 412, 444);
            _gridLinks.EditMode = DataGridViewEditMode.EditOnEnter;
            _gridLinks.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Связь", ReadOnly = true, FillWeight = 52 });
            _gridLinks.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Авто", ReadOnly = true, FillWeight = 18 });
            _gridLinks.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Раздел", FillWeight = 30, FlatStyle = FlatStyle.Flat });
            _gridLinks.DataError += (o, e) => { e.ThrowException = false; };
            _gridLinks.CellValueChanged += (o, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 2) SyncLinks(); };
            _gridLinks.CurrentCellDirtyStateChanged += (o, e) =>
            {
                if (_gridLinks.IsCurrentCellDirty) _gridLinks.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            gbL.Controls.Add(_gridLinks);
        }

        DataGridView Grid(int x, int y, int w, int h) => new DataGridView
        {
            Left = x, Top = y, Width = w, Height = h, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.CellSelect
        };

        void FillGroups()
        {
            _gridGroups.Rows.Clear();
            foreach (var g in _s.Groups) _gridGroups.Rows.Add(g.Name, g.Keywords);
        }

        void SyncGroups()
        {
            _gridGroups.EndEdit();
            _s.Groups = _gridGroups.Rows.Cast<DataGridViewRow>()
                .Select(r => new LinkGroup { Name = (Convert.ToString(r.Cells[0].Value) ?? "").Trim(), Keywords = Convert.ToString(r.Cells[1].Value) ?? "" })
                .Where(g => g.Name.Length > 0).ToList();
            foreach (var l in _links) l.Group = _s.GroupOf(l.TypeName, l.Title);
        }

        const string Auto = "(авто)";

        bool _filling;

        void FillLinks()
        {
            _filling = true;
            var col = (DataGridViewComboBoxColumn)_gridLinks.Columns[2];
            col.Items.Clear();
            col.Items.Add(Auto);
            foreach (var g in _s.Groups) col.Items.Add(g.Name);
            col.Items.Add(LinkSettings.NoGroup);
            _gridLinks.Rows.Clear();
            foreach (var l in _links)
            {
                string ov = _s.Overrides.TryGetValue(l.TypeName, out var o) && col.Items.Contains(o) ? o : Auto;
                int i = _gridLinks.Rows.Add(l.TypeName + (l.Loaded ? "" : "  (выгружена)"), _s.AutoGroup(l.Title), ov);
                _gridLinks.Rows[i].Tag = l;
            }
            _filling = false;
        }

        void SyncLinks()
        {
            if (_filling) return;
            foreach (DataGridViewRow r in _gridLinks.Rows)
            {
                if (!(r.Tag is LinkInfo l)) continue;
                string v = Convert.ToString(r.Cells[2].Value);
                if (string.IsNullOrEmpty(v) || v == Auto) _s.Overrides.Remove(l.TypeName); else _s.Overrides[l.TypeName] = v;
                l.Group = _s.GroupOf(l.TypeName, l.Title);
            }
        }

        /// <summary>Списки разделов на вкладках «Виды» и «Рабочие наборы» (с количеством связей).</summary>
        void FillGroupLists()
        {
            foreach (var lb in new[] { _lbGroups, _lbWsGroups })
            {
                var keep = new HashSet<string>(lb.CheckedItems.Cast<string>().Select(x => x.Split(new[] { "  (" }, StringSplitOptions.None)[0]));
                if (lb.Items.Count == 0) keep.UnionWith(_s.CheckedGroups);
                lb.Items.Clear();
                foreach (var name in _s.Groups.Select(g => g.Name).Concat(new[] { LinkSettings.NoGroup }))
                {
                    int n = _links.Count(l => l.Group == name);
                    if (n == 0 && name == LinkSettings.NoGroup) continue;
                    lb.Items.Add($"{name}  ({n})", keep.Contains(name));
                }
            }
        }

        // ------------------------------------------------------------ выполнение

        List<DB.View> TargetViews() =>
            _rbViews.Checked && _viewSel.Count > 0
                ? _views.Where(v => _viewSel.Contains(v.Id.Value)).ToList()
                : new List<DB.View> { _doc.ActiveView };

        List<LinkInfo> Chosen()
        {
            var g = new HashSet<string>(_lbGroups.CheckedItems.Cast<string>().Select(x => x.Split(new[] { "  (" }, StringSplitOptions.None)[0]));
            return _links.Where(l => g.Contains(l.Group)).ToList();
        }

        void Run(LinkOp op)
        {
            var links = Chosen();
            var views = TargetViews();
            if (links.Count == 0) { Log("Отметьте разделы со связями."); return; }
            if (views.Count == 0 || views[0] == null) { Log("Нет видов."); return; }

            // предупреждения о предопределённых настройках связей
            var warnings = LinkService.Check(_doc, views, links, _links, op);
            if (warnings.Count > 0 && ShowWarnings(warnings, false) == DialogResult.Cancel) return;

            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (var line in LinkService.Apply(_doc, views, links, op, _tbPattern.Text.Trim()))
                    Log(line);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally { Cursor = Cursors.Default; }
        }

        // ------------------------------------------------------------ элементы категорий в связях

        List<HiddenRec> HiddenOnView() => LinkHiddenStore.Load(_doc.ActiveView);

        void UpdateHiddenLabel()
        {
            int n = HiddenOnView().Count;
            _lblHidden.Text = n == 0 ? "Записано скрытых на этом виде: нет" : $"Записано скрытых на этом виде: {n}";
        }

        bool ActiveViewOnlyNote()
        {
            if (_rbViews.Checked && _viewSel.Count > 0)
                return MessageBox.Show(this, "Скрытие элементов связей пока работает только на активном виде.\nПрименить к активному виду?",
                    Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK;
            return true;
        }

        void HideInLinks()
        {
            var links = Chosen();
            var cats = _lbCats.CheckedItems.Cast<LinkCategory>().ToList();
            if (links.Count == 0) { Log("Отметьте разделы со связями."); return; }
            if (cats.Count == 0) { Log("Отметьте категории."); return; }
            if (!ActiveViewOnlyNote()) return;
            var v = _doc.ActiveView;

            var warnings = LinkService.Check(_doc, new List<DB.View> { v }, links, _links, LinkOp.HideInLinks);
            if (warnings.Count > 0 && ShowWarnings(warnings, false) == DialogResult.Cancel) return;

            Cursor = Cursors.WaitCursor;
            var log = new List<string>();
            List<(DB.Reference r, HiddenRec rec)> found;
            try { found = LinkElements.Collect(_doc, v, links, cats, log); }
            finally { Cursor = Cursors.Default; }
            foreach (var l in log) Log(l);
            if (found.Count == 0) { Log("На активном виде не найдено видимых элементов отмеченных категорий в выбранных связях."); return; }

            try
            {
                // сначала запоминаем, что скрываем (в самом виде) — чтобы потом вернуть
                using (var t = new DB.Transaction(_doc, "Запомнить скрываемые элементы связей"))
                {
                    t.Start();
                    LinkHiddenStore.Save(v, HiddenOnView().Concat(found.Select(f => f.rec)));
                    t.Commit();
                }
                _uidoc.Selection.SetReferences(found.Select(f => f.r).ToList());
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); return; }

            Pending = PendingAction.HideInLinks;
            PendingCount = found.Count;
            DialogResult = DialogResult.OK;
            Close();
        }

        void RevealHidden()
        {
            var v = _doc.ActiveView;
            var recs = FilterRecs(HiddenOnView());
            if (recs.Count == 0) { Log("На этом виде нет элементов, скрытых плагином (с учётом отмеченных разделов и категорий)."); return; }
            var log = new List<string>();
            var refs = LinkElements.Rebuild(_doc, recs, log);
            foreach (var l in log) Log(l);
            if (refs.Count == 0) return;
            try
            {
                if (!v.IsInTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements))
                {
                    try { v.EnableRevealHiddenMode(); }
                    catch
                    {
                        using (var t = new DB.Transaction(_doc, "Показать скрытые элементы"))
                        { t.Start(); v.EnableRevealHiddenMode(); t.Commit(); }
                    }
                }
                _uidoc.Selection.SetReferences(refs);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); return; }

            Pending = PendingAction.Reveal;
            PendingCount = refs.Count;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>Записи по отмеченным разделам и категориям (если ничего не отмечено — все).</summary>
        List<HiddenRec> FilterRecs(List<HiddenRec> recs)
        {
            var linkNames = new HashSet<string>(Chosen().Select(l => l.TypeName));
            var catNames = new HashSet<string>(_lbCats.CheckedItems.Cast<LinkCategory>().Select(c => c.Name));
            return recs.Where(r => (linkNames.Count == 0 || linkNames.Contains(r.Link)) &&
                                   (catNames.Count == 0 || catNames.Contains(r.Category))).ToList();
        }

        void ForgetHidden()
        {
            var recs = HiddenOnView();
            var forget = new HashSet<string>(FilterRecs(recs).Select(r => r.Key));
            if (forget.Count == 0) { Log("Список пуст."); return; }
            if (MessageBox.Show(this, $"Забыть {forget.Count} записей о скрытых элементах на этом виде?\nСами элементы останутся скрытыми.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            using (var t = new DB.Transaction(_doc, "Забыть скрытые элементы связей"))
            {
                t.Start();
                LinkHiddenStore.Save(_doc.ActiveView, recs.Where(r => !forget.Contains(r.Key)));
                t.Commit();
            }
            UpdateHiddenLabel();
            Log($"Забыто записей: {forget.Count}.");
        }

        /// <returns>OK — применить; Retry — перевести связи в «По основному виду» и применить; Cancel — отмена</returns>
        DialogResult ShowWarnings(List<string> warnings, bool offerConvert)
        {
            if (warnings.Count == 0) { Log("Предупреждений нет."); return DialogResult.OK; }
            using (var f = new Form
            {
                Text = $"Предупреждения ({warnings.Count})", Font = Font, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(760, 400), MinimizeBox = false, ShowInTaskbar = false
            })
            {
                var tb = new TextBox
                {
                    Left = 8, Top = 8, Width = 744, Height = 340, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                    Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom,
                    Text = string.Join("\r\n", warnings.Select(w => "⚠ " + w))
                };
                var ok = new Button { Text = "Применить", Left = 8, Top = 358, Width = 120, Height = 32, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var conv = new Button { Text = "Перевести связи в «По основному виду» и применить", Left = 134, Top = 358, Width = 360, Height = 32,
                                        DialogResult = DialogResult.Retry, Visible = offerConvert, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var cancel = new Button { Text = "Отмена", Left = 662, Top = 358, Width = 90, Height = 32, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                f.Controls.AddRange(new Control[] { tb, ok, conv, cancel });
                f.CancelButton = cancel;
                FluentTheme.Apply(f);
                foreach (var w in warnings) Log("⚠ " + w);
                return f.ShowDialog(this);
            }
        }

        void SaveSettings()
        {
            SyncGroups();
            _s.CheckedGroups = new HashSet<string>(_lbGroups.CheckedItems.Cast<string>().Select(x => x.Split(new[] { "  (" }, StringSplitOptions.None)[0]));
            _s.CheckedCategories = new HashSet<string>(_lbCats.CheckedItems.Cast<LinkCategory>().Select(c => c.Name));
            _s.LinkedViewPattern = _tbPattern.Text.Trim();
            _s.Save();
        }

        void Log(string text) => _tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");

        static GroupBox Group(Control parent, string text, int x, int y, int w, int h)
        {
            var g = new GroupBox { Text = text, Left = x, Top = y, Width = w, Height = h };
            parent.Controls.Add(g);
            return g;
        }

        // IProgressSink — для перезагрузки связей
        public void Phase(string text, int total) { _bar.Maximum = Math.Max(1, total); _bar.Value = 0; Application.DoEvents(); }
        public void Report(int current) { _bar.Value = Math.Max(0, Math.Min(current, _bar.Maximum)); Application.DoEvents(); }
    }
}
