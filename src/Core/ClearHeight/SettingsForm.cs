using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using BIC = Autodesk.Revit.DB.BuiltInCategory;

namespace VKiPT.Utilities
{
    /// <summary>Owned WPF Fluent settings dialog. Analysis and model writes remain in ClearHeight services.</summary>
    public sealed class SettingsForm : IDisposable
    {
        sealed class CatItem
        {
            public BIC Cat; public string Name;
            public override string ToString()=>Name;
        }
        sealed class RoomRuleRow : INotifyPropertyChanged
        {
            string _minHeightText; bool _check;
            public string Type { get; }
            public int Count { get; }
            public string MinHeightText { get=>_minHeightText; set{if(_minHeightText==value)return;_minHeightText=value;Changed();} }
            public bool Check { get=>_check; set{if(_check==value)return;_check=value;Changed();} }
            public event PropertyChangedEventHandler PropertyChanged;
            public RoomRuleRow(string type,int count,string min,bool check){Type=type;Count=count;_minHeightText=min;_check=check;}
            void Changed([CallerMemberName]string name=null)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
        }
        sealed class DisciplineEditor
        {
            public DisciplineColor Model; public TextBox Name,Keywords; public Button Color,Remove;
        }
        sealed class SourceDisciplineEditor
        {
            public ModelSource Source; public TextBlock Auto; public ComboBox Assigned;
        }

