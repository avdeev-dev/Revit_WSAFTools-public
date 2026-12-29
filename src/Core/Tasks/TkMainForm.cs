using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Rectangle=System.Drawing.Rectangle;
using Screen=System.Windows.Forms.Screen;

namespace VKiPT.Utilities
{
    // Optional, ordinary modeless "Все задачи" window. The Command Strip is the
    // primary task UI. No Revit pane, AppBar, docking timer or screen reservation.
    internal sealed class TkMainForm
    {
        static readonly string[] Filters={"Мои открытые (назначенные мне)","Сегодня и просроченные","7 дней","Просрочено","Все открытые","Выполненные"};
        readonly TkApp app;
        readonly FluentDialog window;
        readonly ComboBox source,filter;
        readonly TextBox search;
        readonly TextBlock banner,empty;
        readonly DataGrid table;
        readonly Button edit,complete,go;
        readonly Brush warning;
        List<TaskItem> tasks=new List<TaskItem>();
        bool ready,closed,loading;
        int generation;
        string loadedPath;
        bool loadedShared;
        DateTime lastActivated=DateTime.MinValue;
        TasksSettings S=>app.Settings;
        string CurrentPath=>app.PathFor(S.Shared);
        internal bool IsDisposed=>closed;
        internal event Action Closed;
        internal TkMainForm(TkApp app)
        {
            this.app=app;
            window=new FluentDialog(app.Owner.Handle,"Все задачи — ВКиПТ",800,660,440,430,FluentPaletteFactory.Make(TkSkin.Dark));
            warning=SystemParameters.HighContrast?SystemColors.WindowTextBrush:StripFluentStyle.BrushOf(TkSkin.Red);
            var root=new DockPanel{LastChildFill=true};
            var heading=window.Text("Задачи",22);heading.FontWeight=FontWeights.SemiBold;heading.Margin=new Thickness(3,0,3,4);
            var controls=new StackPanel();
            controls.Children.Add(heading);
            var commands=new WrapPanel();
            Button Action(string title,Action callback,bool primary=false)
            {
                var b=window.MakeButton(title,primary);
                b.Click+=(o,e)=>CrashLog.Safe(callback,"задачи: действие");
                return b;
            }
            commands.Children.Add(Action("+ Новая задача",()=>NewTask(false),true));
            commands.Children.Add(Action("+ На текущем виде",()=>NewTask(true)));
            commands.Children.Add(Action("Обновить",()=>{app.RefreshContext();ReloadList();}));
            commands.Children.Add(Action("Настройки",OpenSettings));
            controls.Children.Add(commands);
            var query=new Grid();
            query.ColumnDefinitions.Add(new ColumnDefinition());
            query.ColumnDefinitions.Add(new ColumnDefinition());
            query.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            query.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            query.Children.Add(window.Text("Источник",12,window.Muted));
            var label=window.Text("Показать",12,window.Muted);Grid.SetColumn(label,1);query.Children.Add(label);
            source=FluentTable.Combo(window,new[]{"Личные задачи","Общие задачи проекта"});
            filter=FluentTable.Combo(window,Filters);
            source.SelectedIndex=S.Shared?1:0;filter.SelectedIndex=FilterIndex();
            Grid.SetRow(source,1);query.Children.Add(source);Grid.SetRow(filter,1);Grid.SetColumn(filter,1);query.Children.Add(filter);
            controls.Children.Add(query);
            var searchRow=new DockPanel{Margin=new Thickness(3,6,3,3)};
            var clear=Action("Очистить",()=>search.Text="");
            // The closure is executed only after search has been initialized.
            DockPanel.SetDock(clear,Dock.Right);searchRow.Children.Add(clear);
            search=window.Edit("",int.MaxValue);
            search.ToolTip="Поиск по названию, заметкам, тегам, виду и исполнителю";
            System.Windows.Automation.AutomationProperties.SetName(search,"Поиск по задачам");
            searchRow.Children.Add(search);controls.Children.Add(window.Text("Поиск",12,window.Muted));controls.Children.Add(searchRow);
            banner=window.Text("",12,window.Muted);banner.Margin=new Thickness(3,4,3,4);controls.Children.Add(banner);
            var top=window.ScrollSection(window.Panel(controls),root,0.48);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);

