using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    public class FamilyParamForm : IDisposable,IProgressSink
    {
        static readonly string[] SysParams={InsulationData.ParamAbbrev,"Имя системы","Классификация системы"};
        readonly UIDocument _uidoc;
        readonly FamilyParamSettings _s;
        FluentDialog _window;
        FluentChoice _scope;
        CheckBox _cbFamily,_cbType,_cbSystem,_cbSysFam,_cbNested,_cbOnlyEmpty;
        ComboBox _cmbSysParam,_cmbBulkParam;
        TextBox _tbBulkValue,_tbLog;
        DataGrid _grid;
        ProgressBar _bar;
        TextBlock _lblStatus,_lblRows;
        Button _btnRun,_btnClose;
        UIElement[] _lockable;
        List<Row> _rows=new List<Row>();
        bool _running,_cancel,closed,ready,refreshing,bulk;
        string _loadedParam;
        readonly Stopwatch _tick=Stopwatch.StartNew();
        long _last=-1000;
        public FamilyParamForm(UIDocument uidoc,FamilyParamSettings s){_uidoc=uidoc;_s=s;}
        public void ShowDialog(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Заполнение параметров семейств — "+VersionInfo.Full,1180,790,670,500);
            _window.Closed+=(o,e)=>closed=true;
            Build();ready=true;Reload();
            _window.Closing+=(o,e)=>{if(_running||refreshing){e.Cancel=true;return;}SaveRows();SaveSettings();};
            _window.ShowDialog();
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        Button Btn(string title,Action action,bool primary=false)
        {
            var b=_window.MakeButton(title,primary);
            b.Click+=(o,e)=>{try{action();}catch(Exception ex){CrashLog.Write(ex,"параметры семейств: окно");Log("ОШИБКА: "+ex.Message);}};
            return b;
        }
        ComboBox Editable(IEnumerable<string> items,string value)
        {
            var c=new ComboBox{IsEditable=true,IsTextSearchEnabled=true,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,MinHeight=30,Margin=new Thickness(3)};
            FluentTable.ThemeResources(c,_window);foreach(var p in items)c.Items.Add(p);c.Text=value??"";return c;
        }
        void Build()
        {
            var root=new DockPanel{LastChildFill=true};
            var top=new StackPanel();
            var title=_window.Text("Элементы и группировка",15);title.FontWeight=FontWeights.SemiBold;top.Children.Add(title);
            int selected=_uidoc.Selection.GetElementIds().Count;
            int scope=Math.Max(0,Math.Min(2,_s.Scope));if(scope==2&&selected==0)scope=0;
            _scope=new FluentChoice(_window,new[]{"Весь проект","Активный вид","Выбранные ("+selected+")"},scope);_scope.SetOptionEnabled(2,selected>0);top.Children.Add(_scope);
            var group=new WrapPanel();
            _cbFamily=_window.Check("По семейству",_s.ByFamily);_cbType=_window.Check("По типу",_s.ByType);
            _cbSystem=_window.Check("По системе",_s.BySystem);_cbSysFam=_window.Check("Включать системные семейства",_s.IncludeSystemFamilies);
            foreach(var c in new[]{_cbFamily,_cbType,_cbSystem,_cbSysFam})group.Children.Add(c);top.Children.Add(group);
            var param=new DockPanel();var reload=Btn("Обновить список",()=>{SaveRows();Reload();});DockPanel.SetDock(reload,Dock.Right);param.Children.Add(reload);
            _cmbSysParam=Editable(SysParams,_s.SystemParam);_cmbSysParam.IsEnabled=_s.BySystem;param.Children.Add(_cmbSysParam);
            top.Children.Add(_window.Text("Имя системы из параметра",12,_window.Muted));top.Children.Add(param);
            var topCard=_window.Panel(top);DockPanel.SetDock(topCard,Dock.Top);root.Children.Add(topCard);
            var mass=new StackPanel();mass.Children.Add(_window.Text("Массовое назначение выделенным строкам",14));
            var fields=new Grid();fields.ColumnDefinitions.Add(new ColumnDefinition());fields.ColumnDefinitions.Add(new ColumnDefinition());
            _cmbBulkParam=Editable(Array.Empty<string>(),"");_cmbBulkParam.ToolTip="Параметр";fields.Children.Add(_cmbBulkParam);
            _tbBulkValue=_window.Edit("",int.MaxValue);_tbBulkValue.ToolTip="Значение";Grid.SetColumn(_tbBulkValue,1);fields.Children.Add(_tbBulkValue);mass.Children.Add(fields);
            var actions=new WrapPanel();actions.Children.Add(Btn("Назначить",ApplyBulk));actions.Children.Add(Btn("Отметить все",()=>SetAll(true)));actions.Children.Add(Btn("Снять отметки",()=>SetAll(false)));
            _lblRows=_window.Text("",12,_window.Muted);actions.Children.Add(_lblRows);mass.Children.Add(actions);
            var massCard=_window.Panel(mass);DockPanel.SetDock(massCard,Dock.Top);root.Children.Add(massCard);
            var bottom=new StackPanel();
            var checks=new WrapPanel();_cbNested=_window.Check("Учитывать вложенные",_s.Nested);_cbOnlyEmpty=_window.Check("Только пустые значения",_s.OnlyEmpty);checks.Children.Add(_cbNested);checks.Children.Add(_cbOnlyEmpty);bottom.Children.Add(checks);
            bottom.Children.Add(_window.Text("Токены: {sys}, {family}, {type}, {cat}. Параметр [тип] изменяет все экземпляры типа. Доступны только общие (shared) вложенные семейства.",12,_window.Muted));
            _tbLog=_window.Edit("",int.MaxValue);_tbLog.IsReadOnly=true;_tbLog.AcceptsReturn=true;_tbLog.TextWrapping=TextWrapping.Wrap;_tbLog.Height=70;_tbLog.VerticalContentAlignment=VerticalAlignment.Top;_tbLog.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;FluentTable.ThemeResources(_tbLog,_window);bottom.Children.Add(_tbLog);
            _bar=new ProgressBar{Height=6,Minimum=0,Maximum=1,Foreground=_window.Accent,Background=_window.Alternate,BorderThickness=new Thickness(0)};bottom.Children.Add(_bar);
            var buttons=new DockPanel();var right=new WrapPanel();
            _btnRun=Btn("Заполнить",OnRun,true);_btnClose=Btn("Закрыть",()=>_window.Close());_btnClose.IsCancel=true;right.Children.Add(_btnRun);right.Children.Add(_btnClose);DockPanel.SetDock(right,Dock.Right);buttons.Children.Add(right);
            _lblStatus=_window.Text("",12,_window.Muted);buttons.Children.Add(_lblStatus);bottom.Children.Add(buttons);
            var bottomCard=_window.Panel(bottom);DockPanel.SetDock(bottomCard,Dock.Bottom);root.Children.Add(bottomCard);
            _grid=FluentTable.Create(_window);_grid.CanUserSortColumns=false;
            _grid.Columns.Add(FluentTable.CheckColumn(_window,nameof(Row.Use)));
            string[] labels={"Категория","Семейство","Тип","Система","Кол-во"};
            string[] props={nameof(Row.Category),nameof(Row.Family),nameof(Row.Type),nameof(Row.System),nameof(Row.Count)};
            for(int i=0;i<labels.Length;i++)_grid.Columns.Add(FluentTable.TextColumn(_window,labels[i],props[i],i==4?0.5:1.2,true,i==4?65:110));
            var f=new FrameworkElementFactory(typeof(ComboBox));
            f.SetValue(FrameworkElement.StyleProperty,FluentTable.ComboStyle(_window));
            f.SetValue(FrameworkElement.MarginProperty,new Thickness(3,2,3,2));
            f.SetBinding(ItemsControl.ItemsSourceProperty,new Binding(nameof(Row.Parameters)));
            f.SetBinding(Selector.SelectedItemProperty,FluentTable.EditBinding(nameof(Row.Parameter)));
            _grid.Columns.Add(new DataGridTemplateColumn{Header="Заполняемый параметр",Width=new DataGridLength(2,DataGridLengthUnitType.Star),MinWidth=180,CellTemplate=new DataTemplate{VisualTree=f}});
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Значение",nameof(Row.Value),1.4,false,140));
            _grid.PreviewKeyDown+=(o,e)=>{
                if(e.Key!=Key.Space||e.OriginalSource is TextBox||e.OriginalSource is ComboBox||e.OriginalSource is CheckBox)return;
                if(e.OriginalSource is DataGridRow||e.OriginalSource is DataGridCell||e.OriginalSource==_grid){var rows=_grid.SelectedItems.Cast<Row>().ToList();if(rows.Count>0){bool on=!rows.All(r=>r.Use);foreach(var r in rows)r.Use=on;e.Handled=true;}}
            };
            root.Children.Add(_grid);_window.SetBody(root);
            _lockable=new UIElement[]{topCard,massCard,_grid,checks,_btnClose};
            void Changed(){if(!ready||refreshing||_running)return;_cmbSysParam.IsEnabled=_cbSystem.IsChecked==true;SaveRows();Reload();}
            foreach(var c in new[]{_cbFamily,_cbType,_cbSystem,_cbSysFam}){c.Checked+=(o,e)=>Changed();c.Unchecked+=(o,e)=>Changed();}
            _scope.Changed+=i=>Changed();
            _cmbSysParam.DropDownClosed+=(o,e)=>{if(_cbSystem.IsChecked==true&&_loadedParam!=_cmbSysParam.Text.Trim())Changed();};
        }
        public sealed class Row:INotifyPropertyChanged
        {
            internal FpGroup Group;
            internal bool Silent;
            bool use;
            string parameter="",value="";
            public string Category=>Group.Category;
            public string Family=>Group.Family;
            public string Type=>Group.Type;
            public string System=>Group.System.Length>0?Group.System:"<нет>";
            public int Count=>Group.Ids.Count;
            public List<string> Parameters{get;set;}
            public bool Use{get=>use;set{if(use==value)return;use=value;Notify(nameof(Use));}}
            public string Parameter{get=>parameter;set{if(value==null||parameter==value)return;parameter=value;Notify(nameof(Parameter));if(!Silent&&parameter.Length>0)Use=true;}}
            public string Value{get=>value;set{if(this.value==value)return;this.value=value??"";Notify(nameof(Value));if(!Silent&&parameter.Length>0)Use=true;}}
            public event PropertyChangedEventHandler PropertyChanged;
            void Notify(string name)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
        }
        FpOptions Options()=>new FpOptions{Scope=(FpScope)_scope.SelectedIndex,ByFamily=_cbFamily.IsChecked==true,ByType=_cbType.IsChecked==true,BySystem=_cbSystem.IsChecked==true,IncludeSystemFamilies=_cbSysFam.IsChecked==true,SystemParam=_cmbSysParam.Text.Trim()};
        void Reload()
        {
            refreshing=true;_window.Cursor=Cursors.Wait;_loadedParam=null;
            try{
                var o=Options();var groups=FamilyParamFiller.BuildGroups(_uidoc,o);
                _grid.Columns[2].Visibility=o.ByFamily?Visibility.Visible:Visibility.Collapsed;
                _grid.Columns[3].Visibility=o.ByType?Visibility.Visible:Visibility.Collapsed;
                _grid.Columns[4].Visibility=o.BySystem?Visibility.Visible:Visibility.Collapsed;
                var all=new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);var next=new List<Row>();
                foreach(var g in groups)
                {
                    var names=new List<string>{""};names.AddRange(g.Params.Values.OrderBy(p=>p.IsType).ThenBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).Select(p=>p.Display));
                    foreach(var n in names)if(n.Length>0)all.Add(n);
                    var r=new Row{Group=g,Parameters=names,Silent=true};
                    if(_s.Rows.TryGetValue(g.Key,out var mem)&&g.Params.ContainsKey(mem.param)){r.Parameter=mem.param;r.Value=mem.value;}
                    r.Silent=false;r.PropertyChanged+=(sender,e)=>{if(e.PropertyName==nameof(Row.Use)&&!bulk)UpdateCount();};next.Add(r);
                }
                _rows=next;_grid.ItemsSource=_rows;
                string keep=_cmbBulkParam.Text;_cmbBulkParam.Items.Clear();foreach(var p in all)_cmbBulkParam.Items.Add(p);_cmbBulkParam.Text=keep;
                _loadedParam=o.SystemParam;Log($"Строк: {groups.Count}, элементов: {groups.Sum(g=>g.Ids.Count)}.");
            }catch(Exception ex){_rows.Clear();_grid.ItemsSource=null;Log("Ошибка чтения модели: "+ex.Message);}
            finally{refreshing=false;_window.Cursor=null;UpdateCount();}
        }
        void CommitGrid(){_grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);}
        void SaveRows(){CommitGrid();foreach(var r in _rows)if(!string.IsNullOrEmpty(r.Parameter))_s.Rows[r.Group.Key]=(r.Parameter,r.Value??"");}
        void SaveSettings()
        {
            var o=Options();_s.Scope=(int)o.Scope;_s.ByFamily=o.ByFamily;_s.ByType=o.ByType;_s.BySystem=o.BySystem;_s.IncludeSystemFamilies=o.IncludeSystemFamilies;_s.SystemParam=o.SystemParam;
            _s.Nested=_cbNested.IsChecked==true;_s.OnlyEmpty=_cbOnlyEmpty.IsChecked==true;_s.Save();
        }
        void UpdateCount(){var chosen=_rows.Where(r=>r.Use).ToList();_lblRows.Text=$"Отмечено строк: {chosen.Count}, элементов: {chosen.Sum(r=>r.Count)}";}
        void ApplyBulk()
        {
            CommitGrid();string p=_cmbBulkParam.Text.Trim();if(p.Length==0){Log("Выберите параметр для массового назначения.");return;}
            int ok=0,missing=0;bulk=true;
            try{foreach(var r in _grid.SelectedItems.Cast<Row>().ToList()){if(!r.Group.Params.ContainsKey(p)){missing++;continue;}r.Parameter=p;r.Value=_tbBulkValue.Text;r.Use=true;ok++;}}
            finally{bulk=false;UpdateCount();}
            Log($"Назначено строкам: {ok}"+(missing>0?$"; у {missing} строк нет параметра «{p}».":"."));
        }
        void SetAll(bool on){CommitGrid();bulk=true;try{foreach(var r in _rows)r.Use=on;}finally{bulk=false;UpdateCount();}}
        void OnRun()
        {
            if(_running){_cancel=true;_btnRun.IsEnabled=false;return;}
            if(_loadedParam==null||(_cbSystem.IsChecked==true&&_loadedParam!=_cmbSysParam.Text.Trim())){Log("Обновите список после изменения параметра системы.");return;}
            CommitGrid();var jobs=new List<FpJob>();
            foreach(var r in _rows.Where(x=>x.Use))
            {
                if(string.IsNullOrEmpty(r.Parameter)||!r.Group.Params.TryGetValue(r.Parameter,out var p)){Log($"Пропущена строка «{r.Category} {r.Family} {r.Type}»: не выбран параметр.");continue;}
                jobs.Add(new FpJob{Group=r.Group,Param=p,Value=r.Value??""});
            }
            if(jobs.Count==0){Log("Нет отмеченных строк с выбранным параметром.");return;}
            int empty = jobs.Count(j => j.Value.Length == 0);
            if (empty > 0 && MessageBox.Show(_window, $"В {empty} строках значение пустое — параметр будет очищен. Продолжить?", _window.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            SaveRows();
            SaveSettings();
            SetRunning(true);
            FpResult res = null;
            try
            {
                var doc = _uidoc.Document;
                using (var t = new DB.Transaction(doc, "Заполнение параметров семейств"))
                {
                    t.Start();
                    var fo = t.GetFailureHandlingOptions();
                    fo.SetFailuresPreprocessor(new WarningSwallower());
                    t.SetFailureHandlingOptions(fo);
                    res = FamilyParamFiller.Fill(doc, jobs, (_cbNested.IsChecked==true), (_cbOnlyEmpty.IsChecked==true), _cmbSysParam.Text.Trim(), this);
                    t.Commit();
                }
                Log($"Готово: записано {res.Set}" + (res.NestedSet > 0 ? $", во вложенных {res.NestedSet}" : "") +
                    $", без изменений {res.Same}" + (res.SkippedNotEmpty > 0 ? $", пропущено непустых {res.SkippedNotEmpty}" : "") +
                    $", ошибок {res.Errors.Count}.");
            }
            catch (OperationCanceledException) { Log("Остановлено пользователем. Изменения отменены."); }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally { SetRunning(false); }

            if (res != null && res.Errors.Count > 0)
                using (var ef = new FamilyParamErrorsForm(_uidoc, res.Errors)) ef.ShowDialog(new WindowWrapper(new WindowInteropHelper(_window).Handle));
        }


        void SetRunning(bool on)
        {
            _running=on;_cancel=false;
            foreach(var c in _lockable)c.IsEnabled=!on;
            _btnRun.IsEnabled=true;_btnRun.Content=on?"Стоп":"Заполнить";
            if(!on){_bar.Value=0;_lblStatus.Text="";}
        }
        void Log(string text){_tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");_tbLog.ScrollToEnd();}
        public void Phase(string text,int total){_bar.Maximum=Math.Max(1,total);_bar.Value=0;_lblStatus.Text=text;_last=-1000;Pump(0);}
        public void Report(int current){long t=_tick.ElapsedMilliseconds;if(t-_last<100&&current<_bar.Maximum)return;_last=t;Pump(current);}
        void Pump(int current)
        {
            _bar.Value=Math.Max(0,Math.Min(current,_bar.Maximum));_lblStatus.Text=$"{_bar.Value} из {_bar.Maximum}";
            _window.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            if(_cancel)throw new OperationCanceledException();
        }
    }
}
