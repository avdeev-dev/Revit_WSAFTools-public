using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WFAS.Update3.UI;

namespace WFAS.Update3.Wpf
{
    // Channel-free UI contract. All product operations and persistence stay in the host adapter.
    public sealed class Update3ViewState
    {
        public string Product { get; }
        public string Installed { get; }
        public string Available { get; }
        public string Status { get; }
        public string Storage { get; }
        public string LastChecked { get; }
        public string Previous { get; }
        public string Source { get; }
        public string Folder { get; }
        public string Versions { get; }
        public bool Busy { get; }
        public bool CanInstall { get; }
        public bool CanRollback { get; }
        public Update3ViewState(string product,string installed,string available,string status,string storage,string lastChecked,string previous,bool busy,bool canInstall,bool canRollback,string source="GitHub",string folder="",string versions="")
        {
            Product=product??"";Installed=installed??"—";Available=available??"—";Status=status??"";
            Storage=storage??"";LastChecked=lastChecked??"";Previous=previous??"—";
            Busy=busy;CanInstall=canInstall;CanRollback=canRollback;Source=source??"GitHub";Folder=folder??"";Versions=versions??"";
        }
    }

    public sealed class Update3Window : Window
    {
        readonly Func<Update3ViewState> read;
        readonly Action check,install,rollback;
        readonly Action<string,string> changeSource;
        readonly Func<bool> readDark;
        readonly Action<bool> saveDark;
        readonly DispatcherTimer refresh;
        readonly StackPanel sourceSection,versionSection,statusSection,hotHelp;
        readonly TextBlock title,product,installed,available,status,storage,lastChecked,previous,versions;
        readonly ComboBox source;
        readonly TextBox folder;
        readonly Button saveSource,checkButton,installButton,rollbackButton,themeButton;
        readonly ProgressBar progress;
        bool rendering,sourceDirty,dark;
        FluentPalette palette;

