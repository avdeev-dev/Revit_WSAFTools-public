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
        private readonly Brush Surface=B("#F8FAFC"), Ink=B("#172435"), Muted=B("#52647A"),
            BorderBrushSoft=B("#D9E1E9"), Accent=B("#1766BF"), BlueBg=B("#E6F0FC"),
            Red=B("#A92432"), RedBg=B("#FDE9EC"), Amber=B("#855000"), AmberBg=B("#FFF1D6");
        private readonly IntPtr owner;
        internal event Action CloseRequested;
        internal event Action LayoutChanged;
        internal bool AtTop => top;
        private readonly StackPanel root, tasksRow, visibilityRow;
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
        private DateTime taskDate=DateTime.Today;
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
        internal StripView(IntPtr owner, bool dark, bool embedded, TkApp taskService, VisApp visService)
        {
            this.owner=owner; this.taskService=taskService; this.visService=visService; top=embedded||StripLocal.LoadTop(); density=StripLocal.LoadDensity();
            if (dark)
            {
                Surface=B("#303947");Ink=B("#E6EDF5");Muted=B("#B7C4D3");
                BorderBrushSoft=B("#536173");Accent=B("#88BBFA");BlueBg=B("#29476B");
                Red=B("#FFD2D7");RedBg=B("#733B45");Amber=B("#FFE3A5");AmberBg=B("#624D2F");
            }
            Background=Surface;
            Foreground=Ink;
            FontFamily=new FontFamily("Segoe UI");
            FontSize=12;
            Height=StripHeight;
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;

            root=new StackPanel { Margin=new Thickness(5,1,5,1) };
            var chrome=new Border { BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),Background=Surface,Child=root };
            Content=chrome;
            var topGrid=new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            topGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            tasksRow=new StackPanel{Orientation=Orientation.Horizontal};
            taskScroll=Scroll(tasksRow);
            topGrid.Children.Add(taskScroll);
            service=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(service,1); topGrid.Children.Add(service);
            var move=Button("⇅",Muted,Surface);move.ToolTip="Переместить вверх / вниз";
            move.Click+=(s,e)=>{CloseMenu();top=!top;StripLocal.SaveTop(top);StripLocal.Log("Position "+(top?"top":"bottom"));LayoutChanged?.Invoke();};
            move.IsEnabled=!embedded;
            if(embedded)move.ToolTip="Встроенный эксперимент: только верхнее положение";
            service.Children.Add(move);
            densityButton=Button("Размер",Muted,Surface);
            densityButton.Click+=(s,e)=>{
                CloseMenu();
                density=density==StripDensity.Standard?StripDensity.Compact:
                    density==StripDensity.Compact?StripDensity.Minimal:StripDensity.Standard;
                ApplyDensity();
                StripLocal.SaveDensity(density);
                StripLocal.Log("Density "+density);
            };
            service.Children.Add(densityButton);
            var exit=Button("×",Muted,Surface);exit.ToolTip="Закрыть командную строку";
            exit.Click+=(s,e)=>CloseRequested?.Invoke();service.Children.Add(exit);
            root.Children.Add(topGrid);
            visibilityRow=new StackPanel{Orientation=Orientation.Horizontal};
            visibilityScroll=Scroll(visibilityRow);
            root.Children.Add(visibilityScroll);

            flyoutBody=new Border {Background=Surface,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(10),MaxHeight=350,MinWidth=270,MaxWidth=390};
            flyout=new Popup {AllowsTransparency=false,StaysOpen=true,Child=flyoutBody,Placement=PlacementMode.Top};
            openTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(180)};
            closeTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(350)};
            openTimer.Tick+=(s,e)=>{openTimer.Stop();if(pending!=null&&pending.IsMouseOver)CrashLog.Safe(()=>OpenMenu(pending,pendingBuild,false),"командная строка: наведение");};
            closeTimer.Tick+=(s,e)=>{closeTimer.Stop();if(!pinned && !(active?.IsMouseOver??false) && !flyoutBody.IsMouseOver)CloseMenu();};
            flyoutBody.MouseEnter+=(s,e)=>closeTimer.Stop();
            flyoutBody.MouseLeave+=(s,e)=>ScheduleClose();
            flyoutBody.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){CloseMenu();e.Handled=true;}};
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){CloseMenu();e.Handled=true;}};
            Unloaded+=(s,e)=>CloseMenu();
            ApplyDensity();
            StripLocal.Log("Strip initialized; density="+density);
        }
        internal int StripHeight => density==StripDensity.Standard?60:density==StripDensity.Compact?44:26;
        private void SizeStripButton(Button b)
        {
            int height=density==StripDensity.Standard?26:density==StripDensity.Compact?20:22;
            b.MinHeight=0;
            b.Height=height;
            b.FontSize=density==StripDensity.Standard?12:11;
            b.Padding=new Thickness(density==StripDensity.Standard?7:5,0,density==StripDensity.Standard?7:5,0);
            b.Margin=new Thickness(1,density==StripDensity.Standard?1:0,1,density==StripDensity.Standard?1:0);
        }
        private void ApplyDensity()
        {
            densityButton.Content=density==StripDensity.Standard?"Стандартный":
                density==StripDensity.Compact?"Компактный":"Минимальный";
            densityButton.ToolTip="Высота панели: "+densityButton.Content+". Нажмите для переключения режима";
            foreach(var b in service.Children.OfType<Button>())SizeStripButton(b);
            visibilityScroll.Visibility=density==StripDensity.Minimal||visService==null?Visibility.Collapsed:Visibility.Visible;
            RenderTasks();
            RenderVisibility();
            Height=StripHeight;
            LayoutChanged?.Invoke();
        }
        private void AddStripLabel(StackPanel row,string title,Brush color,bool bold)
        {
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
            var b=new Button{Content=label,Foreground=fg,Background=bg,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),Padding=new Thickness(8,3,8,3),Margin=new Thickness(2,2,2,2),MinHeight=27,Cursor=Cursors.Hand};
            var factory=new FrameworkElementFactory(typeof(Border));
            factory.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));
            factory.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
            factory.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
            factory.SetBinding(Border.BorderThicknessProperty,new System.Windows.Data.Binding("BorderThickness"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(FrameworkElement.MarginProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            factory.AppendChild(presenter);
            var template=new ControlTemplate(typeof(Button)){VisualTree=factory};
            var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Control.BorderBrushProperty,Accent));template.Triggers.Add(hover);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};focus.Setters.Add(new Setter(Control.BorderBrushProperty,Accent));template.Triggers.Add(focus);
            b.Template=template;
            return b;
        }
        private static TextBlock Label(string s,Brush color,bool bold=false)=>new TextBlock{Text=s,Foreground=color,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,5,0),TextWrapping=TextWrapping.Wrap};
        private void AddMenu(StackPanel row,string title,Brush fg,Brush bg,Func<FrameworkElement> build)
        {
            var button=Button(title,fg,bg);
            SizeStripButton(button);
            menus[button]=build;
            button.MouseEnter+=(s,e)=>{if(pinned)return;closeTimer.Stop();pending=button;pendingBuild=build;openTimer.Stop();openTimer.Start();};
            button.MouseLeave+=(s,e)=>{if(ReferenceEquals(pending,button))openTimer.Stop();ScheduleClose();};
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
        private void AddAction(StackPanel row,string title,Action action)
        {
            var button=Button(title,Accent,Surface);
            SizeStripButton(button);
            button.Click+=(s,e)=>CrashLog.Safe(()=>{CloseMenu();action();},"командная строка");
            row.Children.Add(button);
        }
        private void RenderTasks()
        {
            ClearRow(tasksRow);
            AddStripLabel(tasksRow,"ВКиПТ",Accent,true);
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
                    AddMenu(tasksRow,"Мои задачи "+opened.Count,Accent,BlueBg,()=>TaskMenu("Мои открытые",opened));
                    AddMenu(tasksRow,"Просрочено "+late.Count,late.Count>0?Red:Muted,late.Count>0?RedBg:Surface,()=>TaskMenu("Просроченные",late));
                    AddMenu(tasksRow,"Сегодня "+today.Count,today.Count>0?Amber:Muted,today.Count>0?AmberBg:Surface,()=>TaskMenu("На сегодня",today));
                    if(density!=StripDensity.Minimal)
                        foreach(var entry in opened.Take(10))
                        {
                            var t=entry.Task;
                            bool todayDue=t.DueDate?.Date==DateTime.Today;
                            var fg=t.Overdue?Red:todayDue?Amber:Ink;var bg=t.Overdue?RedBg:todayDue?AmberBg:Surface;
                            var date=t.DueDate.HasValue?t.DueDate.Value.ToString("dd.MM")+" · ":"";
                            AddMenu(tasksRow,date+Short(t.Title,26),fg,bg,()=>TaskMenu(t.Title,new[]{entry}));
                        }
                }
                AddAction(tasksRow,"+ Задача",()=>taskService.NewTask(false));
                AddAction(tasksRow,"Все задачи",taskService.ShowFloating);
                AddAction(tasksRow,"↻",taskService.RefreshStripTasks);
            }
            if(density==StripDensity.Minimal&&visService!=null)AddMenu(tasksRow,"Видимость ▾",Ink,Surface,VisibilityOverview);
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
            ClearRow(visibilityRow);
            if(visService==null)return;
            AddStripLabel(visibilityRow,"Видимость",Muted,true);
            foreach(var group in groups)
            {
                string key=group.Key;
                AddMenu(visibilityRow,key+" ▾",Ink,Surface,()=>VisibilityMenu(key));
            }
        }
        private StackPanel MenuHeader(string title)
        {
            var stack=new StackPanel();
            var header=new DockPanel{Margin=new Thickness(0,0,0,6)};
            var close=Button("×",Muted,Surface);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);close.Click+=(s,e)=>CloseMenu();
            header.Children.Add(Label(title,Ink,true));
            stack.Children.Add(header);
            return stack;
        }
        private FrameworkElement TaskMenu(string title,IEnumerable<TkApp.MyTask> source)
        {
            var stack=MenuHeader(title);
            var all=source.ToList();
            foreach(var entry in all.Take(50))
            {
                var t=entry.Task;
                var color=t.Overdue?Red:t.DueDate?.Date==DateTime.Today?Amber:Muted;
                stack.Children.Add(Label(t.Title,Ink,true));
                stack.Children.Add(Label((t.DueDate.HasValue?t.DueText():"Без срока")+(t.Overdue?" · просрочено":"")+(entry.Shared?" · общая":" · личная"),color));
                var open=Button("Открыть карточку",Accent,BlueBg);
                open.Click+=(s,e)=>CrashLog.Safe(()=>{CloseMenu();taskService.OpenStripTask(entry);},"командная строка: задача");
                stack.Children.Add(open);
            }
            if(all.Count==0)stack.Children.Add(Label("Нет задач",Muted));
            if(all.Count>50)stack.Children.Add(Label("Ещё "+(all.Count-50)+" — в полном списке",Muted));
            var list=Button("Все задачи",Accent,Surface);
            list.Click+=(s,e)=>CrashLog.Safe(()=>{CloseMenu();taskService.ShowFloating();},"командная строка: список");
            stack.Children.Add(list);
            return new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=320};
        }
        private FrameworkElement VisibilityOverview()
        {
            var stack=MenuHeader("Видимость");
            foreach(var key in groups.Keys)
            {
                string group=key;
                var button=Button(group+" ▸",Ink,Surface);
                button.Click+=(s,e)=>CrashLog.Safe(()=>{pinned=true;ReleaseVisibility();flyoutBody.Child=VisibilityMenu(group);},"командная строка: видимость");
                stack.Children.Add(button);
            }
            return new ScrollViewer{Content=stack,MaxHeight=320,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        }
        private void ReleaseVisibility()
        {
            if(visView==null)return;
            var old=visView;visView=null;
            visService.ReleaseStripView(old);
        }
        private FrameworkElement VisibilityMenu(string key)
        {
            var stack=MenuHeader(key);
            if(density==StripDensity.Minimal)
            {
                var back=Button("‹ Все группы",Accent,Surface);
                back.Click+=(s,e)=>CrashLog.Safe(()=>{ReleaseVisibility();flyoutBody.Child=VisibilityOverview();},"командная строка: назад");
                stack.Children.Add(back);
            }
            // Reuse the production view, settings, aliases and ExternalEvent.
            // There are no synthetic visibility states or batch model operations.
            visView=visService.CreateStripView(groups[key]);
            visView.Width=350;
            visView.Height=density==StripDensity.Minimal?245:280;
            stack.Children.Add(visView);
            return stack;
        }
        private void OpenMenu(Button b,Func<FrameworkElement> build,bool pin)
        {
            if(closed||!IsVisible||b==null||build==null)return;
            closeTimer.Stop();
            if(!ReferenceEquals(active,b)||!flyout.IsOpen)
            {
                flyout.IsOpen=false;
                ReleaseVisibility();
                flyoutBody.Child=build();
                flyout.PlacementTarget=b;
                flyout.Placement=top?PlacementMode.Bottom:PlacementMode.Top;
                active=b;
                flyout.IsOpen=true;
                StripLocal.Log("Flyout opened");
            }
            pinned=pin;
        }
        private void ScheduleClose(){if(!pinned){closeTimer.Stop();closeTimer.Start();}}
        internal void CloseMenu()
        {
            openTimer.Stop();closeTimer.Stop();flyout.IsOpen=false;ReleaseVisibility();flyout.PlacementTarget=null;flyoutBody.Child=null;
            active=null;pending=null;pendingBuild=null;pinned=false;
        }
        internal void Pulse()
        {
            if(closed)return;
            if(!flyout.IsOpen&&(taskSignature!=TaskSignature()||taskDate!=DateTime.Today)){taskDate=DateTime.Today;CloseMenu();RenderTasks();}
            StripNative.GetWindowThreadProcessId(StripNative.GetForegroundWindow(),out var fg);
            StripNative.GetWindowThreadProcessId(owner,out var own);
            if(fg!=own&&flyout.IsOpen)CloseMenu();
        }
        public void Dispose()
        {
            if(closed)return;
            closed=true;
            CloseMenu();
            openTimer.Stop();closeTimer.Stop();
            CloseRequested=null;LayoutChanged=null;
        }
    }
}
