using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;
using Control = System.Windows.Forms.Control;
using TextBox = System.Windows.Forms.TextBox;
using TreeView = System.Windows.Forms.TreeView;
using TreeNode = System.Windows.Forms.TreeNode;
using TreeViewAction = System.Windows.Forms.TreeViewAction;

namespace VKiPT.Utilities
{
    /// <summary>«Рыба для схем»: связи АР → уникальные помещения по этажам → выбор → параметры схемы.</summary>
    internal class FishForm : Form
    {
        readonly Document _doc;
        readonly List<RevitLinkInstance> _links;
        readonly List<FamilySymbol> _syms;
        readonly List<GraphicsStyle> _styles;
        readonly CheckedListBox _lbLinks;
        readonly TreeView _tree;
        readonly TextBox _tbWords;
        readonly ComboBox _cmbSym, _cmbAxis, _cmbGroups, _cmbStyle;
        readonly NumericUpDown _nScale, _nFloor, _nBoxH, _nMinW, _nMaxW, _nGap, _nCluster, _nArch, _nBGap;
        readonly CheckBox _cbPer;
        readonly Label _lblInfo;
        int _collectedAxis = -1;
        bool _busy;

        public FishOptions Options { get; }
        public List<FishRoom> Rooms { get; private set; } = new List<FishRoom>();
        public FamilySymbol Symbol => _cmbSym.SelectedIndex > 0 ? _syms[_cmbSym.SelectedIndex - 1] : null;
        public GraphicsStyle LineStyle => _cmbStyle.SelectedIndex > 0 ? _styles[_cmbStyle.SelectedIndex - 1] : null;

