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
        internal bool IsArchitecture;
    }
    internal sealed class MeasurementOptions
    {
        internal int Mode; // 0 = two points, 1 = dimensions, 2 = height
        internal bool Components, IncludeInsulation, Whole, PickLinked;
        internal string LinkId, FloorWorkset;
        internal double SearchMm;
    }
    // Native modeless dialog's WPF content: only detached choices and values.
    internal sealed class MeasurementPanel:DockPanel
    {
        readonly FluentDialog window;
        readonly FluentChoice modes;
        readonly StackPanel options,pointOptions,elementOptions,floorOptions;
        readonly ComboBox links,worksets;
        readonly TextBox search;
        readonly CheckBox components,insulation,whole,pickLinked;
        readonly Button begin,clear,refresh;
        readonly TextBlock title,details,status,guide;
        readonly Action<MeasurementOptions> submit;
        MeasurementLinkChoice[] available=Array.Empty<MeasurementLinkChoice>();
        int mode;bool busy,ready;
        internal MeasurementPanel(FluentDialog d,Action<MeasurementOptions> submit,Action clearMeasurement,Action refreshLinks,Action close)
        {
            window=d;this.submit=submit;LastChildFill=true;
            var top=new StackPanel();
            modes=new FluentChoice(d,new[]{"Две точки","Размеры","Высота от пола АР"},0);top.Children.Add(modes);
            guide=d.Text("Укажите две точки на поверхностях в 3D-виде.",12,d.Muted);guide.Margin=new Thickness(4);top.Children.Add(guide);
            options=new StackPanel();pointOptions=new StackPanel();elementOptions=new StackPanel();floorOptions=new StackPanel();
            components=d.Check("Показывать горизонталь и перепад высоты",true);pointOptions.Children.Add(components);options.Children.Add(pointOptions);
            // Same checks apply to both element modes, independent of AR choice.
            pickLinked=d.Check("Выбирать элемент из связанной модели",false);elementOptions.Children.Add(pickLinked);
            insulation=d.Check("Учитывать изоляцию",true);elementOptions.Children.Add(insulation);options.Children.Add(elementOptions);
            Label(floorOptions,"Связь АР (проверьте экземпляр)");links=FluentTable.Combo(d,new[]{"Выберите связь АР…"});links.SelectedIndex=0;floorOptions.Children.Add(links);
            Label(floorOptions,"Рабочий набор чистого пола (рекомендуется)");worksets=FluentTable.Combo(d,new[]{"Все рабочие наборы"});worksets.SelectedIndex=0;floorOptions.Children.Add(worksets);
            var row=new StackPanel();Label(row,"Максимальная глубина поиска пола, мм");search=d.Edit("4500",7);row.Children.Add(search);floorOptions.Children.Add(row);
            whole=d.Check("Минимум по выборке точек элемента (оценка)",false);floorOptions.Children.Add(whole);
            options.Children.Add(floorOptions);top.Children.Add(options);
            var topCard=d.ScrollSection(d.Panel(top),this,.56);SetDock(topCard,Dock.Top);Children.Add(topCard);
            var footer=new StackPanel();status=d.Text("",12,d.Muted);status.Margin=new Thickness(4);footer.Children.Add(status);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            begin=d.MakeButton("Измерить",true);clear=d.MakeButton("Очистить");refresh=d.MakeButton("Обновить связи");var closeButton=d.MakeButton("Закрыть");
            foreach(var b in new[]{begin,clear,refresh,closeButton})actions.Children.Add(b);
            begin.Click+=(s,e)=>Start();clear.Click+=(s,e)=>clearMeasurement();refresh.Click+=(s,e)=>refreshLinks();closeButton.Click+=(s,e)=>close();
            footer.Children.Add(actions);SetDock(footer,Dock.Bottom);Children.Add(footer);
            var report=new StackPanel();title=d.Text("Нет измерений",19,d.Ink);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(4,4,4,6);report.Children.Add(title);
            details=d.Text("Результат и линия появятся после выбора. Модель не изменяется.",13,d.Muted);details.Margin=new Thickness(4);report.Children.Add(details);
            var copy=d.MakeButton("Копировать результат");copy.HorizontalAlignment=HorizontalAlignment.Left;copy.Click+=(s,e)=>{try{Clipboard.SetText(title.Text+"\n"+details.Text);status.Text="Результат скопирован.";}catch(Exception ex){status.Text="Не удалось скопировать: "+ex.Message;}};report.Children.Add(copy);
            Children.Add(d.Scroll(d.Panel(report)));
            modes.Changed+=i=>{mode=i;UpdateMode();};links.SelectionChanged+=(s,e)=>{if(ready)SelectLink();};search.TextChanged+=(s,e)=>UpdateButtons();
            ready=true;UpdateMode();
        }
        void Label(Panel container,string value){var t=window.Text(value,12,window.Muted);t.Margin=new Thickness(4,3,4,2);container.Children.Add(t);}
        void UpdateMode()
        {
            pointOptions.Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
            elementOptions.Visibility=mode!=0?Visibility.Visible:Visibility.Collapsed;
            floorOptions.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
            refresh.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;
            guide.Text=mode==0?"Укажите две точки на поверхностях в 3D-виде. Значение не зависит от угла камеры.":mode==1?"Выберите элемент. Длина и сечение — параметры; габарит и низ по сетке поверхностей — оценка.":"Выберите связь пола АР, затем точку на элементе. Измеряется вертикальный просвет до фактической поверхности.";
            begin.Content=mode==0?"Выбрать две точки":mode==1?"Выбрать элемент":"Измерить высоту";UpdateButtons();
        }
        internal void SetLinks(MeasurementLinkChoice[] values)
        {
            string previous=links.SelectedIndex>0&&links.SelectedIndex<=available.Length?available[links.SelectedIndex-1].Id:null;
            string previousWorkset=worksets.SelectedItem as string;
            available=values??Array.Empty<MeasurementLinkChoice>();
            ready=false;try
            {
                links.ItemsSource=null;links.Items.Clear();links.Items.Add("Выберите связь АР…");foreach(var v in available)links.Items.Add(v.Caption);
                int next=Array.FindIndex(available,x=>x.Id==previous);
                if(next<0){var candidates=available.Select((v,i)=>(v,i)).Where(x=>x.v.IsArchitecture).ToArray();if(candidates.Length==1)next=candidates[0].i;}
                links.SelectedIndex=next+1;
                PopulateWorksets(previousWorkset,next>=0&&available[next].Id==previous);
            }
            finally{ready=true;}UpdateButtons();
        }
        void SelectLink(){PopulateWorksets(null,false);UpdateButtons();}
        void PopulateWorksets(string previous,bool retain)
        {
            worksets.ItemsSource=null;worksets.Items.Clear();worksets.Items.Add("Все рабочие наборы");
            if(links.SelectedIndex>0&&links.SelectedIndex<=available.Length)foreach(var ws in available[links.SelectedIndex-1].Worksets)worksets.Items.Add(ws);
            worksets.SelectedIndex=retain&&previous!=null&&worksets.Items.Contains(previous)?worksets.Items.IndexOf(previous):0;
        }
        bool ValidSearch(out double mm)=>double.TryParse(search.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out mm)&&MeasurementMath.Finite(mm)&&mm>=100&&mm<=30000;
        void UpdateButtons()
        {
            if(!ready)return;
            bool valid=mode!=2||(links.SelectedIndex>0&&links.SelectedIndex<=available.Length&&ValidSearch(out _));
            begin.IsEnabled=!busy&&valid;refresh.IsEnabled=clear.IsEnabled=!busy;modes.IsEnabled=options.IsEnabled=!busy;
            begin.ToolTip=valid?"Начать измерение в активном 3D-виде":"Укажите связь АР и глубину от 100 до 30 000 мм";
        }
        void Start()
        {
            if(busy||!begin.IsEnabled)return;
            var request=new MeasurementOptions{Mode=mode,Components=components.IsChecked==true,IncludeInsulation=insulation.IsChecked==true,Whole=whole.IsChecked==true,PickLinked=pickLinked.IsChecked==true};
            if(mode==2)
            {
                if(!ValidSearch(out double mm)||links.SelectedIndex<=0||links.SelectedIndex>available.Length){status.Text="Укажите связь АР и глубину от 100 до 30 000 мм.";return;}
                request.LinkId=available[links.SelectedIndex-1].Id;request.FloorWorkset=worksets.SelectedIndex>0?worksets.SelectedItem as string:"";request.SearchMm=mm;
            }
            submit(request);
        }
        internal void SetBusy(bool value){busy=value;UpdateButtons();}
        internal void SetStatus(string text)=>status.Text=text??"";
        internal void Result(string heading,string text){title.Text=heading??"";details.Text=text??"";}
        internal void ClearResult(){Result("Нет измерений","Временные линии удалены. Выберите новый замер.");}
    }
}