        static readonly (string Caption,string Param)[] Params=
        {
            ("Имя помещения","ROOM_NAME"),("Назначение","ROOM_DEPARTMENT"),("Занятость","ROOM_OCCUPANCY")
        };
        static readonly System.Text.RegularExpressions.Regex ArName=new System.Text.RegularExpressions.Regex(
            @"(^|[_\-\s\.])(АР|AR)([_\-\s\.\d]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        const string AutoItem="(авто)";

        readonly CheckSettings _s;
        readonly Dictionary<string,RoomRule> _rules;
        readonly List<DisciplineColor> _discs;
        DisciplineColor _other;
        readonly IList<ModelSource> _sources;
        readonly Document _doc;
        readonly IntPtr _owner;
        readonly FluentDialog _dialog;
        readonly ObservableCollection<RoomRuleRow> _roomRows=new ObservableCollection<RoomRuleRow>();
        readonly List<DisciplineEditor> _discEditors=new List<DisciplineEditor>();
        readonly List<SourceDisciplineEditor> _sourceEditors=new List<SourceDisciplineEditor>();

        FluentNumberField _nMin,_nStep,_nCluster,_nPad,_nSlope,_nDepth,_nBulk,_nBottomOff,_nCalloutPad,_nDilate;
        FluentCheckList _lbFloorSrc,_lbMepSrc,_lbFloorCat,_lbMepCat;
        CheckBox _cbDelete,_cbExcel,_cbUseRooms,_cbOutside,_cbFill,_cbLegend,_cbFrames,_cbCallouts,_cbCopy,_cbCopyRange,_cbTiles;
        ComboBox _cmbRoomSrc,_cmbParam,_cmbLib;
        Button _btnLoad,_btnBulk,_btnOther;
        DataGrid _grid;
        TextBlock _lblRooms,_lblTiles;
        FluentChoice _fillChoice;
        StackPanel _disciplineRows,_sourceRows;
        public List<ModelSource> FloorSources { get; private set; }=new List<ModelSource>();
        public List<ModelSource> MepSources { get; private set; }=new List<ModelSource>();
        public ModelSource RoomSource { get; private set; }
        public ViewPlan LibraryView { get; private set; }

        public SettingsForm(CheckSettings s,IList<ModelSource> sources,Document doc,IntPtr owner)
        {
            _s=s;_doc=doc;_owner=owner;_sources=sources;
            _discs=s.Disciplines.Select(d=>d.Clone()).ToList();_other=s.OtherDiscipline.Clone();
            _rules=s.RoomRules.ToDictionary(kv=>kv.Key,kv=>new RoomRule{MinMm=kv.Value.MinMm,Check=kv.Value.Check},StringComparer.OrdinalIgnoreCase);
            _dialog=new FluentDialog(owner,"Проверка высоты в чистоте — "+VersionInfo.Display,980,800,760,560);
            BuildUi();UpdateRoomControls();if(_s.UseRooms)LoadRooms();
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
        FluentCheckList CheckList(IEnumerable values)
        {
            var list=new FluentCheckList(_dialog){Height=165};
            foreach(var value in values)
            {
                if(value is ModelSource src)list.Add(src,src.DisplayName,true);
                else if(value is CatItem cat)list.Add(cat,cat.Name,true);
            }
            return list;
        }

        void BuildUi()
        {
            var body=new StackPanel();
            var general=new StackPanel();var rooms=new StackPanel();var view=new StackPanel();var range=new StackPanel();
            AddTabs(body,new[]{"Общие","Помещения","Отображение","Секущие диапазоны"},new UIElement[]{general,rooms,view,range});
            BuildGeneral(general);BuildRooms(rooms);BuildView(view);BuildRange(range);
            var root=new StackPanel();root.Children.Add(body);_dialog.SetBody(_dialog.Scroll(root));
            _dialog.SetActions("Проверить",Commit);
        }

        void BuildGeneral(StackPanel page)
        {
            var numbers=Section("Параметры проверки");
            var left=new StackPanel();var right=new StackPanel();
            _nMin=new FluentNumberField(_dialog,left,"Общая минимальная высота в чистоте, мм",_s.MinClearHeightMm,100,20000);
            _nStep=new FluentNumberField(_dialog,left,"Шаг точек замера вдоль элементов, мм",_s.SampleStepMm,50,5000);
            _nCluster=new FluentNumberField(_dialog,left,"Объединять нарушения в зону в пределах, мм",_s.ClusterSizeMm,100,20000);
            _nPad=new FluentNumberField(_dialog,right,"Отступ рамки от зоны, мм",_s.MarkPaddingMm,0,5000);
            _nSlope=new FluentNumberField(_dialog,right,"Пропускать элементы с уклоном более, °",_s.MaxSlopeDeg,1,89);
            _nDepth=new FluentNumberField(_dialog,right,"Искать пол не глубже, мм (от низа элемента)",_s.MaxSearchDepthMm,500,50000);
            numbers.Children.Add(Two(left,right));page.Children.Add(_dialog.Panel(numbers));

            bool anyLinks=_sources.Any(x=>!x.IsHost);
            _lbFloorSrc=new FluentCheckList(_dialog){Height=160};_lbMepSrc=new FluentCheckList(_dialog){Height=160};
            foreach(var src in _sources)
            {
                bool isAr=!src.IsHost&&ArName.IsMatch(src.Key);
                bool floorDef=_s.HasSavedSources?_s.FloorSourceKeys.Contains(src.Key):(src.IsHost?!anyLinks:isAr);
                bool mepDef=_s.HasSavedSources?_s.MepSourceKeys.Contains(src.Key):(src.IsHost?!anyLinks:!isAr);
                _lbFloorSrc.Add(src,src.DisplayName,floorDef);_lbMepSrc.Add(src,src.DisplayName,mepDef);
            }
            var sources=Section("Модели для анализа");
            sources.Children.Add(Two(Field("Модели с полами (АР)",_lbFloorSrc),Field("Модели с инженерией (ОВ, ВК, ЭОМ…)",_lbMepSrc)));
            page.Children.Add(_dialog.Panel(sources));

            _lbFloorCat=new FluentCheckList(_dialog){Height=190};_lbMepCat=new FluentCheckList(_dialog){Height=190};
            foreach(var c in CategoryCatalog.Floor)_lbFloorCat.Add(new CatItem{Cat=c.Cat,Name=c.Name},c.Name,_s.FloorCategories.Contains(c.Cat));
            foreach(var c in CategoryCatalog.Mep)_lbMepCat.Add(new CatItem{Cat=c.Cat,Name=c.Name},c.Name,_s.MepCategories.Contains(c.Cat));
            var categories=Section("Категории");
            categories.Children.Add(Two(Field("Категории пола",_lbFloorCat),Field("Категории инженерии (низ элемента)",_lbMepCat)));
            page.Children.Add(_dialog.Panel(categories));

            _cbDelete=_dialog.Check("Удалить прежние метки на виде",_s.DeleteOldMarks);
            _cbExcel=_dialog.Check("Выгрузить отчёт в Excel",_s.ExportExcel);
            var output=Section("Результаты");output.Children.Add(_cbDelete);output.Children.Add(_cbExcel);page.Children.Add(_dialog.Panel(output));
        }

        void BuildRooms(StackPanel page)
        {
            _cbUseRooms=_dialog.Check("Учитывать помещения: своя минимальная высота для каждого типа помещения",_s.UseRooms);
            var source=FluentTable.Combo(_dialog,_sources.ToList());
            _cmbRoomSrc=source;
            int idx=_sources.ToList().FindIndex(x=>x.Key==_s.RoomSourceKey);
            if(idx<0)idx=_sources.ToList().FindIndex(x=>!x.IsHost&&ArName.IsMatch(x.Key));if(idx<0)idx=0;
            if(_cmbRoomSrc.Items.Count>0)_cmbRoomSrc.SelectedIndex=idx;
            _cmbParam=FluentTable.Combo(_dialog,Params.Select(p=>p.Caption).ToList());_cmbParam.IsEditable=true;
            var known=Params.FirstOrDefault(p=>p.Param==_s.RoomParam);_cmbParam.Text=known.Caption??_s.RoomParam;
            _btnLoad=MakeAction("Считать помещения",LoadRooms);
            var top=Section("Источник и параметр помещений");top.Children.Add(_cbUseRooms);
            top.Children.Add(Two(Field("Модель с помещениями",_cmbRoomSrc),Field("Тип помещения — по параметру",_cmbParam),1,1));
            top.Children.Add(_btnLoad);_lblRooms=_dialog.Text("Нажмите «Считать помещения». Можно ввести имя любого текстового параметра помещения.",12,_dialog.Muted);
            top.Children.Add(_lblRooms);page.Children.Add(_dialog.Panel(top));

            _grid=FluentTable.Create(_dialog);_grid.Height=330;_grid.MinHeight=180;_grid.SelectionMode=DataGridSelectionMode.Extended;_grid.SelectionUnit=DataGridSelectionUnit.FullRow;
            _grid.Columns.Add(FluentTable.TextColumn(_dialog,"Тип помещения",nameof(RoomRuleRow.Type),3,true,150));
            _grid.Columns.Add(FluentTable.TextColumn(_dialog,"Кол-во",nameof(RoomRuleRow.Count),0.7,true,60));
            _grid.Columns.Add(FluentTable.TextColumn(_dialog,"Мин. высота, мм",nameof(RoomRuleRow.MinHeightText),1.2,false,110));
            var check=FluentTable.CheckColumn(_dialog,nameof(RoomRuleRow.Check));check.Header="Проверять";check.Width=new DataGridLength(100);_grid.Columns.Add(check);
            _grid.ItemsSource=_roomRows;
            var table=Section("Минимальная высота и включение типов помещений");
            table.Children.Add(_grid);
            var bulk=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            _nBulk=new FluentNumberField(_dialog,bulk,"Высота для выделенных строк, мм",Clamp(_s.MinClearHeightMm,100,20000),100,20000);
            bulk.Children.Add(MakeAction("Применить",ApplyBulk));table.Children.Add(bulk);
            _cbOutside=_dialog.Check("Проверять места вне помещений (по общей минимальной высоте)",_s.CheckOutsideRooms);
            table.Children.Add(_cbOutside);
            table.Children.Add(_dialog.Text("Отмечаются только места, где расстояние от пола до низа элемента меньше высоты, заданной для типа помещения. Снимите «Проверять», чтобы исключить тип из проверки.",12,_dialog.Muted));
            page.Children.Add(_dialog.Panel(table));

            _cbUseRooms.Checked+=(s,e)=>{UpdateRoomControls();if(_roomRows.Count==0)LoadRooms();};
            _cbUseRooms.Unchecked+=(s,e)=>UpdateRoomControls();
            _cmbRoomSrc.SelectionChanged+=(s,e)=>{if(_cbUseRooms.IsChecked==true)LoadRooms();};
            _cmbParam.SelectionChanged+=(s,e)=>_dialog.Dispatcher.BeginInvoke(new Action(()=>{if(_cbUseRooms.IsChecked==true)LoadRooms();}));
        }

        void UpdateRoomControls()
        {
            bool on=_cbUseRooms?.IsChecked==true;
            if(_cmbRoomSrc!=null)_cmbRoomSrc.IsEnabled=on;
            if(_cmbParam!=null)_cmbParam.IsEnabled=on;
            if(_btnLoad!=null)_btnLoad.IsEnabled=on;
            if(_grid!=null)_grid.IsEnabled=on;
            if(_nBulk!=null)_nBulk.Box.IsEnabled=on;
            if(_cbOutside!=null)_cbOutside.IsEnabled=on;
        }
        string CurrentParam()
        {
            string t=_cmbParam.Text.Trim();if(t.Length==0)return "ROOM_NAME";
            foreach(var p in Params)if(string.Equals(p.Caption,t,StringComparison.OrdinalIgnoreCase))return p.Param;
            return t;
        }
        void LoadRooms()
        {
            SaveGridToRules(out _);_roomRows.Clear();
            if(!(_cmbRoomSrc.SelectedItem is ModelSource src))return;
            var old=System.Windows.Input.Mouse.OverrideCursor;System.Windows.Input.Mouse.OverrideCursor=System.Windows.Input.Cursors.Wait;
            try
            {
                var roomsData=RoomReader.Read(src,CurrentParam());
                var groups=roomsData.GroupBy(r=>r.TypeKey,StringComparer.OrdinalIgnoreCase).OrderBy(g=>g.Key,StringComparer.CurrentCultureIgnoreCase).ToList();
                _nMin.TryRead(out var min);if(min<100||min>20000)min=_s.MinClearHeightMm;
                foreach(var g in groups)
                {
                    _rules.TryGetValue(g.Key,out var rule);
                    _roomRows.Add(new RoomRuleRow(g.Key,g.Count(),((int)(rule?.MinMm??min)).ToString(CultureInfo.CurrentCulture),rule?.Check??true));
                }
                _lblRooms.Text=roomsData.Count==0?"В выбранной модели нет размещённых помещений.":$"Помещений: {roomsData.Count}, типов: {groups.Count}. Высоту можно править прямо в таблице.";
            }
            catch(Exception ex){_lblRooms.Text="Ошибка чтения помещений: "+ex.Message;}
            finally{System.Windows.Input.Mouse.OverrideCursor=old;}
        }
        bool SaveGridToRules(out string badType)
        {
            badType=null;
            _grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);
            foreach(var row in _roomRows)
            {
                string txt=(row.MinHeightText??"").Replace(" ","").Replace("\u00A0","");
                bool ok=double.TryParse(txt,NumberStyles.Float,CultureInfo.CurrentCulture,out double mm)||double.TryParse(txt,NumberStyles.Float,CultureInfo.InvariantCulture,out mm);
                if(!ok||mm<100||mm>20000){badType=badType??row.Type;continue;}
                _rules[row.Type]=new RoomRule{MinMm=mm,Check=row.Check};
            }
            return badType==null;
        }
        void ApplyBulk()
        {
            if(!_nBulk.Validate(_dialog,out var value))return;
            foreach(RoomRuleRow row in _grid.SelectedItems.Cast<RoomRuleRow>())row.MinHeightText=((int)value).ToString(CultureInfo.CurrentCulture);
        }

        void BuildView(StackPanel page)
        {
            var display=Section("Способ отображения нарушений");
            _cbFill=_dialog.Check("Закрашивать элементы, нарушающие высоту (цвет по разделу)",_s.MarkFill);
            _fillChoice=new FluentChoice(_dialog,new[]{"только нарушающий участок","элемент целиком"},_s.FillWholeElement?1:0);
            _cbLegend=_dialog.Check("Легенда цветов на виде",_s.DrawLegend);
            _cbFrames=_dialog.Check("Красные рамки и подписи зон",_s.MarkFrames);
            display.Children.Add(_cbFill);display.Children.Add(_fillChoice);display.Children.Add(_cbLegend);display.Children.Add(_cbFrames);
            page.Children.Add(_dialog.Panel(display));

            _disciplineRows=new StackPanel();
            var disciplines=Section("Разделы и цвета. Ключевые слова ищутся как отдельные слова в имени файла связи");
            var actions=new StackPanel{Orientation=Orientation.Horizontal};
            actions.Children.Add(MakeAction("Добавить раздел",()=>{
                SyncDiscs();_discs.Add(new DisciplineColor{Name="Новый",Keywords="",R=255,G=0,B=255});RebuildDisciplineRows();RefreshSources();
            }));
            _btnOther=_dialog.MakeButton("");_btnOther.Click+=(s,e)=>PickOther();PaintOther();
            actions.Children.Add(_dialog.Text("Цвет остальных моделей",12,_dialog.Muted));actions.Children.Add(_btnOther);
            disciplines.Children.Add(actions);disciplines.Children.Add(_disciplineRows);page.Children.Add(_dialog.Panel(disciplines));
            RebuildDisciplineRows();

            _sourceRows=new StackPanel();
            var sourceSection=Section("Раздел каждой модели (можно назначить вручную)");
            sourceSection.Children.Add(_sourceRows);page.Children.Add(_dialog.Panel(sourceSection));
            BuildSourceRows();RefreshSources(true);

            _cbFill.Checked+=(s,e)=>UpdateFillControls();_cbFill.Unchecked+=(s,e)=>UpdateFillControls();UpdateFillControls();
        }
        void UpdateFillControls()
        {
            bool enabled=_cbFill.IsChecked==true;_fillChoice.IsEnabled=enabled;_cbLegend.IsEnabled=enabled;
        }
        void RebuildDisciplineRows()
        {
            _disciplineRows.Children.Clear();_discEditors.Clear();
            var header=new Grid{Margin=new Thickness(3,0,3,4)};
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(150)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(110)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(38)});
            var h0=_dialog.Text("Раздел",12,_dialog.Muted);header.Children.Add(h0);
            var h1=_dialog.Text("Ключевые слова",12,_dialog.Muted);Grid.SetColumn(h1,1);header.Children.Add(h1);
            var h2=_dialog.Text("Цвет",12,_dialog.Muted);Grid.SetColumn(h2,2);header.Children.Add(h2);
            _disciplineRows.Children.Add(header);
            foreach(var d in _discs)
            {
                var ed=new DisciplineEditor{Model=d,Name=_dialog.Edit(d.Name,80),Keywords=_dialog.Edit(d.Keywords,500),Color=_dialog.MakeButton(""),Remove=_dialog.MakeButton("×")};
                ed.Color.Click+=(s,e)=>PickColor(d,ed.Color);ed.Remove.ToolTip="Удалить раздел";
                ed.Remove.Click+=(s,e)=>{SyncDiscs();_discs.Remove(d);RebuildDisciplineRows();RefreshSources();};
                ed.Name.LostFocus+=(s,e)=>{SyncDiscs();RefreshSources();};
                ed.Keywords.LostFocus+=(s,e)=>{SyncDiscs();RefreshSources();};
                PaintDisc(ed);
                var row=new Grid{Margin=new Thickness(3,2,3,2)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(150)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(110)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(38)});
                row.Children.Add(ed.Name);Grid.SetColumn(ed.Keywords,1);row.Children.Add(ed.Keywords);Grid.SetColumn(ed.Color,2);row.Children.Add(ed.Color);Grid.SetColumn(ed.Remove,3);row.Children.Add(ed.Remove);
                _disciplineRows.Children.Add(row);_discEditors.Add(ed);
            }
        }
        void SyncDiscs()
        {
            foreach(var ed in _discEditors){ed.Model.Name=(ed.Name.Text??"").Trim();ed.Model.Keywords=(ed.Keywords.Text??"").Trim();}
        }
        void PaintDisc(DisciplineEditor ed)
        {
            var d=ed.Model;var c=Color.FromRgb(d.R,d.G,d.B);
            ed.Color.Background=new SolidColorBrush(c);ed.Color.Foreground=(d.R*299+d.G*587+d.B*114)/1000>140?Brushes.Black:Brushes.White;
            ed.Color.Content=$"{d.R}, {d.G}, {d.B}";
        }
        void PickColor(DisciplineColor d,Button button)
        {
            if(FluentColorPicker.Show(_owner,"Цвет раздела — "+d.Name,d.R,d.G,d.B,out var r,out var g,out var b))
            {d.R=r;d.G=g;d.B=b;var ed=_discEditors.FirstOrDefault(x=>x.Model==d);if(ed!=null)PaintDisc(ed);}
        }
        void PickOther()
        {
            if(FluentColorPicker.Show(_owner,"Цвет остальных моделей",_other.R,_other.G,_other.B,out var r,out var g,out var b))
            {_other.R=r;_other.G=g;_other.B=b;PaintOther();}
        }
        void PaintOther()
        {
            if(_btnOther==null)return;var c=Color.FromRgb(_other.R,_other.G,_other.B);
            _btnOther.Background=new SolidColorBrush(c);_btnOther.Foreground=(_other.R*299+_other.G*587+_other.B*114)/1000>140?Brushes.Black:Brushes.White;
            _btnOther.Content=$"{_other.R}, {_other.G}, {_other.B}";
        }
        void BuildSourceRows()
        {
            _sourceRows.Children.Clear();_sourceEditors.Clear();
            var header=new Grid{Margin=new Thickness(3,0,3,4)};
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var h0=_dialog.Text("Модель",12,_dialog.Muted);header.Children.Add(h0);
            var h1=_dialog.Text("Определено автоматически",12,_dialog.Muted);Grid.SetColumn(h1,1);header.Children.Add(h1);
            var h2=_dialog.Text("Назначить",12,_dialog.Muted);Grid.SetColumn(h2,2);header.Children.Add(h2);
            _sourceRows.Children.Add(header);
            foreach(var src in _sources)
            {
                var ed=new SourceDisciplineEditor{Source=src,Auto=_dialog.Text("",12),Assigned=FluentTable.Combo(_dialog,new[]{AutoItem})};
                var row=new Grid{Margin=new Thickness(3,2,3,2)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                var name=_dialog.Text(src.DisplayName,12);name.ToolTip=src.DisplayName;row.Children.Add(name);
                Grid.SetColumn(ed.Auto,1);row.Children.Add(ed.Auto);Grid.SetColumn(ed.Assigned,2);row.Children.Add(ed.Assigned);
                _sourceRows.Children.Add(row);_sourceEditors.Add(ed);
            }
        }
        void RefreshSources(bool initial=false)
        {
            if(_sourceEditors.Count==0)return;
            SyncDiscs();
            var tmp=new CheckSettings{Disciplines=_discs,OtherDiscipline=_other};
            var names=new List<string>{AutoItem};names.AddRange(_discs.Select(d=>d.Name).Where(n=>n.Length>0).Distinct());names.Add(_other.Name);
            foreach(var ed in _sourceEditors)
            {
                ed.Auto.Text=tmp.AutoDiscipline(ed.Source.Doc?.Title??ed.Source.DisplayName).Name;
                string current=initial?(_s.DisciplineOverrides.TryGetValue(ed.Source.Key,out var ov)?ov:AutoItem):ed.Assigned.SelectedItem as string;
                ed.Assigned.ItemsSource=names;ed.Assigned.SelectedItem=names.Contains(current)?current:AutoItem;
            }
        }

        void BuildRange(StackPanel page)
        {
            var explanation=Section("Секущие диапазоны и выносные виды");
            explanation.Children.Add(_dialog.Text("Выносной вид на каждую зону: секущая плоскость = пол + требуемая высота, низ — чуть выше пола. Элементы выше секущей плоскости не отображаются — видны только нарушающие требование.",12,_dialog.Muted));
            _cbCallouts=_dialog.Check("Создавать выносные виды с локальным секущим диапазоном для каждой зоны",_s.MakeCallouts);
            explanation.Children.Add(_cbCallouts);
            var nums=new StackPanel();
            _nBottomOff=new FluentNumberField(_dialog,nums,"Низ секущего диапазона выше пола, мм",_s.CalloutBottomOffsetMm,0,2000);
            _nCalloutPad=new FluentNumberField(_dialog,nums,"Запас вида вокруг зоны, мм",_s.CalloutPadMm,0,10000);
            explanation.Children.Add(nums);
            _cbCopy=_dialog.Check("Размещать все результаты на копии текущего вида (исходный вид не меняется)",_s.TargetCopyView);
            _cbCopyRange=_dialog.Check("Задать копии вида секущий диапазон по общей минимальной высоте (весь план показывает только элементы ниже нормы)",_s.CopyViewRange);
            explanation.Children.Add(_cbCopy);explanation.Children.Add(_cbCopyRange);
            page.Children.Add(_dialog.Panel(explanation));

            var tile=Section("Фрагменты плана плиткой");
            _cbTiles=_dialog.Check("Копировать шаблонные квадраты в клетки с нарушениями",_s.UsePlanRegionTiles);
            tile.Children.Add(_cbTiles);
            var views=new List<string>();
            if(_doc!=null)
            {
                views=new FilteredElementCollector(_doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                    .Where(v=>!v.IsTemplate&&(v.ViewType==ViewType.FloorPlan||v.ViewType==ViewType.EngineeringPlan))
                    .Select(v=>v.Name).OrderBy(n=>n).ToList();
            }
            _cmbLib=FluentTable.Combo(_dialog,views);
            int i=views.IndexOf(_s.TileLibraryView);if(i<0)i=views.FindIndex(n=>n.IndexOf("шаблон",StringComparison.OrdinalIgnoreCase)>=0);
            if(i<0&&_doc?.ActiveView!=null)i=views.IndexOf(_doc.ActiveView.Name);if(i>=0)_cmbLib.SelectedIndex=i;
            tile.Children.Add(Field("Вид с шаблонами фрагментов",_cmbLib));
            _nDilate=new FluentNumberField(_dialog,tile,"Расширить покрытие вокруг нарушений, клеток",_s.TileDilate,0,3);
            var checkRow=new StackPanel{Orientation=Orientation.Horizontal};
            var btnCheck=MakeAction("Проверить шаблоны",()=>{
                var lib=FindLibView();if(lib==null){_lblTiles.Text="Выберите вид с шаблонами.";return;}
                var notes=new List<string>();var templates=PlanRegionTiles.ReadTemplates(_doc,lib,notes);
                _lblTiles.Text=PlanRegionTiles.Describe(templates)+(notes.Count>0?" "+string.Join(" ",notes):"");
            });
            _lblTiles=_dialog.Text("",12,_dialog.Muted);checkRow.Children.Add(btnCheck);checkRow.Children.Add(_lblTiles);tile.Children.Add(checkRow);
            tile.Children.Add(_dialog.Text("Подготовка: на плане того же уровня нарисуйте одинаковые квадраты-фрагменты, задайте каждому секущий диапазон и поместите внутрь текст с высотой секущей плоскости от уровня в мм. Для каждой клетки с нарушением копируется ближайший шаблон не ниже требуемой высоты.",12,_dialog.Muted));
            page.Children.Add(_dialog.Panel(tile));

            void Update()
            {
                bool callouts=_cbCallouts.IsChecked==true;_nBottomOff.Box.IsEnabled=_nCalloutPad.Box.IsEnabled=callouts;
                _cbCopyRange.IsEnabled=_cbCopy.IsChecked==true;
                bool tiles=_cbTiles.IsChecked==true&&_doc!=null;_cmbLib.IsEnabled=_nDilate.Box.IsEnabled=btnCheck.IsEnabled=tiles;
            }
            _cbCallouts.Checked+=(s,e)=>Update();_cbCallouts.Unchecked+=(s,e)=>Update();
            _cbCopy.Checked+=(s,e)=>Update();_cbCopy.Unchecked+=(s,e)=>Update();
            _cbTiles.Checked+=(s,e)=>Update();_cbTiles.Unchecked+=(s,e)=>Update();Update();
        }

        ViewPlan FindLibView()
        {
            string name=_cmbLib.SelectedItem as string;
            if(_doc==null||string.IsNullOrEmpty(name))return null;
            return new FilteredElementCollector(_doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v=>!v.IsTemplate&&v.Name==name);
        }
        bool Commit()
        {
            FloorSources=_lbFloorSrc.CheckedItems.Cast<ModelSource>().ToList();
            MepSources=_lbMepSrc.CheckedItems.Cast<ModelSource>().ToList();
            var floorCats=_lbFloorCat.CheckedItems.Cast<CatItem>().Select(c=>c.Cat).ToList();
            var mepCats=_lbMepCat.CheckedItems.Cast<CatItem>().Select(c=>c.Cat).ToList();
            if(FloorSources.Count==0||MepSources.Count==0||floorCats.Count==0||mepCats.Count==0)
            {Warn("Выберите хотя бы одну модель и категорию для пола и для инженерии (вкладка «Общие»).");return false;}
            bool gridOk=SaveGridToRules(out string bad);
            if(_cbUseRooms.IsChecked==true)
            {
                RoomSource=_cmbRoomSrc.SelectedItem as ModelSource;
                if(RoomSource==null){Warn("Выберите модель с помещениями.");return false;}
                if(!gridOk){Warn($"Некорректная высота для типа «{bad}» (допустимо 100–20000 мм).");return false;}
                if(_roomRows.Count==0){Warn("Нажмите «Считать помещения» — в таблице нет типов помещений.");return false;}
            }
            if(!_nMin.Validate(_dialog,out var min)||!_nStep.Validate(_dialog,out var step)||!_nCluster.Validate(_dialog,out var cluster)||
               !_nPad.Validate(_dialog,out var pad)||!_nSlope.Validate(_dialog,out var slope)||!_nDepth.Validate(_dialog,out var depth)||
               !_nBottomOff.Validate(_dialog,out var bottom)||!_nCalloutPad.Validate(_dialog,out var calloutPad)||!_nDilate.Validate(_dialog,out var dilate))return false;

            _s.MinClearHeightMm=min;_s.SampleStepMm=step;_s.ClusterSizeMm=cluster;_s.MarkPaddingMm=pad;_s.MaxSlopeDeg=slope;_s.MaxSearchDepthMm=depth;
            _s.DeleteOldMarks=_cbDelete.IsChecked==true;_s.ExportExcel=_cbExcel.IsChecked==true;
            _s.HasSavedSources=true;_s.FloorSourceKeys=FloorSources.Select(x=>x.Key).Distinct().ToList();_s.MepSourceKeys=MepSources.Select(x=>x.Key).Distinct().ToList();
            _s.FloorCategories=floorCats;_s.MepCategories=mepCats;
            _s.UseRooms=_cbUseRooms.IsChecked==true;if(_cmbRoomSrc.SelectedItem is ModelSource rs)_s.RoomSourceKey=rs.Key;
            _s.RoomParam=CurrentParam();_s.CheckOutsideRooms=_cbOutside.IsChecked==true;_s.RoomRules=_rules;
            SyncDiscs();
            if(_discs.Any(d=>string.IsNullOrWhiteSpace(d.Name))){Warn("У каждого раздела должно быть название (вкладка «Отображение»).");return false;}
            _s.MarkFill=_cbFill.IsChecked==true;_s.FillWholeElement=_fillChoice.SelectedIndex==1;_s.DrawLegend=_cbLegend.IsChecked==true;_s.MarkFrames=_cbFrames.IsChecked==true;
            _s.MakeCallouts=_cbCallouts.IsChecked==true;_s.CalloutBottomOffsetMm=bottom;_s.CalloutPadMm=calloutPad;
            _s.TargetCopyView=_cbCopy.IsChecked==true;_s.CopyViewRange=_cbCopy.IsChecked==true&&_cbCopyRange.IsChecked==true;
            _s.UsePlanRegionTiles=_cbTiles.IsChecked==true;_s.TileDilate=(int)dilate;
            if(_cmbLib.SelectedItem is string libName)_s.TileLibraryView=libName;
            if(_s.UsePlanRegionTiles){LibraryView=FindLibView();if(LibraryView==null){Warn("Выберите вид с шаблонами фрагментов плана (вкладка «Секущие диапазоны»).");return false;}}
            if(!_s.MarkFill&&!_s.MarkFrames&&!_s.MakeCallouts&&!_s.CopyViewRange&&!_s.UsePlanRegionTiles)
            {Warn("Выберите хотя бы один способ показа нарушений: закраску, рамки или секущие диапазоны.");return false;}
            _s.Disciplines=_discs;_s.OtherDiscipline=_other;_s.DisciplineOverrides.Clear();
            foreach(var ed in _sourceEditors)
            {
                string v=ed.Assigned.SelectedItem as string;
                if(!string.IsNullOrEmpty(v)&&v!=AutoItem)_s.DisciplineOverrides[ed.Source.Key]=v;
            }
            return true;
        }
        void Warn(string message)=>MessageBox.Show(_dialog,message,_dialog.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
        static double Clamp(double value,double min,double max)=>Math.Max(min,Math.Min(max,value));
    }
}