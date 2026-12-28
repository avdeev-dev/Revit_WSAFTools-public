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
using System.Windows.Markup;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    public class FamilyParamForm : IDisposable,IProgressSink
    {
        static readonly string[] SysParams={InsulationData.ParamAbbrev,"Имя системы","Классификация системы"};
        readonly DB.Document _document;
        readonly TasksBridge _bridge;
        internal const string WindowSlot="VKiPT.FamilyParams.ModelessWindow";
        FluentChoice _tabs,_loiScope;
        FrameworkElement _manualBody,_loiBody,_rdBody;
        CheckBox _loiSystem,_loiFloor,_loiLocation,_loiKit,_loiDiameter,_loiSize;
        ComboBox _loiLink;
        TextBox _loiKitValue,_loiLog;
        TextBlock _loiStatus;
        bool _manualInitialized;
        DB.ElementId _loadedView;
        FpScope _loadedScope;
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
        bool _running,closed,ready,refreshing,bulk;
        string _loadedParam;
        readonly Stopwatch _tick=Stopwatch.StartNew();
        long _last=-1000;
        public FamilyParamForm(UIDocument uidoc,FamilyParamSettings s)
        {
            _document=uidoc.Document;_s=s;_bridge=TasksBridge.Create();
        }
        public void Show(IntPtr owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner,"Заполнение параметров семейств — "+VersionInfo.Full,1180,790,670,500);
            _window.Closing+=(o,e)=>{if(_running){e.Cancel=true;return;}if(ready){SaveRows();SaveSettings();}};
            _window.Closed+=(o,e)=>{
                closed=true;
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(WindowSlot),_window))AppDomain.CurrentDomain.SetData(WindowSlot,null);
                if(!_running)_bridge.Dispose();
            };
            Build();ready=true;
            _window.Show();
            AppDomain.CurrentDomain.SetData(WindowSlot,_window);
            RefreshLinks();
        }
        public void Dispose()
        {
            if(_window!=null&&!closed)_window.Close();
            else if(!_running)_bridge.Dispose();
        }
        // Every model read/write is executed by TasksBridge, never by a WPF click,
        // timer, progress message pump or selection callback.
        void RunApi(Action<UIDocument> work)
        {
            if(_running||closed)return;
            SetRunning(true);
            if(!_bridge.TryRun(app=>{
                try
                {
                    if(closed)return;
                    var current=app.ActiveUIDocument;
                    if(current==null||!_document.IsValidObject||!Equals(current.Document,_document))
                    {Log("Активен другой проект. Вернитесь в исходный проект или откройте новое окно.");return;}
                    work(current);
                }
                catch(Exception ex){CrashLog.Write(ex,"LOI: внешнее событие");if(!closed)Log("ОШИБКА: "+ex.Message);}
                finally
                {
                    if(!closed)SetRunning(false);
                    else _window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(_bridge.Dispose));
                }
            },out var error))
            {SetRunning(false);Log(error);}
        }
        Button Btn(string title,Action action,bool primary=false)
        {
            var b=_window.MakeButton(title,primary);
            b.Click+=(o,e)=>{try{action();}catch(Exception ex){CrashLog.Write(ex,"параметры семейств: окно");Log("ОШИБКА: "+ex.Message);}};
            return b;
        }
        ComboBox Editable(IEnumerable<string> items,string value)
        {
            var c=new ComboBox{IsEditable=true,IsTextSearchEnabled=true,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,MinHeight=30,Margin=new Thickness(3)};
            // Explicit editor template: native WPF themes can paint the editable
            // component white even when the ComboBox background itself is dark.
            if(!SystemParameters.HighContrast)
            {
                const string xaml=@"<ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""{x:Type ComboBox}"">
<Grid><Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""6""/>
<Grid Margin=""1""><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width=""28""/></Grid.ColumnDefinitions>
<TextBox x:Name=""PART_EditableTextBox"" Background=""{TemplateBinding Background}"" Foreground=""{TemplateBinding Foreground}"" BorderThickness=""0"" Padding=""7,4"" VerticalContentAlignment=""Center""><TextBox.Template><ControlTemplate TargetType=""{x:Type TextBox}""><Border Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}"" CornerRadius=""5""><ScrollViewer x:Name=""PART_ContentHost""/></Border></ControlTemplate></TextBox.Template></TextBox>
<ToggleButton Grid.Column=""1"" Focusable=""False"" IsChecked=""{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}"" ClickMode=""Press"" Background=""{TemplateBinding Background}"" Foreground=""{TemplateBinding Foreground}""><ToggleButton.Template><ControlTemplate TargetType=""{x:Type ToggleButton}""><Border Background=""{TemplateBinding Background}"" CornerRadius=""5""><TextBlock Text=""⌄"" Foreground=""{TemplateBinding Foreground}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/></Border></ControlTemplate></ToggleButton.Template></ToggleButton></Grid>
<Popup x:Name=""PART_Popup"" Placement=""Bottom"" AllowsTransparency=""True"" IsOpen=""{TemplateBinding IsDropDownOpen}"" Focusable=""False""><Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""6"" Padding=""4"" MinWidth=""{TemplateBinding ActualWidth}""><ScrollViewer MaxHeight=""{TemplateBinding MaxDropDownHeight}"" VerticalScrollBarVisibility=""Auto""><ItemsPresenter/></ScrollViewer></Border></Popup></Grid>
<ControlTemplate.Triggers><Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.55""/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
                c.Template=(ControlTemplate)XamlReader.Parse(xaml);
            }
            FluentTable.ThemeResources(c,_window);foreach(var p in items)c.Items.Add(p);c.Text=value??"";return c;
        }
        IntPtr Handle=>new WindowInteropHelper(_window).Handle;
        TextBox LogBox()
        {
            var t=_window.Edit("",int.MaxValue);t.IsReadOnly=true;t.AcceptsReturn=true;t.TextWrapping=TextWrapping.Wrap;
            t.VerticalContentAlignment=VerticalAlignment.Top;t.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;FluentTable.ThemeResources(t,_window);return t;
        }
        FrameworkElement BuildLoi()
        {
            var root=new DockPanel{LastChildFill=true};
            var settings=new StackPanel();
            _loiScope=new FluentChoice(_window,new[]{"Весь проект","Активный вид","Выбранные"},0);
            settings.Children.Add(_window.Text("Область заполнения",14));settings.Children.Add(_loiScope);
            _loiSystem=_window.Check("SMNX_Имя системы",false);
            _loiFloor=_window.Check("SMNX_Этаж",false);
            _loiLocation=_window.Check("SMNX_Номер корпуса и SMNX_Номер секции",false);
            _loiKit=_window.Check("SMNX_Комплект",false);
            _loiDiameter=_window.Check("SMNX_Диаметр_Число",false);
            _loiSize=_window.Check("SMNX_Размер",false);
            settings.Children.Add(_loiSystem);settings.Children.Add(_loiFloor);settings.Children.Add(_loiLocation);
            var links=new DockPanel{Margin=new Thickness(26,0,0,6)};
            var refresh=Btn("Обновить связи",RefreshLinks);DockPanel.SetDock(refresh,Dock.Right);links.Children.Add(refresh);
            _loiLink=FluentTable.Combo(_window,Array.Empty<LoiLinkChoice>());_loiLink.ToolTip="Выберите связанную модель КФП";
            links.Children.Add(_loiLink);settings.Children.Add(_window.Text("Связанный файл КФП",12,_window.Muted));settings.Children.Add(links);
            settings.Children.Add(_loiKit);_loiKitValue=_window.Edit("",300);_loiKitValue.Margin=new Thickness(26,0,4,6);
            _loiKitValue.ToolTip="Значение SMNX_Комплект";settings.Children.Add(_loiKitValue);
            settings.Children.Add(_loiDiameter);settings.Children.Add(_loiSize);
            _loiKitValue.IsEnabled=false;_loiKit.Checked+=(o,e)=>_loiKitValue.IsEnabled=true;_loiKit.Unchecked+=(o,e)=>_loiKitValue.IsEnabled=false;
            var settingsCard=_window.Panel(settings);DockPanel.SetDock(settingsCard,Dock.Top);root.Children.Add(settingsCard);
            var footer=new DockPanel();var actions=new WrapPanel();
            actions.Children.Add(Btn("Заполнить",RunLoi,true));actions.Children.Add(Btn("Закрыть",()=>_window.Close()));DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);
            _loiStatus=_window.Text("",12,_window.Muted);footer.Children.Add(_loiStatus);DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
            _loiLog=LogBox();root.Children.Add(_window.Panel(_loiLog));
            return root;
        }
        void RefreshLinks()
        {
            long keep=(_loiLink.SelectedItem as LoiLinkChoice)?.Id??0;
            RunApi(uidoc=>{
                var links=LoiFillService.Links(uidoc.Document);
                _loiLink.ItemsSource=links;
                _loiLink.SelectedItem=links.FirstOrDefault(x=>x.Id==keep);
                if(_loiLink.SelectedItem==null)
                {
                    var kfp=links.Where(x=>x.Label.IndexOf("КФП",StringComparison.OrdinalIgnoreCase)>=0).ToList();
                    if(kfp.Count==1)_loiLink.SelectedItem=kfp[0];
                }
                Log("Загруженных связей: "+links.Count+".");
            });
        }
        void RunLoi()
        {
            var o=new LoiOptions{Scope=(FpScope)_loiScope.SelectedIndex,System=_loiSystem.IsChecked==true,
                Floor=_loiFloor.IsChecked==true,Location=_loiLocation.IsChecked==true,Kit=_loiKit.IsChecked==true,
                Diameter=_loiDiameter.IsChecked==true,Size=_loiSize.IsChecked==true,
                LinkId=(_loiLink.SelectedItem as LoiLinkChoice)?.Id??0,KitValue=_loiKitValue.Text};
            if(!o.System&&!o.Floor&&!o.Location&&!o.Kit&&!o.Diameter&&!o.Size){Log("Отметьте параметры для заполнения.");return;}
            if(o.Kit&&string.IsNullOrWhiteSpace(o.KitValue)){MessageBox.Show(_window,"Введите значение SMNX_Комплект.",_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);return;}
            if(o.Location&&o.LinkId==0){MessageBox.Show(_window,"Выберите связанный файл КФП.",_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);return;}
            RunApi(uidoc=>ShowOutcome(uidoc,LoiFillService.Fill(uidoc,o,rows=>LoiDialogs.ChooseSystems(Handle,rows),this)));
        }
        void RunTransfer()
        {
            RunApi(uidoc=>{
                var roots=LoiFillService.Roots(uidoc,FpScope.Selected).Where(e=>e is DB.FamilyInstance f&&f.SuperComponent==null).ToList();
                if(roots.Count==0){Log("Выберите родительские семейства в модели и повторите команду.");return;}
                var choices=LoiFillService.TransferChoices(roots);
                if(choices.Count==0){Log("Нет доступных исходных параметров.");return;}
                var selected=LoiDialogs.ChooseParameters(Handle,choices);
                if(selected!=null)ShowOutcome(uidoc,LoiFillService.Transfer(uidoc,roots,selected,this));
            });
        }
        void ShowOutcome(UIDocument uidoc,LoiOutcome outcome)
        {
            if(outcome.Cancelled){Log("Отменено: модель не изменена.");return;}
            foreach(var note in outcome.Notes)Log(note);
            Log($"Элементов: {outcome.Elements}; записей: {outcome.Result.Set}; во вложенных: {outcome.Result.NestedSet}; без изменений: {outcome.Result.Same}; ошибок: {outcome.Issues}.");
            if(outcome.Issues>outcome.Result.Errors.Count)Log("В таблице приведены первые "+outcome.Result.Errors.Count+" ошибок.");
            if(outcome.Result.Errors.Count>0)
                using(var ef=new FamilyParamErrorsForm(uidoc,outcome.Result.Errors))ef.ShowDialog(new WindowWrapper(Handle));
        }
        void Build()
        {
            var root=new DockPanel{LastChildFill=true};
            var top=new StackPanel();
            var title=_window.Text("Элементы и группировка",15);title.FontWeight=FontWeights.SemiBold;top.Children.Add(title);
            int scope=Math.Max(0,Math.Min(2,_s.Scope));
            _scope=new FluentChoice(_window,new[]{"Весь проект","Активный вид","Выбранные"},scope);top.Children.Add(_scope);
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
            _btnRun=Btn("Заполнить",OnRun,true);_btnClose=Btn("Закрыть",()=>_window.Close());right.Children.Add(Btn("Перенести параметры во вложенные семейства",RunTransfer));right.Children.Add(_btnRun);right.Children.Add(_btnClose);DockPanel.SetDock(right,Dock.Right);buttons.Children.Add(right);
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
            root.Children.Add(_grid);
            _manualBody=root;_loiBody=BuildLoi();_rdBody=_window.Text("Данный раздел в процессе разработки",16,_window.Muted);
            var outer=new DockPanel{LastChildFill=true};
            _tabs=new FluentChoice(_window,new[]{"Заполнить LOI ОПР","Заполнить LOI РД","Заполнить параметры семейств"},0);
            DockPanel.SetDock(_tabs,Dock.Top);outer.Children.Add(_tabs);
            var layers=new Grid();layers.Children.Add(_loiBody);layers.Children.Add(_rdBody);layers.Children.Add(_manualBody);outer.Children.Add(layers);
            _rdBody.Visibility=_manualBody.Visibility=Visibility.Collapsed;
            _tabs.Changed+=i=>{
                _loiBody.Visibility=i==0?Visibility.Visible:Visibility.Collapsed;
                _rdBody.Visibility=i==1?Visibility.Visible:Visibility.Collapsed;
                _manualBody.Visibility=i==2?Visibility.Visible:Visibility.Collapsed;
                if(i==2&&!_manualInitialized){_manualInitialized=true;Reload();}
            };
            _window.SetBody(outer);
            _lockable=new UIElement[]{_tabs,_manualBody,_loiBody};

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
            var options=Options();
            RunApi(uidoc=>ReloadCore(uidoc,options));
        }
        void ReloadCore(UIDocument uidoc,FpOptions o)
        {
            refreshing=true;_loadedParam=null;
            try{
                _scope.SetLabel(2,"Выбранные ("+uidoc.Selection.GetElementIds().Count+")");
                var groups=FamilyParamFiller.BuildGroups(uidoc,o,this);
                _loadedView=uidoc.Document.ActiveView.Id;_loadedScope=o.Scope;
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
            finally{refreshing=false;UpdateCount();}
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
            if(_running)return;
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
            var opts=Options();bool nested=_cbNested.IsChecked==true,onlyEmpty=_cbOnlyEmpty.IsChecked==true;
            RunApi(uidoc=>{
                // Resolve live scope before any write. Never silently apply stale view/selection
                // rows to elements outside the scope displayed when the user made the assignments.
                if(_loadedScope!=opts.Scope||(opts.Scope==FpScope.ActiveView&&_loadedView!=uidoc.Document.ActiveView.Id))
                {Log("Активный вид или область изменились. Обновите список.");return;}
                if(opts.Scope==FpScope.Selected)
                {
                    var ids=new HashSet<DB.ElementId>(uidoc.Selection.GetElementIds());
                    if(jobs.Any(j=>j.Group.Ids.Any(id=>!ids.Contains(id))))
                    {Log("Выбор элементов изменился. Обновите список.");return;}
                }
                var doc=uidoc.Document;FpResult res;
                using(var t=new DB.Transaction(doc,"Заполнение параметров семейств"))
                {
                    if(t.Start()!=DB.TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать транзакцию.");
                    res=FamilyParamFiller.Fill(doc,jobs,nested,onlyEmpty,opts.SystemParam,this);
                    if(t.Commit()!=DB.TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил запись параметров.");
                }
                Log($"Готово: записано {res.Set}, во вложенных {res.NestedSet}, без изменений {res.Same}, пропущено непустых {res.SkippedNotEmpty}, ошибок {res.Errors.Count}.");
                if(res.Errors.Count>0)
                    using(var ef=new FamilyParamErrorsForm(uidoc,res.Errors))ef.ShowDialog(new WindowWrapper(Handle));
            });
        }

        void SetRunning(bool on)
        {
            _running=on;
            foreach(var c in _lockable)c.IsEnabled=!on;
            _window.Cursor=on?Cursors.Wait:null;
            if(on){_lblStatus.Text=_loiStatus.Text="Выполнение запроса Revit…";}
            else{_bar.Value=0;_lblStatus.Text=_loiStatus.Text="";}
        }
        void Log(string text)
        {
            var t=_tabs?.SelectedIndex==2?_tbLog:_loiLog;
            if(t==null)return;
            t.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");t.ScrollToEnd();
        }
        public void Phase(string text,int total){_bar.Maximum=Math.Max(1,total);_bar.Value=0;_lblStatus.Text=text;_last=-1000;Pump(0);}
        public void Report(int current){long t=_tick.ElapsedMilliseconds;if(t-_last<100&&current<_bar.Maximum)return;_last=t;Pump(current);}
        void Pump(int current)
        {
            _bar.Value=Math.Max(0,Math.Min(current,_bar.Maximum));_lblStatus.Text=$"{_bar.Value} из {_bar.Maximum}";
            _loiStatus.Text=_lblStatus.Text;
        }
    }
}
