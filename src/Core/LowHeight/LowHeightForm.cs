using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DB = Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>WPF Fluent settings for low-height analysis. Geometry and model writes remain in LowHeightService.</summary>
    public sealed class LowHeightForm : IDisposable
    {
        sealed class CatItem
        {
            public long Id; public string Name; public int Count;
            public override string ToString()=>$"{Name}  ({Count})";
        }
        sealed class SourceEditor
        {
            public LhSource Source; public CheckBox Use; public TextBox Group; public Button Color;
        }

        readonly DB.Document _doc;
        readonly IntPtr _owner;
        readonly List<LhSource> _sources;
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<HlPattern> _patterns;
        readonly List<SourceEditor> _sourceEditors=new List<SourceEditor>();
        readonly List<string> _worksetNames=new List<string>();
        readonly HashSet<string> _levelSel=new HashSet<string>();
        readonly FluentDialog _dialog;
        bool _loading;

        ComboBox _cmbTarget,_cmbCat,_cmbMode,_cmbLevels,_cmbText,_cmbPattern,_cmbLabelMode;
        ComboBox _cmbTargetWs,_cmbTarget2,_cmbCat2,_cmbTargetWs2,_cmbHeightFrom,_cmbFloorWs,_cmbLightSet;
        FluentNumberField _nPrism,_nCluster,_nVertDeg,_nDedupe;
        FluentCheckList _lbCats,_lbWs;
        TextBox _tbMask;
        Button _btnZoneColor,_btnLevels;
        CheckBox _cbPaint,_cbDelete,_cbPaintZone,_cbSkipVert,_cbVisible,_cbTarget2,_cbLight,_cbZoneColors,_cbLightDepth,_cbSpread,_cbCombine,_cbDriveDepth;
        FluentChoice _areaChoice;
        byte _zr=255,_zg=0,_zb=0;

        public LhOptions Options { get; private set; }
        public List<LhSource> Sources=>_sources;
        public LhSource Target { get; private set; }
        public LhSource Target2 { get; private set; }
        public LhSource LevelsSource { get; private set; }

        public LowHeightForm(DB.Document doc,IntPtr owner)
        {
            _doc=doc;_owner=owner;
            _textTypes=SystemLegendService.TextTypes(doc);
            _patterns=FilterGraphicsService.Patterns(doc);
            var ls=LinkSettings.Load();
            _sources=new List<LhSource>
            {
                new LhSource{Key=ModelSource.HostKey,Name="Основная модель — "+doc.Title,IsHost=true,Doc=doc,
                    Group=ls.AutoGroup(doc.Title)==LinkSettings.NoGroup?"":ls.AutoGroup(doc.Title),
                    Transforms=new List<DB.Transform>{DB.Transform.Identity}}
            };
            foreach(var li in LinkService.ReadLinks(doc,ls).Where(l=>l.Loaded))
            {
                var d=li.Instances.Select(i=>i.GetLinkDocument()).FirstOrDefault(x=>x!=null);
                _sources.Add(new LhSource{Key=li.TypeName,Name=li.TypeName,Doc=d,Group=li.Group==LinkSettings.NoGroup?"":li.Group,
                    Transforms=li.Instances.Where(i=>i.GetLinkDocument()!=null).Select(i=>i.GetTotalTransform()).ToList(),
                    InstanceIds=li.Instances.Where(i=>i.GetLinkDocument()!=null).Select(i=>i.Id).ToList()});
            }
            var palette=CheckSettings.DefaultDisciplines();
            foreach(var s in _sources)
            {
                var p=palette.FirstOrDefault(x=>x.Name==s.Group);
                (s.R,s.G,s.B)=p!=null?(p.R,p.G,p.B):((byte)255,(byte)128,(byte)0);
            }
            _dialog=new FluentDialog(owner,"Отображение занижения высот — "+VersionInfo.Full,1100,820,780,580);
            BuildUi();
            LoadSettings();
        }

        public bool ShowDialog()=>_dialog.ShowDialog()==true;
        public void Dispose(){try{_dialog.Close();}catch{}}

        StackPanel Section(string title)
        {
            var p=new StackPanel();var h=_dialog.Text(title,14);h.FontWeight=FontWeights.SemiBold;h.Margin=new Thickness(3,2,3,8);p.Children.Add(h);return p;
        }
        StackPanel Field(string caption,UIElement control)
        {
            var p=new StackPanel{Margin=new Thickness(4,3,4,5)};p.Children.Add(_dialog.Text(caption,12,_dialog.Muted));p.Children.Add(control);return p;
        }
        Grid Two(UIElement left,UIElement right,double leftWeight=1,double rightWeight=1)
        {
            var g=new Grid{Margin=new Thickness(0,2,0,2)};
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(leftWeight,GridUnitType.Star)});
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(rightWeight,GridUnitType.Star)});
            Grid.SetColumn(right,1);g.Children.Add(left);g.Children.Add(right);return g;
        }
        Button MakeAction(string text,Action click){var b=_dialog.MakeButton(text);b.Click+=(s,e)=>click();return b;}
        void AddTabs(StackPanel body,string[] names,UIElement[] pages)
        {
            var tabs=new FluentChoice(_dialog,names,0);tabs.Margin=new Thickness(0,0,0,8);body.Children.Add(tabs);
            for(int i=0;i<pages.Length;i++){pages[i].Visibility=i==0?Visibility.Visible:Visibility.Collapsed;body.Children.Add(pages[i]);}
            tabs.Changed+=i=>{for(int k=0;k<pages.Length;k++)pages[k].Visibility=k==i?Visibility.Visible:Visibility.Collapsed;};
        }

        void BuildUi()
        {
            var body=new StackPanel();
            var zones=new StackPanel();var elements=new StackPanel();var labels=new StackPanel();var light=new StackPanel();
            AddTabs(body,new[]{"Зоны","Элементы","Подписи","Зоны светильников"},new UIElement[]{zones,elements,labels,light});

            var target=Section("Основная зона проверки");
            _cmbTarget=FluentTable.Combo(_dialog,_sources.Skip(1).Select(s=>s.Name).ToList());
            _cmbCat=FluentTable.Combo(_dialog,new List<CatItem>());
            _cmbMode=FluentTable.Combo(_dialog,new[]{"по 3D-геометрии элементов (без объёма — призма)","призма по габариту в плане"});
            _cmbTargetWs=FluentTable.Combo(_dialog,new List<string>());
            target.Children.Add(Two(Field("Связь с зонами",_cmbTarget),Field("Категория зоны",_cmbCat),1,1.2));
            target.Children.Add(Two(Field("Способ определения зоны",_cmbMode),Field("Рабочий набор",_cmbTargetWs),1.2,1));
            _nPrism=new FluentNumberField(_dialog,target,"Высота призмы, мм (100–20000)",3000,100,20000);
            _cbPaintZone=_dialog.Check("Закрашивать контур зоны",true);target.Children.Add(_cbPaintZone);
            zones.Children.Add(_dialog.Panel(target));

            var second=Section("Дополнительная связь зон (например, зоны светильников)");
            _cbTarget2=_dialog.Check("Использовать вторую связь зон",false);
            _cmbTarget2=FluentTable.Combo(_dialog,_sources.Skip(1).Select(s=>s.Name).ToList());
            _cmbCat2=FluentTable.Combo(_dialog,new List<CatItem>());
            _cmbTargetWs2=FluentTable.Combo(_dialog,new List<string>());
            second.Children.Add(_cbTarget2);
            second.Children.Add(Two(Field("Связь",_cmbTarget2),Field("Категория",_cmbCat2),1,1));
            second.Children.Add(Field("Рабочий набор",_cmbTargetWs2));
            zones.Children.Add(_dialog.Panel(second));

            _areaChoice=new FluentChoice(_dialog,new[]{"Весь вид","Рамкой на плане"},0);
            var area=Section("Область проверки");area.Children.Add(_areaChoice);
            area.Children.Add(_dialog.Text("При выборе рамки после подтверждения выделите прямоугольник на плане. Проверяются зоны, задетые рамкой; прежние метки удаляются только внутри неё.",12,_dialog.Muted));
            zones.Children.Add(_dialog.Panel(area));

            var sources=Section("Модели и подписи разделов");
            var header=new Grid{Margin=new Thickness(3,0,3,3)};
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(104)});
            header.Children.Add(_dialog.Text("✓",12,_dialog.Muted));
            var h1=_dialog.Text("Модель",12,_dialog.Muted);Grid.SetColumn(h1,1);header.Children.Add(h1);
            var h2=_dialog.Text("Подпись раздела",12,_dialog.Muted);Grid.SetColumn(h2,2);header.Children.Add(h2);
            var h3=_dialog.Text("Цвет",12,_dialog.Muted);Grid.SetColumn(h3,3);header.Children.Add(h3);
            sources.Children.Add(header);
            foreach(var s in _sources)
            {
                var row=new SourceEditor{Source=s,Use=_dialog.Check("",s.Use),Group=_dialog.Edit(s.Group,100),Color=_dialog.MakeButton("")};
                row.Use.Content=_dialog.Text(s.Name,12);row.Use.ToolTip=s.Name;row.Color.Click+=(o,e)=>PickSourceColor(row);PaintRow(row);
                var g=new Grid{Margin=new Thickness(3,2,3,2)};
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(104)});
                Grid.SetColumn(row.Use,1);g.Children.Add(row.Use);Grid.SetColumn(row.Group,2);g.Children.Add(row.Group);Grid.SetColumn(row.Color,3);g.Children.Add(row.Color);
                sources.Children.Add(g);_sourceEditors.Add(row);
            }
            elements.Children.Add(_dialog.Panel(sources));

            var cats=Section("Категории элементов");
            _lbCats=new FluentCheckList(_dialog){Height=225};
            foreach(var c in CategoryCatalog.Mep)_lbCats.Add(c.Cat,c.Name,c.Default);
            cats.Children.Add(_lbCats);
            _cbVisible=_dialog.Check("Только элементы, видимые на этом виде (фильтры, категории, скрытые элементы, режим связей)",true);
            _cbSkipVert=_dialog.Check("Не учитывать вертикальные элементы",false);
            _nVertDeg=new FluentNumberField(_dialog,cats,"Считать вертикальными при наклоне более, ° (5–89)",45,5,89);
            cats.Children.Add(_cbVisible);cats.Children.Add(_cbSkipVert);
            elements.Children.Add(_dialog.Panel(cats));

            var worksets=Section("Рабочие наборы проверяемых элементов");
            _lbWs=new FluentCheckList(_dialog){Height=190};worksets.Children.Add(_lbWs);
            var allNone=new StackPanel{Orientation=Orientation.Horizontal};
            allNone.Children.Add(MakeAction("Все",()=>_lbWs.SetAll(true)));
            allNone.Children.Add(MakeAction("Снять",()=>_lbWs.SetAll(false)));
            allNone.Children.Add(MakeAction("Обновить список",()=>LoadWorksets(null)));
            worksets.Children.Add(allNone);elements.Children.Add(_dialog.Panel(worksets));

            var display=Section("Отметки и оформление зон");
            _cmbLevels=FluentTable.Combo(_dialog,_sources.Select(s=>s.Name).ToList());
            _btnLevels=MakeAction("Уровни: все…",PickLevels);
            display.Children.Add(Two(Field("Уровни для отметок",_cmbLevels),Field("Выбор уровней",_btnLevels),1,0.7));
            _tbMask=_dialog.Edit("{models} — {h} м",160);
            _cmbText=FluentTable.Combo(_dialog,_textTypes.Select(t=>$"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)").ToList());
            display.Children.Add(Two(Field("Формат подписи",_tbMask),Field("Тип текста",_cmbText),1,1));
            _btnZoneColor=_dialog.MakeButton("");_btnZoneColor.Click+=(s,e)=>PickZoneColor();PaintZoneButton();
            _cmbPattern=FluentTable.Combo(_dialog,_patterns.Select(p=>p.ToString()).ToList());
            display.Children.Add(Two(Field("Цвет зоны",_btnZoneColor),Field("Штриховка",_cmbPattern),1,1.5));
            _cmbLabelMode=FluentTable.Combo(_dialog,new[]{"общая на группу","по разделам","по элементам"});
            _nCluster=new FluentNumberField(_dialog,display,"Группировать подписи в пределах, мм (0 — одна группа на зону)",2000,0,100000);
            display.Children.Add(Field("Способ группировки подписей",_cmbLabelMode));
            _cbPaint=_dialog.Check("Подкрашивать элементы цветами моделей",true);
            _cbDelete=_dialog.Check("Удалить прежние метки",true);
            _cbLight=_dialog.Check("Облегчённая графика для печати и DWG",true);
            display.Children.Add(_cbPaint);display.Children.Add(_cbDelete);display.Children.Add(_cbLight);
            labels.Children.Add(_dialog.Panel(display));

            var lightZones=Section("Дополнительная маркировка зон светильников");
            _cbZoneColors=_dialog.Check("Разные цвета отметок: в зонах светильников — синий текст, в зонах проезда — красный",false);
            _cmbLightSet=FluentTable.Combo(_dialog,new[]{"первая связь зон","вторая связь зон"});_cmbLightSet.SelectedIndex=1;
            lightZones.Children.Add(Two(_cbZoneColors,Field("Какая связь является зонами светильников",_cmbLightSet),1.3,1));
            _cbLightDepth=_dialog.Check("Дописывать, насколько элемент заходит в зону светильников (от верха зоны до низа элемента)",false);
            lightZones.Children.Add(_cbLightDepth);
            _nDedupe=new FluentNumberField(_dialog,lightZones,"Не повторять одинаковые подписи ближе, мм (0 — не убирать повторы)",5000,0,100000);
            _cbSpread=_dialog.Check("Раздвигать подписи, чтобы не накладывались друг на друга",true);
            _cbCombine=_dialog.Check("Элемент в зоне проезда и в зоне светильников — одна марка (проезд) с глубиной в обеих зонах",true);
            _cbDriveDepth=_dialog.Check("Глубина в зоне проезда — у всех марок проезда",false);
            lightZones.Children.Add(_cbSpread);lightZones.Children.Add(_cbCombine);lightZones.Children.Add(_cbDriveDepth);
            _cmbHeightFrom=FluentTable.Combo(_dialog,new[]{"от уровня","от перекрытия АР под элементом (нет перекрытия — от уровня)","только от перекрытия АР (нет перекрытия — «?»)"});
            _cmbFloorWs=FluentTable.Combo(_dialog,new List<string>());_cmbFloorWs.ItemsSource=null;_cmbFloorWs.Items.Clear();_cmbFloorWs.Items.Add("2_Архитектуры");_cmbFloorWs.IsEditable=true;_cmbFloorWs.Text="2_Архитектуры";_cmbFloorWs.IsEnabled=false;
            try
            {
                var wsNames=new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach(DB.RevitLinkInstance li in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.RevitLinkInstance)))
                {
                    var ld=li.GetLinkDocument();if(ld==null||!ld.IsWorkshared)continue;
                    foreach(var w in new DB.FilteredWorksetCollector(ld).OfKind(DB.WorksetKind.UserWorkset))wsNames.Add(w.Name);
                }
                foreach(var w in wsNames)if(!_cmbFloorWs.Items.Contains(w))_cmbFloorWs.Items.Add(w);
            }
            catch{}
            lightZones.Children.Add(Two(Field("Отметка элементов",_cmbHeightFrom),Field("Рабочий набор перекрытий АР",_cmbFloorWs),1,1));
            lightZones.Children.Add(_dialog.Text("Отметка берётся от ближайшего перекрытия АР под элементом; при отсутствии перекрытия используется уровень или «?» — согласно выбранному режиму. В маске подписи доступны {dzp} и {dz}.",12,_dialog.Muted));
            light.Children.Add(_dialog.Panel(lightZones));

            _cmbTarget.SelectionChanged+=(s,e)=>{if(!_loading)LoadCategories();};
            _cmbCat.SelectionChanged+=(s,e)=>{if(!_loading)LoadTargetWorksets(null);};
            _cbTarget2.Checked+=(s,e)=>UpdateTarget2();_cbTarget2.Unchecked+=(s,e)=>UpdateTarget2();
            _cmbTarget2.SelectionChanged+=(s,e)=>{if(!_loading)LoadCategories2(null);};
            _cmbCat2.SelectionChanged+=(s,e)=>{if(!_loading)LoadTargetWorksets2(null);};
            _cbSkipVert.Checked+=(s,e)=>_nVertDeg.Box.IsEnabled=true;_cbSkipVert.Unchecked+=(s,e)=>_nVertDeg.Box.IsEnabled=false;
            _cmbHeightFrom.SelectionChanged+=(s,e)=>_cmbFloorWs.IsEnabled=_cmbHeightFrom.SelectedIndex>0;
            var root=new StackPanel();root.Children.Add(body);_dialog.SetBody(_dialog.Scroll(root));
            _dialog.SetActions("Проверить",Commit);
        }

        void PickSourceColor(SourceEditor row)
        {
            var s=row.Source;
            if(FluentColorPicker.Show(_owner,"Цвет раздела — "+s.Name,s.R,s.G,s.B,out var r,out var g,out var b))
            {s.R=r;s.G=g;s.B=b;PaintRow(row);}
        }
        void PaintRow(SourceEditor row)
        {
            var s=row.Source;var c=Color.FromRgb(s.R,s.G,s.B);
            row.Color.Background=new SolidColorBrush(c);row.Color.Foreground=(s.R*299+s.G*587+s.B*114)/1000>140?Brushes.Black:Brushes.White;
            row.Color.Content=$"{s.R},{s.G},{s.B}";row.Color.ToolTip="Изменить цвет";
        }
        void PickZoneColor()
        {
            if(FluentColorPicker.Show(_owner,"Цвет зоны",_zr,_zg,_zb,out var r,out var g,out var b))
            {_zr=r;_zg=g;_zb=b;PaintZoneButton();}
        }
        void PaintZoneButton()
        {
            var c=Color.FromRgb(_zr,_zg,_zb);_btnZoneColor.Background=new SolidColorBrush(c);
            _btnZoneColor.Foreground=(_zr*299+_zg*587+_zb*114)/1000>140?Brushes.Black:Brushes.White;
            _btnZoneColor.Content=$"{_zr},{_zg},{_zb}";
        }

        LhSource TargetSource=>_cmbTarget.SelectedIndex>=0?_sources[_cmbTarget.SelectedIndex+1]:null;
        LhSource TargetSource2=>_cmbTarget2.SelectedIndex>=0?_sources[_cmbTarget2.SelectedIndex+1]:null;
        DB.Document LevelsDoc=>_cmbLevels.SelectedIndex>0?_sources[_cmbLevels.SelectedIndex].Doc:_doc;
        const string AllWs="<все рабочие наборы>";

        void UpdateTarget2()
        {
            bool enabled=_cbTarget2.IsChecked==true;
            _cmbTarget2.IsEnabled=_cmbCat2.IsEnabled=_cmbTargetWs2.IsEnabled=enabled;
        }
        static List<CatItem> CategoriesOf(DB.Document d)
        {
            var counts=new Dictionary<long,CatItem>();if(d==null)return new List<CatItem>();
            foreach(DB.Element e in new DB.FilteredElementCollector(d).WhereElementIsNotElementType())
            {
                var c=e.Category;if(c==null||c.CategoryType!=DB.CategoryType.Model||c.Parent!=null)continue;
                if(!counts.TryGetValue(c.Id.Value,out var ci))counts[c.Id.Value]=ci=new CatItem{Id=c.Id.Value,Name=c.Name};
                ci.Count++;
            }
            return counts.Values.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        void LoadCategories(string preferName=null)
        {
            _cmbCat.ItemsSource=null;_cmbCat.Items.Clear();var t=TargetSource;if(t?.Doc==null)return;
            var old=Mouse.OverrideCursor;Mouse.OverrideCursor=Cursors.Wait;
            List<CatItem> list;
            try
            {
                var counts=new Dictionary<long,CatItem>();
                foreach(DB.Element e in new DB.FilteredElementCollector(t.Doc).WhereElementIsNotElementType())
                {
                    var c=e.Category;if(c==null||c.CategoryType!=DB.CategoryType.Model||c.Parent!=null)continue;
                    if(!counts.TryGetValue(c.Id.Value,out var ci))counts[c.Id.Value]=ci=new CatItem{Id=c.Id.Value,Name=c.Name};
                    ci.Count++;
                }
                list=counts.Values.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            finally{Mouse.OverrideCursor=old;}
            foreach(var c in list)_cmbCat.Items.Add(c);
            long parking=(long)DB.BuiltInCategory.OST_Parking;
            int i=preferName!=null?list.FindIndex(c=>c.Name==preferName):-1;if(i<0)i=list.FindIndex(c=>c.Id==parking);
            if(list.Count>0)_cmbCat.SelectedIndex=Math.Max(0,i);
            LoadTargetWorksets(null);LoadWorksets(null);
        }
        void LoadCategories2(string preferName)
        {
            _cmbCat2.ItemsSource=null;_cmbCat2.Items.Clear();
            var old=Mouse.OverrideCursor;Mouse.OverrideCursor=Cursors.Wait;
            List<CatItem> list;
            try{list=CategoriesOf(TargetSource2?.Doc);}
            finally{Mouse.OverrideCursor=old;}
            foreach(var c in list)_cmbCat2.Items.Add(c);
            int i=preferName!=null?list.FindIndex(c=>c.Name==preferName):-1;
            if(i<0)i=list.FindIndex(c=>c.Name.IndexOf("светильник",StringComparison.CurrentCultureIgnoreCase)>=0);
            if(i<0)i=list.FindIndex(c=>c.Id==(long)DB.BuiltInCategory.OST_LightingFixtures);
            if(list.Count>0)_cmbCat2.SelectedIndex=Math.Max(0,i);
            LoadTargetWorksets2(null);
        }
        void LoadTargetWorksets(string prefer)
        {
            string keep=prefer??(_cmbTargetWs.SelectedItem as string);
            _cmbTargetWs.ItemsSource=null;_cmbTargetWs.Items.Clear();_cmbTargetWs.Items.Add(AllWs);
            if(TargetSource?.Doc!=null&&_cmbCat.SelectedItem is CatItem cat)
                foreach(var (name,count) in LowHeightService.TargetWorksets(TargetSource.Doc,cat.Id))_cmbTargetWs.Items.Add($"{name}  ({count})");
            int i=-1;
            if(!string.IsNullOrEmpty(keep))for(int k=1;k<_cmbTargetWs.Items.Count;k++)
            {string it=(string)_cmbTargetWs.Items[k];if(it==keep||it.StartsWith(keep+"  (",StringComparison.Ordinal)){i=k;break;}}
            _cmbTargetWs.SelectedIndex=Math.Max(0,i);
        }
        void LoadTargetWorksets2(string prefer)
        {
            string keep=prefer??(_cmbTargetWs2.SelectedItem as string);
            _cmbTargetWs2.ItemsSource=null;_cmbTargetWs2.Items.Clear();_cmbTargetWs2.Items.Add(AllWs);
            if(TargetSource2?.Doc!=null&&_cmbCat2.SelectedItem is CatItem cat)
                foreach(var (name,count) in LowHeightService.TargetWorksets(TargetSource2.Doc,cat.Id))_cmbTargetWs2.Items.Add($"{name}  ({count})");
            int i=-1;
            if(!string.IsNullOrEmpty(keep))for(int k=1;k<_cmbTargetWs2.Items.Count;k++)
            {string it=(string)_cmbTargetWs2.Items[k];if(it==keep||it.StartsWith(keep+"  (",StringComparison.Ordinal)){i=k;break;}}
            _cmbTargetWs2.SelectedIndex=Math.Max(0,i);
        }
        static string WsName(ComboBox c)
        {
            if(c.SelectedIndex<=0)return "";
            string it=c.SelectedItem as string??"";int p=it.LastIndexOf("  (",StringComparison.Ordinal);return p>0?it.Substring(0,p):it;
        }
        string TargetWsName()=>WsName(_cmbTargetWs);
        void UpdateLevelsButton()=>_btnLevels.Content=_levelSel.Count==0?"Уровни: все…":$"Уровней: {_levelSel.Count}…";

        void PickLevels()
        {
            var levels=LowHeightService.LevelList(LevelsDoc);
            if(levels.Count==0){MessageBox.Show(_dialog,"В выбранной модели нет уровней.",_dialog.Title,MessageBoxButton.OK,MessageBoxImage.Information);return;}
            var rev=levels.AsEnumerable().Reverse().ToList();
            var d=new FluentDialog(_owner,"Уровни АР для отсчёта высоты",540,580,390,370);
            try
            {
                var body=new StackPanel();body.Children.Add(d.Text("Высота считается от ближайшего отмеченного уровня ниже элемента (уровни чистого пола). Ничего не отмечено — все уровни.",12,d.Muted));
                var list=new FluentCheckList(d){Height=430};
                foreach(var (name,mm) in rev)list.Add(name,$"{name}   ({mm:0} мм)",_levelSel.Contains(name));
                body.Children.Add(list);
                var actions=new StackPanel{Orientation=Orientation.Horizontal};
                var all=d.MakeButton("Все");all.Click+=(s,e)=>list.SetAll(true);
                var none=d.MakeButton("Снять");none.Click+=(s,e)=>list.SetAll(false);
                actions.Children.Add(all);actions.Children.Add(none);body.Children.Add(actions);
                d.SetBody(d.Scroll(body));d.SetActions("Применить",()=>true);
                if(d.ShowDialog()!=true)return;
                _levelSel.Clear();foreach(string n in list.CheckedItems.Cast<string>())_levelSel.Add(n);
                if(_levelSel.Count==rev.Count)_levelSel.Clear();UpdateLevelsButton();
            }
            finally{d.Close();}
        }
        void LoadWorksets(HashSet<string> excluded)
        {
            var keep=excluded??new HashSet<string>(_worksetNames.Where((x,i)=>!_lbWs.GetItemChecked(i)));
            var docs=_sources.Select(s=>s.Doc).ToList();_worksetNames.Clear();_worksetNames.AddRange(LowHeightService.WorksetNames(docs));
            _lbWs.Clear();foreach(var n in _worksetNames)_lbWs.Add(n,n,!keep.Contains(n));
            if(_worksetNames.Count==0){_worksetNames.Add("(модели без рабочих наборов)");_lbWs.Add(_worksetNames[0],_worksetNames[0],true);}
        }

        bool Commit()
        {
            if(TargetSource==null||!(_cmbCat.SelectedItem is CatItem cat)){Warn("Выберите связь и категорию зон.");return false;}
            CatItem cat2=null;
            if(_cbTarget2.IsChecked==true&&(TargetSource2==null||(cat2=_cmbCat2.SelectedItem as CatItem)==null))
            {Warn("Выберите вторую связь и категорию зон (или снимите галку «Использовать вторую связь зон»).");return false;}
            foreach(var row in _sourceEditors){row.Source.Use=row.Use.IsChecked==true;row.Source.Group=(row.Group.Text??"").Trim();}
            if(!_sources.Any(s=>s.Use)){Warn("Отметьте модели с проверяемыми элементами.");return false;}
            var cats=_lbCats.CheckedItems.Cast<DB.BuiltInCategory>().ToList();
            if(cats.Count==0){Warn("Отметьте категории элементов.");return false;}
            if(_cmbText.SelectedIndex<0){Warn("Выберите тип текста для подписей.");return false;}
            if(!_nPrism.Validate(_dialog,out var prism)||!_nCluster.Validate(_dialog,out var cluster)||!_nVertDeg.Validate(_dialog,out var vert)||!_nDedupe.Validate(_dialog,out var dedupe))return false;

            Target=TargetSource;Target2=_cbTarget2.IsChecked==true?TargetSource2:null;
            LevelsSource=_cmbLevels.SelectedIndex>0?_sources[_cmbLevels.SelectedIndex]:null;
            Options=new LhOptions
            {
                TargetLink=Target.Key,TargetCategoryId=cat.Id,PrismMode=_cmbMode.SelectedIndex==1,PrismHeightMm=prism,Categories=cats,
                ExcludedWorksets=new HashSet<string>(_worksetNames.Where((x,i)=>!_lbWs.GetItemChecked(i))),
                LevelsLink=LevelsSource?.Key??"",LabelMask=_tbMask.Text.Trim(),TextTypeId=_textTypes[_cmbText.SelectedIndex].Id,
                ZoneR=_zr,ZoneG=_zg,ZoneB=_zb,ZonePattern=_cmbPattern.SelectedIndex>=0&&!_patterns[_cmbPattern.SelectedIndex].Solid?_patterns[_cmbPattern.SelectedIndex].Name:"",
                PaintElements=_cbPaint.IsChecked==true,DeleteOld=_cbDelete.IsChecked==true,PaintZone=_cbPaintZone.IsChecked==true,TargetWorkset=TargetWsName(),
                LabelMode=Math.Max(0,_cmbLabelMode.SelectedIndex),ClusterMm=cluster,SkipVertical=_cbSkipVert.IsChecked==true,VerticalDeg=vert,
                VisibleOnly=_cbVisible.IsChecked==true,LightGraphics=_cbLight.IsChecked==true,ZoneColors=_cbZoneColors.IsChecked==true,
                LightDepth=_cbLightDepth.IsChecked==true,LightSet=Math.Max(0,_cmbLightSet.SelectedIndex),DedupeMm=dedupe,SpreadLabels=_cbSpread.IsChecked==true,
                CombineZones=_cbCombine.IsChecked==true,DriveDepth=_cbDriveDepth.IsChecked==true,HeightFrom=Math.Max(0,_cmbHeightFrom.SelectedIndex),
                FloorWorkset=_cmbFloorWs.Text.Trim(),AreaMode=_areaChoice.SelectedIndex==1,LevelNames=new HashSet<string>(_levelSel),
                UseTarget2=_cbTarget2.IsChecked==true,TargetLink2=TargetSource2?.Key??"",TargetCategoryId2=cat2?.Id??0,TargetWorkset2=WsName(_cmbTargetWs2)
            };
            SaveSettings(cat.Name);return true;
        }

        static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","low_height.ini");
        void LoadSettings()
        {
            _loading=true;
            try
            {
                var d=new Dictionary<string,string>();var src=new Dictionary<string,string[]>();
                try{if(File.Exists(FilePath))foreach(var line in File.ReadAllLines(FilePath,Encoding.UTF8))
                {var p=line.Split('\t');if(p[0]=="Src"&&p.Length>=7)src[p[1]]=p;else if(p.Length>=2)d[p[0]]=p[1];}}catch{}
                string S(string k,string def)=>d.TryGetValue(k,out var v)?v:def;
                foreach(var row in _sourceEditors)
                {
                    var s=row.Source;if(!src.TryGetValue(s.Key,out var p))continue;
                    row.Use.IsChecked=p[2]=="1";if(p[3].Length>0)row.Group.Text=p[3];
                    if(byte.TryParse(p[4],out var R)&&byte.TryParse(p[5],out var G)&&byte.TryParse(p[6],out var B)){s.R=R;s.G=G;s.B=B;PaintRow(row);}
                }
                int ti=_sources.Skip(1).ToList().FindIndex(s=>s.Key==S("Target",""));
                if(ti<0)ti=_sources.Skip(1).ToList().FindIndex(s=>s.Group=="ЭОМ");
                if(_cmbTarget.Items.Count>0){_cmbTarget.SelectedIndex=Math.Max(0,ti);LoadCategories(S("Category",null));}
                _cmbMode.SelectedIndex=S("Prism","0")=="1"?1:0;_nPrism.Box.Text=S("PrismH","3000");
                var catsSaved=S("Cats",null);
                if(catsSaved!=null){var set=new HashSet<string>(catsSaved.Split('|'));for(int i=0;i<CategoryCatalog.Mep.Length;i++)_lbCats.SetItemChecked(i,set.Contains(CategoryCatalog.Mep[i].Cat.ToString()));}
                LoadWorksets(new HashSet<string>(S("WsOff","").Split('|').Where(x=>x.Length>0)));
                int li=_sources.ToList().FindIndex(s=>!s.IsHost&&s.Key==S("Levels","\u0001"));
                if(li<0)li=_sources.ToList().FindIndex(s=>!s.IsHost&&s.Group=="АР");
                _cmbLevels.SelectedIndex=Math.Max(0,li);
                _levelSel.Clear();foreach(var n in S("LevelNames","").Split('|').Where(x=>x.Length>0))_levelSel.Add(n);UpdateLevelsButton();
                _cbPaintZone.IsChecked=S("PaintZone","1")=="1";
                _cmbLabelMode.SelectedIndex=int.TryParse(S("LabelMode","0"),out int lm)?Math.Max(0,Math.Min(2,lm)):0;
                _nCluster.Box.Text=S("Cluster","2000");_cbSkipVert.IsChecked=S("SkipVert","0")=="1";
                _cbVisible.IsChecked=S("VisibleOnly","1")=="1";_cbLight.IsChecked=S("Light","1")=="1";
                _cbZoneColors.IsChecked=S("ZoneColors","0")=="1";_cbLightDepth.IsChecked=S("LightDepth","0")=="1";
                _cmbLightSet.SelectedIndex=S("LightSet","1")=="0"?0:1;_nDedupe.Box.Text=S("Dedupe","5000");
                _cbSpread.IsChecked=S("Spread","1")=="1";_cbCombine.IsChecked=S("Combine","1")=="1";_cbDriveDepth.IsChecked=S("DriveDepth","0")=="1";
                int.TryParse(S("HeightFrom","0"),out int hf);_cmbHeightFrom.SelectedIndex=Math.Max(0,Math.Min(2,hf));
                _cmbFloorWs.Text=S("FloorWs","2_Архитектуры");_areaChoice.Select(S("AreaMode","0")=="1"?1:0);
                LoadTargetWorksets(S("TargetWs",""));
                int t2=_sources.Skip(1).ToList().FindIndex(x=>x.Key==S("Target2","\u0001"));
                if(t2<0)t2=_sources.Skip(1).ToList().FindIndex(x=>x.Group=="АР");
                if(_cmbTarget2.Items.Count>0){_cmbTarget2.SelectedIndex=Math.Max(0,t2);LoadCategories2(S("Category2",null));LoadTargetWorksets2(S("TargetWs2",""));}
                _cbTarget2.IsChecked=S("UseTarget2","0")=="1";UpdateTarget2();
                _tbMask.Text=S("Mask",_tbMask.Text);
                int bestText=_textTypes.Select((t,i)=>(i,dd:Math.Abs(SystemLegendService.TextSizeMm(t)-2.5))).OrderBy(x=>x.dd).Select(x=>x.i).DefaultIfEmpty(-1).First();
                int savedText=_textTypes.FindIndex(t=>t.Name==S("Text","\u0001"));if(_cmbText.Items.Count>0)_cmbText.SelectedIndex=savedText>=0?savedText:Math.Max(0,bestText);
                var zc=S("Zone","255,0,0").Split(',');if(zc.Length==3&&byte.TryParse(zc[0],out _zr)&&byte.TryParse(zc[1],out _zg)&&byte.TryParse(zc[2],out _zb))PaintZoneButton();
                int pi=_patterns.FindIndex(p=>!p.Solid&&p.Name==S("Pattern","\u0001"));if(pi<0)pi=_patterns.FindIndex(p=>!p.Solid&&!p.Model);if(_cmbPattern.Items.Count>0)_cmbPattern.SelectedIndex=Math.Max(0,pi);
                _cbPaint.IsChecked=S("Paint","1")=="1";_cbDelete.IsChecked=S("Delete","1")=="1";
            }
            finally{_loading=false;}
            _nVertDeg.Box.Text=SValue(FilePath,"VertDeg","45");_nVertDeg.Box.IsEnabled=_cbSkipVert.IsChecked==true;
            _cmbFloorWs.IsEnabled=_cmbHeightFrom.SelectedIndex>0;
        }
        static string SValue(string path,string key,string fallback)
        {
            try{if(File.Exists(path))foreach(var line in File.ReadAllLines(path,Encoding.UTF8)){var p=line.Split('\t');if(p.Length>=2&&p[0]==key)return p[1];}}catch{}
            return fallback;
        }
        void SaveSettings(string catName)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));string T(string x)=>(x??"").Replace('\t',' ');
                var o=Options;var sb=new StringBuilder();
                sb.AppendLine("Target\t"+T(o.TargetLink));sb.AppendLine("Category\t"+T(catName));sb.AppendLine("Prism\t"+(o.PrismMode?1:0));
                sb.AppendLine("PrismH\t"+o.PrismHeightMm.ToString(CultureInfo.InvariantCulture));sb.AppendLine("Cats\t"+string.Join("|",o.Categories));
                sb.AppendLine("WsOff\t"+T(string.Join("|",o.ExcludedWorksets)));sb.AppendLine("Levels\t"+T(o.LevelsLink));sb.AppendLine("Mask\t"+T(o.LabelMask));
                sb.AppendLine("Text\t"+T(_textTypes[_cmbText.SelectedIndex].Name));sb.AppendLine($"Zone\t{o.ZoneR},{o.ZoneG},{o.ZoneB}");sb.AppendLine("Pattern\t"+T(o.ZonePattern));
                sb.AppendLine("Paint\t"+(o.PaintElements?1:0));sb.AppendLine("Delete\t"+(o.DeleteOld?1:0));sb.AppendLine("LabelMode\t"+o.LabelMode);
                sb.AppendLine("UseTarget2\t"+(o.UseTarget2?1:0));sb.AppendLine("Target2\t"+T(o.TargetLink2));
                sb.AppendLine("Category2\t"+T((_cmbCat2.SelectedItem as CatItem)?.Name??""));sb.AppendLine("TargetWs2\t"+T(o.TargetWorkset2));
                sb.AppendLine("Cluster\t"+o.ClusterMm.ToString(CultureInfo.InvariantCulture));sb.AppendLine("SkipVert\t"+(o.SkipVertical?1:0));
                sb.AppendLine("VisibleOnly\t"+(o.VisibleOnly?1:0));sb.AppendLine("Light\t"+(o.LightGraphics?1:0));sb.AppendLine("ZoneColors\t"+(o.ZoneColors?1:0));
                sb.AppendLine("LightDepth\t"+(o.LightDepth?1:0));sb.AppendLine("LightSet\t"+o.LightSet);sb.AppendLine("Dedupe\t"+o.DedupeMm.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Spread\t"+(o.SpreadLabels?1:0));sb.AppendLine("Combine\t"+(o.CombineZones?1:0));sb.AppendLine("DriveDepth\t"+(o.DriveDepth?1:0));
                sb.AppendLine("HeightFrom\t"+o.HeightFrom);sb.AppendLine("FloorWs\t"+T(o.FloorWorkset));sb.AppendLine("AreaMode\t"+(o.AreaMode?1:0));
                sb.AppendLine("VertDeg\t"+o.VerticalDeg.ToString(CultureInfo.InvariantCulture));sb.AppendLine("PaintZone\t"+(o.PaintZone?1:0));
                sb.AppendLine("TargetWs\t"+T(o.TargetWorkset));sb.AppendLine("LevelNames\t"+T(string.Join("|",o.LevelNames)));
                foreach(var s in _sources)sb.AppendLine($"Src\t{T(s.Key)}\t{(s.Use?1:0)}\t{T(s.Group)}\t{s.R}\t{s.G}\t{s.B}");
                File.WriteAllText(FilePath,sb.ToString(),Encoding.UTF8);
            }
            catch{}
        }
        void Warn(string message)=>MessageBox.Show(_dialog,message,_dialog.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}