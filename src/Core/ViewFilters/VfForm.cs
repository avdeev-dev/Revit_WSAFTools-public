using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Color=System.Drawing.Color;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using UIApplication=Autodesk.Revit.UI.UIApplication;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    // Modal: transactions and model reads remain on the original command context.
    public class VfForm : IDisposable
    {
        const string Solid="<Сплошная заливка>";
        readonly UIApplication _app;
        readonly UIDocument _uidoc;
        readonly DB.Document _doc;
        readonly LinkSettings _ls;
        readonly List<LinkInfo> _links;
        readonly List<HlPattern> _patterns;
        readonly VfPreset[] _presets;
        readonly List<(long id,string name)> _allCats;
        readonly List<DB.View> _views;
        readonly HashSet<long> _viewSel=new HashSet<long>();
        readonly FluentDialog _window;
        readonly ObservableCollection<GraphicRow> links=new ObservableCollection<GraphicRow>(), cats=new ObservableCollection<GraphicRow>();
        readonly ObservableCollection<string> patterns=new ObservableCollection<string>();
        DataGrid _gLinks,_gCats,_gPresets;
        ComboBox _cmbAddCat;
        TextBox _tbLog,_presetName;
        FluentChoice _mode,_target;
        ComboBox _cmbCat,_cmbFam,_cmbType,_cmbParam,_cmbOp,_cmbVal,_cmbWs,_cmbPat,_cmbGroupVal,_cmbSetVal;
        CheckBox _cbParam,_cbHalf,_cbLines,_cbOnly,_cbViewParams,_cbHide;
        Slider _nTransp;
        TextBox _tbMask,_tbGroupParam,_tbSetParam;
        Button _btnColor,_btnViews;
        FluentCheckList _lbWsCats;
        byte _fr=255,_fg=0,_fb=0;
        SortedDictionary<string,SortedSet<string>> _famTypes=new SortedDictionary<string,SortedSet<string>>();
        bool closed;

        public VfForm(UIApplication app,int openPreset=-1)
        {
            _app=app;_uidoc=app.ActiveUIDocument;_doc=_uidoc.Document;
            _ls=LinkSettings.Load();_links=LinkService.ReadLinks(_doc,_ls);
            _patterns=FilterGraphicsService.Patterns(_doc);_presets=VfStore.Load();
            _views=ViewPicker.GraphicViews(_doc,true);
            _allCats=new List<(long,string)>();
            foreach(DB.Category c in _doc.Settings.Categories)
                if(c.Parent==null&&(c.CategoryType==DB.CategoryType.Model||c.CategoryType==DB.CategoryType.Annotation)&&!c.IsTagCategory&&c.get_AllowsVisibilityControl(_doc.ActiveView))
                    _allCats.Add((c.Id.Value,c.Name));
            _allCats=_allCats.OrderBy(c=>c.name,StringComparer.CurrentCultureIgnoreCase).ToList();
            patterns.Add(Solid);
            foreach(var p in _patterns.Where(p=>!p.Solid))if(!patterns.Contains(p.Name))patterns.Add(p.Name);
            _window=new FluentDialog(app.MainWindowHandle,"Фильтры видов — "+VersionInfo.Full,1180,790,680,500);
            _window.Closed+=(o,e)=>closed=true;
            BuildUi(openPreset);
        }
        public void ShowDialog(Forms.IWin32Window owner)=>_window.ShowDialog();
        public void Dispose(){if(!closed)_window.Close();}
        IntPtr Handle=>new WindowInteropHelper(_window).Handle;
        Button Btn(string text,Action run,bool primary=false)
        {
            var b=_window.MakeButton(text,primary);
            b.Click+=(o,e)=>{try{run();}catch(Exception ex){Log("ОШИБКА: "+ex.Message);}};
            return b;
        }
        void Label(StackPanel p,string text,bool heading=false)
        {
            var t=_window.Text(text,heading?15:12,heading?_window.Ink:_window.Muted);
            if(heading)t.FontWeight=FontWeights.SemiBold;
            t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);
        }
        ComboBox Combo(StackPanel p,string label,IEnumerable<object> values=null,bool editable=false)
        {
            Label(p,label);
            // Editable native WPF combo retains PART_EditableTextBox; the shared
            // non-editable template deliberately has no text editor.
            var c=FluentTable.Combo(_window,null,editable);

            if(values!=null)foreach(var item in values)c.Items.Add(item);
            p.Children.Add(c);return c;
        }
        TextBox Edit(StackPanel p,string label,string value)
        {
            Label(p,label);var t=_window.Edit(value,int.MaxValue);t.Margin=new Thickness(3);p.Children.Add(t);return t;
        }
        CheckBox Check(StackPanel p,string label,bool value=false)
        {
            var c=_window.Check(label,value);p.Children.Add(c);return c;
        }
        void BuildUi(int openPreset)
        {
            var root=new DockPanel{LastChildFill=true};
            var footer=new DockPanel();
            var close=Btn("Закрыть",()=>_window.Close());close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
            _tbLog=_window.Edit("",int.MaxValue);_tbLog.IsReadOnly=true;_tbLog.AcceptsReturn=true;_tbLog.TextWrapping=TextWrapping.Wrap;
            _tbLog.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;_tbLog.Height=90;_tbLog.VerticalContentAlignment=VerticalAlignment.Top;
            FluentTable.ThemeResources(_tbLog,_window);footer.Children.Add(_tbLog);
            var footerCard=_window.Panel(footer);DockPanel.SetDock(footerCard,Dock.Bottom);root.Children.Add(footerCard);
            var nav=new FluentChoice(_window,new[]{"Связи и категории","Быстрые кнопки","Создать фильтр"},openPreset>=0?1:0);
            DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
            var host=new ContentControl();root.Children.Add(host);
            var pages=new UIElement[]{BuildTab1(),BuildTab2(),BuildTab3()};
            nav.Changed+=i=>host.Content=pages[i];host.Content=pages[nav.SelectedIndex];
            if(openPreset>=0&&openPreset<VfStore.Count)_gPresets.SelectedIndex=openPreset;
            _window.SetBody(root);Log($"Активный вид: «{_doc.ActiveView?.Name}». Связей: {_links.Count}.");
        }

        public sealed class GraphicRow
        {
            internal LinkInfo Link;
            internal long CategoryId;
            public string Name{get;set;}
            public string Group{get;set;}
            public bool Use{get;set;}
            public bool Visible{get;set;}
            public bool Halftone{get;set;}
            public string Transparency{get;set;}
            public bool UseColor{get;set;}
            public byte R{get;set;}
            public byte G{get;set;}
            public byte B{get;set;}
            public string RGB=>R+","+G+","+B;
            public string Pattern{get;set;}
            public bool Lines{get;set;}
            internal void Set(VfGraphic g,bool use)
            {
                Use=use;Visible=g.Visible;Halftone=g.Halftone;Transparency=g.Transparency.ToString();UseColor=g.UseColor;
                R=g.R;G=g.G;B=g.B;Pattern=string.IsNullOrEmpty(g.Pattern)?Solid:g.Pattern;Lines=g.Lines;
            }
            internal VfGraphic Read()=>new VfGraphic{Visible=Visible,Halftone=Halftone,Transparency=int.TryParse(Transparency,out int n)?Math.Max(0,Math.Min(100,n)):0,UseColor=UseColor,R=R,G=G,B=B,Pattern=Pattern==Solid?"":Pattern??"",Lines=Lines};
        }
        DataGrid MakeGraphicGrid(ObservableCollection<GraphicRow> rows,bool link)
        {
            var g=FluentTable.Create(_window);g.CanUserSortColumns=false;g.SelectionMode=DataGridSelectionMode.Single;g.RowHeight=double.NaN;g.MinRowHeight=34;
            void CheckCol(string label,string name,double width)
            {
                var c=FluentTable.CheckColumn(_window,name);c.Header=label;c.Width=new DataGridLength(width);g.Columns.Add(c);
            }
            CheckCol("✓",nameof(GraphicRow.Use),44);
            g.Columns.Add(FluentTable.TextColumn(_window,link?"Связь":"Категория",nameof(GraphicRow.Name),2,true,150));
            if(link)g.Columns.Add(FluentTable.TextColumn(_window,"Раздел",nameof(GraphicRow.Group),1,true,70));
            CheckCol("Видна",nameof(GraphicRow.Visible),65);
            CheckCol("Полутон",nameof(GraphicRow.Halftone),80);
            g.Columns.Add(FluentTable.TextColumn(_window,"Прозр., %",nameof(GraphicRow.Transparency),1,false,84));
            CheckCol("Заливка",nameof(GraphicRow.UseColor),75);
            g.Columns.Add(FluentTable.TextColumn(_window,"Цвет RGB",nameof(GraphicRow.RGB),1,true,95));
            g.Columns.Add(FluentTable.ComboColumn(_window,"Штриховка",nameof(GraphicRow.Pattern),patterns,1.6,150));
            CheckCol("Линии",nameof(GraphicRow.Lines),62);
            g.ItemsSource=rows;return g;
        }
        void ChooseColor(DataGrid grid)
        {
            Commit(grid);
            if(!(grid.SelectedItem is GraphicRow r))return;
            using(var d=new Forms.ColorDialog{Color=Color.FromArgb(r.R,r.G,r.B),FullOpen=true})
                if(d.ShowDialog(new WindowWrapper(Handle))==Forms.DialogResult.OK)
                {
                    r.R=d.Color.R;r.G=d.Color.G;r.B=d.Color.B;r.UseColor=true;grid.Items.Refresh();
                }
        }
        void RememberPattern(GraphicRow r){if(!patterns.Contains(r.Pattern))patterns.Add(r.Pattern);}
        void Commit(DataGrid g){g.CommitEdit(DataGridEditingUnit.Cell,true);g.CommitEdit(DataGridEditingUnit.Row,true);}
        UIElement BuildTab1()
        {
            var panel=new DockPanel{LastChildFill=true};
            var actions=new WrapPanel();
            var apply=Btn("Применить к активному виду",()=>RunApply(LinkRules(),CatRules()),true);actions.Children.Add(apply);
            DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions);
            var content=new Grid();
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            var a=new DockPanel{LastChildFill=true};
            var h=new StackPanel();Label(h,"Связи целиком",true);Label(h,"Настройки относятся ко всем экземплярам отмеченных типов связей на активном виде, не меняют типы в модели.");
            h.Children.Add(Btn("Цвет выбранной связи",()=>ChooseColor(_gLinks)));
            DockPanel.SetDock(h,Dock.Top);a.Children.Add(h);
            foreach(var l in _links){var r=new GraphicRow{Link=l,Name=l.TypeName+(l.Loaded?"":" (выгружена)"),Group=l.Group};r.Set(new VfGraphic(),false);links.Add(r);}
            _gLinks=MakeGraphicGrid(links,true);a.Children.Add(_gLinks);content.Children.Add(a);
            var b=new DockPanel{LastChildFill=true};
            var head=new StackPanel();Label(head,"Категории на виде",true);Label(head,"Действуют на основную модель и связи «По основному виду».");
            var addRow=new WrapPanel();
            _cmbAddCat=FluentTable.Combo(_window,_allCats.Select(c=>c.name).ToList());_cmbAddCat.Width=230;addRow.Children.Add(_cmbAddCat);
            addRow.Children.Add(Btn("Добавить",()=>{if(_cmbAddCat.SelectedIndex>=0){var c=_allCats[_cmbAddCat.SelectedIndex];AddCatRow(c.id,c.name,new VfGraphic(),true);}}));
            addRow.Children.Add(Btn("Удалить",()=>{Commit(_gCats);if(_gCats.SelectedItem is GraphicRow r)cats.Remove(r);}));
            addRow.Children.Add(Btn("Цвет категории",()=>ChooseColor(_gCats)));
            head.Children.Add(addRow);DockPanel.SetDock(head,Dock.Top);b.Children.Add(head);
            _gCats=MakeGraphicGrid(cats,false);b.Children.Add(_gCats);Grid.SetRow(b,1);content.Children.Add(b);
            panel.Children.Add(content);return panel;
        }
        void AddCatRow(long id,string name,VfGraphic g,bool use)
        {
            var r=new GraphicRow{CategoryId=id,Name=name};r.Set(g,use);RememberPattern(r);cats.Add(r);
        }
        List<VfLinkRule> LinkRules(){Commit(_gLinks);return links.Where(r=>r.Use).Select(r=>new VfLinkRule{TypeName=r.Link.TypeName,Group=r.Link.Group,G=r.Read()}).ToList();}
        List<VfCatRule> CatRules(){Commit(_gCats);return cats.Where(r=>r.Use).Select(r=>new VfCatRule{CategoryId=r.CategoryId,CategoryName=r.Name,G=r.Read()}).ToList();}
        void LoadIntoGrids(VfPreset p)
        {
            Commit(_gLinks);Commit(_gCats);
            foreach(var r in links)r.Set(new VfGraphic(),false);
            foreach(var lr in p.Links)
            {
                var rows=links.Where(r=>r.Link.TypeName==lr.TypeName).ToList();
                if(rows.Count==0)rows=links.Where(r=>lr.Group.Length>0&&r.Link.Group==lr.Group).ToList();
                foreach(var r in rows){r.Set(lr.G,true);RememberPattern(r);}
            }
            cats.Clear();foreach(var c in p.Cats)AddCatRow(c.CategoryId,c.CategoryName,c.G,true);
            _gLinks.Items.Refresh();
        }
        void RunApply(List<VfLinkRule> links, List<VfCatRule> cats)
        {
            if (links.Count == 0 && cats.Count == 0) { Log("Отметьте ✓ строки связей или категорий."); return; }
            try
            {
                var v=_doc.ActiveView;
                var preview=VfService.Preview(_doc,v,links,cats,_ls);
                if(!ConfirmScope("Область графики вида",preview,new List<string>()))return;
                foreach(var l in VfService.Apply(_doc,v,links,cats,_ls))Log(l);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
        }


        public sealed class PresetRow
        {
            public int Number{get;set;}
            public string Name{get;set;}
            public string Description{get;set;}
        }
        UIElement BuildTab2()
        {
            var panel=new DockPanel{LastChildFill=true};
            var top=new StackPanel();Label(top,"Десять быстрых кнопок",true);
            Label(top,"Выберите строку и сохраните отмеченные настройки из первой вкладки. Связи запоминаются по имени, в другом проекте — по разделу.");
            _presetName=Edit(top,"Название выбранной кнопки","");
            var actions=new WrapPanel();
            actions.Children.Add(Btn("Переименовать",()=>{int i=Cur();if(i<0)return;var n=_presetName.Text.Trim();_presets[i].Name=n.Length>0?n:$"Настройка {i+1}";SavePresets();}));
            actions.Children.Add(Btn("Сохранить таблицы в кнопку",()=>{
                int i=Cur();if(i<0)return;
                var l=LinkRules();var c=CatRules();if(l.Count==0&&c.Count==0){Log("В таблицах нет отмеченных строк.");return;}
                _presets[i].Links=l;_presets[i].Cats=c;SavePresets();Log($"Кнопка {i+1} сохранена.");
            },true));
            actions.Children.Add(Btn("Загрузить в таблицы",()=>{int i=Cur();if(i>=0){LoadIntoGrids(_presets[i]);Log($"Кнопка {i+1} загружена.");}}));
            actions.Children.Add(Btn("Применить к виду",()=>{int i=Cur();if(i>=0)RunApply(_presets[i].Links,_presets[i].Cats);}));
            actions.Children.Add(Btn("Очистить",()=>{int i=Cur();if(i<0)return;_presets[i]=new VfPreset{Name=$"Настройка {i+1}"};SavePresets();Log($"Кнопка {i+1} очищена.");}));
            top.Children.Add(actions);DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
            _gPresets=FluentTable.Create(_window);_gPresets.IsReadOnly=true;_gPresets.CanUserSortColumns=false;_gPresets.SelectionMode=DataGridSelectionMode.Single;_gPresets.RowHeight=double.NaN;_gPresets.MinRowHeight=34;
            _gPresets.Columns.Add(FluentTable.TextColumn(_window,"№",nameof(PresetRow.Number),0.3,true,45));
            _gPresets.Columns.Add(FluentTable.TextColumn(_window,"Название",nameof(PresetRow.Name),1,true,130));
            var desc=FluentTable.TextColumn(_window,"Настройки",nameof(PresetRow.Description),3,true,200);
            var style=new Style(typeof(TextBlock),desc.ElementStyle);style.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.None));desc.ElementStyle=style;_gPresets.Columns.Add(desc);
            _gPresets.SelectionChanged+=(o,e)=>{int i=Cur();_presetName.Text=i<0?"":_presets[i].Name;};
            RefreshPresets(0);panel.Children.Add(_gPresets);return panel;
        }
        int Cur()=>_gPresets.SelectedItem is PresetRow r?r.Number-1:-1;
        void RefreshPresets(int selected){_gPresets.ItemsSource=_presets.Select((p,i)=>new PresetRow{Number=i+1,Name=p.Name,Description=p.Describe()}).ToList();_gPresets.SelectedIndex=selected;}
        void SavePresets(){int i=Cur();VfStore.Save(_presets);VfStore.RenameRibbon(_app,_presets);RefreshPresets(i);}

        UIElement BuildTab3()
        {
            var root=new StackPanel();
            var left=new StackPanel();Label(left,"Что фильтруем",true);
            _mode=new FluentChoice(_window,new[]{"По категории","По рабочему набору"},0);left.Children.Add(_mode);
            _cmbCat=Combo(left,"Категория",FilterGraphicsService.UsedCategories(_doc).Cast<object>());
            _cmbFam=Combo(left,"Семейство");_cmbType=Combo(left,"Типоразмер");
            _cbParam=Check(left,"Дополнительное условие по параметру");
            _cmbParam=Combo(left,"Параметр");_cmbOp=Combo(left,"Условие",HlAction.OpNames.Cast<object>());_cmbOp.SelectedIndex=0;
            _cmbVal=Combo(left,"Значение",null,true);
            _cmbWs=Combo(left,"Рабочий набор");
            if(_doc.IsWorkshared)foreach(var w in new DB.FilteredWorksetCollector(_doc).OfKind(DB.WorksetKind.UserWorkset).OrderBy(w=>w.Name,NaturalComparer.Instance))_cmbWs.Items.Add(new WsItem{W=w});
            Label(left,"Категории рабочего набора");_lbWsCats=new FluentCheckList(_window){MaxHeight=180,MinHeight=90};left.Children.Add(_lbWsCats);
            _cmbCat.SelectionChanged+=(o,e)=>LoadFamilies();_cmbFam.SelectionChanged+=(o,e)=>LoadTypes();_cmbParam.SelectionChanged+=(o,e)=>LoadValues();
            _mode.Changed+=i=>UpdateMode();if(_cmbCat.Items.Count>0)_cmbCat.SelectedIndex=0;
            var right=new StackPanel();Label(right,"Графика фильтра",true);
            _btnColor=Btn("Цвет",()=>{
                using(var d=new Forms.ColorDialog{Color=Color.FromArgb(_fr,_fg,_fb),FullOpen=true})
                    if(d.ShowDialog(new WindowWrapper(Handle))==Forms.DialogResult.OK){_fr=d.Color.R;_fg=d.Color.G;_fb=d.Color.B;PaintFilterColor();}
            });right.Children.Add(_btnColor);PaintFilterColor();
            _cmbPat=Combo(right,"Штриховка",patterns.Cast<object>());_cmbPat.SelectedIndex=0;
            var percent=_window.Text("Прозрачность: 0%",13);right.Children.Add(percent);
            _nTransp=new Slider{Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true,SmallChange=1,LargeChange=10,Margin=new Thickness(4)};
            _nTransp.ValueChanged+=(o,e)=>percent.Text="Прозрачность: "+(int)_nTransp.Value+"%";right.Children.Add(_nTransp);
            _cbHalf=Check(right,"Полутон");_cbLines=Check(right,"Линии цветом");_cbHide=Check(right,"Скрыть эти элементы");
            Label(right,"Фильтр и вид",true);_tbMask=Edit(right,"Маска имени","{cat}_{family}_{type}");
            Label(right,"Токены: {cat} {family} {type} {param} {value} {workset}");
            _cbOnly=Check(right,"Оставить только отфильтрованные");_cbViewParams=Check(right,"Заполнить параметры вида",true);
            _tbGroupParam=Edit(right,"Параметр группы","SMNX_Группа вида");_cmbGroupVal=Combo(right,"Значение группы",null,true);
            _tbSetParam=Edit(right,"Параметр комплекта","SMNX_Комплект");_cmbSetVal=Combo(right,"Значение комплекта",null,true);
            FillViewParamValues();_target=new FluentChoice(_window,new[]{"Активный вид","Выбранные виды"},0);right.Children.Add(_target);
            _btnViews=Btn("Выбрать виды…",()=>{
                if(ViewPicker.Show(Handle,_views,_viewSel,"Виды для фильтра"))_target.Select(_viewSel.Count>0?1:0);
                _btnViews.Content=_viewSel.Count==0?"Выбрать виды…":"Выбрано: "+_viewSel.Count;
            });right.Children.Add(_btnViews);right.Children.Add(Btn("Создать фильтр и применить",CreateFilter,true));
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(_window.Panel(left));var b=_window.Panel(right);Grid.SetColumn(b,1);grid.Children.Add(b);
            root.Children.Add(grid);UpdateMode();return _window.Scroll(root);
        }

        class WsItem { public DB.Workset W; public override string ToString() => W.Name; }

        void UpdateMode()
        {
            bool cat = (_mode.SelectedIndex==0);
            _cmbCat.IsEnabled = _cmbFam.IsEnabled = _cmbType.IsEnabled = _cbParam.IsEnabled = _cmbParam.IsEnabled = _cmbOp.IsEnabled = _cmbVal.IsEnabled = cat;
            _cmbWs.IsEnabled = _lbWsCats.IsEnabled = !cat;
            if (!cat && _lbWsCats.Count == 0)
            {
                _window.Cursor = Cursors.Wait;
                foreach (var c in VfFilterService.WorksetCategories(_doc)) _lbWsCats.Add(c,c.ToString(),true);
                _window.Cursor = null;
                if (_cmbWs.Items.Count > 0 && _cmbWs.SelectedIndex < 0) _cmbWs.SelectedIndex = 0;
            }
        }

        void LoadFamilies()
        {
            _cmbFam.Items.Clear(); _cmbType.Items.Clear(); _cmbParam.Items.Clear(); _cmbVal.Items.Clear();
            if (!(_cmbCat.SelectedItem is HlCategory c)) return;
            _window.Cursor = Cursors.Wait;
            _famTypes = VfFilterService.FamiliesAndTypes(_doc, c.Id);
            _cmbFam.Items.Add("<любое>");
            foreach (var f in _famTypes.Keys) _cmbFam.Items.Add(f);
            _cmbFam.SelectedIndex = 0;
            foreach (var p in FilterGraphicsService.FilterableParams(_doc, c.Id)) _cmbParam.Items.Add(p);
            if (_cmbParam.Items.Count > 0) _cmbParam.SelectedIndex = 0;
            _window.Cursor = null;
        }

        void LoadTypes()
        {
            _cmbType.Items.Clear();
            _cmbType.Items.Add("<любой>");
            if (_cmbFam.SelectedIndex > 0 && _famTypes.TryGetValue((string)_cmbFam.SelectedItem, out var types))
                foreach (var t in types) _cmbType.Items.Add(t);
            _cmbType.SelectedIndex = 0;
        }

        void LoadValues()
        {
            string keep = _cmbVal.Text;
            _cmbVal.Items.Clear();
            if (_cmbCat.SelectedItem is HlCategory c && _cmbParam.SelectedItem is HlParam p)
                try { foreach (var v in FilterGraphicsService.Values(_doc, c.Id, HlCond.Param, p)) _cmbVal.Items.Add(v); } catch { }
            _cmbVal.Text = keep;
        }

        void FillViewParamValues()
        {
            foreach (var (tb, cmb) in new[] { (_tbGroupParam, _cmbGroupVal), (_tbSetParam, _cmbSetVal) })
            {
                var vals = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.View v in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.View)))
                {
                    string s = v.LookupParameter(tb.Text.Trim())?.AsString();
                    if (!string.IsNullOrWhiteSpace(s)) vals.Add(s);
                }
                cmb.Items.Clear();
                foreach (var s in vals) cmb.Items.Add(s);
                cmb.Text = _doc.ActiveView?.LookupParameter(tb.Text.Trim())?.AsString() ?? "";
            }
        }

        void PaintFilterColor()
        {
            _btnColor.Background = StripFluentStyle.BrushOf(Color.FromArgb(_fr, _fg, _fb));
            _btnColor.Foreground = (_fr * 299 + _fg * 587 + _fb * 114) / 1000 > 140 ? Brushes.Black : Brushes.White;
            _btnColor.Content = $"{_fr},{_fg},{_fb}";
        }

        void CreateFilter()
        {
            var sp = new VfFilterSpec
            {
                ByWorkset = (_mode.SelectedIndex==1), Mask = _tbMask.Text.Trim(), OnlyFiltered = (_cbOnly.IsChecked==true),
                G = new VfGraphic
                {
                    Visible = !(_cbHide.IsChecked==true), UseColor = true, R = _fr, G = _fg, B = _fb, Halftone = (_cbHalf.IsChecked==true),
                    Transparency = (int)_nTransp.Value, Lines = (_cbLines.IsChecked==true),
                    Pattern = (string)_cmbPat.SelectedItem == Solid ? "" : (string)_cmbPat.SelectedItem ?? ""
                },
                FillViewParams = (_cbViewParams.IsChecked==true), GroupParam = _tbGroupParam.Text.Trim(), GroupValue = _cmbGroupVal.Text.Trim(),
                SetParam = _tbSetParam.Text.Trim(), SetValue = _cmbSetVal.Text.Trim()
            };
            if (sp.ByWorkset)
            {
                if (!(_cmbWs.SelectedItem is WsItem w)) { Log("Выберите рабочий набор (модель должна быть с рабочими наборами)."); return; }
                sp.Workset = w.W.Id; sp.WorksetName = w.W.Name;
                sp.WorksetCategories = _lbWsCats.CheckedItems.Cast<HlCategory>().Select(c => c.Id.Value).ToList();
                if (sp.WorksetCategories.Count == 0) { Log("Отметьте категории."); return; }
            }
            else
            {
                if (!(_cmbCat.SelectedItem is HlCategory c)) { Log("Выберите категорию."); return; }
                sp.CategoryId = c.Id.Value; sp.CategoryName = c.Name;
                sp.Family = _cmbFam.SelectedIndex > 0 ? (string)_cmbFam.SelectedItem : "";
                sp.Type = _cmbType.SelectedIndex > 0 ? (string)_cmbType.SelectedItem : "";
                if ((_cbParam.IsChecked==true) && _cmbParam.SelectedItem is HlParam p)
                    sp.ParamRule = new HlAction
                    {
                        Cond = HlCond.Param, CategoryId = c.Id.Value, CategoryName = c.Name, ParamId = p.Id.Value, ParamName = p.Name,
                        Op = (HlOp)Math.Max(0, _cmbOp.SelectedIndex), Value = _cmbVal.Text.Trim()
                    };
            }
            var views = _target.SelectedIndex==1 ? _views.Where(v => _viewSel.Contains(v.Id.Value)).ToList() : new List<DB.View> { _doc.ActiveView };
            if(views.Count==0||(_target.SelectedIndex==1&&views.Count!=_viewSel.Count)){Log("Выбранные виды отсутствуют или изменились. Выберите их заново.");return;}
            try
            {
                var preview=VfFilterService.Preview(_doc,views,sp);
                if(!ConfirmScope("Область фильтра",preview.Lines,preview.Blocking))return;
                foreach(var l in VfFilterService.Create(_doc,views,sp,preview.Signature))Log(l);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
        }


        bool ConfirmScope(string title,List<string> lines,List<string> blocking)
        {
            var d=new FluentDialog(Handle,title,740,490,450,330);
            var body=new StackPanel();
            var notice=d.Text(blocking.Count==0?"Проверьте область применения перед записью.":"Операция заблокирована: невыбранные виды могли бы измениться.",15);
            notice.FontWeight=FontWeights.SemiBold;notice.Margin=new Thickness(4);body.Children.Add(notice);
            if(blocking.Count>0)
            {
                var help=d.Text("Выберите все затрагиваемые виды или задайте другую маску фильтра. Старый общий фильтр сохранится; проверьте его действие на выбранных видах.",13,d.Muted);
                help.Margin=new Thickness(4);body.Children.Add(help);
                body.Children.Add(d.Text(VfScopeGuard.Excerpt(blocking,40)));
                Log("Операция отменена: "+VfScopeGuard.Excerpt(blocking,8));
            }
            body.Children.Add(d.Text(VfScopeGuard.Excerpt(lines,60)));
            d.SetBody(d.Panel(d.Scroll(body)));
            d.SetActions(blocking.Count==0?"Применить":"Закрыть",()=>true);
            return d.ShowDialog()==true&&blocking.Count==0;
        }

        void Log(string text){_tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");_tbLog.ScrollToEnd();}
    }
}
