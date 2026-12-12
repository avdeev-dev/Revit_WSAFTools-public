using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shell;
using System.Windows.Markup;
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
        readonly Border frame;
        readonly DockPanel chrome;
        readonly ScrollViewer scroll;
        readonly TextBlock caption;
        readonly Button closeButton,captionClose,captionMin,captionMax;
        const string FluentTemplates=@"<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
 <Style TargetType=""{x:Type Button}"">
  <Setter Property=""Cursor"" Value=""Hand""/><Setter Property=""Template""><Setter.Value>
   <ControlTemplate TargetType=""{x:Type Button}"">
    <Border x:Name=""Frame"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""7"">
     <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
    </Border>
    <ControlTemplate.Triggers>
     <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Frame"" Property=""Opacity"" Value=""0.86""/></Trigger>
     <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""Frame"" Property=""Opacity"" Value=""0.72""/></Trigger>
     <Trigger Property=""IsKeyboardFocused"" Value=""True""><Setter TargetName=""Frame"" Property=""BorderBrush"" Value=""{DynamicResource WFASAccent}""/><Setter TargetName=""Frame"" Property=""BorderThickness"" Value=""2""/></Trigger>
     <Trigger Property=""IsEnabled"" Value=""False""><Setter TargetName=""Frame"" Property=""Background"" Value=""{DynamicResource WFASCtl}""/><Setter TargetName=""Frame"" Property=""BorderBrush"" Value=""{DynamicResource WFASBorder}""/><Setter Property=""Foreground"" Value=""{DynamicResource WFASMuted}""/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate>
  </Setter.Value></Setter>
 </Style>
 <Style TargetType=""{x:Type TextBox}"">
  <Setter Property=""Padding"" Value=""8,4""/><Setter Property=""VerticalContentAlignment"" Value=""Center""/>
  <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""{x:Type TextBox}"">
   <Border x:Name=""Frame"" CornerRadius=""7"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"">
    <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" Background=""Transparent""/>
   </Border>
   <ControlTemplate.Triggers><Trigger Property=""IsKeyboardFocusWithin"" Value=""True""><Setter TargetName=""Frame"" Property=""BorderBrush"" Value=""{DynamicResource WFASAccent}""/></Trigger><Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.65""/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType=""{x:Type ComboBoxItem}"">
  <Setter Property=""Foreground"" Value=""{DynamicResource WFASText}""/><Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""{x:Type ComboBoxItem}"">
   <Border x:Name=""Item"" Padding=""10,7"" Background=""Transparent"" CornerRadius=""5""><ContentPresenter/></Border>
   <ControlTemplate.Triggers><Trigger Property=""IsHighlighted"" Value=""True""><Setter TargetName=""Item"" Property=""Background"" Value=""{DynamicResource WFASHover}""/></Trigger><Trigger Property=""IsSelected"" Value=""True""><Setter TargetName=""Item"" Property=""Background"" Value=""{DynamicResource WFASSelected}""/><Setter Property=""Foreground"" Value=""{DynamicResource WFASSelectedText}""/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType=""{x:Type ComboBox}"">
  <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""{x:Type ComboBox}"">
   <Grid>
    <ToggleButton x:Name=""Toggle"" Focusable=""False"" ClickMode=""Press"" IsChecked=""{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" Foreground=""{TemplateBinding Foreground}"">
     <ToggleButton.Template><ControlTemplate TargetType=""{x:Type ToggleButton}""><Border x:Name=""Box"" CornerRadius=""7"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1""><Path Data=""M 0 0 L 4 4 L 8 0"" Stroke=""{TemplateBinding Foreground}"" StrokeThickness=""1.5"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,12,0""/></Border><ControlTemplate.Triggers><Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Box"" Property=""Background"" Value=""{DynamicResource WFASHover}""/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter IsHitTestVisible=""False"" Margin=""10,0,32,0"" VerticalAlignment=""Center"" Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""/>
    <Popup x:Name=""PART_Popup"" IsOpen=""{TemplateBinding IsDropDownOpen}"" Placement=""Bottom"" AllowsTransparency=""True"" Focusable=""False"">
     <Border Background=""{DynamicResource WFASCard}"" BorderBrush=""{DynamicResource WFASBorder}"" BorderThickness=""1"" CornerRadius=""7"" Padding=""3"" MinWidth=""{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}"">
      <ScrollViewer MaxHeight=""{TemplateBinding MaxDropDownHeight}"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled""><ItemsPresenter/></ScrollViewer>
     </Border>
    </Popup>
   </Grid>
   <ControlTemplate.Triggers><Trigger Property=""IsKeyboardFocusWithin"" Value=""True""><Setter TargetName=""Toggle"" Property=""BorderBrush"" Value=""{DynamicResource WFASAccent}""/></Trigger><Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.65""/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType=""{x:Type ScrollBar}"">
  <Setter Property=""Width"" Value=""12""/><Setter Property=""Background"" Value=""{DynamicResource WFASBg}""/><Setter Property=""Foreground"" Value=""{DynamicResource WFASBorder}""/>
  <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""{x:Type ScrollBar}"">
   <Border Background=""{TemplateBinding Background}"" Padding=""2""><Track x:Name=""PART_Track"" Orientation=""{TemplateBinding Orientation}"" Minimum=""{TemplateBinding Minimum}"" Maximum=""{TemplateBinding Maximum}"" ViewportSize=""{TemplateBinding ViewportSize}"" Value=""{Binding Value, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}"" IsDirectionReversed=""True"">
    <Track.DecreaseRepeatButton><RepeatButton x:Name=""Before"" Command=""ScrollBar.PageUpCommand"" Focusable=""False""><RepeatButton.Template><ControlTemplate TargetType=""{x:Type RepeatButton}""><Border Background=""Transparent""/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
    <Track.Thumb><Thumb x:Name=""Slider"" Background=""{TemplateBinding Foreground}"" MinHeight=""18""><Thumb.Template><ControlTemplate TargetType=""{x:Type Thumb}""><Border x:Name=""Shape"" Background=""{TemplateBinding Background}"" CornerRadius=""4""/><ControlTemplate.Triggers><Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Shape"" Property=""Background"" Value=""{DynamicResource WFASAccent}""/></Trigger><Trigger Property=""IsDragging"" Value=""True""><Setter TargetName=""Shape"" Property=""Background"" Value=""{DynamicResource WFASAccent}""/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    <Track.IncreaseRepeatButton><RepeatButton x:Name=""After"" Command=""ScrollBar.PageDownCommand"" Focusable=""False""><RepeatButton.Template><ControlTemplate TargetType=""{x:Type RepeatButton}""><Border Background=""Transparent""/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
   </Track></Border>
   <ControlTemplate.Triggers><Trigger Property=""Orientation"" Value=""Horizontal""><Setter TargetName=""PART_Track"" Property=""IsDirectionReversed"" Value=""False""/><Setter TargetName=""Before"" Property=""Command"" Value=""ScrollBar.PageLeftCommand""/><Setter TargetName=""After"" Property=""Command"" Value=""ScrollBar.PageRightCommand""/><Setter TargetName=""Slider"" Property=""MinHeight"" Value=""0""/><Setter TargetName=""Slider"" Property=""MinWidth"" Value=""18""/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
  <Style.Triggers><Trigger Property=""Orientation"" Value=""Horizontal""><Setter Property=""Width"" Value=""Auto""/><Setter Property=""Height"" Value=""12""/></Trigger></Style.Triggers>
 </Style>
 <Style x:Key=""WFASScroll"" TargetType=""{x:Type ScrollViewer}"">
  <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""{x:Type ScrollViewer}"">
   <Grid Background=""{TemplateBinding Background}""><Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
    <ScrollContentPresenter x:Name=""PART_ScrollContentPresenter"" Content=""{TemplateBinding Content}"" ContentTemplate=""{TemplateBinding ContentTemplate}"" CanContentScroll=""{TemplateBinding CanContentScroll}"" Margin=""{TemplateBinding Padding}""/>
    <ScrollBar x:Name=""PART_VerticalScrollBar"" Grid.Column=""1"" Orientation=""Vertical"" Maximum=""{TemplateBinding ScrollableHeight}"" ViewportSize=""{TemplateBinding ViewportHeight}"" Value=""{TemplateBinding VerticalOffset}"" Visibility=""{TemplateBinding ComputedVerticalScrollBarVisibility}""/>
   </Grid>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
</ResourceDictionary>";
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
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
            WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=38,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
            if(!SystemParameters.HighContrast)Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(FluentTemplates));
            var shell=new DockPanel{LastChildFill=true};
            frame=new Border{Child=shell,BorderThickness=new Thickness(1)};
            chrome=new DockPanel{Height=38,LastChildFill=true};
            DockPanel.SetDock(chrome,Dock.Top);shell.Children.Add(chrome);
            var captionButtons=new StackPanel{Orientation=Orientation.Horizontal};
            DockPanel.SetDock(captionButtons,Dock.Right);chrome.Children.Add(captionButtons);
            Button Caption(string glyph,string tip,Action click)
            {
                var b=MakeButton(glyph);b.Width=42;b.MinHeight=30;b.Height=32;b.Padding=new Thickness(0);b.Margin=new Thickness(0,2,2,2);
                b.ToolTip=tip;System.Windows.Automation.AutomationProperties.SetName(b,tip);
                WindowChrome.SetIsHitTestVisibleInChrome(b,true);b.Click+=(sender,args)=>click();captionButtons.Children.Add(b);return b;
            }
            captionMin=Caption("—","Свернуть",()=>SystemCommands.MinimizeWindow(this));
            captionMax=Caption("□","Развернуть или восстановить",()=>{if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);});
            StateChanged+=(sender,args)=>captionMax.Content=WindowState==WindowState.Maximized?"❐":"□";
            captionClose=Caption("×","Закрыть",()=>Close());
            caption=Label(Title,14,true);caption.Margin=new Thickness(12,0,8,0);caption.VerticalAlignment=VerticalAlignment.Center;caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;
            chrome.Children.Add(caption);
            closeButton=MakeButton("Закрыть");closeButton.HorizontalAlignment=HorizontalAlignment.Right;closeButton.Margin=new Thickness(0,8,16,10);
            DockPanel.SetDock(closeButton,Dock.Bottom);shell.Children.Add(closeButton);
            var root=new StackPanel{Margin=new Thickness(16,14,10,4)};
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
            scroll=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
            if(!SystemParameters.HighContrast)scroll.Style=(Style)FindResource("WFASScroll");
            shell.Children.Add(scroll);Content=frame;
            source.SelectionChanged+=(s,e)=>{if(!rendering)sourceDirty=true;folder.Visibility=(source.SelectedItem as string)=="Папка"?Visibility.Visible:Visibility.Collapsed;};
            folder.TextChanged+=(s,e)=>{if(!rendering)sourceDirty=true;};
            saveSource.Click+=(s,e)=>Run(()=>{sourceDirty=false;changeSource((source.SelectedItem as string)=="Папка"?"Folder":"GitHub",folder.Text);});
            checkButton.Click+=(s,e)=>Run(check);
            installButton.Click+=(s,e)=>{if(MessageBox.Show(this,"Установить проверенное обновление?","WFAS Update",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Run(install);};
            rollbackButton.Click+=(s,e)=>{if(MessageBox.Show(this,"Вернуть предыдущую проверенную версию?","WFAS Update",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Run(rollback);};
            themeButton.Click+=(s,e)=>{bool next=!dark;try{saveDark(next);dark=next;ApplyTheme();Render();}catch(Exception){status.Text="Не удалось сохранить тему.";}};closeButton.Click+=(s,e)=>Close();
            PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;Close();}};
            refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};refresh.Tick+=(s,e)=>Render();Closed+=(s,e)=>refresh.Stop();ApplyTheme();Render();refresh.Start();
        }
        void Run(Action action){try{action();Render();}catch(Exception){status.Text="Операция недоступна. Повторите проверку.";}}
        void ApplyTheme()
        {
            palette=FluentPaletteSource.Make(dark);
            bool hc=SystemParameters.HighContrast;
            Brush bg=hc?SystemColors.WindowBrush:Brush(palette.Bg),card=hc?SystemColors.WindowBrush:Brush(palette.Card),
                ink=hc?SystemColors.WindowTextBrush:Brush(palette.Text),muted=hc?SystemColors.WindowTextBrush:Brush(palette.Text2),
                borderBrush=hc?SystemColors.WindowTextBrush:Brush(palette.Border),ctl=hc?SystemColors.ControlBrush:Brush(palette.Ctl),
                ctlBorder=hc?SystemColors.WindowTextBrush:Brush(palette.CtlBorder),accent=hc?SystemColors.HighlightBrush:Brush(palette.Accent),
                onAccent=hc?SystemColors.HighlightTextBrush:Brush(palette.OnAccent);
            Resources["WFASBg"]=bg;Resources["WFASCard"]=card;Resources["WFASText"]=ink;Resources["WFASMuted"]=muted;
            Resources["WFASBorder"]=borderBrush;Resources["WFASCtl"]=ctl;Resources["WFASAccent"]=accent;
            Resources["WFASHover"]=hc?SystemColors.HighlightBrush:Brush(palette.CtlHover);
            Resources["WFASSelected"]=hc?SystemColors.HighlightBrush:Brush(palette.Sel);
            Resources["WFASSelectedText"]=hc?SystemColors.HighlightTextBrush:Brush(palette.SelText);
            Background=frame.Background=scroll.Background=bg;Foreground=ink;frame.BorderBrush=borderBrush;chrome.Background=card;
            foreach(var text in new[]{caption,title,product,installed,available,status,storage,lastChecked,previous,versions})text.Foreground=ink;
            foreach(var section in new[]{sourceSection,versionSection,statusSection,hotHelp})
            {
                var panel=(Border)section.Parent;panel.Background=card;panel.BorderBrush=borderBrush;
                foreach(var child in section.Children)if(child is TextBlock label)label.Foreground=ink;
            }
            foreach(var text in new[]{product,storage,lastChecked,previous,versions})text.Foreground=muted;
            foreach(var button in new[]{saveSource,checkButton,installButton,rollbackButton,themeButton,closeButton,captionMin,captionMax,captionClose})
            {
                bool primary=button==installButton;button.Background=primary?accent:ctl;button.Foreground=primary?onAccent:ink;button.BorderBrush=primary?accent:ctlBorder;
            }
            source.Background=folder.Background=ctl;source.Foreground=folder.Foreground=folder.CaretBrush=ink;source.BorderBrush=folder.BorderBrush=ctlBorder;
            source.BorderThickness=folder.BorderThickness=new Thickness(1);folder.SelectionBrush=accent;
            progress.Background=ctl;progress.Foreground=accent;progress.BorderBrush=borderBrush;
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