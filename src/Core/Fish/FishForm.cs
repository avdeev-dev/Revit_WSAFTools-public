using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms=System.Windows.Forms;
using Document=Autodesk.Revit.DB.Document;
using RevitLinkInstance=Autodesk.Revit.DB.RevitLinkInstance;
using FamilySymbol=Autodesk.Revit.DB.FamilySymbol;
using GraphicsStyle=Autodesk.Revit.DB.GraphicsStyle;

namespace VKiPT.Utilities
{
    internal class FishForm:IDisposable
    {
        readonly Document _doc;
        readonly List<RevitLinkInstance> _links;
        readonly List<FamilySymbol> _syms;
        readonly List<GraphicsStyle> _styles;
        readonly List<FloorRow> floors=new List<FloorRow>();
        FluentDialog _window;
        FluentCheckList _lbLinks;
        StackPanel _floorHost;
        TextBox _tbWords;
        ComboBox _cmbSym,_cmbAxis,_cmbGroups,_cmbStyle;
        TextBox _nScale,_nFloor,_nBoxH,_nMinW,_nMaxW,_nGap,_nCluster,_nArch,_nBGap;
        CheckBox _cbPer;
        TextBlock _lblInfo;
        bool _busy,closed;
        int _collectedAxis=-1;
        public FishOptions Options{get;}
        public List<FishRoom> Rooms{get;private set;}=new List<FishRoom>();
        public FamilySymbol Symbol=>_cmbSym.SelectedIndex>0?_syms[_cmbSym.SelectedIndex-1]:null;
        public GraphicsStyle LineStyle=>_cmbStyle.SelectedIndex>0?_styles[_cmbStyle.SelectedIndex-1]:null;

