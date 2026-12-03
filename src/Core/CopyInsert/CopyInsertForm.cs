using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public class CopyInsertForm : Form
    {
        readonly DB.Document _doc;
        readonly List<(string label, DB.RevitLinkInstance li)> _sources = new List<(string, DB.RevitLinkInstance)>();
        List<CiLevel> _all = new List<CiLevel>();     // уровни выбранного источника
        List<CiLevel> _levels = new List<CiLevel>();  // в порядке списка
        readonly HashSet<string> _checked = new HashSet<string>();
        RadioButton _rbPoints, _rbLevels;
        CheckedListBox _lbLevels;
        ComboBox _cmbSource, _cmbSort;
        bool _filling;
        TextBox _tbParams;
        CheckBox _cbSysType;

        public bool LevelsMode => _rbLevels.Checked;
        public List<CiLevel> SelectedLevels { get; private set; } = new List<CiLevel>();
        public List<CiLevel> AllLevels => _all;
        public CiOptions Options { get; private set; }

        public CopyInsertForm(DB.Document doc, CiGroup g)
        {
            _doc = doc;
            _sources.Add(("Уровни этой модели", null));
            try
            {
                foreach (var li in LinkService.ReadLinks(doc, LinkSettings.Load()).Where(x => x.Loaded)
                             .OrderBy(x => x.Group == "АР" ? 0 : x.Group == "КР" ? 1 : 2).ThenBy(x => x.TypeName))
                    foreach (var inst in li.Instances.Where(i => i.GetLinkDocument() != null))
                        _sources.Add(((string.IsNullOrEmpty(li.Group) ? "Связь" : li.Group) + ": " + li.TypeName + (li.Instances.Count > 1 ? $" (ID {inst.Id.Value})" : ""), inst));
            }
            catch { }
            bool vertical = Math.Abs(g.Axis.Z) > 0.99;

            Text = "Копировать элементы с присоединением — " + VersionInfo.Full;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(620, 560);

            var gi = new GroupBox { Text = "Узел", Left = 8, Top = 6, Width = 604, Height = 62 };
            gi.Controls.Add(new Label
            {
                Left = 10, Top = 24, Width = 584, Height = 32,
                Text = $"Элементов: {g.Ids.Count}. Длина врезки: {UnitUtils(g.Length):0} мм, ось — {(vertical ? "вертикальная (стояк)" : "горизонтальная/наклонная")}. " +
                       $"Внутренних соединений: {g.InternalJoints.Count}."
            });
            Controls.Add(gi);

            var gm = new GroupBox { Text = "Куда копировать", Left = 8, Top = 72, Width = 604, Height = 330 };
            _rbPoints = new RadioButton { Text = "Указать места на трубах щелчком (несколько подряд, Esc — завершить)", Left = 10, Top = 24, Width = 584, Checked = !vertical };
            _rbLevels = new RadioButton { Text = "По стояку — на отмеченных уровнях (то же смещение от уровня, что у исходного узла)", Left = 10, Top = 50, Width = 584, Checked = vertical, Enabled = vertical };
            var lblSrc = new Label { Text = "Уровни из:", Left = 30, Top = 81, Width = 70 };
            _cmbSource = new ComboBox { Left = 102, Top = 78, Width = 492, DropDownStyle = ComboBoxStyle.DropDownList, Enabled = vertical };
            foreach (var s0 in _sources) _cmbSource.Items.Add(s0.label);
            _cmbSource.SelectedIndex = 0;
            _lbLevels = new CheckedListBox { Left = 30, Top = 108, Width = 564, Height = 180, CheckOnClick = true, IntegralHeight = false, Enabled = vertical };
            _lbLevels.ItemCheck += (o, e) =>
            {
                if (_filling || e.Index < 0 || e.Index >= _levels.Count) return;
                if (e.NewValue == CheckState.Checked) _checked.Add(_levels[e.Index].Name); else _checked.Remove(_levels[e.Index].Name);
            };
            var all = new Button { Text = "Все", Left = 30, Top = 294, Width = 70, Height = 28, Enabled = vertical };
            var none = new Button { Text = "Снять", Left = 106, Top = 294, Width = 70, Height = 28, Enabled = vertical };
            all.Click += (o, e) => { for (int i = 0; i < _lbLevels.Items.Count; i++) _lbLevels.SetItemChecked(i, true); };
            none.Click += (o, e) => { for (int i = 0; i < _lbLevels.Items.Count; i++) _lbLevels.SetItemChecked(i, false); };
            var lblSort = new Label { Text = "Сортировка:", Left = 300, Top = 300, Width = 80 };
            _cmbSort = new ComboBox { Left = 382, Top = 296, Width = 212, DropDownStyle = ComboBoxStyle.DropDownList, Enabled = vertical };
            _cmbSort.Items.AddRange(new object[] { "по отметке — сверху вниз", "по отметке — снизу вверх", "по имени" });
            _cmbSort.SelectedIndex = 0;
            if (!vertical) gm.Controls.Add(new Label { Left = 184, Top = 274, Width = 410, ForeColor = SystemColors.GrayText, Text = "По уровням — только для узла с вертикальной осью врезки." });
            gm.Controls.AddRange(new Control[] { _rbPoints, _rbLevels, lblSrc, _cmbSource, _lbLevels, all, none, lblSort, _cmbSort });
            _rbLevels.CheckedChanged += (o, e) => _lbLevels.Enabled = all.Enabled = none.Enabled = _cmbSource.Enabled = _cmbSort.Enabled = _rbLevels.Checked;
            _cmbSource.SelectedIndexChanged += (o, e) => { ReadSource(); FillLevels(); };
            _cmbSort.SelectedIndexChanged += (o, e) => FillLevels();
            Controls.Add(gm);

            var gs = new GroupBox { Text = "Система — как у трубы", Left = 8, Top = 406, Width = 604, Height = 104 };
            _cbSysType = new CheckBox { Text = "Тип системы (классификация) — как у трубы", Left = 10, Top = 24, Width = 584, Checked = true };
            gs.Controls.Add(_cbSysType);
            gs.Controls.Add(new Label { Left = 10, Top = 54, Width = 200, Text = "Параметры с трубы:" });
            _tbParams = new TextBox { Left = 212, Top = 50, Width = 382, Text = "SMNX_Имя системы" };
            gs.Controls.Add(_tbParams);
            gs.Controls.Add(new Label { Left = 212, Top = 76, Width = 382, ForeColor = SystemColors.GrayText, Text = "Несколько — через «;». Имя системы Revit назначит сам." });
            Controls.Add(gs);

            var ok = new Button { Text = "Далее", Left = 426, Top = 520, Width = 90, Height = 32 };
            var cancel = new Button { Text = "Отмена", Left = 522, Top = 520, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;

            ReadSource();
            LoadSettings();
            FillLevels();
            FluentTheme.Apply(this);
        }

        void ReadSource()
        {
            int i = Math.Max(0, _cmbSource.SelectedIndex);
            try { _all = CopyInsertService.LevelsOf(_doc, _sources[i].li); } catch { _all = new List<CiLevel>(); }
        }

        /// <summary>Список уровней в выбранном порядке; отметки сохраняются по имени уровня.</summary>
        void FillLevels()
        {
            _filling = true;
            try
            {
                switch (_cmbSort.SelectedIndex)
                {
                    case 1: _levels = _all.OrderBy(l => l.Z).ToList(); break;
                    case 2: _levels = _all.OrderBy(l => l.Name, NaturalComparer.Instance).ToList(); break;
                    default: _levels = _all.OrderByDescending(l => l.Z).ToList(); break;
                }
                _lbLevels.BeginUpdate();
                _lbLevels.Items.Clear();
                foreach (var l in _levels) _lbLevels.Items.Add($"{l.Name}   ({UnitUtils(l.Z):0} мм)", _checked.Contains(l.Name));
                _lbLevels.EndUpdate();
            }
            finally { _filling = false; }
        }

        static double UnitUtils(double ft) => DB.UnitUtils.ConvertFromInternalUnits(ft, DB.UnitTypeId.Millimeters);

        void OnOk(object sender, EventArgs e)
        {
            if (_rbLevels.Checked)
            {
                SelectedLevels = _levels.Where((l, i) => _lbLevels.GetItemChecked(i)).ToList();
                if (SelectedLevels.Count == 0) { MessageBox.Show(this, "Отметьте уровни.", Text); return; }
            }
            Options = new CiOptions
            {
                SetSystemType = _cbSysType.Checked,
                CopyParams = _tbParams.Text.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToList()
            };
            SaveSettings();
            DialogResult = DialogResult.OK;
            Close();
        }

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "copy_insert.ini");

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
                if (d.TryGetValue("Params", out var p)) _tbParams.Text = p;
                if (d.TryGetValue("SysType", out var s)) _cbSysType.Checked = s == "1";
                if (d.TryGetValue("Sort", out var so) && int.TryParse(so, out int si) && si >= 0 && si < _cmbSort.Items.Count) _cmbSort.SelectedIndex = si;
                if (d.TryGetValue("Source", out var src))
                {
                    int k = _sources.FindIndex(x => x.label == src);
                    if (k > 0) { _cmbSource.SelectedIndex = k; ReadSource(); }
                }
                if (d.TryGetValue("Levels", out var lv) && _lbLevels.Enabled)
                    foreach (var nm in lv.Split('|')) if (nm.Length > 0) _checked.Add(nm);
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                sb.AppendLine("Params\t" + _tbParams.Text.Replace('\t', ' '));
                sb.AppendLine("SysType\t" + (_cbSysType.Checked ? 1 : 0));
                sb.AppendLine("Levels\t" + string.Join("|", SelectedLevels.Select(l => l.Name)));
                sb.AppendLine("Sort\t" + _cmbSort.SelectedIndex);
                sb.AppendLine("Source\t" + (_cmbSource.SelectedItem as string ?? ""));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
