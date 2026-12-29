using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Autodesk.Revit.DB.Plumbing;
using Document=Autodesk.Revit.DB.Document;
using ElementId=Autodesk.Revit.DB.ElementId;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    // Modeless UI; all subsequent model access is marshalled through ExternalEvent.
    internal sealed class InsulationForm : IProgressSink
    {
        const string NoIns="<без изоляции>";
        internal const string WindowSlot="VKiPT.Insulation.ModelessWindow";
        readonly Document _document;
        readonly TasksBridge _bridge;
        readonly InsulationSettings _s;
        readonly Dictionary<string,ElementId> _typeByName;
        readonly List<(string Abbrev,string Size)>[] _withSize=new List<(string,string)>[3], _noSize=new List<(string,string)>[3];
        readonly Dictionary<string,bool> _checkedMem=new Dictionary<string,bool>();
        readonly ObservableCollection<InsulationRow>[] _rows=new ObservableCollection<InsulationRow>[3];
        readonly DataGrid[] _grids=new DataGrid[3];
        readonly FluentDialog _window;
        readonly FluentChoice _mode,_scope,_tabs;
        readonly CheckBox _cbBySize;
        readonly ComboBox _cmbBulkType;
        readonly TextBox _tbBulkThick,_tbLog;
        readonly Button _btnRun,_btnClose,_btnBulk;
        readonly ProgressBar _bar;
        readonly TextBlock _lblStatus;
        readonly FrameworkElement _action,_bulk,_table,_scopePanel;
        bool _running,_bySizeShown,_filling;
        readonly Stopwatch _tick=Stopwatch.StartNew();
        long _last=-1000;

        internal InsulationForm(UIDocument uidoc,InsulationSettings s,List<PipeInsulationType> types,IntPtr owner)
        {
            _document=uidoc.Document;_s=s;
            _typeByName=types.GroupBy(t=>t.Name).ToDictionary(g=>g.Key,g=>g.First().Id);
            for(int g=0;g<3;g++){_withSize[g]=InsulationData.SystemSizeList(uidoc.Document,g,true);_noSize[g]=InsulationData.SystemSizeList(uidoc.Document,g,false);}
            var names=new[]{NoIns}.Concat(_typeByName.Keys).ToArray();
            _window=new FluentDialog(owner,"Изоляция систем — "+VersionInfo.Full,980,760,680,560);
            var root=new DockPanel{LastChildFill=true};
            var top=new StackPanel();
            DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
            var action=new StackPanel();
            action.Children.Add(_window.Text("Действие",13,_window.Muted));
            _mode=new FluentChoice(_window,new[]{"Только добавить","Добавить / заменить","Удалить изоляцию"},0);
            action.Children.Add(_mode);_cbBySize=_window.Check("Группировать по размеру",s.BySize);action.Children.Add(_cbBySize);
            _action=_window.Panel(action);top.Children.Add(_action);
            var hint=_window.Text("Отметьте строки для обработки. Системы — по параметру «"+InsulationData.ParamAbbrev+"».",12,_window.Muted);hint.Margin=new Thickness(6,4,6,4);top.Children.Add(hint);
            var bulk=new WrapPanel();
            _cmbBulkType=FluentTable.Combo(_window,names);_cmbBulkType.Width=230;_cmbBulkType.SelectedIndex=names.Length>1?1:0;
            _tbBulkThick=_window.Edit("",64);_tbBulkThick.Width=76;_tbBulkThick.Margin=new Thickness(3);
            bulk.Children.Add(_window.Text("Выделенным:",12,_window.Muted));bulk.Children.Add(_cmbBulkType);
            bulk.Children.Add(_window.Text("Толщина, мм",12,_window.Muted));bulk.Children.Add(_tbBulkThick);
            _btnBulk=_window.MakeButton("Применить");_btnBulk.Click+=(o,e)=>ApplyBulk();bulk.Children.Add(_btnBulk);
            var all=_window.MakeButton("Все ✓");all.Click+=(o,e)=>SetAllChecked(true);bulk.Children.Add(all);
            var none=_window.MakeButton("Снять все");none.Click+=(o,e)=>SetAllChecked(false);bulk.Children.Add(none);
            _bulk=_window.Panel(bulk);top.Children.Add(_bulk);
            var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
            var scopeStack=new StackPanel();scopeStack.Children.Add(_window.Text("Область",13,_window.Muted));
            int initial=s.Scope>=0&&s.Scope<=2?s.Scope:0;
            _scope=new FluentChoice(_window,new[]{"Весь проект","Активный вид","Выбранные"},initial);scopeStack.Children.Add(_scope);
            _scopePanel=_window.Panel(scopeStack);bottom.Children.Add(_scopePanel);
            var logStack=new StackPanel();logStack.Children.Add(_window.Text("Журнал операций",12,_window.Muted));
            _tbLog=_window.Edit("",int.MaxValue);_tbLog.IsReadOnly=true;_tbLog.AcceptsReturn=true;_tbLog.TextWrapping=TextWrapping.Wrap;_tbLog.Height=82;
            _tbLog.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;_tbLog.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            FluentTable.ThemeResources(_tbLog,_window);logStack.Children.Add(_tbLog);bottom.Children.Add(_window.Panel(logStack));
            var footer=new DockPanel{Margin=new Thickness(3,5,3,0)};
            var buttons=new StackPanel{Orientation=Orientation.Horizontal};
            _btnClose=_window.MakeButton("Закрыть");_btnClose.Click+=(o,e)=>_window.Close();buttons.Children.Add(_btnClose);
            _btnRun=_window.MakeButton("Выполнить",true);_btnRun.Click+=(o,e)=>OnRun();buttons.Children.Add(_btnRun);
            DockPanel.SetDock(buttons,Dock.Right);footer.Children.Add(buttons);
            var progress=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,8,0)};
            _lblStatus=_window.Text("",12,_window.Muted);_bar=new ProgressBar{Height=6,Minimum=0,Maximum=1,Foreground=_window.Accent,Background=_window.Alternate,BorderThickness=new Thickness(0)};
            progress.Children.Add(_lblStatus);progress.Children.Add(_bar);footer.Children.Add(progress);bottom.Children.Add(footer);
            var table=new DockPanel();_tabs=new FluentChoice(_window,InsulationData.GroupNames,0);DockPanel.SetDock(_tabs,Dock.Top);table.Children.Add(_tabs);
            var host=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};table.Children.Add(host);
            for(int g=0;g<3;g++)
            {
                var grid=FluentTable.Create(_window);_grids[g]=grid;
                _rows[g]=new ObservableCollection<InsulationRow>();grid.ItemsSource=_rows[g];
                grid.Columns.Add(FluentTable.CheckColumn(_window,nameof(InsulationRow.Checked)));
                grid.Columns.Add(FluentTable.TextColumn(_window,"Система",nameof(InsulationRow.System),2,true,100));
                grid.Columns.Add(FluentTable.TextColumn(_window,"Размер",nameof(InsulationRow.SizeText),1.4,true,90));
                grid.Columns.Add(FluentTable.ComboColumn(_window,"Тип изоляции",nameof(InsulationRow.Type),names,3,160));
                grid.Columns.Add(FluentTable.TextColumn(_window,"Толщина, мм",nameof(InsulationRow.Thickness),1.4,false,90));
                var rowStyle=new Style(typeof(DataGridRow));
                var disabled=new DataTrigger{Binding=new System.Windows.Data.Binding(nameof(InsulationRow.Editable)),Value=false};disabled.Setters.Add(new Setter(UIElement.IsEnabledProperty,false));rowStyle.Triggers.Add(disabled);grid.RowStyle=rowStyle;
                grid.PreviewKeyDown+=(o,e)=>{
                    if(e.Key!=System.Windows.Input.Key.Space||Keyboard.FocusedElement is TextBox||Keyboard.FocusedElement is ComboBox||Keyboard.FocusedElement is CheckBox)return;
                    var selected=grid.SelectedItems.OfType<InsulationRow>().Where(r=>!r.Placeholder).ToList();if(selected.Count==0)return;
                    bool on=!selected.All(r=>r.Checked);foreach(var r in selected)r.Checked=on;e.Handled=true;
                };
            }
            host.Content=_grids[0];_tabs.Changed+=g=>{foreach(var grid in _grids)Commit(grid);host.Content=_grids[g];};
            _table=_window.Panel(table);root.Children.Add(_table);
            _window.SetBody(root);
            _window.Closing+=(o,e)=>{if(_running){e.Cancel=true;return;}SaveGridsToMemory();SaveSettings();};
            _window.PreviewKeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.Escape&&!_running){e.Handled=true;_window.Close();}};
            _mode.Changed+=i=>UpdateMode();
            _cbBySize.Checked+= (o,e)=>Regroup();_cbBySize.Unchecked+=(o,e)=>Regroup();
            Log("Типов изоляции трубопроводов в проекте: "+types.Count+".");FillGrids();
            _bridge=TasksBridge.Create();
            _window.Closed+=(o,e)=>{
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(WindowSlot),_window))AppDomain.CurrentDomain.SetData(WindowSlot,null);
                _bridge.Dispose();
            };
        }
        internal void Show()
        {
            try{_window.Show();AppDomain.CurrentDomain.SetData(WindowSlot,_window);}
            catch{_bridge.Dispose();throw;}
        }
        void Regroup(){if(_filling||_running)return;SaveGridsToMemory();FillGrids();}
        static void Commit(DataGrid g){g.CommitEdit(DataGridEditingUnit.Cell,true);g.CommitEdit(DataGridEditingUnit.Row,true);}
        static string Key(int g,string a,string s)=>$"{g}|{a}|{s??""}";
        static string KeyAny(int g,string a)=>$"{g}|{a}|*";
        void FillGrids()
        {
            _filling=true;
            try{
                _bySizeShown=_cbBySize.IsChecked==true;
                for(int g=0;g<3;g++){
                    var rows=_rows[g];rows.Clear();
                    foreach(var (a,sz) in _bySizeShown?_withSize[g]:_noSize[g]){
                        _s.Rows.TryGetValue(Key(g,a,sz),out var mem);
                        if(mem==null)_s.Rows.TryGetValue(KeyAny(g,a),out mem);
                        _checkedMem.TryGetValue(Key(g,a,sz),out bool chk);
                        var row=new InsulationRow{System=a,Size=sz,Checked=chk,Type=mem!=null&&_typeByName.ContainsKey(mem.TypeName??"")?mem.TypeName:NoIns,Thickness=mem?.Thickness??""};
                        row.PropertyChanged+=(o,e)=>{if(e.PropertyName==nameof(InsulationRow.Checked)&&!_filling)UpdateTabTitles();};rows.Add(row);
                    }
                    if(rows.Count==0)rows.Add(new InsulationRow{System="Нет элементов с параметром «"+InsulationData.ParamAbbrev+"»",Placeholder=true,Type=NoIns});
                    _grids[g].Columns[2].Visibility=_bySizeShown?Visibility.Visible:Visibility.Collapsed;
                }
            }finally{_filling=false;}
            UpdateTabTitles();UpdateMode();
        }
        void SaveGridsToMemory()
        {
            for(int g=0;g<3;g++){
                Commit(_grids[g]);
                foreach(var row in _rows[g].Where(r=>!r.Placeholder)){
                    string k=Key(g,row.System,row.Size);_checkedMem[k]=row.Checked;
                    if(string.IsNullOrEmpty(row.Type)||row.Type==NoIns)continue;
                    var mem=new InsRowMemory{TypeName=row.Type,Thickness=row.Thickness?.Trim()??""};
                    _s.Rows[k]=mem;_s.Rows[KeyAny(g,row.System)]=mem;
                }
            }
        }
        void SaveSettings(){_s.BySize=_cbBySize.IsChecked==true;_s.Scope=(int)CurrentScope();_s.Save();}
        void UpdateTabTitles(){for(int g=0;g<3;g++){var rows=_rows[g].Where(r=>!r.Placeholder).ToList();_tabs.SetLabel(g,$"{InsulationData.GroupNames[g]} ({rows.Count(r=>r.Checked)}/{rows.Count})");}}
        void ApplyBulk()
        {
            var grid=_grids[_tabs.SelectedIndex];Commit(grid);
            string type=_cmbBulkType.SelectedItem as string??NoIns,thick=_tbBulkThick.Text.Trim();
            foreach(var row in grid.SelectedItems.OfType<InsulationRow>().Where(r=>!r.Placeholder).ToList())
            {row.Type=type;if(thick.Length>0)row.Thickness=thick;row.Checked=true;}
            UpdateTabTitles();
        }
        void SetAllChecked(bool on){Commit(_grids[_tabs.SelectedIndex]);foreach(var row in _rows[_tabs.SelectedIndex].Where(r=>!r.Placeholder))row.Checked=on;UpdateTabTitles();}
        InsScope CurrentScope()=>(InsScope)_scope.SelectedIndex;
        string ScopeText()=>CurrentScope()==InsScope.Selected?"выбранные элементы":CurrentScope()==InsScope.ActiveView?"активный вид":"весь проект";
        void UpdateMode()
        {
            bool remove=_mode.SelectedIndex==2;
            foreach(var grid in _grids){grid.Columns[3].Visibility=grid.Columns[4].Visibility=remove?Visibility.Collapsed:Visibility.Visible;}
            _cmbBulkType.IsEnabled=_tbBulkThick.IsEnabled=_btnBulk.IsEnabled=!remove&&!_running;
            _btnRun.Content=_running?"Выполняется…":remove?"Удалить":"Выполнить";
        }
        void OnRun()
        {
            if (_running)return;

            bool remove = _mode.SelectedIndex == 2;
            bool replace = _mode.SelectedIndex == 1;
            bool bySize = _bySizeShown;
            var requested = new Dictionary<(string, string),(ElementId type,double mm)>[3];
            int rowsTotal = 0;

            for (int g = 0; g < 3; g++)
            {
                requested[g] = new Dictionary<(string, string),(ElementId,double)>();
                Commit(_grids[g]);
                foreach (var row in _rows[g])
                {
                    if (row.Placeholder || !row.Checked) continue;
                    string a=row.System, sz=row.Size;
                    var key = (a, bySize ? sz : null);
                    string label = sz != null ? $"{a} {sz}" : a;

                    if (remove) { requested[g][key] = (null,0); rowsTotal++; continue; }

                    string typeName = row.Type;
                    if (string.IsNullOrEmpty(typeName) || typeName == NoIns || !_typeByName.TryGetValue(typeName, out var type))
                    { Log($"Пропущена {label}: не выбран тип изоляции."); continue; }

                    string txt = row.Thickness?.Trim().Replace(',', '.') ?? "";
                    if (txt.Length == 0) { Log($"Пропущена {label}: не указана толщина."); continue; }
                    if (!double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out double mm))
                    { Log($"Пропущена {label}: неверная толщина «{txt}»."); continue; }
                    if (!InsulationPolicy.Finite(mm) || mm <= 0) { Log($"Пропущена {label}: толщина должна быть больше нуля."); continue; }

                    requested[g][key] = (type,mm);
                    rowsTotal++;
                }
            }

            if (rowsTotal == 0) { Log("Ошибка: не отмечена ни одна подходящая строка."); return; }

            if (remove && MessageBox.Show(_window,
                    $"Удалить изоляцию у элементов отмеченных систем ({rowsTotal} строк)?\nОбласть: {ScopeText()}.",
                    _window.Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            if (replace && MessageBox.Show(_window,
                    $"Заменить существующую изоляцию у элементов отмеченных систем ({rowsTotal} строк)?\nОбласть: {ScopeText()}.\nСовпадающую изоляцию и элементы с противоречивыми правилами плагин не изменит.",
                    _window.Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            SaveGridsToMemory();
            SaveSettings();
            var scope=CurrentScope();
            SetRunning(true);
            if(!_bridge.TryRun(app=>{
                try
                {
                    var current=app.ActiveUIDocument;
                    if(current==null||!_document.IsValidObject||!Equals(current.Document,_document))
                    {Log("Активен другой проект. Вернитесь в исходный проект.");return;}
                    if(scope==InsScope.Selected&&current.Selection.GetElementIds().Count==0)
                    {Log("Выберите элементы в Revit.");return;}
                    var maps=new Dictionary<(string,string),InsRule>[3];
                    for(int i=0;i<3;i++)
                    {
                        maps[i]=new Dictionary<(string,string),InsRule>();
                        foreach(var entry in requested[i])
                        {
                            var type=remove?null:_document.GetElement(entry.Value.type) as PipeInsulationType;
                            if(!remove&&type==null){Log("Тип изоляции изменён или удалён. Откройте окно повторно.");return;}
                            maps[i][entry.Key]=new InsRule{Type=type,ThicknessMm=entry.Value.mm};
                        }
                    }
                    var result=InsulationService.Run(current,remove,bySize,maps,scope,this,replace);
                    foreach(var line in result.Log)Log(line);
                }
                catch(Exception ex){CrashLog.Write(ex,"Изоляция: внешнее событие");Log("ОШИБКА: "+ex.Message);}
                finally{SetRunning(false);}
            },out var error)){SetRunning(false);Log(error);}
        }


        void SetRunning(bool on)
        {
            _running=on;
            foreach(var c in new[]{_action,_bulk,_table,_scopePanel,(FrameworkElement)_btnClose})c.IsEnabled=!on;
            _btnRun.IsEnabled=!on;if(!on){_bar.Value=0;_lblStatus.Text="";}UpdateMode();
        }
        void Log(string text){_tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");_tbLog.ScrollToEnd();}
        public void Phase(string text,int total){_bar.Maximum=Math.Max(1,total);_bar.Value=0;_lblStatus.Text=text;_last=-1000;Pump(0);}
        public void Report(int current){long t=_tick.ElapsedMilliseconds;if(t-_last<100&&current<_bar.Maximum)return;_last=t;Pump(current);}
        void Pump(int current)
        {
            _bar.Value=Math.Max(0,Math.Min(current,_bar.Maximum));_lblStatus.Text=$"{_bar.Value} из {_bar.Maximum}";
            // No nested message pump during a model transaction.
        }
    }
}