            var footer=new StackPanel();
            var actions=new WrapPanel();
            edit=Action("Открыть",()=>{var t=Selected();if(t!=null)Edit(t);},true);
            complete=Action("Выполнить",ToggleDone);
            go=Action("Перейти к виду",()=>{var t=Selected();if(t?.Link!=null)app.GoTo(t.Link);});
            actions.Children.Add(edit);actions.Children.Add(complete);actions.Children.Add(go);
            footer.Children.Add(actions);
            var hint=window.Text("Выберите задачу или откройте её двойным щелчком. Напоминания работают и при закрытом окне.",12,window.Muted);
            hint.Margin=new Thickness(3,4,3,4);footer.Children.Add(hint);
            var footerScroll=window.ScrollSection(footer,root,0.28);DockPanel.SetDock(footerScroll,Dock.Bottom);root.Children.Add(footerScroll);

            table=FluentTable.Create(window);table.IsReadOnly=true;table.CanUserSortColumns=false;
            table.SelectionMode=DataGridSelectionMode.Single;table.RowHeight=double.NaN;table.MinRowHeight=34;
            table.Columns.Add(TextColumn("Задача",nameof(Row.Title),3,130,true));
            table.Columns.Add(TextColumn("Срок",nameof(Row.Due),1.3,85,true));
            table.Columns.Add(TextColumn("Исполнитель",nameof(Row.Assignee),1.2,90,true));
            table.Columns.Add(TextColumn("Вид / лист",nameof(Row.View),1.6,120,true));
            table.SelectionChanged+=(o,e)=>UpdateActions();
            table.MouseDoubleClick+=(o,e)=>{
                var element=e.OriginalSource as DependencyObject;
                if(element==null)return;
                if(ItemsControl.ContainerFromElement(table,element) is DataGridRow row && row.Item is Row data && !loading)
                    CrashLog.Safe(()=>Edit(data.Task),"задачи: открыть");
            };
            var listHost=new Grid();
            listHost.Children.Add(table);
            empty=window.Text("Загрузка задач…",13,window.Muted);empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.VerticalAlignment=VerticalAlignment.Center;empty.IsHitTestVisible=false;empty.Margin=new Thickness(18);
            listHost.Children.Add(empty);root.Children.Add(listHost);
            window.SetBody(root);

