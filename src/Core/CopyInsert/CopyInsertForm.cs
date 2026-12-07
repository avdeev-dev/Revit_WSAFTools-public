using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public class CopyInsertForm : IDisposable
    {
        readonly DB.Document _doc;
        readonly List<(string label,DB.RevitLinkInstance li)> _sources=new List<(string,DB.RevitLinkInstance)>();
        List<CiLevel> _all=new List<CiLevel>(),_levels=new List<CiLevel>();
        readonly HashSet<string> _checked=new HashSet<string>();
        readonly CiGroup _group;
        FluentDialog _window;
        FluentChoice _mode;
        FluentCheckList _lbLevels;
        ComboBox _cmbSource,_cmbSort;
        bool _filling,closed;
        TextBox _tbParams;
        CheckBox _cbSysType;
        TextBlock count;
        public bool LevelsMode=>_mode!=null&&_mode.SelectedIndex==1;
        public List<CiLevel> SelectedLevels{get;private set;}=new List<CiLevel>();
        public List<CiLevel> AllLevels=>_all;
        public CiOptions Options{get;private set;}
        public CopyInsertForm(DB.Document doc,CiGroup g)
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
            _group=g;


        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Копировать элементы с присоединением — "+VersionInfo.Full,690,700,470,400);
            _window.Closed+=(o,e)=>closed=true;
            BuildUi();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void BuildUi()
        {
            var g=_group;bool vertical=Math.Abs(g.Axis.Z)>0.99;
            var stack=new StackPanel();
            void Heading(StackPanel p,string text)
            {
                var h=_window.Text(text,15);h.FontWeight=FontWeights.SemiBold;h.Margin=new Thickness(3,0,3,6);p.Children.Add(h);
            }
            void Hint(StackPanel p,string text){var h=_window.Text(text,12,_window.Muted);h.Margin=new Thickness(3,4,3,4);p.Children.Add(h);}
            var info=new StackPanel();Heading(info,"Исходный узел");
            info.Children.Add(_window.Text($"Элементов: {g.Ids.Count} · Длина врезки: {UnitUtils(g.Length):0} мм · Внутренних соединений: {g.InternalJoints.Count}"));
            Hint(info,vertical?"Вертикальная ось (стояк)":"Горизонтальная / наклонная ось");
            stack.Children.Add(_window.Panel(info));
            var dest=new StackPanel();Heading(dest,"Куда копировать");
            _mode=new FluentChoice(_window,new[]{"Указать места","По уровням"},vertical?1:0);
            _mode.SetOptionEnabled(1,vertical);dest.Children.Add(_mode);
            var modeHint=_window.Text("",12,_window.Muted);modeHint.Margin=new Thickness(3,4,3,4);dest.Children.Add(modeHint);
            var levelsPanel=new StackPanel();
            Hint(levelsPanel,"Уровни из:");
            _cmbSource=FluentTable.Combo(_window,_sources.Select(x=>x.label).ToList());_cmbSource.SelectedIndex=0;levelsPanel.Children.Add(_cmbSource);
            Hint(levelsPanel,"Сортировка");
            _cmbSort=FluentTable.Combo(_window,new[]{"По отметке — сверху вниз","По отметке — снизу вверх","По имени"});
            _cmbSort.SelectedIndex=0;levelsPanel.Children.Add(_cmbSort);
            var actions=new DockPanel();
            count=_window.Text("Выбрано: 0",12,_window.Muted);DockPanel.SetDock(count,Dock.Right);actions.Children.Add(count);
            var buttons=new WrapPanel();var all=_window.MakeButton("Все");var none=_window.MakeButton("Снять");
            buttons.Children.Add(all);buttons.Children.Add(none);actions.Children.Add(buttons);levelsPanel.Children.Add(actions);
            _lbLevels=new FluentCheckList(_window){Height=180};levelsPanel.Children.Add(_lbLevels);
            dest.Children.Add(levelsPanel);
            all.Click+=(o,e)=>_lbLevels.SetAll(true);none.Click+=(o,e)=>_lbLevels.SetAll(false);
            _lbLevels.Changed+=()=>{
                if(_filling)return;
                for(int i=0;i<_levels.Count;i++)
                    if(_lbLevels.GetItemChecked(i))_checked.Add(_levels[i].Name);else _checked.Remove(_levels[i].Name);
                UpdateCount();
            };
            void Mode()
            {
                levelsPanel.IsEnabled=LevelsMode;_lbLevels.IsEnabled=LevelsMode;
                modeHint.Text=LevelsMode?"Сохранится смещение исходного узла относительно уровня.":"Указывайте места на трубах щелчком. Esc — завершить."+(vertical?"":" По уровням можно копировать только вертикальные узлы.");
            }
            _mode.Changed+=i=>Mode();
            _cmbSource.SelectionChanged+=(o,e)=>{ReadSource();FillLevels();};
            _cmbSort.SelectionChanged+=(o,e)=>FillLevels();
            stack.Children.Add(_window.Panel(dest));
            var system=new StackPanel();Heading(system,"Система — как у трубы");
            _cbSysType=_window.Check("Тип системы (классификация) — как у трубы",true);system.Children.Add(_cbSysType);
            Hint(system,"Параметры с трубы");
            _tbParams=_window.Edit("SMNX_Имя системы",int.MaxValue);system.Children.Add(_tbParams);
            Hint(system,"Несколько — через «;». Имя системы Revit назначит сам.");
            stack.Children.Add(_window.Panel(system));
            Mode();ReadSource();LoadSettings();FillLevels();
            _window.SetBody(_window.Scroll(stack));_window.SetActions("Далее",Commit);
        }
        void ReadSource()
        {
            int i = Math.Max(0, _cmbSource.SelectedIndex);
            try { _all = CopyInsertService.LevelsOf(_doc, _sources[i].li); } catch { _all = new List<CiLevel>(); }
        }


        void FillLevels()
        {
            _filling=true;
            try
            {
                switch(_cmbSort.SelectedIndex)
                {
                    case 1:_levels=_all.OrderBy(l=>l.Z).ToList();break;
                    case 2:_levels=_all.OrderBy(l=>l.Name,NaturalComparer.Instance).ToList();break;
                    default:_levels=_all.OrderByDescending(l=>l.Z).ToList();break;
                }
                _lbLevels.Clear();
                foreach(var l in _levels)_lbLevels.Add(l,$"{l.Name}   ({UnitUtils(l.Z):0} мм)",_checked.Contains(l.Name));
            }
            finally{_filling=false;}
            UpdateCount();
        }
        void UpdateCount()=>count.Text="Выбрано: "+_lbLevels.CheckedItems.Count()+" / "+_levels.Count;
        static double UnitUtils(double ft)=>DB.UnitUtils.ConvertFromInternalUnits(ft,DB.UnitTypeId.Millimeters);
        bool Commit()
        {
            if(LevelsMode)
            {
                SelectedLevels=_levels.Where((l,i)=>_lbLevels.GetItemChecked(i)).ToList();
                if(SelectedLevels.Count==0){MessageBox.Show(_window,"Отметьте уровни.",_window.Title);return false;}
            }
            Options=new CiOptions{SetSystemType=_cbSysType.IsChecked==true,CopyParams=_tbParams.Text.Split(';').Select(x=>x.Trim()).Where(x=>x.Length>0).ToList()};
            SaveSettings();return true;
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
                if (d.TryGetValue("SysType", out var s)) _cbSysType.IsChecked = s == "1";
                if (d.TryGetValue("Sort", out var so) && int.TryParse(so, out int si) && si >= 0 && si < _cmbSort.Items.Count) _cmbSort.SelectedIndex = si;
                if (d.TryGetValue("Source", out var src))
                {
                    int k = _sources.FindIndex(x => x.label == src);
                    if (k > 0) { _cmbSource.SelectedIndex = k; ReadSource(); }
                }
                if (d.TryGetValue("Levels", out var lv) && _lbLevels.IsEnabled)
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
                sb.AppendLine("SysType\t" + (_cbSysType.IsChecked==true ? 1 : 0));
                sb.AppendLine("Levels\t" + string.Join("|", SelectedLevels.Select(l => l.Name)));
                sb.AppendLine("Sort\t" + _cmbSort.SelectedIndex);
                sb.AppendLine("Source\t" + (_cmbSource.SelectedItem as string ?? ""));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}

