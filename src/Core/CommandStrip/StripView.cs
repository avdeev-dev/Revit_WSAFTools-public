using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    internal sealed class StripView : UserControl, IDisposable
    {
        private static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex);
        private readonly Brush PopupSurface, CheckOnAccent;
        private readonly ControlTemplate buttonTemplate;
        private Brush Surface=B("#E5E8EB"), ButtonFill;
        private readonly bool darkTheme,adaptiveCopy,recoveryWindow;
        private bool adaptiveCompact;
        private bool adaptiveActive;
        private readonly Brush Ink=B("#172435"), Muted=B("#52647A"),
            BorderBrushSoft=B("#D9E1E9"), Accent=B("#1766BF"), BlueBg=B("#E6F0FC"),
            Red=B("#A92432"), RedBg=B("#FDE9EC"), Amber=B("#855000"), AmberBg=B("#FFF1D6");
        private readonly IntPtr owner;
        internal event Action CloseRequested;
        internal event Action LayoutChanged;
        internal event Action<bool> MoveRequested;
        internal bool AtTop => top;
        internal bool HasTasks=>showTasks;
        internal bool HasVisibility=>showVisibility;
        private readonly StackPanel root, tasksRow, visibilityRow, visibilityActions;
        private readonly Grid topGrid, visibilityGrid;
        private readonly Brush temporaryOff, temporaryOn, temporaryInk, temporaryActiveInk;
        private readonly ScrollViewer taskScroll, visibilityScroll;
        private readonly Popup flyout;
        private readonly DispatcherTimer openTimer, closeTimer;
        private Button active, pending;
        private Func<FrameworkElement> pendingBuild;
        private readonly Border flyoutBody;
        private bool pinned, top, closed;
        private StripDensity density;
        private readonly StackPanel service;
        private readonly Button densityButton;
        private Button temporaryViewButton,measurementClearButton;
        private const string MeasurementClearTip="Очистить результаты измерений (только временные линии и подписи; размеры Revit не удаляются).";
        private const string TemporaryViewTip="Временно изменять видимость и графику без снятия шаблона вида. При отключении временные изменения отменяются. Назначенный шаблон сохраняется.";
        private DateTime taskDate=DateTime.Today;
        private bool showTasks,showVisibility;
        private bool fullLists,hoverMenus;
        private bool advancedMenus,measurementAvailable;
        private readonly List<Button> measurementButtons=new List<Button>();
        private readonly HashSet<string> hiddenButtons;
        private readonly TkApp taskService;
        private readonly VisApp visService;
        private List<TkApp.MyTask> displayedTasks;
        private string taskSignature;
        private VisPaneView visView;
        private readonly Dictionary<string,int> groups=new Dictionary<string,int>{
            ["Аннотации"]=1, ["Элементы"]=0, ["Связи"]=3,
            ["РН связей"]=4, ["Фильтры"]=2
        };
        private readonly Dictionary<Button,Func<FrameworkElement>> menus=new Dictionary<Button,Func<FrameworkElement>>();
        private static string VisibilityGroupLabel(string key)
            =>key=="Связи"?"Связанные файлы":key=="РН связей"?"Рабочие наборы":key;
        internal StripView(IntPtr owner, bool dark, bool embedded, TkApp taskService, VisApp visService,bool showTasks,bool showVisibility,bool? atTop=null,bool adaptiveCompact=false,bool adaptiveCopy=false,bool recoveryWindow=false)
        {
            this.recoveryWindow=recoveryWindow;this.adaptiveCompact=adaptiveCompact;this.adaptiveCopy=adaptiveCopy;adaptiveActive=!adaptiveCopy;
            this.owner=owner; this.taskService=taskService; this.visService=visService; top=atTop??StripLocal.LoadTop(); density=adaptiveCompact?StripDensity.Minimal:StripLocal.LoadDensity();darkTheme=dark;
            this.showTasks=showTasks;this.showVisibility=showVisibility;
            fullLists=StripLocal.Read("command-strip-list.txt")!="compact";
            hoverMenus=StripLocal.LoadHoverMenus();
            hiddenButtons=StripLocal.LoadHiddenButtons();
            if (dark)
            {
                Surface=B("#303947");Ink=B("#E6EDF5");Muted=B("#B7C4D3");
                BorderBrushSoft=B("#536173");Accent=B("#88BBFA");BlueBg=B("#29476B");
                Red=B("#FFD2D7");RedBg=B("#733B45");Amber=B("#FFE3A5");AmberBg=B("#624D2F");
            }
            var palette=FluentTheme.Make(dark);
            Surface=SystemParameters.HighContrast?SystemColors.ControlBrush:B(dark?"#414D5E":"#E5E8EB");
            ButtonFill=StripFluentStyle.SubtleFill(Surface,dark);
            PopupSurface=SystemParameters.HighContrast?SystemColors.ControlBrush:StripFluentStyle.BrushOf(palette.Card);
            CheckOnAccent=SystemParameters.HighContrast?SystemColors.HighlightTextBrush:StripFluentStyle.BrushOf(palette.OnAccent);
            Ink=StripFluentStyle.BrushOf(palette.Text);
            Muted=StripFluentStyle.BrushOf(palette.Text2);
            BorderBrushSoft=StripFluentStyle.BrushOf(palette.CtlBorder);
            Accent=StripFluentStyle.BrushOf(palette.Accent);
            BlueBg=StripFluentStyle.BrushOf(palette.Sel);
            if(SystemParameters.HighContrast){Ink=SystemColors.ControlTextBrush;Muted=SystemColors.ControlTextBrush;BorderBrushSoft=SystemColors.ControlTextBrush;}
            temporaryOff=SystemParameters.HighContrast?SystemColors.ControlBrush:B(dark?"#554661":"#E9DFF2");
            temporaryOn=SystemParameters.HighContrast?SystemColors.HighlightBrush:B(dark?"#765399":"#D2B5EC");
            temporaryInk=SystemParameters.HighContrast?SystemColors.ControlTextBrush:B(dark?"#F0E1FF":"#56366E");
            temporaryActiveInk=SystemParameters.HighContrast?SystemColors.HighlightTextBrush:B(dark?"#FFFFFF":"#38204D");
            buttonTemplate=StripFluentStyle.ButtonTemplate(Accent);
            Background=Surface;
            Foreground=Ink;
            FontFamily=new FontFamily("Segoe UI");
            FontSize=12;
            Height=StripHeight;
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;

            root=new StackPanel { Margin=new Thickness(5,1,5,1) };
            var chrome=new Border { BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(0),Background=Surface,Child=root };
            Content=chrome;
            topGrid=new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            topGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            topGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            tasksRow=new StackPanel{Orientation=Orientation.Horizontal};
            taskScroll=Scroll(tasksRow);
            topGrid.Children.Add(taskScroll);
            service=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(service,2); topGrid.Children.Add(service);
            var move=Button("⇅",Muted,Surface);move.ToolTip="Переместить вверх / вниз";
            move.Click+=(s,e)=>{CloseMenu();if(MoveRequested!=null)MoveRequested(!top);else if(SaveMenuPreferences(
                new Dictionary<string,string>{{StripPreferenceEdit.LegacyPositionFile,StripPreferenceEdit.Position(!top)}}))
                {top=!top;LayoutChanged?.Invoke();}};
            move.ToolTip=showTasks&&showVisibility?"Переместить обе ленты; раздельное положение — в настройках":"Переместить эту ленту вверх / вниз";
            if(!recoveryWindow)service.Children.Add(move);
            densityButton=Button("Размер",Muted,Surface);
            densityButton.Click+=(s,e)=>{
                CloseMenu();
                var nextDensity=density==StripDensity.Standard?StripDensity.Compact:
                    density==StripDensity.Compact?StripDensity.Minimal:StripDensity.Standard;
                if(!SaveMenuPreferences(new Dictionary<string,string>{{StripPreferenceEdit.DensityFile,nextDensity.ToString()}}))return;
                density=nextDensity;ApplyDensity();
                CommandStripSession.ReloadSettings();
                StripLocal.Log("Density "+density);
            };
            service.Children.Add(densityButton);

            AddMenu(service,"⚙",Muted,Surface,SettingsMenu);
            var exit=Button("×",Muted,Surface);exit.ToolTip=showTasks&&showVisibility?"Закрыть обе ленты":"Закрыть эту ленту";
            exit.Click+=(s,e)=>CloseRequested?.Invoke();service.Children.Add(exit);
            root.Children.Add(topGrid);
            visibilityRow=new StackPanel{Orientation=Orientation.Horizontal};
            visibilityScroll=Scroll(visibilityRow);
            visibilityGrid=new Grid();
            visibilityGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            visibilityGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            visibilityGrid.Children.Add(visibilityScroll);
            visibilityActions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0)};
            root.Children.Add(visibilityGrid);

            // The popup is a separate WPF surface; transparent corners reveal
            // the drawing underneath instead of exposing an opaque black HWND.
            // High contrast uses a square opaque surface, no layered animation.
            bool transparent=!SystemParameters.HighContrast;
            flyoutBody=new Border {Background=PopupSurface,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),CornerRadius=transparent?StripFluentStyle.FlyoutRadius:new CornerRadius(0),Padding=new Thickness(12),MaxHeight=900,MinWidth=290,MaxWidth=1600,SnapsToDevicePixels=true,UseLayoutRounding=true};
            flyout=new Popup {AllowsTransparency=transparent,StaysOpen=true,Child=flyoutBody,Placement=PlacementMode.Top,PopupAnimation=PopupAnimation.None};
            openTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(90)};
            closeTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(350)};
            openTimer.Tick+=(s,e)=>{openTimer.Stop();if(hoverMenus&&!pinned&&pending!=null&&pending.IsMouseOver)CrashLog.Safe(()=>OpenMenu(pending,pendingBuild,false),"командная строка: наведение");};
            closeTimer.Tick+=(s,e)=>{closeTimer.Stop();if(!pinned && !(active?.IsMouseOver??false) && !flyoutBody.IsMouseOver)CloseMenu();};
            flyoutBody.MouseEnter+=(s,e)=>closeTimer.Stop();
            flyoutBody.MouseLeave+=(s,e)=>ScheduleClose();
            flyoutBody.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){CloseMenu();e.Handled=true;}};
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){CloseMenu();e.Handled=true;}};
            Unloaded+=(s,e)=>{if(!closed)CloseMenu();};
            ApplyDensity();
            if(adaptiveCopy){IsEnabled=false;ToolTip="Активируйте этот вид Revit";ToolTipService.SetShowOnDisabled(this,true);}
            StripLocal.Log("Strip initialized; density="+density);
        }
        internal bool OwnsPopup(IntPtr hwnd) => hwnd!=IntPtr.Zero&&flyout.IsOpen&&
            PresentationSource.FromVisual(flyoutBody) is HwndSource source&&source.Handle==hwnd;
        internal bool OwnsPointer(int x,int y)
        {
            bool Contains(FrameworkElement element)
            {
                if(!element.IsLoaded||!element.IsVisible||element.ActualWidth<=0||element.ActualHeight<=0)return false;
                var a=element.PointToScreen(new Point(0,0));
                var b=element.PointToScreen(new Point(element.ActualWidth,element.ActualHeight));
                return x>=a.X&&x<b.X&&y>=a.Y&&y<b.Y;
            }
            return !closed&&(Contains(this)||(flyout.IsOpen&&Contains(flyoutBody)));
        }
        internal bool OwnsAdaptiveInput(DependencyObject source)
        {
            if(source==null||!(source is Visual))return false;
            return ReferenceEquals(this,source)||IsAncestorOf(source)||
                (flyout.IsOpen&&(ReferenceEquals(flyoutBody,source)||flyoutBody.IsAncestorOf(source)));
        }
        internal bool IsDispatchReady=>AdaptiveLayoutPolicy.CanDispatch(closed,adaptiveActive,IsEnabled,IsVisible)&&!VisApp.MeasurementShortcutActive;
        internal void SetAdaptiveActive(bool value)
        {
            if(!adaptiveCopy||closed||adaptiveActive==value)return;
            if(!value)CloseMenu();
            adaptiveActive=value;IsEnabled=value;
            ToolTip=value?null:"Активируйте этот вид Revit";
            UpdateTemporaryViewButton();UpdateMeasurementButtons();
        }
        internal void UseHostBackground(FrameworkElement header)
        {
            if(closed||SystemParameters.HighContrast)return;
            // Read only opaque brushes from the already inspected document-tab header and its ancestors.
            for(DependencyObject node=header;node!=null;node=VisualTreeHelper.GetParent(node))
            {
                Brush brush=node is Panel p?p.Background:node is Border b?b.Background:node is Control c?c.Background:null;
                if(!(brush is SolidColorBrush solid)||solid.Color.A!=255||solid.Opacity<0.99)continue;
                var color=solid.Color;
                double luminance=(0.2126*color.R+0.7152*color.G+0.0722*color.B)/255.0;
                if((luminance<0.5)!=darkTheme)continue;
                if(Surface is SolidColorBrush existing&&existing.Color==color)return;
                CloseMenu();
                var oldFill=ButtonFill;
                var newSurface=new SolidColorBrush(color);newSurface.Freeze();
                Surface=newSurface;ButtonFill=StripFluentStyle.SubtleFill(Surface,darkTheme);
                Background=Surface;
                if(Content is Border chrome)chrome.Background=Surface;
                foreach(var button in service.Children.OfType<Button>())if(ReferenceEquals(button.Background,oldFill))button.Background=ButtonFill;
                ApplyDensity();
                return;
            }
        }
        internal int StripHeight => density==StripDensity.Minimal?26:showTasks&&showVisibility?(density==StripDensity.Standard?60:44):(density==StripDensity.Standard?32:24);
        private void SizeStripButton(Button b)
        {
            int height=density==StripDensity.Standard?26:density==StripDensity.Compact?20:22;
            b.MinHeight=0;
            b.Height=height;
            b.FontSize=density==StripDensity.Standard?12:11;
            b.Padding=new Thickness(density==StripDensity.Standard?7:5,0,density==StripDensity.Standard?7:5,0);
            b.Margin=new Thickness(1,density==StripDensity.Standard?1:0,1,density==StripDensity.Standard?1:0);
        }
        internal bool AdaptiveCompact=>adaptiveCompact;
        internal bool SetAdaptiveCompact(bool compact)
        {
            if(closed||!adaptiveCopy||adaptiveCompact==compact)return false;
            CloseMenu();
            adaptiveCompact=compact;
            density=compact?StripDensity.Minimal:StripLocal.LoadDensity();
            ApplyDensity();
            return true;
        }
        private void ApplyDensity()
        {
            densityButton.Visibility=adaptiveCompact?Visibility.Collapsed:Visibility.Visible;
            densityButton.Content=density==StripDensity.Standard?"Стандартный":
                density==StripDensity.Compact?"Компактный":"Минимальный";
            densityButton.ToolTip="Высота панели: "+densityButton.Content+". Нажмите для переключения режима";
            foreach(var b in service.Children.OfType<Button>())SizeStripButton(b);
            bool separateRow=showTasks&&showVisibility&&density!=StripDensity.Minimal;
            visibilityGrid.Visibility=separateRow?Visibility.Visible:Visibility.Collapsed;
            if(visibilityActions.Parent is Panel oldParent)oldParent.Children.Remove(visibilityActions);
            if(showVisibility){Grid.SetColumn(visibilityActions,1);(separateRow?visibilityGrid:topGrid).Children.Add(visibilityActions);}
            RenderTasks();
            RenderVisibility();
            Height=StripHeight;
            LayoutChanged?.Invoke();
        }
        internal void ReloadSettings()
        {
            CloseMenu();top=StripLocal.LoadTop();density=adaptiveCompact?StripDensity.Minimal:StripLocal.LoadDensity();
            fullLists=StripLocal.Read("command-strip-list.txt")!="compact";
            hoverMenus=StripLocal.LoadHoverMenus();
            hiddenButtons.Clear();
            hiddenButtons.UnionWith(StripLocal.LoadHiddenButtons());
            ApplyDensity();
        }
        internal void SetSections(bool tasks,bool visibility)
        {
            CloseMenu();showTasks=tasks;showVisibility=visibility;ApplyDensity();
        }
        private void AddStripLabel(StackPanel row,string title,Brush color,bool bold)
        {
            if(adaptiveCompact&&(title=="Видимость"||title=="Задачи"))return;
            var label=Label(title,color,bold);
            label.FontSize=density==StripDensity.Standard?12:11;
            label.Margin=new Thickness(3,0,3,0);
            label.TextWrapping=TextWrapping.NoWrap;
            row.Children.Add(label);
        }
        private static ScrollViewer Scroll(StackPanel child)
        {
            var scroll=new ScrollViewer{Content=child,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
            scroll.PreviewMouseWheel+=(s,e)=>{scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-e.Delta/2.0);e.Handled=true;};
            return scroll;
        }
        private Button Button(string label,Brush fg,Brush bg)
        {
            var b=new Button{Content=label,Foreground=fg,Background=ReferenceEquals(bg,Surface)?ButtonFill:bg,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),Padding=new Thickness(8,3,8,3),Margin=new Thickness(2,2,2,2),MinHeight=27,Cursor=Cursors.Hand};
            b.Template=buttonTemplate;
            return b;
        }
        private static TextBlock Label(string s,Brush color,bool bold=false)=>new TextBlock{Text=s,Foreground=color,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,5,0),TextWrapping=TextWrapping.Wrap};
        private string CompactTitle(string title)
        {
            if(!adaptiveCompact)return title;
            if(title.StartsWith("Просрочено "))return "Проср. "+title.Substring("Просрочено ".Length);
            if(title.StartsWith("Сегодня "))return "Сег. "+title.Substring("Сегодня ".Length);
            switch(title)
            {
                case "Связанные файлы ▾":return "Связи ▾";
                case "Рабочие наборы ▾":return "РН ▾";
                case "Аннотации ▾":return "Анн. ▾";
                case "Элементы ▾":return "Эл. ▾";
                case "Инструменты ▾":return "Инстр. ▾";
                case "Все задачи":return "Все";
                case "+ Задача":return "+";
                default:return title;
            }
        }
        private void AddMenu(StackPanel row,string title,Brush fg,Brush bg,Func<FrameworkElement> build,bool hover=true)
        {
            var button=Button(CompactTitle(title),fg,bg);
            if(adaptiveCompact)button.ToolTip=title;
            SizeStripButton(button);
            menus[button]=build;
            if(hover)
            {
                button.MouseEnter+=(s,e)=>{if(!hoverMenus||pinned||closed||!IsEnabled)return;closeTimer.Stop();pending=button;pendingBuild=build;openTimer.Stop();openTimer.Start();};
                button.MouseLeave+=(s,e)=>{if(!hoverMenus)return;if(ReferenceEquals(pending,button))openTimer.Stop();ScheduleClose();};
            }
            button.Click+=(s,e)=>{openTimer.Stop();if(ReferenceEquals(active,button)&&pinned)CloseMenu();else CrashLog.Safe(()=>OpenMenu(button,build,true),"командная строка: открытие");};
            row.Children.Add(button);
        }
        private void ClearRow(StackPanel row)
        {
            foreach(var b in row.Children.OfType<Button>())menus.Remove(b);
            row.Children.Clear();
        }
        private static string Short(string text,int limit)
        {
            text=(text??"").Replace("\r"," ").Replace("\n"," ");
            return text.Length<=limit?text:text.Substring(0,limit-1)+"…";
        }
        private void AddAction(StackPanel row,string title,Action action,string tooltip=null,bool pauseForDialog=false)
        {
            var button=Button(CompactTitle(title),Accent,Surface);
            if(tooltip!=null||adaptiveCompact)button.ToolTip=tooltip??title;
            SizeStripButton(button);
            button.Click+=(s,e)=>CrashLog.Safe(()=>{
                if(!IsDispatchReady)return;
                CloseMenu();
                if(pauseForDialog&&adaptiveCopy&&!CommandStripSession.PauseAdaptiveForContext())return;
                action();
            },"командная строка");
            row.Children.Add(button);
        }
        private void RenderTasks()
        {
            ClearRow(tasksRow);
            if(!showTasks)return;
            AddStripLabel(tasksRow,"Задачи",Accent,true);
            displayedTasks=taskService?.StripTasks;
            var opened=displayedTasks?.Where(x=>!x.Task.Done).ToList()??new List<TkApp.MyTask>();
            taskSignature=TaskSignature();
            if(taskService!=null)
            {
                if(displayedTasks==null)AddStripLabel(tasksRow,"Загрузка задач…",Muted,false);
                else
                {
                    var late=opened.Where(x=>x.Task.Overdue).ToList();
                    var today=opened.Where(x=>x.Task.DueDate?.Date==DateTime.Today).ToList();
                    if(!hiddenButtons.Contains("mine"))AddMenu(tasksRow,"Мои "+opened.Count,Accent,BlueBg,()=>TaskMenu("Мои открытые",opened));
                    if(!hiddenButtons.Contains("late"))AddMenu(tasksRow,"Просрочено "+late.Count,late.Count>0?Red:Muted,late.Count>0?RedBg:Surface,()=>TaskMenu("Просроченные",late));
                    if(!hiddenButtons.Contains("today"))AddMenu(tasksRow,"Сегодня "+today.Count,today.Count>0?Amber:Muted,today.Count>0?AmberBg:Surface,()=>TaskMenu("На сегодня",today));
                    if(density!=StripDensity.Minimal&&!hiddenButtons.Contains("chips"))
                        foreach(var entry in opened.Take(10))
                        {
                            var t=entry.Task;
                            bool todayDue=t.DueDate?.Date==DateTime.Today;
                            var fg=t.Overdue?Red:todayDue?Amber:Ink;var bg=t.Overdue?RedBg:todayDue?AmberBg:Surface;
                            var date=t.DueDate.HasValue?t.DueDate.Value.ToString("dd.MM")+" · ":"";
                            AddMenu(tasksRow,date+Short(t.Title,26),fg,bg,()=>TaskMenu(t.Title,new[]{entry}));
                        }
                }
                if(!hiddenButtons.Contains("new"))AddAction(tasksRow,"+ Задача",()=>taskService.NewTask(false),pauseForDialog:true);
                if(!hiddenButtons.Contains("all"))AddAction(tasksRow,"Все задачи",taskService.ShowFloating,pauseForDialog:true);
                if(!hiddenButtons.Contains("refresh"))AddAction(tasksRow,"↻",taskService.RefreshStripTasks);
            }

        }
        private string TaskSignature()
        {
            var list=taskService?.StripTasks;
            if(list==null)return "loading";
            // Bounded UI signature; published list is replaced only on UI thread.
            return DateTime.Today.ToString("yyyyMMdd")+"|"+list.Count+"|"+
                list.Count(x=>x.Task.Overdue)+"|"+list.Count(x=>x.Task.DueDate?.Date==DateTime.Today)+"|"+
                string.Join("|",list.Take(10).Select(x=>x.Task.Id+":"+x.Task.Modified+":"+x.Task.Due+":"+x.Task.DueTime+":"+x.Task.Title));
        }
        private void RenderVisibility()
        {
            temporaryViewButton=measurementClearButton=null;measurementButtons.Clear();
            advancedMenus=CommandStripSession.Enabled;measurementAvailable=VisApp.MeasurementShortcutsVisible();
            ClearRow(visibilityRow);
            ClearRow(visibilityActions);
            if(visService==null||!showVisibility)return;
            var row=!showTasks||density==StripDensity.Minimal?tasksRow:visibilityRow;
            AddStripLabel(row,"Видимость",Muted,true);
            foreach(var group in groups)
            {
                string key=group.Key;
                if(!hiddenButtons.Contains(key))AddMenu(row,VisibilityGroupLabel(key)+" ▾",Ink,Surface,()=>VisibilityMenu(key));
            }
            if(advancedMenus)
            {
                if(!hiddenButtons.Contains("quick-systems"))AddMenu(row,"Системы ▾",Accent,Surface,()=>QuickVisibilityMenu(true));
                if(new[]{"quick-favorites","quick-views","quick-context"}.Any(x=>!hiddenButtons.Contains(x)))
                    AddMenu(row,"Инструменты ▾",Accent,Surface,QuickToolsMenu);
            }
            if(measurementAvailable)
            {
                // In a narrow adaptive copy keep optional long actions in
                // the horizontal scroll row, not in the fixed-size suffix.
                var measurements=adaptiveCompact?row:visibilityActions;
                bool pointsVisible=!hiddenButtons.Contains(MeasurementShortcutPolicy.TwoPoints);
                bool floorVisible=!hiddenButtons.Contains(MeasurementShortcutPolicy.Floor);
                if(pointsVisible)AddMeasurementButton(measurements,0);
                if(floorVisible)AddMeasurementButton(measurements,2);
                if(MeasurementShortcutPolicy.ShowClear(pointsVisible,floorVisible))AddMeasurementClearButton(measurements);
                UpdateMeasurementButtons();
            }
            if(!hiddenButtons.Contains("temporary-view"))
            {
                temporaryViewButton=Button("Временный вид",Ink,Surface);
                SizeStripButton(temporaryViewButton);
                ToolTipService.SetShowOnDisabled(temporaryViewButton,true);
                temporaryViewButton.Click+=(s,e)=>CrashLog.Safe(()=>{if(!IsDispatchReady)return;CloseMenu();visService.ToggleTemporaryView();UpdateTemporaryViewButton();},"временные свойства вида");
                visibilityActions.Children.Add(temporaryViewButton);
                UpdateTemporaryViewButton();
            }
            if(!hiddenButtons.Contains("vis-settings"))AddAction(visibilityActions,"⚙",()=>visService.ShowStripSettings(new WindowWrapper(owner)),"Настройки видимости",pauseForDialog:true);
        }
        private void StartMeasurement(int mode,bool settings)
        {
            if(!IsDispatchReady||visService==null)return;
            CloseMenu();
            FinishMeasurementRequest(visService.RunMeasurementShortcut(mode,settings,()=>IsDispatchReady));
        }
        private void FinishMeasurementRequest(string error)
        {
            if(!string.IsNullOrEmpty(error))
            {
                var ownerWindow=Window.GetWindow(this);
                if(ownerWindow!=null)MessageBox.Show(ownerWindow,error,"Измерения 3D",MessageBoxButton.OK,MessageBoxImage.Warning);
                else MessageBox.Show(error,"Измерения 3D",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            UpdateMeasurementButtons();
        }
        private void AddMeasurementButton(StackPanel row,int mode)
        {
            var button=Button(MeasurementShortcutPolicy.Caption(mode,adaptiveCompact),Accent,Surface);
            SizeStripButton(button);
            button.Tag=mode;
            ToolTipService.SetShowOnDisabled(button,true);
            button.Click+=(s,e)=>CrashLog.Safe(()=>StartMeasurement(mode,false),"мультилента: измерение");
            // Use the existing native-modal bridge, not another unmanaged
            // ContextMenu HWND. Right-click opens saved mode settings only.
            button.PreviewMouseRightButtonUp+=(s,e)=>{
                e.Handled=true;
                CrashLog.Safe(()=>StartMeasurement(mode,true),"мультилента: настройки измерения");
            };
            row.Children.Add(button);measurementButtons.Add(button);
        }
        private void AddMeasurementClearButton(StackPanel row)
        {
            // EraseTool (Segoe MDL2 Assets), not the window-close glyph.
            var button=Button("\uE75C",Ink,Surface);
            SizeStripButton(button);
            button.Width=button.Height;button.Padding=new Thickness(0);
            button.FontFamily=new FontFamily("Segoe MDL2 Assets");button.FontSize=13;
            var typeface=new Typeface(button.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
            if(!typeface.TryGetGlyphTypeface(out var glyphs)||!glyphs.CharacterToGlyphMap.ContainsKey(0xE75C))
            {
                // Vector fallback for a missing system glyph; same Fluent
                // foreground, fixed footprint, no close-window ambiguity.
                button.Content=new System.Windows.Shapes.Path{
                    Data=Geometry.Parse("M2,9 L8,3 L13,8 L7,14 L2,9 Z M5,6 L10,11 M7,14 L14,14"),
                    Stroke=Ink,StrokeThickness=1.35,Width=14,Height=14,Stretch=Stretch.Uniform};
            }
            System.Windows.Automation.AutomationProperties.SetName(button,"Очистить результаты измерений");
            ToolTipService.SetShowOnDisabled(button,true);
            button.Click+=(s,e)=>CrashLog.Safe(()=>{
                if(!IsDispatchReady||visService==null)return;
                CloseMenu();
                FinishMeasurementRequest(visService.ClearMeasurementShortcut(()=>IsDispatchReady));
            },"мультилента: очистка измерений");
            row.Children.Add(button);measurementClearButton=button;
        }
        private void UpdateMeasurementButtons()
        {
            bool enabled=adaptiveActive&&visService?.MeasurementShortcutReady()==true;
            if(measurementClearButton!=null)
            {
                measurementClearButton.IsEnabled=enabled;
                measurementClearButton.ToolTip=MeasurementClearTip+
                    (enabled?"":"\nОткройте активный 3D-вид проекта в режиме «ВКиПТ» или дождитесь окончания операции.");
            }
            foreach(var button in measurementButtons)
            {
                button.IsEnabled=enabled;
                button.ToolTip=MeasurementShortcutPolicy.Caption((int)button.Tag,false)+
                    " — ЛКМ: измерить с сохранёнными настройками. ПКМ: настройки."+
                    (enabled?"":"\nОткройте активный 3D-вид проекта в режиме «ВКиПТ» или дождитесь окончания операции.");
            }
        }
        private void UpdateTemporaryViewButton()
        {
            if(temporaryViewButton==null||visService==null)return;
            bool active=false;
            bool enabled=adaptiveActive&&visService.TemporaryViewState(out active);
            temporaryViewButton.IsEnabled=enabled;
            temporaryViewButton.Background=active?temporaryOn:temporaryOff;
            temporaryViewButton.Foreground=active?temporaryActiveInk:temporaryInk;
            temporaryViewButton.Content=adaptiveCompact?(active?"✓ ВВ":"ВВ"):(active?"✓ Временный вид":"Временный вид");
            temporaryViewButton.ToolTip=TemporaryViewTip+(enabled?"":"\nНедоступно или выполняется изменение.")+(string.IsNullOrEmpty(visService.TemporaryViewError)?"":"\n"+visService.TemporaryViewError);
        }
        private StackPanel MenuHeader(string title)
        {
            var stack=new StackPanel();
            var header=new DockPanel{Margin=new Thickness(0,0,0,6)};
            var close=Button("×",Muted,PopupSurface);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);close.Click+=(s,e)=>CloseMenu();
            var heading=Label(title,Ink,true);
            heading.FontSize=13;
            header.Children.Add(heading);
            stack.Children.Add(header);
            return stack;
        }
        private FrameworkElement TaskMenu(string title,IEnumerable<TkApp.MyTask> source)
        {
            var stack=MenuHeader(title);
            var all=source.ToList();
            bool individual=all.Count==1&&string.Equals(title,all[0].Task.Title,StringComparison.Ordinal);
            foreach(var entry in all.Take(50))
            {
                var t=entry.Task;
                var color=t.Overdue?Red:t.DueDate?.Date==DateTime.Today?Amber:Muted;
                var item=new StackPanel{Margin=new Thickness(0,3,0,7)};
                if(!individual)item.Children.Add(Label(t.Title,Ink,true));
                item.Children.Add(Label((t.DueDate.HasValue?t.DueText():"Без срока")+(t.Overdue?" · просрочено":"")+(entry.Shared?" · общая":" · личная"),color));
                if(!string.IsNullOrWhiteSpace(t.Notes))
                {
                    var note=Label(Short(t.Notes,180),Muted);note.Margin=new Thickness(5,5,5,4);item.Children.Add(note);
                }
                var actions=new WrapPanel{Margin=new Thickness(0,7,0,0)};
                void ActionButton(string caption,Brush fg,Brush bg,Action action,string tip)
                {
                    var button=Button(caption,fg,bg);button.ToolTip=tip;
                    button.Click+=(s,e)=>CrashLog.Safe(()=>{
                        CloseMenu();
                        if(adaptiveCopy&&!CommandStripSession.PauseAdaptiveForContext())return;
                        action();
                    },"командная строка: задача");
                    actions.Children.Add(button);
                }
                ActionButton("✓ Выполнено",Accent,BlueBg,()=>taskService.QuickStripTask(entry,true),"Отметить задачу выполненной");
                ActionButton("Отложить на день",Ink,PopupSurface,()=>taskService.QuickStripTask(entry,false),"Перенести срок на один день от текущего срока или сегодняшнего дня; время сохраняется. С подтверждением.");
                ActionButton("Открыть",Ink,PopupSurface,()=>taskService.OpenStripTask(entry),"Открыть полную карточку задачи");
                if(t.Link!=null)ActionButton("К виду ↗",Ink,PopupSurface,()=>taskService.GoToStripTask(entry),"Перейти к привязанному виду");
                item.Children.Add(actions);
                if(individual)stack.Children.Add(item);
                else stack.Children.Add(new Border{Child=item,CornerRadius=StripFluentStyle.ControlRadius,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),Padding=new Thickness(6),Margin=new Thickness(0,0,0,5)});
            }
            if(all.Count==0)stack.Children.Add(Label("Нет задач",Muted));
            if(all.Count>50)stack.Children.Add(Label("Ещё "+(all.Count-50)+" — в полном списке",Muted));
            return FluentScroll.Create(stack,PopupSurface,BorderBrushSoft,Accent,380);
        }
        private CheckBox MenuCheck(string text,bool value,Thickness margin)=>
            StripCheckBoxStyle.Create(text,value,PopupSurface,Ink,BorderBrushSoft,
                SystemParameters.HighContrast?SystemColors.HighlightBrush:Accent,CheckOnAccent,margin);
        private bool SaveMenuPreferences(Dictionary<string,string> changes,StripPreferenceEdit edit=null)=>
            StripLocal.TrySaveUserPreferences(changes,edit,Window.GetWindow(this));
        private FrameworkElement SettingsMenu()
        {
            var stack=MenuHeader("Настройки мультиленты");
            StripPreferenceEdit edit;
            try{edit=StripLocal.EditPreferences();}
            catch(Exception ex){stack.Children.Add(Label("Не удалось прочитать настройки: "+ex.Message,Red));return stack;}
            var storedHidden=edit.Hidden;
            void PositionChoice(bool taskSection,string label)
            {
                bool position=edit.Top(taskSection);
                var choice=Button(label+": "+(position?"сверху":"снизу"),Ink,Surface);
                choice.ToolTip="Изменить положение этой ленты";
                choice.Click+=(s,e)=>{
                    var name=taskSection?StripPreferenceEdit.TaskPositionFile:StripPreferenceEdit.VisibilityPositionFile;
                    if(SaveMenuPreferences(new Dictionary<string,string>{{name,StripPreferenceEdit.Position(!position)}},edit))
                    {CloseMenu();CommandStripSession.ReloadSettings();}
                };
                stack.Children.Add(choice);
            }
            if(!recoveryWindow&&showTasks)PositionChoice(true,"Задачи");
            if(!recoveryWindow&&showVisibility)PositionChoice(false,"Видимость");
            var mode=Button(edit.FullLists?"Список: полный":"Список: компактный",Accent,Surface);
            mode.Click+=(s,e)=>{
                if(SaveMenuPreferences(new Dictionary<string,string>{{StripPreferenceEdit.ListFile,edit.FullLists?"compact":"full"}},edit))
                {CloseMenu();CommandStripSession.ReloadSettings();}
            };
            if(showVisibility)stack.Children.Add(mode);
            var hoverChoice=MenuCheck("Открывать меню при наведении",edit.Hover,new Thickness(5,3,5,3));
            stack.Children.Add(hoverChoice);
            stack.Children.Add(Label("Показывать на ленте",Ink,true));
            var choices=new Dictionary<string,string>();
            if(showTasks)
            {
                choices["mine"]="Мои задачи";choices["late"]="Просрочено";choices["today"]="Сегодня";
                choices["chips"]="Карточки со сроками";choices["new"]="Новая задача";choices["all"]="Все задачи";choices["refresh"]="Обновить задачи";
            }
            if(showVisibility)
            {
                foreach(var key in groups.Keys)choices[key]=VisibilityGroupLabel(key);
                if(CommandStripSession.Enabled){choices["quick-systems"]="Системы";choices["quick-favorites"]="Избранные команды";choices["quick-views"]="Избранные виды";choices["quick-context"]="Контекст выделения";}
                choices[MeasurementShortcutPolicy.TwoPoints]=MeasurementShortcutPolicy.TwoPointsLabel;
                choices[MeasurementShortcutPolicy.Floor]=MeasurementShortcutPolicy.FloorLabel;
                choices["temporary-view"]="Временный вид";
                choices["vis-settings"]="Настройки видимости";
            }
            var draft=new HashSet<string>(storedHidden,StringComparer.Ordinal);
            var choicesBoxes=new List<CheckBox>();
            var bulkChoices=new WrapPanel();
            var chooseAll=Button("ВКЛ все",Accent,Surface);
            var chooseNone=Button("ВЫКЛ все",Ink,Surface);
            chooseAll.ToolTip=chooseNone.ToolTip="Все пункты «Показывать на ленте». Сохранение — кнопкой «Применить».";
            chooseAll.Click+=(s,e)=>{foreach(var box in choicesBoxes)box.IsChecked=true;};
            chooseNone.Click+=(s,e)=>{foreach(var box in choicesBoxes)box.IsChecked=false;};
            bulkChoices.Children.Add(chooseAll);bulkChoices.Children.Add(chooseNone);stack.Children.Add(bulkChoices);
            foreach(var entry in choices)
            {
                var key=entry.Key;
                var box=MenuCheck(entry.Value,!storedHidden.Contains(key),new Thickness(5,3,5,3));
                box.Checked+=(s,e)=>draft.Remove(key);
                box.Unchecked+=(s,e)=>draft.Add(key);
                choicesBoxes.Add(box);stack.Children.Add(box);
            }
            var apply=Button("Применить",Accent,BlueBg);
            apply.Click+=(s,e)=>{
                var changes=edit.HiddenChanges(choices.Keys.Select(key=>new KeyValuePair<string,bool>(key,!draft.Contains(key))));
                changes[StripPreferenceEdit.HoverFile]=StripPreferenceEdit.Flag(hoverChoice.IsChecked==true);
                if(SaveMenuPreferences(changes,edit)){CloseMenu();CommandStripSession.ReloadSettings();}
            };
            stack.Children.Add(apply);
            if(showVisibility&&measurementAvailable)
            {
                stack.Children.Add(Label("Настройки измерений 3D",Ink,true));
                foreach(var shortcutMode in new[]{0,2})
                {
                    var settingMode=shortcutMode;
                    var settingsButton=Button(MeasurementShortcutPolicy.Caption(settingMode,false)+" — настройки",Ink,Surface);
                    settingsButton.IsEnabled=visService?.MeasurementShortcutReady()==true;
                    settingsButton.Click+=(s,e)=>CrashLog.Safe(()=>StartMeasurement(settingMode,true),"мультилента: настройки измерений");
                    stack.Children.Add(settingsButton);
                }
            }
            return FluentScroll.Create(stack,PopupSurface,BorderBrushSoft,Accent,600);
        }
        private void ReleaseVisibility()
        {
            if(visView==null)return;
            var old=visView;visView=null;
            visService.ReleaseStripView(old);
        }
        private FrameworkElement VisibilityMenu(string key)
        {
            var stack=MenuHeader(VisibilityGroupLabel(key));
            // Use current monitor limits; full mode uses multiple columns and
            // only scrolls when the list cannot physically fit.
            var screen=System.Windows.Forms.Screen.FromHandle(owner).WorkingArea;
            uint dpi=StripNative.GetDpiForWindow(owner);if(dpi==0)dpi=96;
            bool wide=groups[key]>=3;
            double width=Math.Min(fullLists?1500:wide?650:350,screen.Width*96.0/dpi-40);
            double height=fullLists?Math.Min(850,screen.Height*96.0/dpi-180):320;
            visView=visService.CreateStripView(groups[key],fullLists,Math.Max(280,width),Math.Max(200,height),PopupSurface,Ink,Muted,Accent,BlueBg,BorderBrushSoft);
            stack.Children.Add(visView);
            if(key=="Связи"&&CommandStripSession.Enabled)
            {
                var advanced=Button("Группы и профили…",Muted,Surface);
                advanced.Click+=(s,e)=>{ReleaseVisibility();stack.Children.Clear();stack.Children.Add(QuickVisibilityMenu(false));};
                stack.Children.Add(advanced);
            }
            return stack;
        }

        // Unified strip functions in both ribbon modes. Native commands still
        // respect the visible ribbon, permissions and exact PostCommand identity.
        private FrameworkElement QuickVisibilityMenu(bool systems)
        {
            var stack=MenuHeader(systems?"Системы":"Группы связей");
            var hint=Label(systems
                ?"Трубы, фитинги, арматура и изоляция основной модели на активном виде. Фильтр вида скрывает только элементы систем основной модели. Связи сохраняются. Сброс удаляет фильтр WFAS."
                :"Выберите несколько связанных файлов. Изменяется обычная настройка видимости типов на активном виде; для временной работы включите «Временный вид» заранее. Модели связей не редактируются.",Muted);
            stack.Children.Add(hint);
            var search=new TextBox{Margin=new Thickness(3),MinHeight=26,ToolTip="Поиск по названию"};
            StripFluentStyle.StyleSearch(search,PopupSurface,Ink,BorderBrushSoft,Accent);
            stack.Children.Add(search);
            var status=Label("Чтение активного вида…",Muted);stack.Children.Add(status);
            var selectionStatus=Label("",Muted);stack.Children.Add(selectionStatus);
            var tools=new WrapPanel();stack.Children.Add(tools);
            var all=Button("Выбрать найденные",Ink,Surface);
            var clear=Button("Снять выбор",Ink,Surface);
            var refresh=Button("Обновить",Accent,Surface);
            var onlyFavorites=MenuCheck("Только избранное",false,new Thickness(4));
            tools.Children.Add(all);tools.Children.Add(clear);tools.Children.Add(refresh);
            if(systems)tools.Children.Add(onlyFavorites);
            var list=new StackPanel();
            stack.Children.Add(FluentScroll.Create(list,PopupSurface,BorderBrushSoft,Accent,280));
            var actions=new WrapPanel();stack.Children.Add(actions);
            var hide=Button(systems?"Скрыть выбранные":"Скрыть выбранные",Ink,Surface);
            var show=Button(systems?"Изолировать":"Показать выбранные",Accent,BlueBg);
            var enableAll=Button("ВКЛ все",Accent,BlueBg);
            var disableAll=Button("ВЫКЛ все",Ink,Surface);
            enableAll.ToolTip=systems?"Убрать только фильтр систем WFAS; другие фильтры и связи не изменяются.":"Показать все связи из текущего списка с учётом поиска.";
            disableAll.ToolTip=systems?"Скрыть все найденные именованные системы основной модели; другие категории и связи не изменяются.":"Скрыть все связи из текущего списка с учётом поиска.";
            actions.Children.Add(enableAll);actions.Children.Add(disableAll);
            var reset=Button("Сбросить фильтр систем",Ink,Surface);
            reset.ToolTip="Удаляет только фильтр систем WFAS с текущего вида. Остальные фильтры и связи не меняются.";
            actions.Children.Add(hide);actions.Children.Add(show);
            if(systems)actions.Children.Add(reset);
            var favorites=new HashSet<string>(StripLocal.Read("command-strip-systems-favorites.txt")
                .Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries),StringComparer.CurrentCultureIgnoreCase);
            var selected=new HashSet<VisApp.QuickVisibilityRow>();
            const string presetFile="command-strip-link-presets.txt";
            var presets=LinkVisibilityPresets.Parse(StripLocal.Read(presetFile));
            var presetPanel=new StackPanel();
            var presetName=new TextBox{Margin=new Thickness(3),MinHeight=26,ToolTip="Название группы или профиля"};
            StripFluentStyle.StyleSearch(presetName,PopupSurface,Ink,BorderBrushSoft,Accent);
            var presetChoices=new StackPanel();
            var presetActions=new WrapPanel();
            var saveGroup=Button("Сохранить группу",Ink,Surface);
            var saveProfile=Button("Сохранить профиль",Accent,Surface);
            var extendedProfile=MenuCheck("В профиль добавить категории и фильтры",false,new Thickness(3));
            extendedProfile.ToolTip="Сохраняются флажки видимости категорий и назначенных фильтров; не графика и не шаблоны.";
            var includeWorksets=MenuCheck("В профиль добавить рабочие наборы",false,new Thickness(3));
            includeWorksets.ToolTip="Сохраняется состояние на этом виде: видимый, скрытый или «Использовать глобальную настройку». Открытие и закрытие рабочих наборов не меняется.";
            var removePreset=Button("Удалить",Muted,Surface);
            var applyProfile=Button("Применить профиль",Accent,BlueBg);
            LinkVisibilityPreset chosenPreset=null;
            if(!systems)
            {
                presetPanel.Children.Add(Label("Сохранённые группы и профили видимости",Ink,true));
                presetPanel.Children.Add(presetName);
                presetPanel.Children.Add(extendedProfile);
                presetPanel.Children.Add(includeWorksets);
                presetActions.Children.Add(saveGroup);presetActions.Children.Add(saveProfile);
                presetActions.Children.Add(removePreset);presetActions.Children.Add(applyProfile);
                presetPanel.Children.Add(presetActions);
                presetPanel.Children.Add(FluentScroll.Create(presetChoices,PopupSurface,BorderBrushSoft,Accent,104));
                stack.Children.Add(presetPanel);
            }
            VisApp.QuickVisibilityData data=null;
            bool busy=false,loaded=false;
            int request=0;

            bool Alive()=>IsDispatchReady && CommandStripSession.Enabled && stack.IsLoaded;
            IEnumerable<VisApp.QuickVisibilityRow> Filtered()
            {
                if(data==null)return Enumerable.Empty<VisApp.QuickVisibilityRow>();
                var q=search.Text.Trim();
                return data.Rows.Where(x=>(!systems||onlyFavorites.IsChecked!=true||favorites.Contains(x.Name))
                    && (q.Length==0||x.Name.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0));
            }
            void UpdateButtons()
            {
                bool available=data!=null&&!busy&&CommandStripSession.Enabled;
                bool editable=available&&(!systems||!data.TemporaryActive);
                list.IsEnabled=editable;search.IsEnabled=editable;onlyFavorites.IsEnabled=editable;
                all.IsEnabled=editable;clear.IsEnabled=editable;refresh.IsEnabled=!busy;
                hide.IsEnabled=editable&&selected.Count>0;show.IsEnabled=editable&&selected.Count>0;
                selectionStatus.Text="Выбрано: "+selected.Count+(selected.Count>0?" · вне поиска: "+selected.Count(x=>!Filtered().Contains(x)):"");
                enableAll.IsEnabled=editable&&(systems?data.SystemsFilterActive:Filtered().Any());
                disableAll.IsEnabled=editable&&(systems?data.Rows.Count>0:Filtered().Any());
                reset.IsEnabled=available&&systems&&!data.TemporaryActive&&data.SystemsFilterActive;
                bool scoped=editable&&!systems&&!string.IsNullOrEmpty(data.ProjectScope);
                presetPanel.IsEnabled=scoped;
                saveGroup.IsEnabled=scoped&&selected.Count>0;
                extendedProfile.IsEnabled=scoped&&data.ExtraProfileStates!=null;
                includeWorksets.IsEnabled=scoped&&data.WorksetProfileStates!=null&&data.WorksetProfileStates.Count>0;
                saveProfile.IsEnabled=scoped&&(data.Rows.Count>0||
                    (extendedProfile.IsChecked==true&&data.ExtraProfileStates!=null&&data.ExtraProfileStates.Count>0)||
                    (includeWorksets.IsChecked==true&&data.WorksetProfileStates!=null&&data.WorksetProfileStates.Count>0));
                removePreset.IsEnabled=scoped&&chosenPreset!=null;
                applyProfile.IsEnabled=scoped&&chosenPreset!=null&&chosenPreset.Profile;
            }
            void RenderPresets()
            {
                presetChoices.Children.Clear();
                if(systems||data==null)return;
                foreach(var preset in presets.Where(x=>x.Scope==data.ProjectScope).OrderBy(x=>x.Profile).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase))
                {
                    var b=Button((preset.Profile?"Профиль: ":"Группа: ")+preset.Name+" · "+(preset.States.Count+preset.WorksetStates.Count),Ink,ReferenceEquals(chosenPreset,preset)?BlueBg:Surface);
                    b.Click+=(s,e)=>{
                        if(!Alive()||busy)return;
                        chosenPreset=preset;presetName.Text=preset.Name;
                        extendedProfile.IsChecked=preset.Profile&&preset.States.Keys.Any(x=>x.StartsWith("C:",StringComparison.Ordinal)||x.StartsWith("F:",StringComparison.Ordinal));
                        includeWorksets.IsChecked=preset.Profile&&preset.WorksetStates.Count>0;
                        if(!preset.Profile)
                        {
                            if(!LinkVisibilityPresets.ExactMembers(preset,data.Rows.Select(x=>x.UniqueId)))
                            {status.Text="Часть связей группы отсутствует. Группа не выбрана.";selected.Clear();}
                            else
                            {
                                selected.Clear();
                                foreach(var row in data.Rows.Where(x=>preset.States.ContainsKey(x.UniqueId)))selected.Add(row);
                                search.Text="";
                                status.Text="Группа выбрана: "+preset.Name;
                            }
                        }
                        else status.Text="Профиль выбран. Для применения включите «Временный вид».";
                        Render();
                    };
                    presetChoices.Children.Add(b);
                }
            }
            void Render()
            {
                list.Children.Clear();
                if(data!=null)
                {
                    var rows=Filtered().OrderByDescending(x=>systems&&favorites.Contains(x.Name)).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
                    foreach(var row in rows)
                    {
                        var item=new DockPanel{Margin=new Thickness(2)};
                        if(systems)
                        {
                            var star=Button(favorites.Contains(row.Name)?"★":"☆",Accent,Surface);
                            star.MinWidth=30;star.ToolTip="Закрепить систему в избранном на этом компьютере";
                            DockPanel.SetDock(star,Dock.Right);item.Children.Add(star);
                            star.Click+=(s,e)=>CrashLog.Safe(()=>{
                                if(!Alive()||busy)return;
                                if(!favorites.Add(row.Name))favorites.Remove(row.Name);
                                StripLocal.Save("command-strip-systems-favorites.txt",string.Join("\n",favorites.OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase)));
                                Render();
                            },"мультилента: избранные системы");
                        }
                        var check=Button((systems?"":row.On?"✓  ":"○  ")+row.Name+(systems?" · "+row.Count:""),Ink,selected.Contains(row)?BlueBg:Surface);
                        check.HorizontalContentAlignment=HorizontalAlignment.Left;
                        check.ToolTip=systems?row.Name:row.Name+" · ID "+row.Id;
                        check.Click+=(s,e)=>{if(!Alive()||busy)return;if(!selected.Add(row))selected.Remove(row);check.Background=selected.Contains(row)?BlueBg:Surface;UpdateButtons();};
                        item.Children.Add(check);list.Children.Add(item);
                    }
                    if(rows.Length==0)list.Children.Add(Label(systems&&data.TemporaryActive?"Сначала отключите штатное временное скрытие/изоляцию Revit.":"Нет подходящих элементов.",Muted));
                }
                RenderPresets();UpdateButtons();
            }
            void Load(string notice=null)
            {
                if(!Alive()||busy)return;
                busy=true;data=null;chosenPreset=null;selected.Clear();extendedProfile.IsChecked=false;includeWorksets.IsChecked=false;Render();status.Text="Чтение активного вида…";
                int ticket=++request;
                visService.ReadQuickVisibility(systems,(value,error)=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;data=value;
                    status.Text=error??(notice==null?"":notice+" · ")+(value==null?"Нет данных":value.Context.ViewName+(value.TemporaryActive?" · отключите временную изоляцию Revit":" · "+value.Rows.Count+(value.SystemsFilterActive?" · фильтр систем активен":"")));
                    Render();
                })));
            }
            void Apply(bool positive,bool resetMode=false,bool bulk=false)
            {
                if(!Alive()||busy||data==null)return;
                if(resetMode)
                {
                    // Require an explicit in-popup confirmation; do not open an unowned modal window.
                    if(!systems||data.TemporaryActive||!data.SystemsFilterActive)return;
                }
                else if(data.TemporaryActive)return;
                var target=bulk?(systems?data.Rows.AsEnumerable():Filtered()).ToArray():selected.ToArray();
                if(!resetMode&&target.Length==0)return;
                var expected=data;
                var names=target.Select(x=>x.Name).ToArray();
                var ids=target.Select(x=>x.Id).ToArray();
                busy=true;UpdateButtons();status.Text="Применение…";
                int ticket=++request;
                Action<string> done=error=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;Load(error??"Готово");
                }));
                if(systems)visService.ApplyQuickSystems(expected,names,positive,resetMode,done);
                else visService.ApplyQuickLinks(expected,ids,positive,done);
            }
            void SavePreset(bool profile)
            {
                if(!Alive()||busy||systems||data==null||string.IsNullOrEmpty(data.ProjectScope))return;
                var rows=profile?data.Rows.AsEnumerable():selected.AsEnumerable();
                var preset=new LinkVisibilityPreset{Scope=data.ProjectScope,Name=presetName.Text.Trim(),Profile=profile,
                    States=rows.ToDictionary(x=>x.UniqueId,x=>profile?x.On:true,StringComparer.Ordinal),
                    WorksetStates=profile&&includeWorksets.IsChecked==true&&data.WorksetProfileStates!=null
                        ?new Dictionary<string,int>(data.WorksetProfileStates,StringComparer.Ordinal)
                        :new Dictionary<string,int>(StringComparer.Ordinal)};
                if(profile&&includeWorksets.IsChecked==true&&data.WorksetProfileStates==null)
                {status.Text="Состояние рабочих наборов недоступно. Обновите список.";return;}
                if(profile&&extendedProfile.IsChecked==true)
                {
                    if(data.ExtraProfileStates==null){status.Text="Категории и фильтры недоступны; обновите список.";return;}
                    foreach(var state in data.ExtraProfileStates)preset.States.Add(state.Key,state.Value);
                }
                // Refuse accidental overwrite unless the user has selected the exact preset.
                var same=presets.FirstOrDefault(x=>x.Scope==preset.Scope&&x.Profile==profile&&
                    string.Equals(x.Name,preset.Name,StringComparison.OrdinalIgnoreCase));
                if(same!=null&&!ReferenceEquals(same,chosenPreset)){status.Text="Выберите существующую запись для замены.";return;}
                if(!LinkVisibilityPresets.TrySave(presets,preset)){status.Text="Введите название (до 80 символов) и выберите хотя бы один компонент профиля. Проверьте лимит записей.";return;}
                StripLocal.Save(presetFile,LinkVisibilityPresets.Store(presets));chosenPreset=preset;
                status.Text=profile?"Профиль видимости сохранён.":"Группа связей сохранена.";Render();
            }
            extendedProfile.Checked+=(s,e)=>UpdateButtons();extendedProfile.Unchecked+=(s,e)=>UpdateButtons();
            includeWorksets.Checked+=(s,e)=>UpdateButtons();includeWorksets.Unchecked+=(s,e)=>UpdateButtons();
            saveGroup.Click+=(s,e)=>CrashLog.Safe(()=>SavePreset(false),"группы связей: сохранение");
            saveProfile.Click+=(s,e)=>CrashLog.Safe(()=>SavePreset(true),"профили связей: сохранение");
            removePreset.Click+=(s,e)=>CrashLog.Safe(()=>{
                if(!Alive()||busy||chosenPreset==null)return;
                presets.Remove(chosenPreset);chosenPreset=null;
                StripLocal.Save(presetFile,LinkVisibilityPresets.Store(presets));status.Text="Запись удалена.";Render();
            },"профили связей: удаление");
            applyProfile.Click+=(s,e)=>CrashLog.Safe(()=>{
                if(!Alive()||busy||data==null||chosenPreset==null||!chosenPreset.Profile)return;
                busy=true;UpdateButtons();status.Text="Применение профиля…";
                int ticket=++request;
                visService.ApplyLinkProfile(data,chosenPreset,()=>Alive()&&ticket==request,error=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;Load(error??"Профиль применён");
                })));
            },"профили связей: применение");
            search.TextChanged+=(s,e)=>Render();
            onlyFavorites.Checked+=(s,e)=>Render();onlyFavorites.Unchecked+=(s,e)=>Render();
            all.Click+=(s,e)=>{foreach(var row in Filtered())selected.Add(row);Render();};
            clear.Click+=(s,e)=>{selected.Clear();Render();};
            refresh.Click+=(s,e)=>Load();
            hide.Click+=(s,e)=>Apply(false);show.Click+=(s,e)=>Apply(true);
            reset.Click+=(s,e)=>Apply(false,true);
            enableAll.Click+=(s,e)=>Apply(true,systems,true);
            disableAll.Click+=(s,e)=>Apply(false,false,true);
            stack.Loaded+=(s,e)=>{if(!loaded){loaded=true;Load();}};
            stack.Unloaded+=(s,e)=>{++request;loaded=false;busy=false;};
            UpdateButtons();
            return stack;
        }


        private FrameworkElement QuickCommandsMenu(bool favoritesOnly)
        {
            var stack=MenuHeader(favoritesOnly?"Избранные команды":"Поиск команд");
            stack.Children.Add(Label("Команды текущего режима. ★ — закрепить, название — запросить запуск в Revit. Недоступные команды не запускаются.",Muted));
            var search=new TextBox{Margin=new Thickness(3),MinHeight=26,ToolTip="Поиск по названию, разделу или назначению"};
            StripFluentStyle.StyleSearch(search,PopupSurface,Ink,BorderBrushSoft,Accent);
            stack.Children.Add(search);
            var modes=new WrapPanel();stack.Children.Add(modes);
            var only=MenuCheck("Избранное",favoritesOnly,new Thickness(4));
            var recentOnly=MenuCheck("Недавние запросы",false,new Thickness(4));
            var refresh=Button("Обновить",Accent,Surface);
            modes.Children.Add(only);modes.Children.Add(recentOnly);modes.Children.Add(refresh);
            var status=Label("Чтение команд…",Muted);stack.Children.Add(status);
            var list=new StackPanel();stack.Children.Add(FluentScroll.Create(list,PopupSurface,BorderBrushSoft,Accent,320));
            const string favFile="command-strip-command-favorites.txt",recentFile="command-strip-command-recent.txt";
            var favorites=QuickCommandPreferences.Parse(StripLocal.Read(favFile),64);
            var recent=QuickCommandPreferences.Parse(StripLocal.Read(recentFile),12);
            VisApp.QuickCommandData data=null;
            bool busy=false,loaded=false;
            int request=0;
            bool Alive()=>loaded&&IsDispatchReady&&CommandStripSession.Enabled;
            void Render()
            {
                list.Children.Clear();
                search.IsEnabled=!busy;only.IsEnabled=!busy;recentOnly.IsEnabled=!busy;refresh.IsEnabled=!busy;
                if(data==null)return;
                var rows=data.Rows.Where(x=>(only.IsChecked!=true||favorites.Contains(x.Id)) &&
                    (recentOnly.IsChecked!=true||recent.Contains(x.Id)) &&
                    QuickCommandPreferences.Matches(search.Text,x.Caption,x.Panel,x.Description))
                    .OrderBy(x=>recentOnly.IsChecked==true?recent.IndexOf(x.Id):0)
                    .ThenBy(x=>only.IsChecked==true?favorites.IndexOf(x.Id):favorites.Contains(x.Id)?0:1)
                    .ThenBy(x=>x.Panel,StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(x=>x.Caption,StringComparer.CurrentCultureIgnoreCase).ToArray();
                foreach(var row in rows)
                {
                    var item=new DockPanel{Margin=new Thickness(2)};
                    var star=Button(favorites.Contains(row.Id)?"★":"☆",Accent,Surface);
                    star.MinWidth=30;star.IsEnabled=!busy;star.ToolTip="Добавить или убрать из избранного";
                    DockPanel.SetDock(star,Dock.Right);item.Children.Add(star);
                    star.Click+=(s,e)=>CrashLog.Safe(()=>{
                        if(!Alive()||busy)return;
                        favorites=QuickCommandPreferences.Toggle(favorites,row.Id,64);
                        StripLocal.Save(favFile,QuickCommandPreferences.Store(favorites));Render();
                    },"мультилента: избранные команды");
                    var run=Button(row.Caption,Ink,Surface);
                    run.Content=Label(row.Caption+"  ·  "+row.Panel,row.Available?Ink:Muted);
                    run.HorizontalContentAlignment=HorizontalAlignment.Left;
                    run.IsEnabled=!busy&&row.Available;
                    run.ToolTip=(row.Description??"")+(row.Available?"":"\n"+row.Reason);
                    ToolTipService.SetShowOnDisabled(run,true);
                    run.Click+=(s,e)=>CrashLog.Safe(()=>{
                        if(!Alive()||busy||data==null||!row.Available)return;
                        var expected=data;busy=true;status.Text="Запрос запуска…";Render();
                        int ticket=++request;
                        visService.PostQuickCommand(expected,row,()=>Alive()&&ticket==request,error=>{
                            // Save an accepted request even if Revit opens a modal command
                            // and the popup is unloaded before its dispatcher callback.
                            if(error==null)
                            {
                                var latest=QuickCommandPreferences.Parse(StripLocal.Read(recentFile),12);
                                recent=QuickCommandPreferences.Remember(latest,row.Id,12);
                                StripLocal.Save(recentFile,QuickCommandPreferences.Store(recent));
                            }
                            Dispatcher.BeginInvoke(new Action(()=>{
                                if(!Alive()||ticket!=request)return;
                                busy=false;
                                if(error!=null){status.Text=error;Render();return;}
                                CloseMenu();
                            }));
                        });
                    },"мультилента: запуск команды");
                    item.Children.Add(run);list.Children.Add(item);
                }
                if(rows.Length==0)list.Children.Add(Label("Нет подходящих команд. Избранное других режимов сохраняется.",Muted));
            }
            void Load()
            {
                if(!Alive()||busy)return;
                busy=true;data=null;Render();status.Text="Чтение команд…";
                int ticket=++request;
                visService.ReadQuickCommands((value,error)=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;data=value;
                    status.Text=error??(value==null?"Нет данных":value.Context.ViewName+" · команд "+value.Rows.Count);
                    Render();
                })));
            }
            search.TextChanged+=(s,e)=>Render();
            only.Checked+=(s,e)=>Render();only.Unchecked+=(s,e)=>Render();
            recentOnly.Checked+=(s,e)=>Render();recentOnly.Unchecked+=(s,e)=>Render();
            refresh.Click+=(s,e)=>Load();
            stack.Loaded+=(s,e)=>{if(!loaded){loaded=true;Load();}};
            stack.Unloaded+=(s,e)=>{++request;loaded=false;busy=false;};
            Render();
            return stack;
        }



        private FrameworkElement QuickToolsMenu()
        {
            var stack=MenuHeader("Инструменты");
            stack.Children.Add(Label("Быстрый доступ к избранному, видам и контекстным инструментам.",Muted));
            var tabs=new WrapPanel();stack.Children.Add(tabs);
            var content=new ContentControl();stack.Children.Add(content);
            var choices=new List<Tuple<string,string,Func<FrameworkElement>,Button>>();
            void Add(string key,string label,Func<FrameworkElement> build)
            {
                if(hiddenButtons.Contains(key))return;
                var button=Button(label,Ink,Surface);button.MinWidth=84;button.ToolTip=label;
                var choice=Tuple.Create(key,label,build,button);choices.Add(choice);
                button.Click+=(s,e)=>Select(choice);
                tabs.Children.Add(button);
            }
            void Select(Tuple<string,string,Func<FrameworkElement>,Button> choice)
            {
                foreach(var item in choices)item.Item4.Background=ReferenceEquals(item,choice)?BlueBg:ButtonFill;
                content.Content=choice.Item3();
            }
            Add("quick-favorites","★ Избранное",()=>QuickCommandsMenu(true));
            Add("quick-views","Виды",QuickViewsMenu);
            Add("quick-context","Контекст",QuickSelectionMenu);
            if(choices.Count==0)content.Content=Label("Нет включённых инструментов. Измените настройки мультиленты.",Muted);
            else Select(choices[0]);
            return stack;
        }

        private FrameworkElement QuickViewsMenu()
        {
            var stack=MenuHeader("Избранные виды");
            stack.Children.Add(Label("Планы, разрезы, фасады и ортогональные 3D-виды текущей модели. ★ — закрепить; название — открыть.",Muted));
            var search=new TextBox{Margin=new Thickness(3),MinHeight=26,ToolTip="Поиск по названию или типу вида"};
            StripFluentStyle.StyleSearch(search,PopupSurface,Ink,BorderBrushSoft,Accent);
            stack.Children.Add(search);
            var tools=new WrapPanel();stack.Children.Add(tools);
            var only=MenuCheck("Только избранное",true,new Thickness(4));
            var refresh=Button("Обновить",Accent,Surface);
            tools.Children.Add(only);tools.Children.Add(refresh);
            var status=Label("Чтение видов…",Muted);stack.Children.Add(status);
            var list=new StackPanel();stack.Children.Add(FluentScroll.Create(list,PopupSurface,BorderBrushSoft,Accent,340));
            const string file="command-strip-view-favorites.txt";
            var favorites=QuickViewPreferences.Parse(StripLocal.Read(file));
            VisApp.QuickViewData data=null;
            bool busy=false,loaded=false;int request=0;
            bool Alive()=>loaded&&IsDispatchReady&&CommandStripSession.Enabled;
            void Render()
            {
                list.Children.Clear();search.IsEnabled=!busy;only.IsEnabled=!busy;refresh.IsEnabled=!busy;
                if(data==null)return;
                bool Favorite(VisApp.QuickViewRow row)=>QuickViewPreferences.Contains(favorites,data.ProjectScope,row.UniqueId);
                var rows=data.Rows.Where(x=>(only.IsChecked!=true||Favorite(x))&&QuickCommandPreferences.Matches(search.Text,x.Name,x.Kind))
                    .OrderByDescending(Favorite).ThenBy(x=>x.Kind,StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
                foreach(var row in rows.Take(200))
                {
                    var item=new DockPanel{Margin=new Thickness(2)};
                    var star=Button(Favorite(row)?"★":"☆",Accent,Surface);
                    star.MinWidth=30;star.IsEnabled=!busy&&!string.IsNullOrEmpty(data.ProjectScope);
                    DockPanel.SetDock(star,Dock.Right);item.Children.Add(star);
                    star.Click+=(s,e)=>CrashLog.Safe(()=>{
                        if(!Alive()||busy||data==null)return;
                        var latest=QuickViewPreferences.Parse(StripLocal.Read(file));
                        if(!QuickViewPreferences.Toggle(latest,data.ProjectScope,row.UniqueId))
                        {status.Text="Не удалось сохранить: проверьте идентификатор проекта и лимит избранного.";return;}
                        favorites=latest;StripLocal.Save(file,QuickViewPreferences.Store(favorites));Render();
                    },"мультилента: избранные виды");
                    bool current=row.UniqueId==data.Context.SourceViewUid;
                    var run=Button(row.Name,Ink,current?BlueBg:Surface);
                    run.Content=Label((current?"✓ ":"")+row.Name+" · "+row.Kind,Ink);
                    run.ToolTip=row.Name;run.IsEnabled=!busy&&!current;
                    run.Click+=(s,e)=>CrashLog.Safe(()=>{
                        if(!Alive()||busy||data==null)return;
                        busy=true;status.Text="Запрос перехода…";Render();int ticket=++request;
                        visService.OpenQuickView(data,row,()=>Alive()&&ticket==request,error=>Dispatcher.BeginInvoke(new Action(()=>{
                            if(!Alive()||ticket!=request)return;
                            busy=false;if(error==null)CloseMenu();else{status.Text=error;Render();}
                        })));
                    },"мультилента: переход к виду");
                    item.Children.Add(run);list.Children.Add(item);
                }
                if(rows.Length==0)list.Children.Add(Label(only.IsChecked==true?"Нет избранных видов. Снимите флажок и закрепите нужные.":"Нет подходящих видов.",Muted));
                if(rows.Length>200)list.Children.Add(Label("Первые 200 видов из "+rows.Length+". Уточните поиск.",Muted));
            }
            void Load()
            {
                if(!Alive()||busy)return;
                busy=true;data=null;status.Text="Чтение видов…";Render();int ticket=++request;
                visService.ReadQuickViews((value,error)=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;data=value;status.Text=error??(value==null?"Нет данных":value.Context.ViewName+" · видов "+value.Rows.Count);Render();
                })));
            }
            search.TextChanged+=(s,e)=>Render();only.Checked+=(s,e)=>Render();only.Unchecked+=(s,e)=>Render();
            refresh.Click+=(s,e)=>Load();
            stack.Loaded+=(s,e)=>{if(!loaded){loaded=true;Load();}};
            stack.Unloaded+=(s,e)=>{++request;loaded=false;busy=false;};
            Render();return stack;
        }

        private FrameworkElement QuickSelectionMenu()
        {
            var stack=MenuHeader("Контекст выделения");
            stack.Children.Add(Label("Сведения о текущем выделении. Обновите после его изменения. Отметки Z — относительно внутреннего начала модели.",Muted));
            var status=Label("Чтение выделения…",Muted);stack.Children.Add(status);
            var list=new StackPanel();stack.Children.Add(FluentScroll.Create(list,PopupSurface,BorderBrushSoft,Accent,300));
            var commandPanel=new StackPanel();stack.Children.Add(Label("Подходящие инструменты",Ink,true));stack.Children.Add(commandPanel);
            var tools=new WrapPanel();stack.Children.Add(tools);
            var refresh=Button("Обновить",Ink,Surface);
            var expand=Button("Выделить системы на виде",Accent,BlueBg);
            expand.ToolTip="Заменяет выделение элементами найденных систем в основной модели, до 5000. Модель не изменяется.";
            tools.Children.Add(refresh);tools.Children.Add(expand);
            VisApp.QuickSelectionData data=null;
            bool busy=false,loaded=false;int request=0;
            bool Alive()=>loaded&&IsDispatchReady&&CommandStripSession.Enabled;
            void Render()
            {
                list.Children.Clear();commandPanel.Children.Clear();
                if(data!=null)foreach(var line in data.Lines)list.Children.Add(Label(line,Ink));
                var commands=data?.Commands?.Rows??new List<VisApp.QuickCommandRow>();
                foreach(var group in commands.GroupBy(x=>VKiPT.Utilities.Shared.QuickContextPolicy.Group(x.Id)))
                {
                    commandPanel.Children.Add(Label(group.Key,Muted,true));
                    foreach(var row in group)
                    {
                        var run=Button(row.Caption,Ink,Surface);run.IsEnabled=!busy;run.ToolTip=row.Description;
                        run.HorizontalContentAlignment=HorizontalAlignment.Left;
                        run.Click+=(s,e)=>CrashLog.Safe(()=>{
                            if(!Alive()||busy||data?.Commands==null)return;
                            var expected=data.Commands;busy=true;status.Text="Запрос команды: "+row.Caption;Render();int ticket=++request;
                            visService.PostQuickCommand(expected,row,()=>Alive()&&ticket==request,error=>{
                                if(error==null)
                                {
                                    const string recentFile="command-strip-command-recent.txt";
                                    var recent=QuickCommandPreferences.Parse(StripLocal.Read(recentFile),12);
                                    recent=QuickCommandPreferences.Remember(recent,row.Id,12);
                                    StripLocal.Save(recentFile,QuickCommandPreferences.Store(recent));
                                }
                                Dispatcher.BeginInvoke(new Action(()=>{
                                    if(!Alive()||ticket!=request)return;
                                    busy=false;if(error==null)CloseMenu();else{status.Text=error;Render();}
                                }));
                            });
                        },"контекстные команды: запуск");
                        commandPanel.Children.Add(run);
                    }
                }
                if(commands.Count==0)commandPanel.Children.Add(Label(data==null?"Загрузите выделение.":"Для текущего выделения нет доступных команд в текущем режиме.",Muted));
                refresh.IsEnabled=!busy;expand.IsEnabled=!busy&&data!=null&&data.CanSelectSystems;
            }
            void Load(string notice=null)
            {
                if(!Alive()||busy)return;
                busy=true;data=null;status.Text="Чтение выделения…";Render();int ticket=++request;
                visService.ReadQuickSelection((value,error)=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;data=value;status.Text=error??(notice==null?"":notice+" · ")+(value?.Context.ViewName??"Нет данных");Render();
                })));
            }
            refresh.Click+=(s,e)=>Load();
            expand.Click+=(s,e)=>CrashLog.Safe(()=>{
                if(!Alive()||busy||data==null||!data.CanSelectSystems)return;
                busy=true;status.Text="Выделение систем…";Render();int ticket=++request;
                visService.ExpandQuickSelection(data,()=>Alive()&&ticket==request,error=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(!Alive()||ticket!=request)return;
                    busy=false;Load(error??"Выделение обновлено");
                })));
            },"мультилента: выделение систем");
            stack.Loaded+=(s,e)=>{if(!loaded){loaded=true;Load();}};
            stack.Unloaded+=(s,e)=>{++request;loaded=false;busy=false;};
            Render();return stack;
        }

        private void OpenMenu(Button b,Func<FrameworkElement> build,bool pin)
        {
            if(!IsDispatchReady||!IsEnabled||!IsVisible||b==null||build==null)return;
            closeTimer.Stop();
            if(!ReferenceEquals(active,b)||!flyout.IsOpen)
            {
                flyout.IsOpen=false;
                ReleaseVisibility();
                flyoutBody.MaxWidth=1600;flyoutBody.MaxHeight=900;
                flyoutBody.Child=build();
                if(visView==null)flyoutBody.MaxWidth=390;
                flyout.PlacementTarget=b;
                flyout.Placement=top?PlacementMode.Bottom:PlacementMode.Top;
                active=b;
                flyout.IsOpen=true;
                flyoutBody.BeginAnimation(UIElement.OpacityProperty,null);
                if(!adaptiveCopy&&!recoveryWindow&&flyout.AllowsTransparency&&SystemParameters.ClientAreaAnimation&&SystemParameters.MenuAnimation)
                    flyoutBody.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0.0,1.0,TimeSpan.FromMilliseconds(100)){FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
                StripLocal.Log("Flyout opened");
            }
            pinned=pin;
        }
        private void ScheduleClose(){if(!pinned){closeTimer.Stop();closeTimer.Start();}}
        internal void CloseMenu()
        {
            openTimer.Stop();closeTimer.Stop();flyoutBody.BeginAnimation(UIElement.OpacityProperty,null);flyout.IsOpen=false;ReleaseVisibility();flyout.PlacementTarget=null;flyoutBody.Child=null;
            active=null;pending=null;pendingBuild=null;pinned=false;
        }
        internal void Pulse()
        {
            if(closed)return;
            if(advancedMenus!=CommandStripSession.Enabled||measurementAvailable!=VisApp.MeasurementShortcutsVisible()){CloseMenu();RenderTasks();RenderVisibility();}
            UpdateTemporaryViewButton();UpdateMeasurementButtons();
            if(showTasks&&!flyout.IsOpen&&(taskSignature!=TaskSignature()||taskDate!=DateTime.Today)){taskDate=DateTime.Today;CloseMenu();RenderTasks();RenderVisibility();}
            StripNative.GetWindowThreadProcessId(StripNative.GetForegroundWindow(),out var fg);
            StripNative.GetWindowThreadProcessId(owner,out var own);
            if(fg!=own&&flyout.IsOpen)CloseMenu();
        }
        public void Dispose()
        {
            if(closed)return;
            closed=true;
            openTimer.Stop();closeTimer.Stop();
            try{CloseMenu();}
            finally{CloseRequested=null;LayoutChanged=null;MoveRequested=null;menus.Clear();}
        }
    }
}