        public FishForm(Document doc)
        {
            _doc = doc;
            Options = FishOptions.Load();
            _links = FishService.Links(doc);
            _syms = FishService.Symbols(doc);
            _styles = FishService.LineStyles(doc);


        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Рыба для схем ВК",1120,790,680,480);
            _window.Closed+=(o,e)=>closed=true;
            Build();Reload();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Label(StackPanel p,string text,bool title=false)
        {
            var t=_window.Text(text,title?15:12,title?_window.Ink:_window.Muted);if(title)t.FontWeight=FontWeights.SemiBold;
            t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);
        }
        ComboBox Combo(StackPanel p,string label,IEnumerable<string> items)
        {Label(p,label);var c=FluentTable.Combo(_window,items.ToList());p.Children.Add(c);return c;}
        TextBox Num(StackPanel p,string label,double value,double min,double max)
        {
            Label(p,label);if(double.IsNaN(value)||double.IsInfinity(value))value=min;
            var t=_window.Edit(Math.Max(min,Math.Min(max,value)).ToString(CultureInfo.CurrentCulture),24);t.Margin=new Thickness(3);
            t.ToolTip=label+" ("+min+"–"+max+")";p.Children.Add(t);return t;
        }
        Button Btn(string label,Action action){var b=_window.MakeButton(label);b.Click+=(o,e)=>{try{action();}catch(Exception ex){Warn(ex.Message);}};return b;}
        void Build()
        {
            var root=new DockPanel{LastChildFill=true};
            var nav=new FluentChoice(_window,new[]{"Связи и помещения","Параметры схемы"},0);
            DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
            var host=new ContentControl();root.Children.Add(host);
            var rooms=new DockPanel{LastChildFill=true};
            var top=new StackPanel();Label(top,"Связи АР",true);
            _lbLinks=new FluentCheckList(_window){Height=110};
            var names=_links.Select(FishService.LinkName).ToList();
            var checks=names.Select(n=>Options.Links.Count>0?Options.Links.Contains(n):IsAr(n)).ToList();
            for(int i=0;i<names.Count;i++)_lbLinks.Add(names[i],names[i],checks[i]||!checks.Any(x=>x));
            top.Children.Add(_lbLinks);
            var refresh=Btn("Обновить помещения",Reload);top.Children.Add(refresh);
            Label(top,"Помещения по этажам — уникальные наименования",true);
            DockPanel.SetDock(top,Dock.Top);rooms.Children.Add(top);
            var footer=new StackPanel();Label(footer,"Слова для отбора (через «;»)");
            _tbWords=_window.Edit(Options.Keywords,int.MaxValue);footer.Children.Add(_tbWords);
            var buttons=new WrapPanel();
            buttons.Children.Add(Btn("Отметить по словам",()=>{Options.Keywords=_tbWords.Text;SetAll(n=>Options.KeywordMatch(n));}));
            buttons.Children.Add(Btn("Все",()=>SetAll(n=>true)));buttons.Children.Add(Btn("Снять",()=>SetAll(n=>false)));footer.Children.Add(buttons);
            _lblInfo=_window.Text("",12,_window.Muted);footer.Children.Add(_lblInfo);
            DockPanel.SetDock(footer,Dock.Bottom);rooms.Children.Add(footer);
            _floorHost=new StackPanel();rooms.Children.Add(_window.Scroll(_floorHost));

            var settings=new StackPanel();Label(settings,"Семейство помещения",true);
            _cmbSym=Combo(settings,"Элемент узла",new[]{"<без помещений — только контур здания>"}.Concat(_syms.Select(FishService.SymName)));
            int si = _syms.FindIndex(s => FishService.SymName(s) == Options.Symbol);
            if (si < 0) si = _syms.FindIndex(s => s.FamilyName == Options.Symbol);
            if (si < 0) si = _syms.FindIndex(s => s.FamilyName.StartsWith("SMNX_DC_ВК_т_Помещение", StringComparison.OrdinalIgnoreCase));
            if (si < 0) si = _syms.FindIndex(s => s.FamilyName.IndexOf("Помещение", StringComparison.OrdinalIgnoreCase) >= 0);
            _cmbSym.SelectedIndex = si + 1;

            _cmbSym.ToolTip="Параметры экземпляра: SMNX_Ширина, SMNX_Высота и SMNX_Наименование.";
            Label(settings,"Размеры схемы",true);
            _nScale=Num(settings,"Масштаб чертёжного вида, 1:",Options.Scale,1,1000);
            _nFloor=Num(settings,"Высота этажа на схеме, мм",Options.FloorMm,1000,20000);
            _nBoxH=Num(settings,"Высота кубика помещения, мм",Options.BoxHMm,300,10000);
            _nMinW=Num(settings,"Ширина кубика — от, мм",Options.BoxMinWMm,300,20000);
            _nMaxW=Num(settings,"Ширина кубика — до, мм",Options.BoxMaxWMm,300,20000);
            _nGap=Num(settings,"Зазор между кубиками, мм",Options.BoxGapMm,0,5000);
            Label(settings,"Развёртка и корпуса",true);
            _cmbAxis=Combo(settings,"Ось развёртки",new[]{"Вдоль оси X модели","Вдоль оси Y модели"});_cmbAxis.SelectedIndex=Options.Axis==1?1:0;
            _cmbGroups=Combo(settings,"Корпуса / секции",new[]{"По расположению","Каждая связь — корпус"});_cmbGroups.SelectedIndex=Options.Groups==1?1:0;
            _nCluster=Num(settings,"Помещения ближе — один корпус, мм",Options.ClusterMm,0,50000);
            _nArch=Num(settings,"Разрыв на этаже больше — проём, мм",Options.ArchMm,500,50000);
            _nBGap=Num(settings,"Зазор между корпусами, мм",Options.BuildGapMm,0,100000);
            _cmbStyle=Combo(settings,"Стиль линий контура",new[]{"<по умолчанию>"}.Concat(_styles.Select(g=>g.Name)));
            int li2 = _styles.FindIndex(g => g.Name == Options.LineStyle);
            if (li2 < 0 && string.IsNullOrEmpty(Options.LineStyle)) li2 = _styles.FindIndex(g => g.Name.IndexOf("Тонкие", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);

            _cmbStyle.SelectedIndex=li2+1;
            _cbPer=_window.Check("",Options.PerGroup);_cbPer.Content=_window.Text("Помещение — в каждом корпусе (иначе один раз на этаж)");settings.Children.Add(_cbPer);
            Label(settings,"Будет создан чертёжный вид: контур по этажам, подземная часть, подписи этажей и выбранные помещения. Положение — по координатам модели, упрощённо.");
            var pages=new UIElement[]{_window.Panel(rooms),_window.Scroll(_window.Panel(settings))};
            nav.Changed+=i=>host.Content=pages[i];host.Content=pages[0];
            _lbLinks.Changed+=()=>{if(!_busy)try{Reload();}catch(Exception ex){Warn(ex.Message);}};
            _window.SetBody(root);_window.SetActions("Создать схему",Commit);
        }
        static bool IsAr(string n)
        {
            string u = " " + (n ?? "").ToUpperInvariant().Replace('_', ' ').Replace('-', ' ').Replace('.', ' ') + " ";
            return u.Contains(" АР ") || u.Contains(" AR ") || u.Contains("АРХ") || u.Contains(" АРХИТ");
        }

        List<RevitLinkInstance> CheckedLinks() =>
            Enumerable.Range(0, _links.Count).Where(i => _lbLinks.GetItemChecked(i)).Select(i => _links[i]).ToList();


        sealed class RoomRow
        {
            internal string Key,Name;
            internal CheckBox Check;
        }
        sealed class FloorRow
        {
            internal StackPanel Body;
            internal CheckBox All;
            internal List<RoomRow> Rooms=new List<RoomRow>();
        }
        void Reload()
        {
            _window.Cursor=Cursors.Wait;_busy=true;
            try
            {
                StoreState();
                _collectedAxis=_cmbAxis.SelectedIndex;
                Rooms=FishService.Collect(_doc,CheckedLinks(),_collectedAxis);
                floors.Clear();_floorHost.Children.Clear();
                foreach(var f in FishService.Floors(Rooms))
                {
                    string el=(f.Elev>=0?"+":"")+(U.ToMm(f.Elev)/1000.0).ToString("0.000",CultureInfo.InvariantCulture);
                    string name=$"{f.Name} ({el}) — наименований: {f.Names.Count}"+(f.Under?" · подземный / паркинг":"");
                    var floor=new FloorRow{Body=new StackPanel()};
                    var card=new StackPanel();var head=new DockPanel();
                    var toggle=_window.MakeButton("Развернуть");
                    DockPanel.SetDock(toggle,Dock.Right);head.Children.Add(toggle);
                    floor.All=_window.Check("",false);floor.All.Content=_window.Text(name);floor.All.ToolTip=name;head.Children.Add(floor.All);card.Children.Add(head);
                    foreach(var kv in f.Names)
                    {
                        string key=FishOptions.Key(f.Name,kv.Key);
                        bool on=Options.Checked.Contains(key)||(!Options.Unchecked.Contains(key)&&Options.KeywordMatch(kv.Key));
                        var box=_window.Check("",on);box.Content=_window.Text(kv.Value>1?$"{kv.Key} ×{kv.Value}":kv.Key);
                        box.Margin=new Thickness(20,2,3,2);floor.Body.Children.Add(box);
                        floor.Rooms.Add(new RoomRow{Key=key,Name=kv.Key,Check=box});
                        void Changed(){if(_busy)return;_busy=true;try{Sync(floor);}finally{_busy=false;}UpdateInfo();}
                        box.Checked+=(o,e)=>Changed();box.Unchecked+=(o,e)=>Changed();
                    }
                    void SetFloor(bool on){if(_busy)return;_busy=true;try{foreach(var r in floor.Rooms)r.Check.IsChecked=on;}finally{_busy=false;}UpdateInfo();}
                    floor.All.Checked+=(o,e)=>SetFloor(true);floor.All.Unchecked+=(o,e)=>SetFloor(false);
                    Sync(floor);
                    floor.Body.Visibility=floor.Rooms.Any(r=>r.Check.IsChecked==true)?Visibility.Visible:Visibility.Collapsed;
                    toggle.Content=floor.Body.Visibility==Visibility.Visible?"Свернуть":"Развернуть";
                    toggle.Click+=(o,e)=>{bool open=floor.Body.Visibility!=Visibility.Visible;floor.Body.Visibility=open?Visibility.Visible:Visibility.Collapsed;toggle.Content=open?"Свернуть":"Развернуть";};
                    card.Children.Add(floor.Body);floors.Add(floor);_floorHost.Children.Add(_window.Panel(card));
                }
            }
            catch{Rooms=new List<FishRoom>();floors.Clear();_floorHost.Children.Clear();throw;}
            finally{_busy=false;_window.Cursor=null;UpdateInfo();}
        }
        static void Sync(FloorRow f){f.All.IsChecked=f.Rooms.Count>0&&f.Rooms.All(r=>r.Check.IsChecked==true);}
        void SetAll(Func<string,bool> pred)
        {
            _busy=true;try{foreach(var f in floors){foreach(var r in f.Rooms)r.Check.IsChecked=pred(r.Name);Sync(f);}}finally{_busy=false;}UpdateInfo();
        }
        void StoreState()
        {
            foreach(var r in floors.SelectMany(f=>f.Rooms))
                if(r.Check.IsChecked==true){Options.Checked.Add(r.Key);Options.Unchecked.Remove(r.Key);}
                else{Options.Unchecked.Add(r.Key);Options.Checked.Remove(r.Key);}
        }
        void UpdateInfo()
        {
            int on=floors.Sum(f=>f.Rooms.Count(r=>r.Check.IsChecked==true));
            _lblInfo.Text=Rooms.Count==0?(_links.Count==0?"В проекте нет загруженных связей.":"В отмеченных связях нет помещений (с площадью и наименованием)."):$"Помещений в связях: {Rooms.Count}; этажей: {floors.Count}; отмечено для схемы: {on}.";
        }
        static double Read(TextBox t,double min,double max)
        {
            string v=t.Text.Trim();
            if((!double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out double n)&&!double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))||double.IsNaN(n)||double.IsInfinity(n)||n<min||n>max)throw new ArgumentException("Проверьте поле: "+t.ToolTip);
            return n;
        }
        bool Commit()
        {
            try
            {
                if(Rooms.Count==0){Warn("Нет помещений — отметьте связи АР с помещениями.");return false;}
                double scale=Read(_nScale,1,1000),floor=Read(_nFloor,1000,20000),h=Read(_nBoxH,300,10000),w1=Read(_nMinW,300,20000),w2=Read(_nMaxW,300,20000),gap=Read(_nGap,0,5000),cluster=Read(_nCluster,0,50000),arch=Read(_nArch,500,50000),bgap=Read(_nBGap,0,100000);
                if(scale!=Math.Truncate(scale)){Warn("Масштаб должен быть целым числом.");return false;}
                StoreState();
                Options.Links=new HashSet<string>(_lbLinks.CheckedItems.Cast<string>());
                Options.Symbol=Symbol!=null?FishService.SymName(Symbol):"";
                Options.Scale=(int)scale;Options.FloorMm=floor;Options.BoxHMm=h;Options.BoxMinWMm=Math.Min(w1,w2);Options.BoxMaxWMm=Math.Max(w1,w2);
                Options.BoxGapMm=gap;Options.Axis=_cmbAxis.SelectedIndex;Options.Groups=_cmbGroups.SelectedIndex;
                Options.ClusterMm=cluster;Options.ArchMm=arch;Options.BuildGapMm=bgap;Options.PerGroup=_cbPer.IsChecked==true;
                Options.LineStyle=LineStyle?.Name??"";Options.Keywords=_tbWords.Text;
                if(_collectedAxis!=Options.Axis)Rooms=FishService.Collect(_doc,CheckedLinks(),Options.Axis);
                Options.Save();return true;
            }
            catch(Exception ex){Warn(ex.Message);return false;}
        }
        void Warn(string text)=>MessageBox.Show(_window,text,_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}
