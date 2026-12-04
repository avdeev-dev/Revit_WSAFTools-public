using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WFAS.Update.Wpf
{
    // UI-only contract. No Revit API, networking, disk IO or activation in this view.
    public sealed class UpdateViewState
    {
        public string Product { get; }
        public string Installed { get; }
        public string Channel { get; }
        public string Available { get; }
        public string Status { get; }
        public string Storage { get; }
        public string LastChecked { get; }
        public bool Busy { get; }
        public bool CanInstall { get; }
        public bool CanRollback { get; }
        public string InstalledChannel { get; }
        public bool CanChangeChannel { get; }
        public UpdateViewState(string product,string installed,string channel,string available,string status,string storage,
            string lastChecked,bool busy,bool canInstall,bool canRollback,string installedChannel=null,bool canChangeChannel=true)
        {
            Product=product;Installed=installed;Channel=channel;Available=available;Status=status;Storage=storage;
            LastChecked=lastChecked;Busy=busy;CanInstall=canInstall;CanRollback=canRollback;
            InstalledChannel=installedChannel??channel;CanChangeChannel=canChangeChannel;
        }
    }

    public sealed class UpdateWindow : Window
    {
        readonly Func<UpdateViewState> read;
        readonly Action check,install,rollback;
        readonly DispatcherTimer refresh;
        readonly TextBlock installed,available,status,storage,lastChecked,channel;
        readonly Button checkButton,installButton,rollbackButton;
        readonly ProgressBar progress;
        readonly ComboBox channelSelector;
        readonly Action<string> changeChannel;
        bool rendering;
        static Brush BrushFrom(string value)=>(Brush)new BrushConverter().ConvertFromString(value);
        static readonly Brush Ink=BrushFrom("#17202D"),Muted=BrushFrom("#536174"),Accent=BrushFrom("#1766CC");
        static TextBlock Text(string value,double size,Brush color)
            =>new TextBlock{Text=value,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
        static Button ButtonFor(string label,bool primary=false)
            =>new Button{Content=label,MinHeight=36,Padding=new Thickness(14,6,14,6),Margin=new Thickness(0,0,8,8),
                Background=primary?Accent:BrushFrom("#FFFFFF"),Foreground=primary?Brushes.White:Ink,
                BorderBrush=primary?Accent:BrushFrom("#CBD3DF"),BorderThickness=new Thickness(1),FontSize=13};
        static Border Section(UIElement child)=>new Border{Child=child,Background=Brushes.White,BorderBrush=BrushFrom("#E0E5EC"),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(16),Margin=new Thickness(0,0,0,12)};
        public UpdateWindow(IntPtr owner,Func<UpdateViewState> read,Action check,Action install,Action rollback,Action<string> changeChannel=null)
        {
            this.read=read??throw new ArgumentNullException(nameof(read));
            this.check=check??throw new ArgumentNullException(nameof(check));
            this.install=install??throw new ArgumentNullException(nameof(install));
            this.rollback=rollback??throw new ArgumentNullException(nameof(rollback));this.changeChannel=changeChannel;
            Title="Центр обновлений WFAS";Width=620;Height=590;MinWidth=400;MinHeight=320;
            WindowStartupLocation=owner==IntPtr.Zero?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            if(owner!=IntPtr.Zero)new WindowInteropHelper(this).Owner=owner;
            ShowInTaskbar=false;Background=BrushFrom("#F5F7FA");FontFamily=new FontFamily("Segoe UI");
            var root=new StackPanel{Margin=new Thickness(24)};
            var header=Text("Центр обновлений",26,Ink);header.FontWeight=FontWeights.SemiBold;root.Children.Add(header);
                        channel=Text("",13,Muted);root.Children.Add(channel);
            var preferences=new StackPanel();
            preferences.Children.Add(Text("Канал обновлений",13,Muted));
            channelSelector=new ComboBox{MinHeight=36,Margin=new Thickness(0,0,0,8),ItemsSource=new[]{"Stable","Alpha"}};
            preferences.Children.Add(channelSelector);
            preferences.Children.Add(Text("Stable — стабильные версии. Alpha — предварительные версии. Смена канала применяется после подтверждения установки и перезапуска Revit.",12,Muted));
            root.Children.Add(Section(preferences));
            var versions=new StackPanel();
            versions.Children.Add(Text("Установленная версия",12,Muted));
            installed=Text("",22,Ink);installed.FontWeight=FontWeights.SemiBold;versions.Children.Add(installed);
            versions.Children.Add(Text("Доступное обновление",12,Muted));
            available=Text("",18,Ink);versions.Children.Add(available);
            var actions=new WrapPanel();
            checkButton=ButtonFor("Проверить");installButton=ButtonFor("Установить",true);
            actions.Children.Add(checkButton);actions.Children.Add(installButton);versions.Children.Add(actions);
            root.Children.Add(Section(versions));
            var details=new StackPanel();
            details.Children.Add(Text("Состояние",14,Ink));
            progress=new ProgressBar{Height=4,IsIndeterminate=true,Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,10)};
            details.Children.Add(progress);
            status=Text("",14,Ink);details.Children.Add(status);
            lastChecked=Text("",12,Muted);details.Children.Add(lastChecked);
            storage=Text("",13,Muted);details.Children.Add(storage);
            root.Children.Add(Section(details));
            rollbackButton=ButtonFor("Вернуться к предыдущей версии");root.Children.Add(rollbackButton);
            root.Children.Add(Text("Обновления применяются в безопасный момент или при следующем запуске Revit. Закройте окно для горячей активации.",12,Muted));
            var close=ButtonFor("Закрыть");close.HorizontalAlignment=HorizontalAlignment.Right;root.Children.Add(close);
            Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            channelSelector.SelectionChanged+=(s,e)=>{
                if(!rendering&&this.changeChannel!=null&&channelSelector.SelectedItem is string selected)
                    Run(()=>this.changeChannel(selected));
            };
            checkButton.Click+=(s,e)=>Run(this.check);
            installButton.Click+=(s,e)=>{
                var state=this.read();
                if(state.InstalledChannel!=state.Channel&&MessageBox.Show(this,
                    "Перейти на "+state.Channel+"? Возможна установка более ранней версии. Потребуется перезапуск Revit.",
                    "Смена канала",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                Run(this.install);
            };
            rollbackButton.Click+=(s,e)=>{
                if(MessageBox.Show(this,"Вернуть предыдущую проверенную версию?","Откат",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Run(this.rollback);
            };
            close.Click+=(s,e)=>Close();
            PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;Close();}};
            refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
            refresh.Tick+=(s,e)=>Render();Closed+=(s,e)=>refresh.Stop();
            Render();refresh.Start();
        }
        void Run(Action action){try{action();Render();}catch(Exception){status.Text="Операция недоступна. Повторите проверку.";}}
        void Render()
        {
            try{
                var s=read();if(s==null)return;
                channel.Text=s.Product+"  ·  Установлен: "+s.InstalledChannel+"  ·  GitHub";
                rendering=true;try{channelSelector.SelectedItem=s.Channel;channelSelector.IsEnabled=changeChannel!=null&&!s.Busy&&s.CanChangeChannel;}finally{rendering=false;}
                installed.Text=s.Installed;available.Text=s.Available;status.Text=s.Status;
                storage.Text=s.Storage;lastChecked.Text=s.LastChecked;
                checkButton.IsEnabled=!s.Busy;installButton.IsEnabled=!s.Busy&&s.CanInstall;
                rollbackButton.IsEnabled=!s.Busy&&s.CanRollback;
                progress.Visibility=s.Busy?Visibility.Visible:Visibility.Collapsed;
            }catch(Exception){status.Text="Состояние временно недоступно.";installButton.IsEnabled=false;rollbackButton.IsEnabled=false;}
        }
    }
}
