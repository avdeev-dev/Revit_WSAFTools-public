using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    // Modal setup only: placement algorithm and command remain unchanged.
    public class OpeningForm : IDisposable
    {
        readonly OpeningOptions _o;
        readonly DB.Document doc;
        readonly int selectedCount;
        readonly DB.View activeView;
        readonly List<(long Id,string Text,string Group)> _links=new List<(long,string,string)>();
        readonly List<DB.View> _views;
        readonly Dictionary<TextBox,double> ranges=new Dictionary<TextBox,double>();
        readonly List<FixedRow> fixedRows=new List<FixedRow>();
        FluentDialog _window;
        FluentCheckList _lbLinks;
        CheckBox _cbPipes,_cbDucts,_cbTrays,_cbConduits,_cbIns,_cbColor,_cbAvoid,_cbAvoidKr,_cbAvoidSlab,_cbForce,_cbKrW,_cbKrF,_cbKrFd,_cbArW,_cbArF,_cbArC,_cbArR,_cbExtra,_cbMerge,_cbShafts,_cbDelete;
        ComboBox _cmbSymbol,_cmbInsert,_cmbExtraMode,_cmbShaftWs,_cmbScope,_cmbView;
        DataGrid _gridFixed;
        TextBox _tbW,_tbH,_tbD,_nClear,_nT1,_nT2,_nE1,_nE2,_nE3,_nProtrude,_nRound,_nMergeE,_nMergeB,_nWallGap,_nSlabGap;
        bool closed;
        public long ChosenViewId{get;private set;}
        public OpeningOptions Options=>_o;

        public OpeningForm(DB.Document doc,int selectedCount,DB.View activeView)
        {
            this.doc=doc;this.selectedCount=selectedCount;this.activeView=activeView;
            _o=OpeningOptions.Load();
            _views=new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v=>!v.IsTemplate&&(v is DB.ViewPlan||v is DB.ViewSection||v is DB.View3D))
                .OrderBy(v=>v.Name,NaturalComparer.Instance).ToList();
        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Расстановка отверстий — "+VersionInfo.Full,1150,790,620,470);
            _window.Closed+=(o,e)=>closed=true;
            Build();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Label(StackPanel p,string text,bool heading=false)
        {
            var t=_window.Text(text,heading?15:12,heading?_window.Ink:_window.Muted);
            if(heading)t.FontWeight=FontWeights.SemiBold;t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);
        }
        StackPanel Section(StackPanel parent,string title)
        {
            var p=new StackPanel();Label(p,title,true);parent.Children.Add(_window.Panel(p));return p;
        }
        CheckBox Cb(Panel p,string text,bool on)
        {
            var c=_window.Check("",on);c.Content=_window.Text(text);c.ToolTip=text;p.Children.Add(c);return c;
        }
        TextBox Edit(StackPanel p,string label,string value)
        {
            Label(p,label);var t=_window.Edit(value,int.MaxValue);t.Margin=new Thickness(3);p.Children.Add(t);return t;
        }
        TextBox Num(StackPanel p,string label,double value,double max)
        {
            if(double.IsNaN(value)||double.IsInfinity(value))value=0;
            var t=Edit(p,label,Math.Max(0,Math.Min(max,value)).ToString(CultureInfo.CurrentCulture));t.ToolTip=label+" (0–"+max+")";ranges[t]=max;return t;
        }
        ComboBox Combo(StackPanel p,string label,IEnumerable<string> values=null,bool editable=false)
        {
            Label(p,label);
            var c=editable?new ComboBox{IsEditable=true,IsTextSearchEnabled=false,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,MinHeight=30,Margin=new Thickness(3)}:FluentTable.Combo(_window,null);
            if(editable)FluentTable.ThemeResources(c,_window);
            if(values!=null)foreach(var v in values)c.Items.Add(v);
            p.Children.Add(c);return c;
        }
        WrapPanel Checks(StackPanel p){var w=new WrapPanel();p.Children.Add(w);return w;}
        void Build()
        {
            var root=new DockPanel{LastChildFill=true};
            var nav=new FluentChoice(_window,new[]{"Сети и конструкции","Бокс и зазоры","Смещения и габариты"},0);DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
            var content=new ContentControl();root.Children.Add(content);
            var pages=new UIElement[]{BuildNetworks(),BuildBox(),BuildOffsets()};
            nav.Changed+=i=>content.Content=pages[i];content.Content=pages[0];
            _window.SetBody(root);_window.SetActions("Расставить",Commit);
        }
        UIElement BuildNetworks()
        {
            var body=new StackPanel();
            var g1=Section(body,"Сети основной модели");var net=Checks(g1);
            _cbPipes=Cb(net,"Трубы",_o.Pipes);_cbDucts=Cb(net,"Воздуховоды",_o.Ducts);
            _cbTrays=Cb(net,"Кабельные лотки",_o.Trays);_cbConduits=Cb(net,"Короба",_o.Conduits);_cbIns=Cb(g1,"С учётом изоляции",_o.Insulation);
            _cmbScope=Combo(g1,"Область",new[]{"Вся модель","Активный вид","Выбранный вид",$"Выделенные элементы ({selectedCount})"});
            _cmbScope.SelectedIndex=Math.Max(0,Math.Min(3,_o.Scope==3&&selectedCount==0?0:(_o.ViewOnly&&_o.Scope==0?1:_o.Scope)));
            if(selectedCount>0&&_o.Scope!=3)_cmbScope.SelectedIndex=3;
            _cmbView=Combo(g1,"Вид",_views.Select(v=>v.Name));int av=activeView==null?-1:_views.FindIndex(v=>v.Id==activeView.Id);
            if(_cmbView.Items.Count>0)_cmbView.SelectedIndex=Math.Max(0,av);
            _cmbView.IsEnabled=_cmbScope.SelectedIndex==2;_cmbScope.SelectionChanged+=(o,e)=>_cmbView.IsEnabled=_cmbScope.SelectedIndex==2;
            var g2=Section(body,"Связи и конструкции");
            try
            {
                foreach (var li in LinkService.ReadLinks(doc, LinkSettings.Load()).Where(l => l.Loaded))
                    foreach (var inst in li.Instances)
                    {
                        string grp = string.IsNullOrEmpty(li.Group) ? "—" : li.Group;
                        _links.Add((inst.Id.Value, $"{li.TypeName}   [{grp}]", grp));
                    }
            }
            catch { }

            _lbLinks=new FluentCheckList(_window){Height=210};
            foreach(var l in _links)_lbLinks.Add(l.Id,l.Text,string.Equals(l.Group,"КР",StringComparison.OrdinalIgnoreCase)||string.Equals(l.Group,"АР",StringComparison.OrdinalIgnoreCase));
            var actions=new WrapPanel();var all=_window.MakeButton("Все");var none=_window.MakeButton("Снять");
            all.Click+=(o,e)=>_lbLinks.SetAll(true);none.Click+=(o,e)=>_lbLinks.SetAll(false);actions.Children.Add(all);actions.Children.Add(none);g2.Children.Add(actions);g2.Children.Add(_lbLinks);
            Label(g2,"КР");var kr=Checks(g2);
            _cbKrW=Cb(kr,"Стены",_o.KrWalls);_cbKrF=Cb(kr,"Перекрытия",_o.KrFloors);_cbKrFd=Cb(kr,"Фундаменты",_o.KrFound);
            Label(g2,"АР");var ar=Checks(g2);
            _cbArW=Cb(ar,"Стены",_o.ArWalls);_cbArF=Cb(ar,"Перекрытия",_o.ArFloors);_cbArC=Cb(ar,"Потолки",_o.ArCeilings);_cbArR=Cb(ar,"Крыши",_o.ArRoofs);
            Label(g2,"Раздел связи (КР / АР) задаётся в «Связанные файлы»; связь без раздела проверяется как АР.");
            var g3=Section(body,"Шахты и прежние боксы");
            _cbShafts=Cb(g3,"Шахты из рабочего набора",_o.Shafts);
            _cmbShaftWs=Combo(g3,"Рабочий набор шахт",null,true);
            try
            {
                if (doc.IsWorkshared)
                    foreach (var w in new DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset).Select(x => x.Name).OrderBy(x => x)) _cmbShaftWs.Items.Add(w);
            }
            catch { }
            _cmbShaftWs.Text = _o.ShaftWorkset;

            Label(g3,"Сети внутри шахты отдельных отверстий не получают: отверстие — по пересечению шахты с конструкцией, без зазора.");
            _cbDelete=Cb(g3,"Удалить прежние боксы плагина перед расстановкой",_o.DeleteOld);
            return _window.Scroll(body);
        }
        UIElement BuildBox()
        {
            var body=new StackPanel();
            var g4=Section(body,"Бокс — семейство обобщённой модели");
            _cmbSymbol=Combo(g4,"Семейство и тип");
            foreach (var s in new DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_GenericModel).OfClass(typeof(DB.FamilySymbol))
                         .Cast<DB.FamilySymbol>().Select(s => s.FamilyName + " : " + s.Name).OrderBy(x => x, NaturalComparer.Instance))
                _cmbSymbol.Items.Add(s);
            int si = _cmbSymbol.Items.IndexOf(_o.Symbol);
            if (si >= 0) _cmbSymbol.SelectedIndex = si; else if (_cmbSymbol.Items.Count > 0) _cmbSymbol.SelectedIndex = 0;

            _tbW=Edit(g4,"Параметр ширины",_o.PW);_tbH=Edit(g4,"Параметр высоты",_o.PH);_tbD=Edit(g4,"Параметр глубины",_o.PD);
            _cmbInsert=Combo(g4,"Точка вставки",new[]{"В центре бокса","В центре низа"});_cmbInsert.SelectedIndex=_o.BottomInsert?1:0;
            Label(g4,"Ось X — ширина, Y — глубина, Z — высота. Стена: ширина вдоль стены, глубина — толщина; плита: высота — толщина.");
            var g5=Section(body,"Зазоры");
            _nClear=Num(g5,"Зазор от грани элемента с каждой стороны, мм",_o.ClearMm,1000);
            _cbExtra=Cb(g5,"Дополнительный зазор по ЗнП (по длине отверстия)",_o.Extra);
            _nT1=Num(g5,"Первая граница длины, мм",_o.T1,10000);_nE1=Num(g5,"Добавка до первой границы, мм",_o.E1,1000);
            _nT2=Num(g5,"Вторая граница длины, мм",_o.T2,10000);_nE2=Num(g5,"Добавка до второй границы, мм",_o.E2,1000);
            _nE3=Num(g5,"Добавка свыше второй границы, мм",_o.E3,1000);
            _cmbExtraMode=Combo(g5,"Как добавлять зазор",new[]{"С каждой стороны","К размеру (всего)"});_cmbExtraMode.SelectedIndex=_o.ExtraPerSide?0:1;
            _nProtrude=Num(g5,"Выступ за грань конструкции, мм",_o.ProtrudeMm,500);
            _nRound=Num(g5,"Округление размера вверх, мм",_o.RoundMm,500);
            var g6=Section(body,"Объединение отверстий в одной стене / плите");
            _cbMerge=Cb(g6,"Объединять близкие отверстия",_o.Merge);
            _nMergeE=Num(g6,"Расстояние между элементами меньше, мм",_o.MergeElemMm,10000);_nMergeB=Num(g6,"Между гранями боксов меньше, мм",_o.MergeBoxMm,10000);
            Label(g6,"Объединённый бокс охватывает все отверстия группы.");
            return _window.Scroll(body);
        }
        public sealed class FixedRow
        {
            public string Family{get;set;}
            public string S1{get;set;}
            public string S2{get;set;}
        }
        UIElement BuildOffsets()
        {
            var body=new StackPanel();
            var g7=Section(body,"Подкраска, стены и перекрытия");
            _cbColor=Cb(g7,"Подкрасить боксы на виде",_o.Colorize);
            Label(g7,"Новый — зелёный, объединённый — синий, смещённый от стены — фиолетовый.");
            _cbAvoid=Cb(g7,"Смещать боксы в плитах от стен",_o.AvoidWalls);
            _cbAvoidKr=Cb(g7,"Учитывать также стены КР",_o.AvoidKrWalls);_cbAvoidKr.ToolTip="Снято — только стены АР; отмечено — стены АР и КР.";
            _nWallGap=Num(g7,"Стена у плиты в пределах, мм",_o.WallGapMm,5000);
            Label(g7,"По проекции на стену; трубы остаются внутри (иначе зазор подрезается по грани).");
            _cbAvoidSlab=Cb(g7,"Смещать боксы в стенах от перекрытий по высоте",_o.AvoidSlabs);
            _cbAvoidSlab.ToolTip="Бокс сдвигается вверх или вниз; если трубы не дают — подрезается по низу или верху плиты.";
            _nSlabGap=Num(g7,"Перекрытие за гранью стены в пределах, мм",_o.SlabGapMm,5000);
            _cbForce=Cb(g7,"Сдвигать, даже если трубы выйдут из бокса",_o.ForceShift);
            _cbForce.ToolTip="При включении бокс сдвигается даже при выходе трубы; в комментарии отмечается «ТРУБА ВЫХОДИТ ИЗ БОКСА».";
            void Update(){_cbAvoidKr.IsEnabled=_nWallGap.IsEnabled=_cbAvoid.IsChecked==true;_nSlabGap.IsEnabled=_cbAvoidSlab.IsChecked==true;}
            _cbAvoid.Checked+=(o,e)=>Update();_cbAvoid.Unchecked+=(o,e)=>Update();_cbAvoidSlab.Checked+=(o,e)=>Update();_cbAvoidSlab.Unchecked+=(o,e)=>Update();Update();
            var g8=Section(body,"Фиксированный габарит для семейств");
            var familyNames=new List<string>{""};
            foreach (var fn in new DB.FilteredElementCollector(doc).OfClass(typeof(DB.FamilySymbol)).Cast<DB.FamilySymbol>()
                         .Where(fs => fs.Category != null && fs.Category.CategoryType == DB.CategoryType.Model && fs.Category.Id.Value != (long)DB.BuiltInCategory.OST_GenericModel)
                         .Select(fs => fs.FamilyName).Distinct().OrderBy(x => x, NaturalComparer.Instance))
                familyNames.Add(fn);

            for(int i=0;i<10;i++)
            {
                var fx=i<_o.Fixed.Count?_o.Fixed[i]:null;string fam=fx?.Family??"";
                if(fam.Length>0&&!familyNames.Contains(fam))familyNames.Add(fam);
                fixedRows.Add(new FixedRow{Family=fam,S1=fx==null?"":fx.S1.ToString("0.##"),S2=fx==null?"":fx.S2.ToString("0.##")});
            }
            _gridFixed=FluentTable.Create(_window);_gridFixed.Height=370;_gridFixed.CanUserSortColumns=false;
            _gridFixed.Columns.Add(FluentTable.ComboColumn(_window,"Семейство",nameof(FixedRow.Family),familyNames,3,170));
            _gridFixed.Columns.Add(FluentTable.TextColumn(_window,"Р1, мм",nameof(FixedRow.S1),1,false,80));
            _gridFixed.Columns.Add(FluentTable.TextColumn(_window,"Р2, мм",nameof(FixedRow.S2),1,false,80));
            _gridFixed.ItemsSource=fixedRows;g8.Children.Add(_gridFixed);
            Label(g8,"Бокс этого размера по центру пересечения, без зазоров и объединения; трубы внутри него отдельных отверстий не получают. Стена: Р1 — вдоль стены, Р2 — высота; плита: Р1 — вдоль кромки, Р2 — поперёк.");
            return _window.Scroll(body);
        }
        bool Commit()
        {
            var values=new Dictionary<TextBox,double>();
            foreach(var entry in ranges)
            {
                var t=entry.Key;string v=t.Text.Trim();
                if((!double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out double n)&&!double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))||double.IsNaN(n)||double.IsInfinity(n)||n<0||n>entry.Value)
                {Warn("Проверьте числовое поле: "+t.ToolTip);return false;}
                values[t]=n;
            }
            if (_cmbSymbol.SelectedItem == null) { Warn("Загрузите в проект и выберите семейство бокса (обобщённая модель)."); return false; }
            if (!_lbLinks.CheckedItems.Any()) { Warn("Отметьте связи, с которыми искать пересечения."); return false; }
            _o.Pipes = (_cbPipes.IsChecked==true); _o.Ducts = (_cbDucts.IsChecked==true); _o.Trays = (_cbTrays.IsChecked==true); _o.Conduits = (_cbConduits.IsChecked==true);
            _o.Insulation = (_cbIns.IsChecked==true); _o.ViewOnly = false;
            _o.Scope = _cmbScope.SelectedIndex;
            if (_o.Scope == 2)
            {
                if (_cmbView.SelectedIndex < 0) { Warn("Выберите вид."); return false; }
                ChosenViewId = _views[_cmbView.SelectedIndex].Id.Value;
            }
            _o.Colorize = (_cbColor.IsChecked==true); _o.AvoidWalls = (_cbAvoid.IsChecked==true); _o.AvoidKrWalls = (_cbAvoidKr.IsChecked==true); _o.WallGapMm = values[_nWallGap]; _o.AvoidSlabs = (_cbAvoidSlab.IsChecked==true); _o.ForceShift = (_cbForce.IsChecked==true); _o.SlabGapMm = values[_nSlabGap];
            _gridFixed.CommitEdit(DataGridEditingUnit.Cell,true);_gridFixed.CommitEdit(DataGridEditingUnit.Row,true);
            _o.Fixed = new List<FixedSize>();
            foreach (var r in fixedRows)
            {
                string fam = (r.Family ?? "").Trim();
                if (fam.Length == 0) continue;
                double.TryParse((r.S1 ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s1);
                double.TryParse((r.S2 ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s2);
                if (s1 <= 0 || s2 <= 0 || double.IsNaN(s1) || double.IsNaN(s2) || double.IsInfinity(s1) || double.IsInfinity(s2)) { Warn($"Фиксированный габарит «{fam}»: укажите оба размера."); return false; }
                _o.Fixed.Add(new FixedSize { Family = fam, S1 = s1, S2 = s2 });
            }
            _o.KrWalls = (_cbKrW.IsChecked==true); _o.KrFloors = (_cbKrF.IsChecked==true); _o.KrFound = (_cbKrFd.IsChecked==true);
            _o.ArWalls = (_cbArW.IsChecked==true); _o.ArFloors = (_cbArF.IsChecked==true); _o.ArCeilings = (_cbArC.IsChecked==true); _o.ArRoofs = (_cbArR.IsChecked==true);
            _o.LinkIds = new HashSet<long>(_lbLinks.CheckedItems.Cast<long>());
            _o.Symbol = (string)_cmbSymbol.SelectedItem;
            _o.PW = _tbW.Text.Trim(); _o.PH = _tbH.Text.Trim(); _o.PD = _tbD.Text.Trim();
            _o.BottomInsert = _cmbInsert.SelectedIndex == 1;
            _o.ClearMm = values[_nClear]; _o.Extra = (_cbExtra.IsChecked==true); _o.ExtraPerSide = _cmbExtraMode.SelectedIndex == 0;
            _o.T1 = values[_nT1]; _o.T2 = values[_nT2]; _o.E1 = values[_nE1]; _o.E2 = values[_nE2]; _o.E3 = values[_nE3];
            _o.ProtrudeMm = values[_nProtrude]; _o.RoundMm = values[_nRound];
            _o.Merge = (_cbMerge.IsChecked==true); _o.MergeElemMm = values[_nMergeE]; _o.MergeBoxMm = values[_nMergeB];
            _o.Shafts = (_cbShafts.IsChecked==true); _o.ShaftWorkset = _cmbShaftWs.Text.Trim(); _o.DeleteOld = (_cbDelete.IsChecked==true);
            if (_o.T2 <= _o.T1) { Warn("Вторая граница доп. зазора должна быть больше первой."); return false; }

            _o.Save();return true;
        }
        void Warn(string text)=>MessageBox.Show(_window,text,_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}
