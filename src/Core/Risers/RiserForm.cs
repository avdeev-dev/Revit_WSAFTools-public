using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    public class RiserForm : IDisposable
    {
        readonly UIDocument _uidoc;
        readonly RiserSettings _s;
        readonly List<DB.Level> _levels;
        readonly HashSet<string> _levelSel;
        readonly static string[] SysParams={InsulationData.ParamAbbrev,"SMNX_Имя системы","Имя системы","Классификация системы"};
        FluentDialog _window;
        ComboBox _cmbSysParam,_cmbNumParam,_cmbOrder,_cmbLevelRule;
        Button _btnLevels;
        CheckBox _cbTrunk,_cbFittings,_cbLevel,_cbShort;
        TextBox _tbFormat,_tbShortFormat,_nBand,_nMinHeight,_nMaxOffset;
        FluentChoice _mode,_scope;
        DataGrid _grid;
        TextBlock _lblSys;
        List<Row> _rows=new List<Row>();
        string _foundParam;
        bool closed;
        public HashSet<string> SelectedSystems{get;private set;}=new HashSet<string>();
        public List<double> LevelZs{get;private set;}=new List<double>();

        public RiserForm(UIDocument uidoc,RiserSettings s)
        {
            _uidoc=uidoc;_s=s;
            _levels=new DB.FilteredElementCollector(uidoc.Document).OfClass(typeof(DB.Level)).Cast<DB.Level>().OrderBy(l=>l.ProjectElevation).ToList();
            _levelSel=new HashSet<string>(s.LevelNames.Where(n=>_levels.Any(l=>l.Name==n)));
        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Нумерация стояков — "+VersionInfo.Full,1060,790,620,480);
            _window.Closed+=(o,e)=>closed=true;
            BuildUi();FindSystems();UpdateEnabled();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Label(StackPanel p,string text,bool title=false)
        {
            var t=_window.Text(text,title?15:12,title?_window.Ink:_window.Muted);
            if(title)t.FontWeight=FontWeights.SemiBold;
            t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);
        }
        Button ButtonFor(string title,Action action,bool primary=false)
        {
            var b=_window.MakeButton(title,primary);
            b.Click+=(o,e)=>{try{action();}catch(Exception ex){CrashLog.Write(ex,"нумерация стояков: окно");Warn(ex.Message);}};
            return b;
        }
        ComboBox Combo(StackPanel p,string label,IEnumerable<string> items,bool editable=false)
        {
            Label(p,label);
            var c=editable?new ComboBox{IsEditable=true,IsTextSearchEnabled=false,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,MinHeight=30,Margin=new Thickness(3)}:FluentTable.Combo(_window,items.ToList());
            if(editable){FluentTable.ThemeResources(c,_window);foreach(var v in items)c.Items.Add(v);}
            p.Children.Add(c);return c;
        }
        TextBox Edit(StackPanel p,string label,string value)
        {
            Label(p,label);var t=_window.Edit(value,int.MaxValue);t.Margin=new Thickness(3);p.Children.Add(t);return t;
        }
        TextBox Number(StackPanel p,string label,double value,double min,double max,double fallback)
        {
            if(double.IsNaN(value)||double.IsInfinity(value))value=fallback;
            var t=Edit(p,label,Math.Max(min,Math.Min(max,value)).ToString(CultureInfo.CurrentCulture));t.ToolTip="Диапазон: "+min+"–"+max+" мм";return t;
        }
        CheckBox Check(StackPanel p,string text,bool value)
        {
            var b=_window.Check("",value);b.Content=_window.Text(text);b.ToolTip=text;p.Children.Add(b);return b;
        }
        void BuildUi()
        {
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var left=new StackPanel();
            Label(left,"1. Системы",true);
            _cmbSysParam=Combo(left,"Имя системы из параметра",SysParams,true);_cmbSysParam.Text=_s.SystemParam;
            var searchActions=new WrapPanel();
            searchActions.Children.Add(ButtonFor("Найти системы",()=>{SaveGrid();FindSystems();},true));
            _lblSys=_window.Text("",12,_window.Muted);searchActions.Children.Add(_lblSys);left.Children.Add(searchActions);
            _grid=FluentTable.Create(_window);_grid.Height=240;_grid.CanUserSortColumns=false;
            var check=FluentTable.CheckColumn(_window,nameof(Row.Use));check.Header="✓";_grid.Columns.Add(check);
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Система",nameof(Row.Name),2,true,90));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Труб",nameof(Row.Count),0.8,true,65));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Начать с №",nameof(Row.Start),1,false,90));left.Children.Add(_grid);
            _cmbSysParam.SelectionChanged+=(o,e)=>{if(_window.IsVisible)_window.Dispatcher.BeginInvoke(new Action(()=>{if(closed)return;try{SaveGrid();FindSystems();}catch(Exception ex){Warn(ex.Message);}}));};
            Label(left,"2. Запись номера",true);
            _cmbNumParam=Combo(left,"Параметр номера",TextParams(),true);_cmbNumParam.Text=_s.NumberParam;
            _cbFittings=Check(left,"Записывать также в фитинги и арматуру",_s.IncludeFittings);
            _tbFormat=Edit(left,"Формат номера",_s.Format);
            Label(left,"{n} — номер стояка, {sys} — система. Ответвления: 2 → 2.1, 2.2.");
            Label(left,"3. Режим нумерации",true);
            _mode=new FluentChoice(_window,new[]{"Перезапись с 1","С заданных номеров","С учётом текущих"},Math.Max(0,Math.Min(2,_s.Mode)));left.Children.Add(_mode);
            Label(left,"С учётом текущих: номер берётся с нижнего пронумерованного участка, сохраняется по всей высоте. Новые стояки получают свободные номера.");
            _mode.Changed+=i=>UpdateEnabled();

            var right=new StackPanel();
            Label(right,"4. Порядок и область",true);
            _cmbOrder=Combo(right,"Порядок нумерации",RiserNumbering.OrderNames);_cmbOrder.SelectedIndex=Math.Max(0,Math.Min(_s.Order,RiserNumbering.OrderNames.Length-1));
            _nBand=Number(right,"Допуск «в одном ряду», мм",_s.BandMm,0,20000,500);
            int sel=_uidoc.Selection.GetElementIds().Count;
            int scope=Math.Max(0,Math.Min(3,_s.Scope));if(scope==2&&sel==0)scope=0;
            _scope=new FluentChoice(_window,new[]{"Весь проект","Активный вид","Выбранные ("+sel+")","Начало стояка"},scope);_scope.SetOptionEnabled(2,sel>0);right.Children.Add(_scope);
            Label(right,"Активный вид выбирает стояки по всей высоте проекта; существующие номера сохраняются, даже если на верхнем этаже части стояков нет.");
            _scope.Changed+=i=>UpdateEnabled();
            Label(right,"5. Стояки, подъёмы и опуски",true);
            _nMinHeight=Number(right,"Минимальная высота стояка, мм",_s.MinRiserHeightMm,100,100000,1500);
            _cbLevel=Check(right,"Определять подъёмы / опуски также по уровням",_s.UseLevel);
            _cmbLevelRule=Combo(right,"Правило",new[]{"Не пересекает ни один уровень","Целиком ниже верхнего отмеченного уровня"});_cmbLevelRule.SelectedIndex=Math.Max(0,Math.Min(1,_s.LevelRule));
            _btnLevels=ButtonFor("Уровни…",PickLevels);right.Children.Add(_btnLevels);UpdateLevelsButton();
            _cbShort=Check(right,"Нумеровать подъёмы и опуски отдельно",_s.NumberShort);
            _tbShortFormat=Edit(right,"Формат подъёмов и опусков",_s.ShortFormat);
            Label(right,"6. Дополнительные настройки",true);
            _nMaxOffset=Number(right,"Макс. горизонтальное смещение / разветвление, мм",_s.MaxOffsetMm,100,100000,3000);
            _cbTrunk=Check(right,"Основной стояк выше ответвления всегда сохраняет номер; суффиксы .1, .2 — только у ответвлений",true);
            _cbTrunk.IsEnabled=false;
            _cbLevel.Checked+=(o,e)=>UpdateEnabled();_cbLevel.Unchecked+=(o,e)=>UpdateEnabled();
            _cbShort.Checked+=(o,e)=>UpdateEnabled();_cbShort.Unchecked+=(o,e)=>UpdateEnabled();
            var a=_window.Panel(left);var b=_window.Panel(right);
            grid.Children.Add(a);Grid.SetColumn(b,1);grid.Children.Add(b);
            _window.SetBody(_window.Scroll(grid));_window.SetActions("Пронумеровать",Commit);
        }
        void UpdateEnabled()
        {
            bool activeView=_scope.SelectedIndex==(int)RiserScope.ActiveView;
            _mode.SetOptionEnabled(0,!activeView);_mode.SetOptionEnabled(1,!activeView);
            if(activeView&&_mode.SelectedIndex!=2)_mode.Select(2);
            _grid.Columns[3].IsReadOnly=_mode.SelectedIndex!=1;
            _cmbLevelRule.IsEnabled=_btnLevels.IsEnabled=_cbLevel.IsChecked==true;
            _tbShortFormat.IsEnabled=_cbShort.IsChecked==true;
        }
        void UpdateLevelsButton()
        {
            int n=_levelSel.Count;
            _btnLevels.Content=n==0?"Уровни: не выбраны…":n<=2?"Уровни: "+string.Join(", ",_levels.Where(l=>_levelSel.Contains(l.Name)).Select(l=>l.Name)):"Уровни: выбрано "+n+"…";
            _btnLevels.ToolTip=string.Join(", ",_levels.Where(l=>_levelSel.Contains(l.Name)).Select(l=>l.Name));
        }
        void PickLevels()
        {
            var d=new FluentDialog(new WindowInteropHelper(_window).Handle,"Уровни для подъёмов и опусков",540,560,380,350);
            var root=new DockPanel{LastChildFill=true};
            var hint=d.Text(_cmbLevelRule.SelectedIndex==0?"Отметьте уровни этажей: вертикаль, не пересекающая их, — подъём/опуск.":"Вертикаль, целиком ниже верхнего отмеченного уровня, — подъём/опуск.",13,d.Muted);
            DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);
            var list=new FluentCheckList(d);
            foreach(var l in _levels.AsEnumerable().Reverse())list.Add(l.Name,$"{l.Name}   ({U.ToMm(l.ProjectElevation):0} мм)",_levelSel.Contains(l.Name));
            var actions=new WrapPanel();var all=d.MakeButton("Все");var none=d.MakeButton("Снять");
            all.Click+=(o,e)=>list.SetAll(true);none.Click+=(o,e)=>list.SetAll(false);actions.Children.Add(all);actions.Children.Add(none);
            DockPanel.SetDock(actions,Dock.Top);root.Children.Add(actions);root.Children.Add(d.Panel(list));
            d.SetBody(root);d.SetActions("Применить",()=>true);
            if(d.ShowDialog()!=true)return;
            _levelSel.Clear();foreach(var n in list.CheckedItems.Cast<string>())_levelSel.Add(n);UpdateLevelsButton();
        }
        public sealed class Row
        {
            internal string Key;
            public string Name=>Key.Length>0?Key:"<без системы>";
            public bool Use{get;set;}
            public int Count{get;set;}
            public string Start{get;set;}
        }
        IEnumerable<string> TextParams()
        {
            var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var p in new DB.FilteredElementCollector(_uidoc.Document).OfClass(typeof(DB.Plumbing.Pipe)).Take(30))
                foreach (DB.Parameter par in p.Parameters)
                    if (par.StorageType == DB.StorageType.String && !par.IsReadOnly && par.Definition != null)
                        names.Add(par.Definition.Name);
            return names;
        }


        void FindSystems()
        {
            _window.Cursor=Cursors.Wait;
            try
            {
                string param = _cmbSysParam.Text.Trim();
                var counts = new Dictionary<string, int>();
                foreach (var p in new DB.FilteredElementCollector(_uidoc.Document).OfClass(typeof(DB.Plumbing.Pipe))
                             .Cast<DB.Plumbing.Pipe>())
                {
                    if (!RiserModel.IsVertical(p, 5, out _)) continue;
                    string sys = RiserModel.SystemOf(p, param);
                    counts[sys] = counts.TryGetValue(sys, out int c) ? c + 1 : 1;
                }
                _rows=new List<Row>();
                foreach (var kv in counts.OrderBy(k => k.Key, NaturalComparer.Instance))
                {
                    int start = _s.Start.TryGetValue(kv.Key, out int st) ? st : 1;
                    _rows.Add(new Row{Key=kv.Key,Use=!_s.Disabled.Contains(kv.Key),Count=kv.Value,Start=start.ToString()});
                }
                _grid.ItemsSource=_rows;
                _foundParam=param;
                _lblSys.Text = $"Систем: {counts.Count}, вертикальных труб: {counts.Values.Sum()}";
            }
            finally { _window.Cursor=null; }
        }


        void SaveGrid()
        {
            _grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);
            foreach(var r in _rows)
            {
                if(r.Use)_s.Disabled.Remove(r.Key);else _s.Disabled.Add(r.Key);
                if(int.TryParse(r.Start,out int st)&&st>0)_s.Start[r.Key]=st;
            }
        }
        static bool ReadNumber(TextBox t,double min,double max,out double n)
        {
            string v=t.Text.Trim();
            return (double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out n)||double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))&&!double.IsNaN(n)&&!double.IsInfinity(n)&&n>=min&&n<=max;
        }
        bool Commit()
        {
            if(!string.Equals(_foundParam,_cmbSysParam.Text.Trim(),StringComparison.Ordinal)){Warn("Имя параметра системы изменено. Нажмите «Найти системы».");return false;}
            SaveGrid();SelectedSystems=new HashSet<string>(_rows.Where(r=>r.Use).Select(r=>r.Key));
            if(SelectedSystems.Count==0){Warn("Отметьте хотя бы одну систему.");return false;}
            if(string.IsNullOrWhiteSpace(_cmbNumParam.Text)){Warn("Укажите параметр для записи номера.");return false;}
            if(!_tbFormat.Text.Contains("{n}")){Warn("В формате номера должно быть {n}.");return false;}
            if(_cbShort.IsChecked==true&&!_tbShortFormat.Text.Contains("{n}")){Warn("В формате подъёмов/опусков должно быть {n}.");return false;}
            if(_cbLevel.IsChecked==true&&_levelSel.Count==0){Warn("Выберите уровни для определения подъёмов и опусков (или снимите галочку).");return false;}
            if(_mode.SelectedIndex==1&&_rows.Any(r=>r.Use&&(!int.TryParse(r.Start,out int st)||st<=0))){Warn("Начальный номер выбранной системы должен быть положительным целым числом.");return false;}
            if(!ReadNumber(_nBand,0,20000,out var band)||!ReadNumber(_nMinHeight,100,100000,out var height)||!ReadNumber(_nMaxOffset,100,100000,out var offset)){Warn("Проверьте диапазоны размеров: допуск 0–20000, высота и смещение 100–100000 мм.");return false;}
            _s.SystemParam=_cmbSysParam.Text.Trim();_s.NumberParam=_cmbNumParam.Text.Trim();_s.Format=_tbFormat.Text.Trim();_s.ShortFormat=_tbShortFormat.Text.Trim();
            _s.IncludeFittings=_cbFittings.IsChecked==true;_s.Mode=_mode.SelectedIndex;_s.Scope=_scope.SelectedIndex;_s.Order=_cmbOrder.SelectedIndex;
            _s.BandMm=band;_s.MinRiserHeightMm=height;_s.MaxOffsetMm=offset;_s.UseLevel=_cbLevel.IsChecked==true;
            _s.LevelNames=_levels.Where(l=>_levelSel.Contains(l.Name)).Select(l=>l.Name).ToList();_s.LevelRule=_cmbLevelRule.SelectedIndex;
            _s.KeepTrunkNumber=_cbTrunk.IsChecked==true;_s.NumberShort=_cbShort.IsChecked==true;
            LevelZs=_s.UseLevel?_levels.Where(l=>_levelSel.Contains(l.Name)).Select(l=>l.ProjectElevation).ToList():new List<double>();
            return true;
        }
        void Warn(string t)=>MessageBox.Show(_window,t,_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}
