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
    internal sealed class MeasurementOptions
    {
        internal int Mode; // 0 = two points, 1 = dimensions, 2 = height
        internal MeasurementDirection Direction;
        internal bool IncludeInsulation, Whole, PickLinked, Structural, DimensionVertical;
        internal string LinkId, FloorWorkset;
        internal double SearchMm;
    }
    // Native modeless dialog's WPF content: only detached choices and values.
    internal sealed class MeasurementPanel:DockPanel
    {
        readonly FluentDialog window;
        readonly FluentChoice modes;
        readonly StackPanel options,pointOptions,dimensionOptions,elementOptions,floorOptions;
        readonly ComboBox links,worksets,directions,dimensionDirection;
        readonly TextBox search;
        readonly CheckBox free,structural,insulation,whole,pickLinked;
        readonly Button begin,clear,refresh;
        readonly TextBlock title,details,status,guide,sourceHint;
        readonly Action<MeasurementOptions> submit;
        MeasurementLinkChoice[] available=Array.Empty<MeasurementLinkChoice>();
        int mode;bool busy,ready;
        internal MeasurementPanel(FluentDialog d,Action<MeasurementOptions> submit,Action clearMeasurement,Action refreshLinks,Action close,Action onModeChanged=null)
        {
            window=d;this.submit=submit;LastChildFill=true;
            var top=new StackPanel();
            modes=new FluentChoice(d,new[]{"Две точки","Размеры","Высота АР / КР"},0);top.Children.Add(modes);
            guide=d.Text("Укажите две точки на поверхностях в 3D-виде.",12,d.Muted);guide.Margin=new Thickness(4);top.Children.Add(guide);
            options=new StackPanel();pointOptions=new StackPanel();dimensionOptions=new StackPanel();elementOptions=new StackPanel();floorOptions=new StackPanel();
            free=d.Check("Свободное измерение (без ортогональности)",false);pointOptions.Children.Add(free);
            Label(pointOptions,"Направление ортогонального измерения");
            directions=FluentTable.Combo(d,new[]{"Авто (большая составляющая)","Горизонталь","Вертикаль"});directions.SelectedIndex=0;
            pointOptions.Children.Add(directions);free.Checked+=(s,e)=>directions.IsEnabled=false;free.Unchecked+=(s,e)=>directions.IsEnabled=true;options.Children.Add(pointOptions);
            Label(dimensionOptions,"Направление размера");
            dimensionDirection=FluentTable.Combo(d,new[]{"Горизонтальный размер","Вертикальный размер"});dimensionDirection.SelectedIndex=0;
            dimensionOptions.Children.Add(dimensionDirection);options.Children.Add(dimensionOptions);
            pickLinked=d.Check("Выбирать также элементы из связей",false);elementOptions.Children.Add(pickLinked);options.Children.Add(elementOptions);
            insulation=d.Check("Учитывать изоляцию",true);floorOptions.Children.Add(insulation);
            structural=d.Check("КР — измерять до верхней поверхности плиты",false);floorOptions.Children.Add(structural);
            Label(floorOptions,"Источник пола (авто по имени или конкретный экземпляр)");links=FluentTable.Combo(d,new[]{"Авто: все связи АР"});links.SelectedIndex=0;floorOptions.Children.Add(links);
            sourceHint=d.Text("",12,d.Muted);sourceHint.Margin=new Thickness(4,2,4,4);floorOptions.Children.Add(sourceHint);
            Label(floorOptions,"Рабочий набор (необязательно; для чистого пола АР — рекомендуется)");worksets=FluentTable.Combo(d,new[]{"Все рабочие наборы"});worksets.SelectedIndex=0;floorOptions.Children.Add(worksets);
            var row=new StackPanel();Label(row,"Максимальная глубина поиска пола, мм");search=d.Edit("4500",7);row.Children.Add(search);floorOptions.Children.Add(row);
            whole=d.Check("Минимум по выборке точек элемента (оценка)",false);floorOptions.Children.Add(whole);
            options.Children.Add(floorOptions);top.Children.Add(options);
            var topCard=d.ScrollSection(d.Panel(top),this,.56);SetDock(topCard,Dock.Top);Children.Add(topCard);
            var footer=new StackPanel();status=d.Text("",12,d.Muted);status.Margin=new Thickness(4);footer.Children.Add(status);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            begin=d.MakeButton("Измерить",true);clear=d.MakeButton("Очистить");clear.ToolTip="Удаляет только временные замеры, не штатные размеры Revit.";refresh=d.MakeButton("Обновить связи");var closeButton=d.MakeButton("Закрыть");
            foreach(var b in new[]{begin,clear,refresh,closeButton})actions.Children.Add(b);
            begin.Click+=(s,e)=>Start();clear.Click+=(s,e)=>clearMeasurement();refresh.Click+=(s,e)=>refreshLinks();closeButton.Click+=(s,e)=>close();
            footer.Children.Add(actions);SetDock(footer,Dock.Bottom);Children.Add(footer);
            var report=new StackPanel();title=d.Text("Нет измерений",19,d.Ink);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(4,4,4,6);report.Children.Add(title);
            details=d.Text("Временные замеры не изменяют модель. В режиме «Размеры» штатный размер Revit создаётся только при подтверждённых опорных ссылках.",13,d.Muted);details.Margin=new Thickness(4);report.Children.Add(details);
            var copy=d.MakeButton("Копировать результат");copy.HorizontalAlignment=HorizontalAlignment.Left;copy.Click+=(s,e)=>{try{Clipboard.SetText(title.Text+"\n"+details.Text);status.Text="Результат скопирован.";}catch(Exception ex){status.Text="Не удалось скопировать: "+ex.Message;}};report.Children.Add(copy);
            Children.Add(d.Scroll(d.Panel(report)));
            modes.Changed+=i=>{mode=i;UpdateMode();if(ready){ClearResult();status.Text="";onModeChanged?.Invoke();}};links.SelectionChanged+=(s,e)=>{if(ready)SelectLink();};search.TextChanged+=(s,e)=>UpdateButtons();
            structural.Checked+=(s,e)=>ResetRole();structural.Unchecked+=(s,e)=>ResetRole();
            ready=true;UpdateMode();UpdateSourceHint();
        }
        void Label(Panel container,string value){var t=window.Text(value,12,window.Muted);t.Margin=new Thickness(4,3,4,2);container.Children.Add(t);}
        void UpdateMode()
        {
            pointOptions.Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
            dimensionOptions.Visibility=mode==1?Visibility.Visible:Visibility.Collapsed;
            elementOptions.Visibility=mode!=0?Visibility.Visible:Visibility.Collapsed;
            floorOptions.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
            refresh.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
            guide.Text=mode==0?"Укажите две точки на поверхностях. По умолчанию — ортогональная горизонталь или вертикаль в модели.":mode==1?"Укажите две опорные грани/линии или точки рядом с элементами. Размер будет размещён локально, в выбранном направлении. При поддерживаемой привязке создаётся штатный размер Revit; иначе показывается временный размер без изменения модели.":"Укажите точку на элементе. Измеряется вертикальный просвет до верхней поверхности пола АР или плиты КР ниже элемента.";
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
        }
        void ResetRole(){if(ready)PopulateLinks(null,null);}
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
            bool valid=mode!=2||((ExplicitLink()!=null||Automatic().Length>0)&&ValidSearch(out _));
            begin.IsEnabled=!busy&&valid;refresh.IsEnabled=clear.IsEnabled=!busy;modes.IsEnabled=options.IsEnabled=!busy;
            begin.ToolTip=valid?"Начать в активном 3D-виде":"Нужна подходящая или вручную выбранная связь и глубина от 100 до 30 000 мм";
        }
        void Start()
        {
            if(busy||!begin.IsEnabled)return;
            var direction=free.IsChecked==true?MeasurementDirection.Spatial:directions.SelectedIndex==1?MeasurementDirection.Horizontal:directions.SelectedIndex==2?MeasurementDirection.Vertical:MeasurementDirection.Auto;
            var request=new MeasurementOptions{Mode=mode,Direction=direction,IncludeInsulation=insulation.IsChecked==true,Whole=whole.IsChecked==true,PickLinked=pickLinked.IsChecked==true,Structural=Structural,DimensionVertical=dimensionDirection.SelectedIndex==1};
            if(mode==2)
            {
                if(!ValidSearch(out double mm)||(ExplicitLink()==null&&Automatic().Length==0)){status.Text="Нужна подходящая или вручную выбранная связь и глубина от 100 до 30 000 мм.";return;}
                request.LinkId=ExplicitLink()?.Id;request.FloorWorkset=worksets.SelectedIndex>0?worksets.SelectedItem as string:"";request.SearchMm=mm;
            }
            submit(request);
        }
        internal void SetBusy(bool value){busy=value;UpdateButtons();}
        internal void SetStatus(string text)=>status.Text=text??"";
        internal void Result(string heading,string text){title.Text=heading??"";details.Text=text??"";}
        internal void ClearResult(){Result("Нет измерений","Временные линии удалены. Выберите новый замер.");}
    }
}
