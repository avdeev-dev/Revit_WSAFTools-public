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
    /// <summary>WPF Fluent settings for above-ceiling analysis. Revit analysis remains in AbCeilingService.</summary>
    public sealed class AbCeilingForm : IDisposable
    {
        sealed class CatItem
        {
            public long Id; public string Name; public int Count;
            public override string ToString()=>$"{Name}  ({Count})";
        }
        sealed class SourceEditor
        {
            public AbSource Source; public CheckBox Use; public TextBox Group; public Button Color;
        }

        readonly DB.Document _doc;
        readonly IntPtr _owner;
        readonly List<AbSource> _sources;
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<HlPattern> _patterns;
        readonly List<SourceEditor> _sourceEditors=new List<SourceEditor>();
        readonly List<string> _worksetNames=new List<string>();
        readonly HashSet<string> _ceilLevelSel=new HashSet<string>();
        readonly FluentDialog _dialog;
        bool _loading;

        ComboBox _cmbCeilLink,_cmbCeilCat,_cmbCeilWs,_cmbText,_cmbPattern,_cmbLabelMode,_cmbHeightFrom,_cmbFloorWs;
        FluentNumberField _nGap,_nCluster,_nDedupe,_nVertDeg;
        FluentCheckList _lbCats,_lbWs;
        TextBox _tbMask;
        Button _btnCeilColor,_btnCeilLevels;
        CheckBox _cbBelow,_cbAbove,_cbPaint,_cbPaintCeil,_cbDelete,_cbSkipVert,_cbVisible,_cbSpread,_cbLight;
        FluentChoice _areaChoice;
        byte _cr=150,_cg=150,_cb=150;

        public AbOptions Options { get; private set; }
        public List<AbSource> Sources=>_sources;
        public AbSource CeilSource { get; private set; }

        public AbCeilingForm(DB.Document doc,IntPtr owner)
        {
            _doc=doc;_owner=owner;
            _textTypes=SystemLegendService.TextTypes(doc);
            _patterns=FilterGraphicsService.Patterns(doc);
            var ls=LinkSettings.Load();
            _sources=new List<AbSource>
            {
                new AbSource{Key=ModelSource.HostKey,Name="Основная модель — "+doc.Title,IsHost=true,Doc=doc,
                    Group=ls.AutoGroup(doc.Title)==LinkSettings.NoGroup?"":ls.AutoGroup(doc.Title),
                    Transforms=new List<DB.Transform>{DB.Transform.Identity}}
            };
            foreach(var li in LinkService.ReadLinks(doc,ls).Where(l=>l.Loaded))
            {
                var d=li.Instances.Select(i=>i.GetLinkDocument()).FirstOrDefault(x=>x!=null);
                _sources.Add(new AbSource{Key=li.TypeName,Name=li.TypeName,Doc=d,Group=li.Group==LinkSettings.NoGroup?"":li.Group,
                    Transforms=li.Instances.Where(i=>i.GetLinkDocument()!=null).Select(i=>i.GetTotalTransform()).ToList(),
                    InstanceIds=li.Instances.Where(i=>i.GetLinkDocument()!=null).Select(i=>i.Id).ToList()});
            }
            var palette=CheckSettings.DefaultDisciplines();
            foreach(var s in _sources)
            {
                var p=palette.FirstOrDefault(x=>x.Name==s.Group);
                (s.R,s.G,s.B)=p!=null?(p.R,p.G,p.B):((byte)255,(byte)128,(byte)0);
            }
            _dialog=new FluentDialog(owner,"Потолки и запотолочное пространство — "+VersionInfo.Full,1080,790,760,560);
            BuildUi();
            LoadSettings();
        }

        public bool ShowDialog()=>_dialog.ShowDialog()==true;
        public void Dispose(){try{_dialog.Close();}catch{}}

        StackPanel Section(string title)
        {
            var p=new StackPanel();
            var h=_dialog.Text(title,14);h.FontWeight=FontWeights.SemiBold;h.Margin=new Thickness(3,2,3,8);p.Children.Add(h);
            return p;
        }
        StackPanel Field(string caption,UIElement control)
        {
            var p=new StackPanel{Margin=new Thickness(4,3,4,5)};
            p.Children.Add(_dialog.Text(caption,12,_dialog.Muted));p.Children.Add(control);return p;
        }
        Grid Two(UIElement left,UIElement right,double leftWeight=1,double rightWeight=1)
        {
            var g=new Grid{Margin=new Thickness(0,2,0,2)};
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(leftWeight,GridUnitType.Star)});
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(rightWeight,GridUnitType.Star)});
            Grid.SetColumn(right,1);g.Children.Add(left);g.Children.Add(right);return g;
        }
        Button MakeAction(string text,Action click)
        {
            var b=_dialog.MakeButton(text);b.Click+=(s,e)=>click();return b;
        }
        void AddTabs(StackPanel body,string[] names,UIElement[] pages)
        {
            var tabs=new FluentChoice(_dialog,names,0);tabs.Margin=new Thickness(0,0,0,8);body.Children.Add(tabs);
            for(int i=0;i<pages.Length;i++){pages[i].Visibility=i==0?Visibility.Visible:Visibility.Collapsed;body.Children.Add(pages[i]);}
            tabs.Changed+=i=>{for(int k=0;k<pages.Length;k++)pages[k].Visibility=k==i?Visibility.Visible:Visibility.Collapsed;};
        }

        void BuildUi()
        {
            var body=new StackPanel();
            var pageCeil=new StackPanel();var pageElements=new StackPanel();var pageLabels=new StackPanel();var pageGraphics=new StackPanel();
            AddTabs(body,new[]{"Потолки","Элементы","Марки","Графика"},new UIElement[]{pageCeil,pageElements,pageLabels,pageGraphics});

            var ceiling=Section("Источник потолков");
            _cmbCeilLink=FluentTable.Combo(_dialog,_sources.Skip(1).Select(s=>s.Name).ToList());
            _cmbCeilCat=FluentTable.Combo(_dialog,new List<CatItem>());
            _cmbCeilWs=FluentTable.Combo(_dialog,new List<string>());
            ceiling.Children.Add(Two(Field("Связь АР",_cmbCeilLink),Field("Категория потолка",_cmbCeilCat),1,1.3));
            _btnCeilLevels=MakeAction("Уровни: все…",PickCeilingLevels);
            ceiling.Children.Add(Two(Field("Рабочий набор",_cmbCeilWs),Field("Уровни",_btnCeilLevels),1,0.8));
            ceiling.Children.Add(_dialog.Text("Потолки берутся из связи АР: категория «Потолки» или «Перекрытия», если потолок сделан перекрытием. Ничего не выбрано в уровнях — проверяются все уровни.",12,_dialog.Muted));
            pageCeil.Children.Add(_dialog.Panel(ceiling));

            var what=Section("Что отмечать");
            _cbBelow=_dialog.Check("Элементы ниже нижней грани потолка (под потолком)",true);
            _cbAbove=_dialog.Check("Элементы над потолком с зазором меньше заданного",false);
            _nGap=new FluentNumberField(_dialog,what,"Зазор над потолком, мм (0–2000)",50,0,2000);
            _nGap.Box.ToolTip="От верхней грани потолка до низа элемента. 0 — только элементы, которые потолок задевают.";
            what.Children.Add(_cbBelow);what.Children.Add(_cbAbove);
            what.Children.Add(_dialog.Text("Элемент, который проходит над одним потолком и заходит под другой (коридор без потолка), показывается как «под потолком» — это место, где трубу не спрятать.",12,_dialog.Muted));
            pageCeil.Children.Add(_dialog.Panel(what));
            _areaChoice=new FluentChoice(_dialog,new[]{"Весь вид","Рамкой на плане"},0);
            var area=Section("Область проверки");area.Children.Add(_areaChoice);
            area.Children.Add(_dialog.Text("При выборе рамки после подтверждения выделите прямоугольник на плане. Проверяются потолки, задетые рамкой; прежние метки удаляются только внутри неё.",12,_dialog.Muted));
            pageCeil.Children.Add(_dialog.Panel(area));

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
                row.Use.Content=_dialog.Text(s.Name,12);row.Use.ToolTip=s.Name;
                row.Color.Click+=(o,e)=>PickSourceColor(row);PaintRow(row);
                var g=new Grid{Margin=new Thickness(3,2,3,2)};
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(104)});
                g.Children.Add(row.Use);Grid.SetColumn(row.Use,1);
                Grid.SetColumn(row.Group,2);g.Children.Add(row.Group);Grid.SetColumn(row.Color,3);g.Children.Add(row.Color);
                sources.Children.Add(g);_sourceEditors.Add(row);
            }
            pageElements.Children.Add(_dialog.Panel(sources));

            var cats=Section("Категории элементов");
            _lbCats=new FluentCheckList(_dialog){Height=205};
            foreach(var c in CategoryCatalog.Mep)_lbCats.Add(c.Cat,c.Name,c.Default);
            cats.Children.Add(_lbCats);
            _cbVisible=_dialog.Check("Только элементы, видимые на этом виде (фильтры, категории, скрытые элементы, режим связей)",true);
            _cbSkipVert=_dialog.Check("Не учитывать вертикальные элементы",false);
            _nVertDeg=new FluentNumberField(_dialog,cats,"Считать вертикальными при наклоне более, ° (5–89)",45,5,89);
            cats.Children.Add(_cbVisible);cats.Children.Add(_cbSkipVert);
            pageElements.Children.Add(_dialog.Panel(cats));

            var worksets=Section("Рабочие наборы проверяемых элементов");
            _lbWs=new FluentCheckList(_dialog){Height=180};
            worksets.Children.Add(_lbWs);
            var allNone=new StackPanel{Orientation=Orientation.Horizontal};
            allNone.Children.Add(MakeAction("Все",()=>_lbWs.SetAll(true)));
            allNone.Children.Add(MakeAction("Снять",()=>_lbWs.SetAll(false)));
            worksets.Children.Add(allNone);pageElements.Children.Add(_dialog.Panel(worksets));

            var labels=Section("Подписи");
            _tbMask=_dialog.Edit("{models} — {h} м",160);
            _cmbText=FluentTable.Combo(_dialog,_textTypes.Select(t=>$"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)").ToList());
            _cmbLabelMode=FluentTable.Combo(_dialog,new[]{"общая на группу","по разделам","по элементам"});
            labels.Children.Add(Two(Field("Формат подписи",_tbMask),Field("Тип текста",_cmbText),1,1));
            labels.Children.Add(Field("Группировка марок",_cmbLabelMode));
            _nCluster=new FluentNumberField(_dialog,labels,"Группировать элементы ближе, мм (0 — одна марка на потолок)",2000,0,100000);
            _nCluster.Box.ToolTip="Участки элементов ближе этого расстояния подписываются вместе; 0 — одна марка на потолок.";
            _nDedupe=new FluentNumberField(_dialog,labels,"Не повторять марки ближе, мм",5000,0,100000);
            _cbSpread=_dialog.Check("Раздвигать марки, чтобы не накладывались",true);
            _cbLight=_dialog.Check("Облегчённая графика для печати и DWG",true);
            labels.Children.Add(_cbSpread);labels.Children.Add(_cbLight);
            pageLabels.Children.Add(_dialog.Panel(labels));

            var graphics=Section("Цвет и штриховка потолка");
            _btnCeilColor=_dialog.MakeButton("");_btnCeilColor.Click+=(s,e)=>PickCeilingColor();PaintCeilButton();
            _cmbPattern=FluentTable.Combo(_dialog,_patterns.Select(p=>p.ToString()).ToList());
            graphics.Children.Add(Two(Field("Цвет потолка",_btnCeilColor),Field("Штриховка",_cmbPattern),1,2));
            _cbPaintCeil=_dialog.Check("Закрашивать потолок",true);
            _cbPaint=_dialog.Check("Подкрашивать участки цветами моделей",true);
            _cbDelete=_dialog.Check("Удалить прежние метки",true);
            graphics.Children.Add(_cbPaintCeil);graphics.Children.Add(_cbPaint);graphics.Children.Add(_cbDelete);
            _cmbHeightFrom=FluentTable.Combo(_dialog,new[]{"от уровня","от перекрытия АР под элементом (нет перекрытия — от уровня)","только от перекрытия АР (нет перекрытия — «?»)"});
            _cmbFloorWs=FluentTable.Combo(_dialog,new[]{"2_Архитектуры"});_cmbFloorWs.IsEditable=true;
            graphics.Children.Add(Two(Field("Отметка элементов",_cmbHeightFrom),Field("Рабочий набор перекрытий АР",_cmbFloorWs),1,1));
            graphics.Children.Add(_dialog.Text("Связи нельзя перекрасить напрямую через API. На плане рисуются области: потолок — его цветом, участки под потолком — цветом модели, над потолком — красным. Марки ставятся на текущем виде.",12,_dialog.Muted));
            pageGraphics.Children.Add(_dialog.Panel(graphics));

            _cmbCeilLink.SelectionChanged+=(s,e)=>{if(!_loading)LoadCeilCategories();};
            _cmbCeilCat.SelectionChanged+=(s,e)=>{if(!_loading)LoadCeilWorksets(null);};
            _cbAbove.Checked+=(s,e)=>_nGap.Box.IsEnabled=true;_cbAbove.Unchecked+=(s,e)=>_nGap.Box.IsEnabled=false;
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
            row.Color.Background=new SolidColorBrush(c);
            row.Color.Foreground=(s.R*299+s.G*587+s.B*114)/1000>140?Brushes.Black:Brushes.White;
            row.Color.Content=$"{s.R},{s.G},{s.B}";row.Color.ToolTip="Изменить цвет";
        }
        void PickCeilingColor()
        {
            if(FluentColorPicker.Show(_owner,"Цвет потолка",_cr,_cg,_cb,out var r,out var g,out var b))
            {_cr=r;_cg=g;_cb=b;PaintCeilButton();}
        }
        void PaintCeilButton()
        {
            var c=Color.FromRgb(_cr,_cg,_cb);_btnCeilColor.Background=new SolidColorBrush(c);
            _btnCeilColor.Foreground=(_cr*299+_cg*587+_cb*114)/1000>140?Brushes.Black:Brushes.White;
            _btnCeilColor.Content=$"{_cr},{_cg},{_cb}";
        }

        AbSource CeilSourceSel=>_cmbCeilLink.SelectedIndex>=0?_sources[_cmbCeilLink.SelectedIndex+1]:null;
        const string AllWs="<все рабочие наборы>";

        void LoadCeilCategories(string preferName=null)
        {
            _cmbCeilCat.ItemsSource=null;_cmbCeilCat.Items.Clear();var t=CeilSourceSel;
            if(t?.Doc==null){LoadCeilWorksets(null);return;}
            var old=Mouse.OverrideCursor;Mouse.OverrideCursor=Cursors.Wait;
            List<(long id,string name,int count)> list;
            try{list=AbCeilingService.CeilingCategories(t.Doc);}
            finally{Mouse.OverrideCursor=old;}
            foreach(var c in list)_cmbCeilCat.Items.Add(new CatItem{Id=c.id,Name=c.name,Count=c.count});
            int i=preferName!=null?list.FindIndex(c=>c.name==preferName):-1;
            if(i<0)i=list.FindIndex(c=>c.id==(long)DB.BuiltInCategory.OST_Ceilings);
            if(i<0)i=list.FindIndex(c=>c.id==(long)DB.BuiltInCategory.OST_Floors);
            if(list.Count>0)_cmbCeilCat.SelectedIndex=Math.Max(0,i);
            LoadCeilWorksets(null);
        }
        static string WsName(ComboBox c)
        {
            if(c.SelectedIndex<=0)return "";
            string it=c.SelectedItem as string??"";
            int p=it.LastIndexOf("  (",StringComparison.Ordinal);return p>0?it.Substring(0,p):it;
        }
        void LoadCeilWorksets(string prefer)
        {
            string keep=prefer??(_cmbCeilWs.SelectedItem as string);
            _cmbCeilWs.ItemsSource=null;_cmbCeilWs.Items.Clear();_cmbCeilWs.Items.Add(AllWs);
            if(CeilSourceSel?.Doc!=null&&_cmbCeilCat.SelectedItem is CatItem cat)
                foreach(var (name,count) in AbCeilingService.TargetWorksets(CeilSourceSel.Doc,cat.Id))_cmbCeilWs.Items.Add($"{name}  ({count})");
            int i=-1;
            if(!string.IsNullOrEmpty(keep))for(int k=1;k<_cmbCeilWs.Items.Count;k++)
            {string it=(string)_cmbCeilWs.Items[k];if(it==keep||it.StartsWith(keep+"  (",StringComparison.Ordinal)){i=k;break;}}
            _cmbCeilWs.SelectedIndex=Math.Max(0,i);
        }
        void UpdateCeilLevelsButton()=>_btnCeilLevels.Content=_ceilLevelSel.Count==0?"Уровни: все…":$"Уровней: {_ceilLevelSel.Count}…";

        void PickCeilingLevels()
        {
            var levels=AbCeilingService.LevelList(CeilSourceSel?.Doc);
            if(levels.Count==0){MessageBox.Show(_dialog,"В выбранной связи нет уровней.",_dialog.Title,MessageBoxButton.OK,MessageBoxImage.Information);return;}
            var d=new FluentDialog(_owner,"Уровни потолков",520,560,380,360);
            try
            {
                var body=new StackPanel();body.Children.Add(d.Text("Проверяются только потолки отмеченных уровней. Ничего не отмечено — все уровни.",12,d.Muted));
                var list=new FluentCheckList(d){Height=420};
                foreach(var (name,mm) in levels)list.Add(name,$"{name}   ({mm:0} мм)",_ceilLevelSel.Contains(name));
                body.Children.Add(list);
                var actions=new StackPanel{Orientation=Orientation.Horizontal};
                var all=d.MakeButton("Все");all.Click+=(s,e)=>list.SetAll(true);
                var none=d.MakeButton("Снять");none.Click+=(s,e)=>list.SetAll(false);
                actions.Children.Add(all);actions.Children.Add(none);body.Children.Add(actions);
                d.SetBody(d.Scroll(body));d.SetActions("Применить",()=>true);
                if(d.ShowDialog()!=true)return;
                _ceilLevelSel.Clear();foreach(string n in list.CheckedItems.Cast<string>())_ceilLevelSel.Add(n);
                if(_ceilLevelSel.Count==levels.Count)_ceilLevelSel.Clear();UpdateCeilLevelsButton();
            }
            finally{d.Close();}
        }

        void LoadWorksets(HashSet<string> excluded)
        {
            var keep=excluded??new HashSet<string>(_worksetNames.Where((x,i)=>!_lbWs.GetItemChecked(i)));
            var docs=_sources.Select(s=>s.Doc).ToList();_worksetNames.Clear();_worksetNames.AddRange(AbCeilingService.WorksetNames(docs));
            _lbWs.Clear();foreach(var n in _worksetNames)_lbWs.Add(n,n,!keep.Contains(n));
            if(_worksetNames.Count==0){_worksetNames.Add("(модели без рабочих наборов)");_lbWs.Add(_worksetNames[0],_worksetNames[0],true);}
        }

        bool Commit()
        {
            if(CeilSourceSel==null||!(_cmbCeilCat.SelectedItem is CatItem cat)){Warn("Выберите связь и категорию потолков.");return false;}
            if(_cbBelow.IsChecked!=true&&_cbAbove.IsChecked!=true){Warn("Отметьте, что искать: элементы под потолком и/или над потолком.");return false;}
            foreach(var row in _sourceEditors){row.Source.Use=row.Use.IsChecked==true;row.Source.Group=(row.Group.Text??"").Trim();}
            if(!_sources.Any(s=>s.Use)){Warn("Отметьте модели с проверяемыми элементами.");return false;}
            var cats=_lbCats.CheckedItems.Cast<DB.BuiltInCategory>().ToList();
            if(cats.Count==0){Warn("Отметьте категории элементов.");return false;}
            if(_cmbText.SelectedIndex<0){Warn("Выберите тип текста для марок.");return false;}
            if(!_nGap.Validate(_dialog,out var gap)||!_nVertDeg.Validate(_dialog,out var vert)||!_nCluster.Validate(_dialog,out var cluster)||!_nDedupe.Validate(_dialog,out var dedupe))return false;
            CeilSource=CeilSourceSel;
            Options=new AbOptions
            {
                CeilingLink=CeilSource.Key,CeilingCategoryId=cat.Id,CeilingWorkset=WsName(_cmbCeilWs),CeilingLevels=new HashSet<string>(_ceilLevelSel),
                ShowBelow=_cbBelow.IsChecked==true,ShowAbove=_cbAbove.IsChecked==true,GapMm=gap,Categories=cats,
                ExcludedWorksets=new HashSet<string>(_worksetNames.Where((x,i)=>!_lbWs.GetItemChecked(i))),
                SkipVertical=_cbSkipVert.IsChecked==true,VerticalDeg=vert,VisibleOnly=_cbVisible.IsChecked==true,
                LabelMask=_tbMask.Text.Trim(),TextTypeId=_textTypes[_cmbText.SelectedIndex].Id,
                PaintElements=_cbPaint.IsChecked==true,PaintCeiling=_cbPaintCeil.IsChecked==true,DeleteOld=_cbDelete.IsChecked==true,
                CeilR=_cr,CeilG=_cg,CeilB=_cb,
                CeilPattern=_cmbPattern.SelectedIndex>=0&&!_patterns[_cmbPattern.SelectedIndex].Solid?_patterns[_cmbPattern.SelectedIndex].Name:"",
                LabelMode=Math.Max(0,_cmbLabelMode.SelectedIndex),ClusterMm=cluster,DedupeMm=dedupe,
                SpreadLabels=_cbSpread.IsChecked==true,LightGraphics=_cbLight.IsChecked==true,
                HeightFrom=Math.Max(0,_cmbHeightFrom.SelectedIndex),FloorWorkset=_cmbFloorWs.Text.Trim(),
                AreaMode=_areaChoice.SelectedIndex==1
            };
            SaveSettings(cat.Name);return true;
        }

        static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","above_ceiling.ini");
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
                int ti=_sources.Skip(1).ToList().FindIndex(s=>s.Key==S("CeilLink",""));
                if(ti<0)ti=_sources.Skip(1).ToList().FindIndex(s=>s.Group=="АР");
                if(_cmbCeilLink.Items.Count>0){_cmbCeilLink.SelectedIndex=Math.Max(0,ti);LoadCeilCategories(S("CeilCat",null));}
                _ceilLevelSel.Clear();foreach(var n in S("CeilLevels","").Split('|').Where(x=>x.Length>0))_ceilLevelSel.Add(n);UpdateCeilLevelsButton();
                LoadCeilWorksets(S("CeilWs",""));
                _cbBelow.IsChecked=S("Below","1")=="1";_cbAbove.IsChecked=S("Above","0")=="1";
                _nGap.Box.Text=S("Gap","50");
                var catsSaved=S("Cats",null);
                if(catsSaved!=null){var set=new HashSet<string>(catsSaved.Split('|'));for(int i=0;i<CategoryCatalog.Mep.Length;i++)_lbCats.SetItemChecked(i,set.Contains(CategoryCatalog.Mep[i].Cat.ToString()));}
                LoadWorksets(new HashSet<string>(S("WsOff","").Split('|').Where(x=>x.Length>0)));
                _cbSkipVert.IsChecked=S("SkipVert","0")=="1";_nVertDeg.Box.Text=S("VertDeg","45");_cbVisible.IsChecked=S("VisibleOnly","1")=="1";
                _tbMask.Text=S("Mask",_tbMask.Text);
                int bestText=_textTypes.Select((t,i)=>(i,dd:Math.Abs(SystemLegendService.TextSizeMm(t)-2.5))).OrderBy(x=>x.dd).Select(x=>x.i).DefaultIfEmpty(-1).First();
                int savedText=_textTypes.FindIndex(t=>t.Name==S("Text","\u0001"));if(_cmbText.Items.Count>0)_cmbText.SelectedIndex=savedText>=0?savedText:Math.Max(0,bestText);
                _cmbLabelMode.SelectedIndex=int.TryParse(S("LabelMode","0"),out int lm)?Math.Max(0,Math.Min(2,lm)):0;
                _nCluster.Box.Text=S("Cluster","2000");_nDedupe.Box.Text=S("Dedupe","5000");
                _cbSpread.IsChecked=S("Spread","1")=="1";_cbLight.IsChecked=S("Light","1")=="1";
                _cbPaint.IsChecked=S("Paint","1")=="1";_cbPaintCeil.IsChecked=S("PaintCeil","1")=="1";_cbDelete.IsChecked=S("Delete","1")=="1";
                var cc=S("CeilColor","150,150,150").Split(',');if(cc.Length==3&&byte.TryParse(cc[0],out _cr)&&byte.TryParse(cc[1],out _cg)&&byte.TryParse(cc[2],out _cb))PaintCeilButton();
                int pi=_patterns.FindIndex(p=>!p.Solid&&p.Name==S("CeilPattern","\u0001"));if(pi<0)pi=_patterns.FindIndex(p=>!p.Solid&&!p.Model);if(_cmbPattern.Items.Count>0)_cmbPattern.SelectedIndex=Math.Max(0,pi);
                int.TryParse(S("HeightFrom","0"),out int hf);_cmbHeightFrom.SelectedIndex=Math.Max(0,Math.Min(2,hf));
                _cmbFloorWs.Text=S("FloorWs","2_Архитектуры");_areaChoice.Select(S("AreaMode","0")=="1"?1:0);
            }
            finally{_loading=false;}
            _nGap.Box.IsEnabled=_cbAbove.IsChecked==true;_nVertDeg.Box.IsEnabled=_cbSkipVert.IsChecked==true;_cmbFloorWs.IsEnabled=_cmbHeightFrom.SelectedIndex>0;
        }
        void SaveSettings(string catName)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));string T(string x)=>(x??"").Replace('\t',' ');
                var o=Options;var sb=new StringBuilder();
                sb.AppendLine("CeilLink\t"+T(o.CeilingLink));sb.AppendLine("CeilCat\t"+T(catName));sb.AppendLine("CeilWs\t"+T(o.CeilingWorkset));
                sb.AppendLine("CeilLevels\t"+T(string.Join("|",o.CeilingLevels)));sb.AppendLine("Below\t"+(o.ShowBelow?1:0));sb.AppendLine("Above\t"+(o.ShowAbove?1:0));
                sb.AppendLine("Gap\t"+o.GapMm.ToString(CultureInfo.InvariantCulture));sb.AppendLine("Cats\t"+string.Join("|",o.Categories));
                sb.AppendLine("WsOff\t"+T(string.Join("|",o.ExcludedWorksets)));sb.AppendLine("SkipVert\t"+(o.SkipVertical?1:0));
                sb.AppendLine("VertDeg\t"+o.VerticalDeg.ToString(CultureInfo.InvariantCulture));sb.AppendLine("VisibleOnly\t"+(o.VisibleOnly?1:0));
                sb.AppendLine("Mask\t"+T(o.LabelMask));sb.AppendLine("Text\t"+T(_textTypes[_cmbText.SelectedIndex].Name));sb.AppendLine("LabelMode\t"+o.LabelMode);
                sb.AppendLine("Cluster\t"+o.ClusterMm.ToString(CultureInfo.InvariantCulture));sb.AppendLine("Dedupe\t"+o.DedupeMm.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Spread\t"+(o.SpreadLabels?1:0));sb.AppendLine("Light\t"+(o.LightGraphics?1:0));sb.AppendLine("Paint\t"+(o.PaintElements?1:0));
                sb.AppendLine("PaintCeil\t"+(o.PaintCeiling?1:0));sb.AppendLine("Delete\t"+(o.DeleteOld?1:0));sb.AppendLine($"CeilColor\t{o.CeilR},{o.CeilG},{o.CeilB}");
                sb.AppendLine("CeilPattern\t"+T(o.CeilPattern));sb.AppendLine("HeightFrom\t"+o.HeightFrom);sb.AppendLine("FloorWs\t"+T(o.FloorWorkset));
                sb.AppendLine("AreaMode\t"+(o.AreaMode?1:0));
                foreach(var s in _sources)sb.AppendLine($"Src\t{T(s.Key)}\t{(s.Use?1:0)}\t{T(s.Group)}\t{s.R}\t{s.G}\t{s.B}");
                File.WriteAllText(FilePath,sb.ToString(),Encoding.UTF8);
            }
            catch{}
        }
        void Warn(string message)=>MessageBox.Show(_dialog,message,_dialog.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}