            source.SelectionChanged+=(o,e)=>{
                if(!ready)return;
                S.Shared=source.SelectedIndex==1;S.Save();
                ready=false;filter.SelectedIndex=FilterIndex();ready=true;ReloadList();
            };
            filter.SelectionChanged+=(o,e)=>{
                if(!ready||filter.SelectedIndex<0)return;
                if(S.Shared)S.FilterShared=filter.SelectedIndex;else S.Filter=filter.SelectedIndex;
                S.Save();Fill();
            };
            search.TextChanged+=(o,e)=>{if(ready)Fill();};
            window.SizeChanged+=(o,e)=>AdjustColumns();
            window.SourceInitialized+=(o,e)=>LoadBounds();
            window.Closing+=(o,e)=>SaveBounds();
            window.Closed+=(o,e)=>{closed=true;generation++;Closed?.Invoke();};
            window.Activated+=(o,e)=>{
                if((DateTime.Now-lastActivated).TotalSeconds<5)return;
                lastActivated=DateTime.Now;app.RefreshContext();ReloadList();
            };
            window.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape&&!(Keyboard.FocusedElement is ComboBox c&&c.IsDropDownOpen)){e.Handled=true;window.Close();}};
            ready=true;AdjustColumns();UpdateActions();
        }

        DataGridTextColumn TextColumn(string title,string path,double weight,double min,bool wrap)
        {
            var col=FluentTable.TextColumn(window,title,path,weight,true,min);
            if(wrap)
            {
                var style=new Style(typeof(TextBlock),col.ElementStyle);
                style.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.None));
                style.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(7,5,7,5)));
                col.ElementStyle=style;
            }
            return col;
        }
        internal void Show(){window.Show();window.Activate();if(generation==0)ReloadList();}
        internal void Activate(){if(closed)return;if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();}
        internal void Close(){if(!closed)window.Close();}
        public void OnContextChanged(){if(!closed&&window.IsVisible)ReloadList();}
        int FilterIndex()=>Math.Max(0,Math.Min(Filters.Length-1,S.Shared?S.FilterShared:S.Filter));
        public void ReloadList()
        {
            if(closed)return;
            int gen=++generation;bool shared=S.Shared;string path=CurrentPath;
            loading=true;
            // Do not let a click operate on rows from a previous source or project.
            if(loadedShared!=shared||!string.Equals(loadedPath,path,StringComparison.OrdinalIgnoreCase))tasks.Clear();
            banner.Text="Загрузка задач…";banner.Foreground=window.Muted;Fill();
            app.RunBackground(()=>{
                var result=new List<TaskItem>();string problem=null;
                try{
                    if(shared&&!app.SharedReady())problem="Общие задачи недоступны. Проверьте общую папку и имя проекта в настройках.";
                    else result=TaskStore.Load(path);
                }catch(Exception ex){CrashLog.Write(ex,"задачи: загрузка списка");problem="Не удалось загрузить задачи. Обновите список или проверьте настройки.";}
                app.Post(()=>{
                    if(closed||gen!=generation)return;
                    if(S.Shared!=shared||!string.Equals(CurrentPath,path,StringComparison.OrdinalIgnoreCase)){ReloadList();return;}
                    tasks=result;loadedShared=shared;loadedPath=path;loading=false;
                    app.KnownUsers=Users().ToList();
                    var mine=tasks.Where(t=>TaskListQuery.Mine(t,shared,app.User)).ToList();
                    int over=mine.Count(t=>t.Overdue),today=mine.Count(t=>!t.Done&&t.DueDate?.Date==DateTime.Today);
                    banner.Text=problem??((shared?"Проект «"+app.ProjectName()+"»":"Личные задачи")+": просрочено "+over+", сегодня "+today+", открыто "+mine.Count(t=>!t.Done)+(shared?" (мои).":"."));
                    banner.Foreground=problem!=null||over>0?warning:window.Muted;Fill();
                });
            });
        }
        sealed class Row
        {
            internal TaskItem Task {get;}
            public string Title {get;}
            public string Due {get;}
            public string Assignee=>Task.Assignee;
            public string View=>Task.Link==null?"":(Task.Link.IsSheet?"Лист: ":"Вид: ")+Task.Link.ViewName;
            internal Row(TaskItem t)
            {
                Task=t;
                Title=(t.Done?"✓ ":t.Priority==3?"‼ ":t.Priority==2?"! ":"")+t.Title;
                if(t.Subtasks.Count>0)Title+="  ·  "+t.Subtasks.Count(x=>x.Done)+"/"+t.Subtasks.Count;
                Due=t.DueDate.HasValue?(t.Overdue?"⚠ ":"")+t.DueText()+(t.Reminders.Count>0&&!t.Done?" ⏰":""):"";
            }
        }
        void Fill()
        {
            if(!ready)return;
            var selected=(table.SelectedItem as Row)?.Task.Id;
            var rows=TaskListQuery.Filter(tasks,S.Shared,app.User,filter.SelectedIndex,search.Text,DateTime.Today).Select(t=>new Row(t)).ToList();
            table.ItemsSource=rows;
            if(selected!=null)table.SelectedItem=rows.FirstOrDefault(r=>r.Task.Id==selected);
            empty.Text=loading?"Загрузка задач…":"Нет задач по выбранному фильтру";
            empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
            table.IsEnabled=!loading;
            AdjustColumns();UpdateActions();
        }
        TaskItem Selected()=>!loading&&string.Equals(loadedPath,CurrentPath,StringComparison.OrdinalIgnoreCase)&&loadedShared==S.Shared?(table.SelectedItem as Row)?.Task:null;
        void UpdateActions()
        {
            var task=Selected();
            edit.IsEnabled=complete.IsEnabled=task!=null;go.IsEnabled=task?.Link!=null;
            complete.Content=task?.Done==true?"Вернуть в работу":"Выполнить";
        }
        void AdjustColumns()
        {
            if(table==null)return;
            double width=window.ActualWidth>0?window.ActualWidth:window.Width;
            table.Columns[2].Visibility=S.Shared&&width>=640?Visibility.Visible:Visibility.Collapsed;
            table.Columns[3].Visibility=width>=740?Visibility.Visible:Visibility.Collapsed;
        }
        void ToggleDone()
        {
            var t=Selected();if(t==null)return;
            var c=t.Clone();c.Done=!t.Done;c.DoneAt=c.Done?TaskItem.Now():"";c.Modified=TaskItem.Now();
            try{TaskStore.Save(loadedPath,new[]{c});app.TasksChanged();}
            catch(Exception ex){CrashLog.Write(ex,"задачи: сохранение");MessageBox.Show(window,"Не удалось сохранить задачу:\n"+ex.Message,window.Title);}
        }
        IEnumerable<string> Users()=>tasks.SelectMany(x=>new[]{x.Assignee,x.Author});
        void Edit(TaskItem t)
        {
            if(loading||loadedShared!=S.Shared||!string.Equals(loadedPath,CurrentPath,StringComparison.OrdinalIgnoreCase))return;
            app.OpenEditor(loadedPath,loadedShared,t,Users(),false,new WindowWrapper(new WindowInteropHelper(window).Handle));
        }
        public void NewTask(bool onCurrentView)
        {
            if(S.Shared&&(string.IsNullOrWhiteSpace(S.SharedFolder)||app.ProjectName().Length==0)){OpenSettings();return;}
            app.OpenEditor(CurrentPath,S.Shared,null,Users(),onCurrentView,new WindowWrapper(new WindowInteropHelper(window).Handle));
        }
        void OpenSettings()=>app.OpenSettings(new WindowWrapper(new WindowInteropHelper(window).Handle));

        // Preserve the existing physical-pixel bounds file, but never read or
        // apply legacy DockSide/DockWidth. No monitor-edge snapping.
        static string BoundsFile=>Path.Combine(TaskStore.Dir,"tasks_window.ini");
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
        void LoadBounds()
        {
            try{
                if(!File.Exists(BoundsFile))return;
                var p=File.ReadAllText(BoundsFile,Encoding.UTF8).Split(',');if(p.Length<4)return;
                var r=new Rectangle(int.Parse(p[0],CultureInfo.InvariantCulture),int.Parse(p[1],CultureInfo.InvariantCulture),int.Parse(p[2],CultureInfo.InvariantCulture),int.Parse(p[3],CultureInfo.InvariantCulture));
                if(r.Width<440||r.Height<430||!Screen.AllScreens.Any(s=>s.WorkingArea.IntersectsWith(r)))return;
                SetWindowPos(new WindowInteropHelper(window).Handle,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,0x0014);
            }catch{}
        }
        void SaveBounds()
        {
            try{
                if(window.WindowState!=WindowState.Normal||!TkWin.GetWindowRect(new WindowInteropHelper(window).Handle,out var r))return;
                Directory.CreateDirectory(TaskStore.Dir);
                File.WriteAllText(BoundsFile,string.Join(",",r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top),Encoding.UTF8);
            }catch{}
        }
    }
}
