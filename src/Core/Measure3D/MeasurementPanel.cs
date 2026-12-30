using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    internal sealed class MeasurementLinkChoice
    {
        internal string Id, Caption;
        internal string[] Worksets=Array.Empty<string>();
        internal bool IsArchitecture,IsStructural;
    }
    // Native modeless dialog's WPF content: only detached choices and values.
    internal sealed class MeasurementPanel:DockPanel
    {
        readonly FluentDialog window;
        readonly FluentChoice modes;
        readonly StackPanel options,pointOptions,dimensionOptions,elementOptions,floorOptions;
        readonly ComboBox links,worksets,directions,normalSide,dimensionDirection;
        readonly TextBox search;
        readonly CheckBox free,structural,insulation,whole,pickLinked,keepLocalPlane,dimensionAxes;
        readonly Button begin,clear,refresh,save,resetSource;
        readonly TextBlock title,details,status,guide,sourceHint;
        readonly Action<MeasurementOptions> submit;
        readonly Action<MeasurementPreferences> savePreferences;
        readonly bool[] linkModes={true,true,true};
        MeasurementLinkChoice[] available=Array.Empty<MeasurementLinkChoice>();
        int mode;bool busy,ready;
        internal bool SavedFloorUnavailable{get;private set;}
        internal bool CanMeasureFloor=>!SavedFloorUnavailable&&(ExplicitLink()!=null||Automatic().Length>0)&&ValidSearch(out _);
        internal MeasurementPanel(FluentDialog d,Action<MeasurementOptions> submit,Action clearMeasurement,Action refreshLinks,Action close,Action onModeChanged=null,Action<MeasurementPreferences> savePreferences=null)
        {
            window=d;this.submit=submit;this.savePreferences=savePreferences;LastChildFill=true;
            var top=new StackPanel();
            modes=new FluentChoice(d,new[]{"Две точки","Размеры","Высота АР / КР"},0);top.Children.Add(modes);
            guide=d.Text("Укажите две точки на поверхностях в 3D-виде.",12,d.Muted);guide.Margin=new Thickness(4);top.Children.Add(guide);
            options=new StackPanel();pointOptions=new StackPanel();dimensionOptions=new StackPanel();elementOptions=new StackPanel();floorOptions=new StackPanel();
            free=d.Check("Свободное измерение (без ортогональности)",false);pointOptions.Children.Add(free);
            Label(pointOptions,"К какой поверхности перпендикуляр");
            normalSide=FluentTable.Combo(d,new[]{"Автоматически (обе поверхности)","Ко второй опоре"});normalSide.SelectedIndex=0;pointOptions.Children.Add(normalSide);
            Label(pointOptions,"Ограничение направления");
            directions=FluentTable.Combo(d,new[]{"Авто (точный перпендикуляр)","Только горизонтальный","Только вертикальный Z","Только по X","Только по Y"});directions.SelectedIndex=0;
            pointOptions.Children.Add(directions);free.Checked+=(s,e)=>{directions.IsEnabled=false;normalSide.IsEnabled=false;};free.Unchecked+=(s,e)=>{directions.IsEnabled=true;normalSide.IsEnabled=true;};options.Children.Add(pointOptions);
            Label(dimensionOptions,"Направление размера");
            dimensionDirection=FluentTable.Combo(d,new[]{"Горизонтальный размер","Вертикальный размер"});dimensionDirection.SelectedIndex=0;
            dimensionOptions.Children.Add(dimensionDirection);
            dimensionAxes=d.Check("Размер по осям прямых труб/воздуховодов (при наличии ссылок)",false);dimensionOptions.Children.Add(dimensionAxes);
            keepLocalPlane=d.Check("Разрешить сохранить локальную рабочую плоскость, если Revit требует",false);dimensionOptions.Children.Add(keepLocalPlane);
            options.Children.Add(dimensionOptions);
            pickLinked=d.Check("Выбирать также элементы из связей",true);elementOptions.Children.Add(pickLinked);options.Children.Add(elementOptions);
            insulation=d.Check("Учитывать изоляцию",true);floorOptions.Children.Add(insulation);
            structural=d.Check("КР — измерять до верхней поверхности плиты",false);floorOptions.Children.Add(structural);
            Label(floorOptions,"Источник пола (авто по имени или конкретный экземпляр)");links=FluentTable.Combo(d,new[]{"Авто: все связи АР"});links.SelectedIndex=0;floorOptions.Children.Add(links);
            sourceHint=d.Text("",12,d.Muted);sourceHint.Margin=new Thickness(4,2,4,4);floorOptions.Children.Add(sourceHint);
            resetSource=d.MakeButton("Сбросить источник на авто");resetSource.HorizontalAlignment=HorizontalAlignment.Left;resetSource.Visibility=Visibility.Collapsed;
            resetSource.Click+=(s,e)=>{SavedFloorUnavailable=false;PopulateLinks(null,null);status.Text="Источник сброшен. Сохраните настройки.";};floorOptions.Children.Add(resetSource);
            Label(floorOptions,"Рабочий набор (необязательно; для чистого пола АР — рекомендуется)");worksets=FluentTable.Combo(d,new[]{"Все рабочие наборы"});worksets.SelectedIndex=0;floorOptions.Children.Add(worksets);
            var row=new StackPanel();Label(row,"Максимальная глубина поиска пола, мм");search=d.Edit("4500",7);row.Children.Add(search);floorOptions.Children.Add(row);
            whole=d.Check("Минимум по выборке точек элемента (оценка)",false);floorOptions.Children.Add(whole);
            options.Children.Add(floorOptions);top.Children.Add(options);
            var topCard=d.ScrollSection(d.Panel(top),this,.56);SetDock(topCard,Dock.Top);Children.Add(topCard);
            var footer=new StackPanel();status=d.Text("",12,d.Muted);status.Margin=new Thickness(4);footer.Children.Add(status);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            begin=d.MakeButton("Измерить",true);clear=d.MakeButton("Очистить");clear.ToolTip="Удаляет только временные замеры, не штатные размеры Revit.";refresh=d.MakeButton("Обновить связи");save=d.MakeButton("Сохранить настройки");save.ToolTip="Сохранить параметры для быстрых кнопок мультиленты и следующих измерений.";save.Visibility=savePreferences==null?Visibility.Collapsed:Visibility.Visible;var closeButton=d.MakeButton("Закрыть");
            foreach(var b in new[]{begin,clear,refresh,save,closeButton})actions.Children.Add(b);
            begin.Click+=(s,e)=>Start();clear.Click+=(s,e)=>clearMeasurement();refresh.Click+=(s,e)=>refreshLinks();save.Click+=(s,e)=>Save();closeButton.Click+=(s,e)=>close();
            footer.Children.Add(actions);SetDock(footer,Dock.Bottom);Children.Add(footer);
            var report=new StackPanel();title=d.Text("Нет измерений",19,d.Ink);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(4,4,4,6);report.Children.Add(title);
            details=d.Text("Временные замеры не изменяют модель. В режиме «Размеры» штатный размер Revit создаётся только при подтверждённых опорных ссылках.",13,d.Muted);details.Margin=new Thickness(4);report.Children.Add(details);
            var copy=d.MakeButton("Копировать результат");copy.HorizontalAlignment=HorizontalAlignment.Left;copy.Click+=(s,e)=>CopyResult(copy);report.Children.Add(copy);
            Children.Add(d.Scroll(d.Panel(report)));
            modes.Changed+=i=>{
                if(i==mode)return;
                linkModes[mode]=pickLinked.IsChecked==true;mode=i;pickLinked.IsChecked=linkModes[mode];UpdateMode();
                if(ready){ClearResult();status.Text="";onModeChanged?.Invoke();}
            };links.SelectionChanged+=(s,e)=>{if(ready){SavedFloorUnavailable=false;SelectLink();}};worksets.SelectionChanged+=(s,e)=>{if(ready){SavedFloorUnavailable=false;UpdateButtons();}};search.TextChanged+=(s,e)=>UpdateButtons();
            structural.Checked+=(s,e)=>ResetRole();structural.Unchecked+=(s,e)=>ResetRole();
            ready=true;UpdateMode();UpdateSourceHint();
        }
        // The system clipboard can be locked briefly by another process.
        // Retry only that specific contention error, on the WPF dispatcher,
        // without blocking Revit or copying a superseded result.
        async void CopyResult(Button button)
        {
            string snapshot=title.Text+"\n"+details.Text;
            button.IsEnabled=false;
            try
            {
                for(int attempt=0;attempt<3;attempt++)
                {
                    if(!window.IsVisible||busy||snapshot!=title.Text+"\n"+details.Text)return;
                    try{Clipboard.SetText(snapshot);status.Text="Результат скопирован.";return;}
                    catch(System.Runtime.InteropServices.ExternalException ex) when(ex.HResult==unchecked((int)0x800401D0))
                    {
                        if(attempt==2){status.Text="Буфер обмена занят. Повторите копирование.";return;}
                        await System.Threading.Tasks.Task.Delay(100*(attempt+1));
                    }
                }
            }
            catch(Exception ex){if(window.IsVisible)status.Text="Не удалось скопировать: "+ex.Message;}
            finally{button.IsEnabled=true;}
        }
        void Label(Panel container,string value){var t=window.Text(value,12,window.Muted);t.Margin=new Thickness(4,3,4,2);container.Children.Add(t);}
        void UpdateMode()
        {
            pointOptions.Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
            dimensionOptions.Visibility=mode==1?Visibility.Visible:Visibility.Collapsed;
            elementOptions.Visibility=Visibility.Visible;
            floorOptions.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
            refresh.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
            guide.Text=mode==0?"Выберите два физических элемента в любом порядке. Уровни, оси, опорные плоскости и аннотации не выбираются. «Авто» ищет реальный просвет между трубой/воздуховодом и плоскостью. Остальные направления — строгие. Свободный режим измеряет две точки.":mode==1?"Укажите две опорные грани/линии или точки рядом с элементами. Размер будет размещён локально, в выбранном направлении. При поддерживаемой привязке создаётся штатный размер Revit на локальной плоскости; иначе показывается временный размер.":"Укажите точку на элементе. Измеряется вертикальный просвет до верхней поверхности пола АР или плиты КР ниже элемента.";
            begin.Content=mode==0?"Выбрать две точки":mode==1?"Поставить размер":"Измерить высоту";UpdateButtons();
        }
        bool Structural=>structural.IsChecked==true;
        MeasurementLinkChoice[] Automatic()=>available.Where(x=>Structural?x.IsStructural:x.IsArchitecture).ToArray();
        MeasurementLinkChoice ExplicitLink()=>links.SelectedIndex>0&&links.SelectedIndex<=available.Length?available[links.SelectedIndex-1]:null;
        string AutoCaption()=>Structural?"Авто: все связи КР":"Авто: все связи АР";
        internal void SetLinks(MeasurementLinkChoice[] values)
        {
            string previous=ExplicitLink()?.Id;
            string previousWorkset=worksets.SelectedItem as string;
            available=values??Array.Empty<MeasurementLinkChoice>();
            PopulateLinks(previous,previousWorkset);
            if((previous!=null&&ExplicitLink()?.Id!=previous)||(previousWorkset!=null&&previousWorkset!="Все рабочие наборы"&&!Equals(worksets.SelectedItem,previousWorkset)))
            {SavedFloorUnavailable=true;UpdateSourceHint();UpdateButtons();}
        }
        void ResetRole(){if(ready){SavedFloorUnavailable=false;PopulateLinks(null,null);}}
        void PopulateLinks(string previous,string previousWorkset)
        {
            ready=false;try
            {
                links.ItemsSource=null;links.Items.Clear();links.Items.Add(AutoCaption());foreach(var v in available)links.Items.Add(v.Caption);
                int next=Array.FindIndex(available,x=>x.Id==previous);
                links.SelectedIndex=next+1;
                PopulateWorksets(previousWorkset);UpdateSourceHint();
            }
            finally{ready=true;}UpdateButtons();
        }
        void SelectLink(){PopulateWorksets(null);UpdateSourceHint();UpdateButtons();}
        void UpdateSourceHint()
        {
            if(SavedFloorUnavailable){sourceHint.Text="Сохранённая связь или рабочий набор отсутствует. Выберите новый источник или сбросьте на авто.";return;}
            var selected=ExplicitLink();
            if(selected!=null){sourceHint.Text="Вручную: "+selected.Caption;return;}
            int count=Automatic().Length;
            sourceHint.Text=count==0?"Нет подходящих загруженных связей. Выберите источник вручную.":$"Авто: подходящих загруженных экземпляров — {count}. Будет найден ближайший подтверждённый верх поверхности, с указанием источника.";
        }
        void PopulateWorksets(string previous)
        {
            worksets.ItemsSource=null;worksets.Items.Clear();worksets.Items.Add("Все рабочие наборы");
            var selected=ExplicitLink();
            var sources=selected==null?Automatic():new[]{selected};
            foreach(var ws in sources.SelectMany(x=>x.Worksets).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase))worksets.Items.Add(ws);
            worksets.SelectedIndex=previous!=null&&worksets.Items.Contains(previous)?worksets.Items.IndexOf(previous):0;
        }
        bool ValidSearch(out double mm)=>double.TryParse(search.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out mm)&&MeasurementMath.Finite(mm)&&mm>=100&&mm<=30000;
        void UpdateButtons()
        {
            if(!ready)return;
            bool valid=mode!=2||CanMeasureFloor;
            begin.IsEnabled=!busy&&valid;refresh.IsEnabled=clear.IsEnabled=save.IsEnabled=resetSource.IsEnabled=!busy;resetSource.Visibility=SavedFloorUnavailable?Visibility.Visible:Visibility.Collapsed;modes.IsEnabled=options.IsEnabled=!busy;
            begin.ToolTip=valid?"Начать в активном 3D-виде":"Нужна подходящая или вручную выбранная связь и глубина от 100 до 30 000 мм";
        }
        MeasurementDirection PointDirection()=>free.IsChecked==true?MeasurementDirection.Spatial:directions.SelectedIndex==1?MeasurementDirection.Horizontal:
            directions.SelectedIndex==2?MeasurementDirection.Vertical:directions.SelectedIndex==3?MeasurementDirection.X:
            directions.SelectedIndex==4?MeasurementDirection.Y:MeasurementDirection.Auto;
        internal void SelectMode(int value){if(value>=0&&value<=2&&mode!=value)modes.Select(value);}
        internal void ApplyPreferences(MeasurementPreferences p)
        {
            if(p==null)return;
            ready=false;
            try
            {
                linkModes[0]=p.PointsLinks;linkModes[1]=p.DimensionLinks;linkModes[2]=p.FloorLinks;pickLinked.IsChecked=linkModes[mode];
                free.IsChecked=p.PointDirection==MeasurementDirection.Spatial;
                directions.SelectedIndex=p.PointDirection==MeasurementDirection.Horizontal?1:p.PointDirection==MeasurementDirection.Vertical?2:p.PointDirection==MeasurementDirection.X?3:p.PointDirection==MeasurementDirection.Y?4:0;
                directions.IsEnabled=normalSide.IsEnabled=free.IsChecked!=true;normalSide.SelectedIndex=p.PerpendicularFromFirst?0:1;
                dimensionDirection.SelectedIndex=p.DimensionVertical?1:0;keepLocalPlane.IsChecked=p.DimensionKeepLocalPlane;dimensionAxes.IsChecked=p.DimensionAxes;
                structural.IsChecked=p.Structural;whole.IsChecked=p.Whole;insulation.IsChecked=p.Insulation;
                search.Text=p.SearchMm.ToString("0.###",CultureInfo.GetCultureInfo("ru-RU"));
                SavedFloorUnavailable=false;PopulateLinks(p.LinkId,p.FloorWorkset);
                SavedFloorUnavailable=(!string.IsNullOrEmpty(p.LinkId)&&ExplicitLink()?.Id!=p.LinkId)||
                    (!string.IsNullOrEmpty(p.FloorWorkset)&&!Equals(worksets.SelectedItem,p.FloorWorkset));
                if(SavedFloorUnavailable)
                {
                    sourceHint.Text="Сохранённая связь или рабочий набор отсутствует. Выберите новый источник и сохраните настройки; автоматическая подмена не выполняется.";
                    if(mode==2)status.Text=sourceHint.Text;
                }
            }
            finally{ready=true;}UpdateButtons();
        }
        internal MeasurementPreferences SnapshotPreferences()
        {
            if(!ValidSearch(out double mm))throw new FormatException("Глубина поиска должна быть от 100 до 30 000 мм.");
            if(SavedFloorUnavailable)throw new InvalidOperationException("Сохранённый источник пола недоступен. Выберите связь или рабочий набор заново.");
            linkModes[mode]=pickLinked.IsChecked==true;
            return new MeasurementPreferences{PointDirection=PointDirection(),PerpendicularFromFirst=normalSide.SelectedIndex==0,PointsLinks=linkModes[0],DimensionLinks=linkModes[1],FloorLinks=linkModes[2],
                DimensionVertical=dimensionDirection.SelectedIndex==1,DimensionKeepLocalPlane=keepLocalPlane.IsChecked==true,DimensionAxes=dimensionAxes.IsChecked==true,
                Structural=Structural,Whole=whole.IsChecked==true,Insulation=insulation.IsChecked==true,SearchMm=mm,
                LinkId=ExplicitLink()?.Id??"",FloorWorkset=worksets.SelectedIndex>0?worksets.SelectedItem as string:""};
        }
        void Save()
        {
            if(busy||savePreferences==null)return;
            try{savePreferences(SnapshotPreferences());status.Text="Настройки сохранены для быстрых кнопок мультиленты.";}
            catch(Exception ex){status.Text="Настройки не сохранены: "+ex.Message;}
        }
        void Start()
        {
            if(busy||!begin.IsEnabled)return;
            var request=new MeasurementOptions{Mode=mode,Direction=PointDirection(),PerpendicularFromFirst=normalSide.SelectedIndex==0,IncludeInsulation=insulation.IsChecked==true,Whole=whole.IsChecked==true,PickLinked=pickLinked.IsChecked==true,Structural=Structural,DimensionVertical=dimensionDirection.SelectedIndex==1,DimensionKeepLocalPlane=keepLocalPlane.IsChecked==true,DimensionAxes=dimensionAxes.IsChecked==true};
            if(mode==2)
            {
                if(SavedFloorUnavailable||!ValidSearch(out double mm)||(ExplicitLink()==null&&Automatic().Length==0)){status.Text="Нужна подходящая или вручную выбранная связь и глубина от 100 до 30 000 мм.";return;}
                request.LinkId=ExplicitLink()?.Id;request.FloorWorkset=worksets.SelectedIndex>0?worksets.SelectedItem as string:"";request.SearchMm=mm;
            }
            submit(request);
        }
        internal void SetBusy(bool value){busy=value;UpdateButtons();}
        internal string StatusText=>status.Text;
        internal string ResultHeading=>title.Text;
        internal string ResultDetails=>details.Text;
        internal void SetStatus(string text)=>status.Text=text??"";
        internal bool HasResult{get;private set;}
        internal void Result(string heading,string text){title.Text=heading??"";details.Text=text??"";HasResult=true;}
        internal void ClearResult(){Result("Нет измерений","Временные линии удалены. Выберите новый замер.");HasResult=false;}
    }
}