        static SolidColorBrush Brush(System.Drawing.Color c)=>new SolidColorBrush(System.Windows.Media.Color.FromArgb(c.A,c.R,c.G,c.B));
        static TextBlock Label(string value,double size,bool strong=false)=>new TextBlock{Text=value,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,7)};
        static Button MakeButton(string value)=>new Button{Content=value,MinHeight=36,Padding=new Thickness(14,6,14,6),Margin=new Thickness(0,0,8,8),FontSize=13,BorderThickness=new Thickness(1),HorizontalContentAlignment=HorizontalAlignment.Center};
        static Border Card(UIElement child)=>new Border{Child=child,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Padding=new Thickness(16),Margin=new Thickness(0,0,0,12)};
        public Update3Window(IntPtr owner,Func<Update3ViewState> read,Action check,Action install,Action rollback,Action<string,string> changeSource,Func<bool> readDarkTheme,Action<bool> saveDarkTheme)
        {
            this.read=read??throw new ArgumentNullException(nameof(read));this.check=check??throw new ArgumentNullException(nameof(check));
            this.install=install??throw new ArgumentNullException(nameof(install));this.rollback=rollback??throw new ArgumentNullException(nameof(rollback));
            this.changeSource=changeSource??throw new ArgumentNullException(nameof(changeSource));
            readDark=readDarkTheme??throw new ArgumentNullException(nameof(readDarkTheme));saveDark=saveDarkTheme??throw new ArgumentNullException(nameof(saveDarkTheme));
            dark=readDark();Title="Центр обновлений WFAS";Width=600;Height=690;MinWidth=420;MinHeight=360;
            WindowStartupLocation=owner==IntPtr.Zero?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            if(owner!=IntPtr.Zero)new WindowInteropHelper(this).Owner=owner;ShowInTaskbar=false;FontFamily=new System.Windows.Media.FontFamily("Segoe UI");
            var root=new StackPanel{Margin=new Thickness(22)};
            var header=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,16)};title=Label("Центр обновлений",24,true);
            themeButton=MakeButton("Тёмная тема");DockPanel.SetDock(themeButton,Dock.Right);header.Children.Add(themeButton);header.Children.Add(title);root.Children.Add(header);
            product=Label("",13);root.Children.Add(product);
            sourceSection=new StackPanel();sourceSection.Children.Add(Label("Источник обновлений",13,true));
            source=new ComboBox{MinHeight=36,Margin=new Thickness(0,0,0,8),ItemsSource=new[]{"GitHub","Папка"}};sourceSection.Children.Add(source);
            folder=new TextBox{MinHeight=34,MaxLength=1024,Margin=new Thickness(0,0,0,8)};sourceSection.Children.Add(folder);
            saveSource=MakeButton("Сохранить источник");sourceSection.Children.Add(saveSource);
            sourceSection.Children.Add(Label("Сотрудникам для сетевой папки достаточно прав чтения.",12));root.Children.Add(Card(sourceSection));
            versionSection=new StackPanel();versionSection.Children.Add(Label("Установленная версия",12));installed=Label("",22,true);versionSection.Children.Add(installed);
            versionSection.Children.Add(Label("Доступная версия",12));available=Label("",18,true);versionSection.Children.Add(available);
            versions=Label("",12);versionSection.Children.Add(versions);
            var actions=new WrapPanel();checkButton=MakeButton("Проверить");installButton=MakeButton("Установить обновление");
            actions.Children.Add(checkButton);actions.Children.Add(installButton);versionSection.Children.Add(actions);root.Children.Add(Card(versionSection));
            statusSection=new StackPanel();statusSection.Children.Add(Label("Состояние",13,true));
            progress=new ProgressBar{Height=4,IsIndeterminate=true,Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,10)};statusSection.Children.Add(progress);
            status=Label("",13);storage=Label("",12);lastChecked=Label("",12);previous=Label("",12);
            statusSection.Children.Add(status);statusSection.Children.Add(lastChecked);statusSection.Children.Add(storage);statusSection.Children.Add(previous);root.Children.Add(Card(statusSection));
            rollbackButton=MakeButton("Вернуться к предыдущей версии");root.Children.Add(rollbackButton);
            hotHelp=new StackPanel();
            hotHelp.Children.Add(Label("Что такое горячее обновление?",14,true));
            hotHelp.Children.Add(Label("Это переключение инженерных команд на новую совместимую версию ядра без перезапуска Revit. Уже запущенные фоновые службы могут оставаться на прежней версии до перезапуска.",12));
            hotHelp.Children.Add(Label("Когда запускается: нажмите «Проверить», затем «Установить обновление». После загрузки и проверки пакета закройте это окно. Плагин дождётся безопасного момента простоя Revit, когда его команды не выполняются и нет открытых мешающих окон или активной транзакции.",12));
            hotHelp.Children.Add(Label("Когда нужен перезапуск: если изменились загрузчик, зависимости или контракт ядра, либо проверка совместимости не пройдена, версия подготавливается к следующему запуску Revit. При изменении Bootstrap потребуется полный установочный пакет.",12));
            hotHelp.Children.Add(Label("Автоматическая проверка только ищет новые версии. Установка требует подтверждения пользователя. Закрытие окна обновлений не означает, что обновление уже применено: смотрите состояние и установленную версию.",12));
            root.Children.Add(Card(hotHelp));
            var close=MakeButton("Закрыть");close.HorizontalAlignment=HorizontalAlignment.Right;root.Children.Add(close);
            Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            source.SelectionChanged+=(s,e)=>{if(!rendering)sourceDirty=true;folder.Visibility=(source.SelectedItem as string)=="Папка"?Visibility.Visible:Visibility.Collapsed;};
            folder.TextChanged+=(s,e)=>{if(!rendering)sourceDirty=true;};
            saveSource.Click+=(s,e)=>Run(()=>{sourceDirty=false;changeSource((source.SelectedItem as string)=="Папка"?"Folder":"GitHub",folder.Text);});
            checkButton.Click+=(s,e)=>Run(check);
            installButton.Click+=(s,e)=>{if(MessageBox.Show(this,"Установить проверенное обновление?","WFAS Update",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Run(install);};
            rollbackButton.Click+=(s,e)=>{if(MessageBox.Show(this,"Вернуть предыдущую проверенную версию?","WFAS Update",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Run(rollback);};
            themeButton.Click+=(s,e)=>{bool next=!dark;try{saveDark(next);dark=next;ApplyTheme();Render();}catch(Exception){status.Text="Не удалось сохранить тему.";}};close.Click+=(s,e)=>Close();
            PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;Close();}};
            refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};refresh.Tick+=(s,e)=>Render();Closed+=(s,e)=>refresh.Stop();ApplyTheme();Render();refresh.Start();
        }
        void Run(Action action){try{action();Render();}catch(Exception){status.Text="Операция недоступна. Повторите проверку.";}}
        void ApplyTheme()
        {
            palette=FluentPaletteSource.Make(dark);Background=Brush(palette.Bg);
            foreach(var text in new[]{title,product,installed,available,status,storage,lastChecked,previous,versions})text.Foreground=Brush(palette.Text);
            foreach(var text in new[]{product,storage,lastChecked,previous,versions})text.Foreground=Brush(palette.Text2);
            foreach(var border in new[]{(Border)sourceSection.Parent,(Border)versionSection.Parent,(Border)statusSection.Parent,(Border)hotHelp.Parent}){border.Background=Brush(palette.Card);border.BorderBrush=Brush(palette.Border);}
            foreach(var button in new[]{saveSource,checkButton,installButton,rollbackButton,themeButton}){bool primary=button==installButton;button.Background=Brush(primary?palette.Accent:palette.Ctl);button.Foreground=Brush(primary?palette.OnAccent:palette.Text);button.BorderBrush=Brush(primary?palette.Accent:palette.CtlBorder);}
            foreach(var section in new[]{sourceSection,versionSection,statusSection,hotHelp})
                foreach(var child in section.Children)if(child is TextBlock label)label.Foreground=Brush(palette.Text);
            source.Background=folder.Background=Brush(palette.Ctl);source.Foreground=folder.Foreground=Brush(palette.Text);source.BorderBrush=folder.BorderBrush=Brush(palette.CtlBorder);
            themeButton.Content=dark?"Светлая тема":"Тёмная тема";
        }
        void Render()
        {
            try{var s=read();if(s==null)return;rendering=true;try{product.Text=s.Product+"  ·  Источник: "+(s.Source=="Folder"?"Папка":"GitHub");
                if(!sourceDirty){source.SelectedItem=s.Source=="Folder"?"Папка":"GitHub";folder.Text=s.Folder;}
                source.IsEnabled=folder.IsEnabled=saveSource.IsEnabled=!s.Busy;folder.Visibility=(source.SelectedItem as string)=="Папка"?Visibility.Visible:Visibility.Collapsed;
            }finally{rendering=false;}
            installed.Text=s.Installed;available.Text=s.Available;versions.Text=s.Versions;status.Text=s.Status;storage.Text=s.Storage;lastChecked.Text=s.LastChecked;previous.Text="Предыдущая версия: "+s.Previous;
            checkButton.IsEnabled=!s.Busy;installButton.IsEnabled=!s.Busy&&s.CanInstall;rollbackButton.IsEnabled=!s.Busy&&s.CanRollback;progress.Visibility=s.Busy?Visibility.Visible:Visibility.Collapsed;
            }catch(Exception){status.Text="Состояние временно недоступно.";installButton.IsEnabled=false;rollbackButton.IsEnabled=false;}
        }
    }
}