        public FishForm(Document doc)
        {
            FormHandle.Ensure(this);
            _doc = doc;
            Options = FishOptions.Load();
            _links = FishService.Links(doc);
            _syms = FishService.Symbols(doc);
            _styles = FishService.LineStyles(doc);

            Text = "Рыба для схем ВК";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(990, 650);

            // ---- левая часть: связи и помещения
            Controls.Add(new Label { Text = "Связи АР (помещения берутся из отмеченных):", Left = 10, Top = 10, Width = 560 });
            _lbLinks = new CheckedListBox { Left = 10, Top = 30, Width = 570, Height = 84, CheckOnClick = true };
            foreach (var li in _links) _lbLinks.Items.Add(FishService.LinkName(li));
            bool any = false;
            for (int i = 0; i < _links.Count; i++)
            {
                string n = (string)_lbLinks.Items[i];
                bool on = Options.Links.Count > 0 ? Options.Links.Contains(n) : IsAr(n);
                if (on) { _lbLinks.SetItemChecked(i, true); any = true; }
            }
            if (!any) for (int i = 0; i < _links.Count; i++) _lbLinks.SetItemChecked(i, true);
            _lbLinks.ItemCheck += (s, e) => BeginInvoke(new Action(Reload));

            Controls.Add(new Label { Text = "Помещения по этажам — только уникальные наименования. Отметьте, какие показать на схеме:", Left = 10, Top = 122, Width = 570 });
            _tree = new TreeView { Left = 10, Top = 142, Width = 570, Height = 420, CheckBoxes = true, ShowLines = true, HideSelection = false };
            _tree.AfterCheck += (s, e) =>
            {
                if (_busy || e.Action == TreeViewAction.Unknown) return;
                _busy = true;
                try
                {
                    if (e.Node.Level == 0) foreach (TreeNode c in e.Node.Nodes) c.Checked = e.Node.Checked;
                    else if (e.Node.Parent != null) e.Node.Parent.Checked = e.Node.Parent.Nodes.Cast<TreeNode>().All(c => c.Checked);
                }
                finally { _busy = false; }
                UpdateInfo();
            };

            Controls.Add(new Label { Text = "Слова:", Left = 10, Top = 575, Width = 46 });
            _tbWords = new TextBox { Left = 58, Top = 572, Width = 300, Text = Options.Keywords };
            UiTips.New().SetToolTip(_tbWords, "Через «;». «Отметить по словам» отмечает на всех этажах помещения, в наименовании которых есть любое из слов (регистр не важен).");
            var bWords = new Button { Text = "Отметить по словам", Left = 364, Top = 570, Width = 130, Height = 26 };
            var bAll = new Button { Text = "Все", Left = 498, Top = 570, Width = 40, Height = 26 };
            var bNone = new Button { Text = "Снять", Left = 540, Top = 570, Width = 40, Height = 26 };
            bWords.Click += (s, e) => { Options.Keywords = _tbWords.Text; SetAll(n => Options.KeywordMatch(n)); };
            bAll.Click += (s, e) => SetAll(n => true);
            bNone.Click += (s, e) => SetAll(n => false);
            _lblInfo = new Label { Left = 10, Top = 604, Width = 570, Height = 36, ForeColor = SystemColors.GrayText };

            // ---- правая часть: параметры схемы
            int x = 600, w = 380, y = 10;
            Label L(string t, int top, int width = 250) { var l = new Label { Text = t, Left = x, Top = top + 3, Width = width }; Controls.Add(l); return l; }
            NumericUpDown N(int top, double v, int min, int max, int inc)
            {
                var n = new NumericUpDown { Left = x + w - 96, Top = top, Width = 96, Minimum = min, Maximum = max, Increment = inc, Value = (decimal)Math.Max(min, Math.Min(max, v)) };
                Controls.Add(n); return n;
            }

            L("Семейство помещения (элемент узла):", y, w); y += 22;
            _cmbSym = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbSym.Items.Add("<без помещений — только контур здания>");
            foreach (var s in _syms) _cmbSym.Items.Add(FishService.SymName(s));
            int si = _syms.FindIndex(s => FishService.SymName(s) == Options.Symbol);
            if (si < 0) si = _syms.FindIndex(s => s.FamilyName == Options.Symbol);
            if (si < 0) si = _syms.FindIndex(s => s.FamilyName.StartsWith("SMNX_DC_ВК_т_Помещение", StringComparison.OrdinalIgnoreCase));
            if (si < 0) si = _syms.FindIndex(s => s.FamilyName.IndexOf("Помещение", StringComparison.OrdinalIgnoreCase) >= 0);
            _cmbSym.SelectedIndex = si + 1;
            Controls.Add(_cmbSym);
            UiTips.New().SetToolTip(_cmbSym, "Семейство SMNX_DC_ВК_т_Помещение: параметры экземпляра SMNX_Ширина, SMNX_Высота (габарит кубика) и SMNX_Наименование.");
            y += 34;

            L("Масштаб чертёжного вида, 1:", y); _nScale = N(y, Options.Scale, 1, 1000, 25); y += 30;
            L("Высота этажа на схеме, мм:", y); _nFloor = N(y, Options.FloorMm, 1000, 20000, 250); y += 30;
            L("Высота кубика помещения, мм:", y); _nBoxH = N(y, Options.BoxHMm, 300, 10000, 100); y += 30;
            L("Ширина кубика — от, мм:", y); _nMinW = N(y, Options.BoxMinWMm, 300, 20000, 100); y += 30;
            L("Ширина кубика — до, мм:", y); _nMaxW = N(y, Options.BoxMaxWMm, 300, 20000, 100); y += 30;
            UiTips.New().SetToolTip(_nMaxW, "Ширина кубика — по ширине помещения вдоль схемы, но не меньше «от» и не больше «до»: санузел квартиры не станет шире 3000.");
            L("Зазор между кубиками, мм:", y); _nGap = N(y, Options.BoxGapMm, 0, 5000, 50); y += 34;

            L("Ось развёртки (вид на здание):", y, 200);
            _cmbAxis = new ComboBox { Left = x + 200, Top = y, Width = w - 200, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbAxis.Items.AddRange(new object[] { "вдоль оси X модели", "вдоль оси Y модели" });
            _cmbAxis.SelectedIndex = Options.Axis == 1 ? 1 : 0; Controls.Add(_cmbAxis); y += 30;
            L("Корпуса / секции:", y, 200);
            _cmbGroups = new ComboBox { Left = x + 200, Top = y, Width = w - 200, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbGroups.Items.AddRange(new object[] { "по расположению", "каждая связь — корпус" });
            _cmbGroups.SelectedIndex = Options.Groups == 1 ? 1 : 0; Controls.Add(_cmbGroups); y += 30;
            L("Помещения ближе, мм — один корпус:", y); _nCluster = N(y, Options.ClusterMm, 0, 50000, 500); y += 30;
            L("Разрыв на этаже больше, мм — проём (арка):", y); _nArch = N(y, Options.ArchMm, 500, 50000, 500); y += 30;
            UiTips.New().SetToolTip(_nArch, "Если на этаже между помещениями пусто больше этого (арка, проезд) — контур этажа рисуется с разрывом.");
            L("Зазор между корпусами на схеме, мм:", y); _nBGap = N(y, Options.BuildGapMm, 0, 100000, 1000); y += 30;
            UiTips.New().SetToolTip(_nBGap, "Только если корпуса накладываются друг на друга вдоль оси развёртки — тогда их раздвигают.");
            L("Стиль линий контура:", y, 140);
            _cmbStyle = new ComboBox { Left = x + 140, Top = y, Width = w - 140, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbStyle.Items.Add("<по умолчанию>");
            foreach (var g in _styles) _cmbStyle.Items.Add(g.Name);
            int li2 = _styles.FindIndex(g => g.Name == Options.LineStyle);
            if (li2 < 0 && string.IsNullOrEmpty(Options.LineStyle)) li2 = _styles.FindIndex(g => g.Name.IndexOf("Тонкие", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);
            _cmbStyle.SelectedIndex = li2 + 1; Controls.Add(_cmbStyle); y += 34;
            _cbPer = new CheckBox { Text = "Помещение — в каждом корпусе (иначе один раз на этаж)", Left = x, Top = y, Width = w, Checked = Options.PerGroup };
            Controls.Add(_cbPer); y += 30;
            Controls.Add(new Label
            {
                Text = "Будет создан чертёжный вид: контур здания по этажам (линии), подземная часть / паркинг, подписи этажей и кубики выбранных помещений. " +
                       "Положение — по координатам модели, упрощённо.",
                Left = x, Top = y, Width = w, Height = 50, ForeColor = SystemColors.GrayText
            });

            var ok = new Button { Text = "Создать схему", Left = 770, Top = 610, Width = 114, Height = 30 };
            var cancel = new Button { Text = "Отмена", Left = 890, Top = 610, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += (s, e) => OnOk();
            Controls.AddRange(new Control[] { _lbLinks, _tree, _tbWords, bWords, bAll, bNone, _lblInfo, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            Reload();
            FluentTheme.Apply(this);
        }

        static bool IsAr(string n)
        {
            string u = " " + (n ?? "").ToUpperInvariant().Replace('_', ' ').Replace('-', ' ').Replace('.', ' ') + " ";
            return u.Contains(" АР ") || u.Contains(" AR ") || u.Contains("АРХ") || u.Contains(" АРХИТ");
        }

        List<RevitLinkInstance> CheckedLinks() =>
            Enumerable.Range(0, _links.Count).Where(i => _lbLinks.GetItemChecked(i)).Select(i => _links[i]).ToList();

        void Reload()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                StoreState();
                _collectedAxis = _cmbAxis.SelectedIndex;
                Rooms = FishService.Collect(_doc, CheckedLinks(), _collectedAxis);
                var floors = FishService.Floors(Rooms);
                _busy = true;
                _tree.BeginUpdate();
                _tree.Nodes.Clear();
                foreach (var f in floors)
                {
                    string el = (f.Elev >= 0 ? "+" : "") + (U.ToMm(f.Elev) / 1000.0).ToString("0.000", CultureInfo.InvariantCulture);
                    var fn = new TreeNode($"{f.Name}   ({el})  —  наименований: {f.Names.Count}" + (f.Under ? "   · подземный / паркинг" : ""));
                    foreach (var kv in f.Names)
                    {
                        string key = FishOptions.Key(f.Name, kv.Key);
                        bool on = Options.Checked.Contains(key) || (!Options.Unchecked.Contains(key) && Options.KeywordMatch(kv.Key));
                        fn.Nodes.Add(new TreeNode(kv.Value > 1 ? $"{kv.Key}   ×{kv.Value}" : kv.Key) { Tag = key, Checked = on });
                    }
                    fn.Checked = fn.Nodes.Count > 0 && fn.Nodes.Cast<TreeNode>().All(c => c.Checked);
                    _tree.Nodes.Add(fn);
                }
                // этажи с отмеченными помещениями — раскрыты
                foreach (TreeNode fn in _tree.Nodes) if (fn.Nodes.Cast<TreeNode>().Any(c => c.Checked)) fn.Expand();
                _tree.EndUpdate();
            }
            finally { _busy = false; Cursor = Cursors.Default; }
            UpdateInfo();
        }

        void SetAll(Func<string, bool> pred)
        {
            _busy = true;
            try
            {
                foreach (TreeNode fn in _tree.Nodes)
                {
                    foreach (TreeNode c in fn.Nodes)
                    {
                        string key = (string)c.Tag;
                        c.Checked = pred(key.Substring(key.IndexOf('\u001F') + 1));
                    }
                    fn.Checked = fn.Nodes.Count > 0 && fn.Nodes.Cast<TreeNode>().All(c => c.Checked);
                }
            }
            finally { _busy = false; }
            UpdateInfo();
        }

        /// <summary>Отметки дерева → настройки (помнятся между запусками; не показанные сейчас этажи не трогаются).</summary>
        void StoreState()
        {
            foreach (TreeNode fn in _tree.Nodes)
                foreach (TreeNode c in fn.Nodes)
                {
                    string key = (string)c.Tag;
                    if (c.Checked) { Options.Checked.Add(key); Options.Unchecked.Remove(key); }
                    else { Options.Unchecked.Add(key); Options.Checked.Remove(key); }
                }
        }

        void UpdateInfo()
        {
            int floors = _tree.Nodes.Count, on = _tree.Nodes.Cast<TreeNode>().Sum(fn => fn.Nodes.Cast<TreeNode>().Count(c => c.Checked));
            _lblInfo.Text = Rooms.Count == 0
                ? (_links.Count == 0 ? "В проекте нет загруженных связей." : "В отмеченных связях нет помещений (с площадью и наименованием).")
                : $"Помещений в связях: {Rooms.Count}; этажей: {floors}; отмечено для схемы: {on}.";
        }

        void OnOk()
        {
            if (Rooms.Count == 0) { MessageBox.Show(this, "Нет помещений — отметьте связи АР с помещениями.", Text); return; }
            StoreState();
            Options.Links = new HashSet<string>(Enumerable.Range(0, _links.Count).Where(i => _lbLinks.GetItemChecked(i)).Select(i => (string)_lbLinks.Items[i]));
            Options.Symbol = Symbol != null ? FishService.SymName(Symbol) : "";
            Options.Scale = (int)_nScale.Value; Options.FloorMm = (double)_nFloor.Value; Options.BoxHMm = (double)_nBoxH.Value;
            Options.BoxMinWMm = (double)Math.Min(_nMinW.Value, _nMaxW.Value); Options.BoxMaxWMm = (double)Math.Max(_nMinW.Value, _nMaxW.Value);
            Options.BoxGapMm = (double)_nGap.Value; Options.Axis = _cmbAxis.SelectedIndex; Options.Groups = _cmbGroups.SelectedIndex;
            Options.ClusterMm = (double)_nCluster.Value; Options.ArchMm = (double)_nArch.Value; Options.BuildGapMm = (double)_nBGap.Value;
            Options.PerGroup = _cbPer.Checked; Options.LineStyle = LineStyle?.Name ?? ""; Options.Keywords = _tbWords.Text;
            if (_collectedAxis != Options.Axis) Rooms = FishService.Collect(_doc, CheckedLinks(), Options.Axis);
            Options.Save();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
