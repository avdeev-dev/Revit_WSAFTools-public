using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using Pipe=Autodesk.Revit.DB.Plumbing.Pipe;
using PipeType=Autodesk.Revit.DB.Plumbing.PipeType;

namespace VKiPT.Utilities
{
    // One settings contract, two independent command windows. Revit services
    // and transactions remain in the original callers.
    public class AutoTagForm:IDisposable
    {
        const string None="<не маркировать>";
        readonly DB.Document _doc;
        readonly List<PipeType> _pipeTypes;
        readonly List<DB.FamilySymbol> _pipeTags,_accTags;
        readonly List<DB.GraphicsStyle> _lineStyles;
        readonly List<DB.DimensionType> _dimTypes;
        readonly List<TagRow> rows=new List<TagRow>();
        readonly List<NumberField> numbers=new List<NumberField>();
        readonly List<string> tagNames=new List<string>();
        readonly HashSet<long> used;
        readonly int selectionCount;
        readonly bool _dims;
        FluentDialog window;
        DataGrid _grid;
        ComboBox _cmbAcc,_cmbShelf,_cmbDimType,_cmbDimPrio;
        CheckBox _cbRisers,_cbLifts,_cbHoriz,_cbAcc,_cbOnce,_cbLeader,_cbBundles,_cbSkip,_cbDelete,_cbSelected,_cbAvoid,
            _cbStack,_cbDimRisers,_cbDimHoriz,_cbDimLinks,_cbDimHost,_cbDimWalls,_cbDimGrids,_cbDimSkip,_cbDimJog;
        NumberField _nCluster,_nDimMax,_nDimOff,_nGridMax,_nJog,_nLift,_nMinLen,_nEvery,_nGap,_nDimGap,_nDimRiserGroup;
        bool closed;
        public AtOptions Options{get;private set;}
        static string TagName(DB.FamilySymbol s)=>$"{s.FamilyName} : {s.Name}";
        public AutoTagForm(DB.Document doc,DB.View view,int selectedCount,bool dimensions=false)
        {
            _dims = dimensions;
            _doc = doc;
            var usedTypes = new HashSet<long>(new DB.FilteredElementCollector(doc, view.Id).OfClass(typeof(Pipe)).Select(p => p.GetTypeId().Value));
            _pipeTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>()
                .OrderByDescending(t => usedTypes.Contains(t.Id.Value)).ThenBy(t => t.Name, NaturalComparer.Instance).ToList();
            List<DB.FamilySymbol> Tags(params DB.BuiltInCategory[] cats) =>
                new DB.FilteredElementCollector(doc).OfClass(typeof(DB.FamilySymbol)).Cast<DB.FamilySymbol>()
                    .Where(s => s.Category != null && cats.Any(c => s.Category.Id.Value == (long)c))
                    .OrderBy(s => TagName(s), NaturalComparer.Instance).ToList();
            _pipeTags = Tags(DB.BuiltInCategory.OST_PipeTags, DB.BuiltInCategory.OST_MultiCategoryTags);
            _accTags = Tags(DB.BuiltInCategory.OST_PipeAccessoryTags, DB.BuiltInCategory.OST_MultiCategoryTags);
            _lineStyles = SystemLegendService.LineStyles(doc);
            _dimTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.DimensionType)).Cast<DB.DimensionType>()
                .Where(t => t.StyleType == DB.DimensionStyleType.Linear).OrderBy(t => t.Name, NaturalComparer.Instance).ToList();


            used=usedTypes;selectionCount=selectedCount;
        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            window=new FluentDialog(owner?.Handle??IntPtr.Zero,(_dims?"Размеры на виде":"Автомаркировка")+" — "+VersionInfo.Full, _dims?720:1120,790,540,470);
            window.Closed+=(o,e)=>closed=true;Build();LoadSettings();_grid.Items.Refresh();UpdateDeletion();
            return window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(window!=null&&!closed)window.Close();}
        void Label(StackPanel p,string text,bool title=false)
        {
            var t=window.Text(text,title?15:12,title?window.Ink:window.Muted);
            if(title)t.FontWeight=FontWeights.SemiBold;t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);
        }
        CheckBox Cb(StackPanel p,string caption,bool on)
        {
            var c=window.Check("",on);c.Content=window.Text(caption);c.ToolTip=caption;p.Children.Add(c);return c;
        }
        ComboBox Combo(StackPanel p,string label,IEnumerable<string> values,int index=0)
        {
            Label(p,label);var c=FluentTable.Combo(window,values.ToList());if(c.Items.Count>0)c.SelectedIndex=Math.Max(0,Math.Min(index,c.Items.Count-1));p.Children.Add(c);return c;
        }
        sealed class NumberField
        {
            internal readonly TextBox Box;
            internal readonly decimal Minimum,Maximum;
            internal NumberField(TextBox box,decimal min,decimal max){Box=box;Minimum=min;Maximum=max;}
            internal bool TryRead(out decimal value)
            {
                string v=Box.Text.Trim();
                return (decimal.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out value)||decimal.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out value))&&value>=Minimum&&value<=Maximum&&value==decimal.Truncate(value);
            }
            internal decimal Value{get{if(!TryRead(out var value))throw new ArgumentException("Некорректное значение: "+Box.ToolTip);return value;}set=>Box.Text=Math.Max(Minimum,Math.Min(Maximum,value)).ToString(CultureInfo.CurrentCulture);}
        }
        NumberField Num(StackPanel p,string label,decimal value,decimal min,decimal max)
        {
            Label(p,label);var box=window.Edit(value.ToString(CultureInfo.CurrentCulture),24);box.ToolTip=label+" ("+min+"–"+max+")";
            var n=new NumberField(box,min,max);numbers.Add(n);p.Children.Add(box);return n;
        }
        public sealed class TagRow
        {
            internal PipeType Pipe;
            public string Name{get;set;}
            public string Riser{get;set;}
            public string Lift{get;set;}
            public string Horiz{get;set;}
        }
        void Build()
        {
            var tags=new DockPanel{LastChildFill=true};
            var top=new StackPanel();Label(top,"Марки по типам труб",true);Label(top,"Типы, присутствующие на виде, располагаются первыми.");
            var bulk=window.MakeButton("Как в первой строке — всем");
            bulk.Click+=(o,e)=>{CommitGrid();if(rows.Count==0)return;foreach(var r in rows){r.Riser=rows[0].Riser;r.Lift=rows[0].Lift;r.Horiz=rows[0].Horiz;}_grid.Items.Refresh();};
            top.Children.Add(bulk);DockPanel.SetDock(top,Dock.Top);tags.Children.Add(top);
            var acc=new StackPanel();_cmbAcc=Combo(acc,"Марка арматуры",new[]{None}.Concat(_accTags.Select(TagName)),_accTags.Count>0?1:0);
            DockPanel.SetDock(acc,Dock.Bottom);tags.Children.Add(acc);
            tagNames.Add(None);tagNames.AddRange(_pipeTags.Select(TagName));
            string def=tagNames.Count>1?tagNames[1]:None;
            foreach(var t in _pipeTypes)rows.Add(new TagRow{Pipe=t,Name=t.Name+(used.Contains(t.Id.Value)?"":" (нет на виде)"),Riser=def,Lift=def,Horiz=def});
            _grid=FluentTable.Create(window);_grid.CanUserSortColumns=false;_grid.SelectionUnit=DataGridSelectionUnit.CellOrRowHeader;
            _grid.Columns.Add(FluentTable.TextColumn(window,"Тип трубы",nameof(TagRow.Name),1.2,true,160));
            _grid.Columns.Add(FluentTable.ComboColumn(window,"Стояк",nameof(TagRow.Riser),tagNames,1.5,160));
            _grid.Columns.Add(FluentTable.ComboColumn(window,"Подъём / опуск",nameof(TagRow.Lift),tagNames,1.5,160));
            _grid.Columns.Add(FluentTable.ComboColumn(window,"Горизонталь",nameof(TagRow.Horiz),tagNames,1.5,160));
            _grid.ItemsSource=rows;tags.Children.Add(_grid);
            var what=new StackPanel();Label(what,"Что маркировать",true);
            _cbRisers=Cb(what,"Стояки",true);_cbLifts=Cb(what,"Подъёмы / опуски",true);_nLift=Num(what,"Подъём / опуск пересекает уровней не более",1,0,10);
            _cbHoriz=Cb(what,"Горизонтальные трубы",true);_nMinLen=Num(what,"Минимальная длина участка, мм",1000,0,100000);
            _nEvery=Num(what,"Каждый N-й участок линии",1,1,50);_cbOnce=Cb(what,"Один раз на прямую линию (самый длинный участок)",false);
            _cbAcc=Cb(what,"Арматура",true);_cbStack=Cb(what,"Группы стояков — стопкой",true);_nCluster=Num(what,"Группировать стояки ближе, мм",500,50,5000);
            _cbOnce.Checked+=(o,e)=>_nEvery.Box.IsEnabled=false;_cbOnce.Unchecked+=(o,e)=>_nEvery.Box.IsEnabled=true;
            var placement=new StackPanel();Label(placement,"Размещение",true);
            _cbLeader=Cb(placement,"Выноска у одиночных марок",true);_cbBundles=Cb(placement,"Пучки параллельных труб — этажеркой",true);
            _nGap=Num(placement,"Расстояние между трубами в пучке, мм",600,50,5000);
            int thin=_lineStyles.FindIndex(x=>x.Name.IndexOf("Тонк",StringComparison.OrdinalIgnoreCase)>=0||x.Name.IndexOf("Thin",StringComparison.OrdinalIgnoreCase)>=0);
            _cmbShelf=Combo(placement,"Линии выноски и полок",_lineStyles.Select(x=>x.Name),Math.Max(0,thin));
            _cbSkip=Cb(placement,"Пропускать элементы, у которых уже есть марка на виде",true);
            _cbAvoid=Cb(placement,"Не накладывать марки на элементы модели",true);
            _cbAvoid.ToolTip="Трубы, воздуховоды, лотки — по реальной ширине с изоляцией; фитинги, арматура, оборудование — по габариту.";
            Label(placement,"Стояки и подъёмы определяются по всей модели. Соосные участки через фитинги считаются одной линией. Неразмещённые без наложений марки отмечаются в отчёте.");
            var dim=new StackPanel();Label(dim,"Размеры до стен, колонн и осей",true);
            _cbDimRisers=Cb(dim,"Стояки — до ближайших опор (группы — цепочкой)",true);
            _cbDimHoriz=Cb(dim,"Горизонтальные трубы — от опоры (пучки — цепочкой)",true);
            Label(dim,"Опоры",true);_cbDimWalls=Cb(dim,"Стены и колонны",true);_cbDimGrids=Cb(dim,"Оси",true);
            _cbDimLinks=Cb(dim,"Из связей АР/КР",true);_cbDimHost=Cb(dim,"Из основной модели",true);
            _cmbDimPrio=Combo(dim,"Приоритет",new[]{"ближайшая опора","сначала оси","сначала стены и колонны"});
            _nDimMax=Num(dim,"До стены не дальше, мм",3000,100,20000);_nGridMax=Num(dim,"До оси не дальше, мм",8000,100,50000);
            _nDimOff=Num(dim,"Отступ линии, мм",8,2,50);_cmbDimType=Combo(dim,"Тип размера",new[]{"<по умолчанию>"}.Concat(_dimTypes.Select(t=>t.Name)));
            _cbDimSkip=Cb(dim,"Не повторять размер, если на трубе уже есть",true);
            _cbDimJog=Cb(dim,"Не дублировать поперечный размер подъёма, если его задаёт участок",true);
            _cbDimJog.ToolTip="Если горизонтальный участок уже имеет размер до параллельной оси, в месте подъёма второй такой размер не нужен. Размер вдоль трубы остаётся.";
            _nJog=Num(dim,"Расстояние до участка, мм",1500,100,10000);
            _nDimGap=Num(dim,"Пучок горизонтальных труб — не дальше, мм",600,50,5000);
            _nDimRiserGroup=Num(dim,"Группа стояков — не дальше, мм",600,50,5000);
            void SyncPrio()=>_cmbDimPrio.IsEnabled=_cbDimWalls.IsChecked==true&&_cbDimGrids.IsChecked==true;
            _cbDimWalls.Checked+=(o,e)=>SyncPrio();_cbDimWalls.Unchecked+=(o,e)=>SyncPrio();_cbDimGrids.Checked+=(o,e)=>SyncPrio();_cbDimGrids.Unchecked+=(o,e)=>SyncPrio();
            Label(dim,"Горизонтальные участки обрабатываются первыми. Марки этим окном не меняются.");
            var root=new DockPanel{LastChildFill=true};
            var common=new StackPanel();_cbSelected=Cb(common,$"Только выделенные элементы ({selectionCount})",false);_cbSelected.IsEnabled=selectionCount>0;
            _cbDelete=Cb(common,"Заменить подтверждённое оформление плагина",false);
            _cbSelected.Checked+=(o,e)=>UpdateDeletion();_cbSelected.Unchecked+=(o,e)=>UpdateDeletion();
            var card=window.Panel(common);DockPanel.SetDock(card,Dock.Bottom);root.Children.Add(card);
            if(_dims)root.Children.Add(window.Scroll(window.Panel(dim)));
            else{
                var nav=new FluentChoice(window,new[]{"Марки по типам","Что маркировать","Размещение"},0);DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
                var host=new ContentControl();root.Children.Add(host);
                var pages=new UIElement[]{window.Panel(tags),window.Scroll(window.Panel(what)),window.Scroll(window.Panel(placement))};
                nav.Changed+=i=>host.Content=pages[i];host.Content=pages[0];
            }
            window.SetBody(root);window.SetActions(_dims?"Образмерить":"Маркировать",Commit);
        }
        void CommitGrid(){_grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);}
        void UpdateDeletion()
        {
            bool selected=_cbSelected.IsChecked==true;_cbDelete.IsEnabled=!selected;
            if(selected)_cbDelete.IsChecked=false;
            _cbDelete.Content=window.Text(selected?"Прежнее оформление сохраняется":_dims?"Заменить подтверждённые размеры плагина на этом виде":"Заменить подтверждённые марки и их полки на этом виде");
            _cbDelete.ToolTip="По умолчанию только добавление. Для замены показывается точное количество. Ручное, прежнее без доказанного владения и изменённое оформление не удаляется.";
        }
        void Warn(string message)=>MessageBox.Show(window,message,window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
        DB.ElementId Sym(object cellValue, List<DB.FamilySymbol> list)
        {
            string s = cellValue as string;
            return list.FirstOrDefault(t => TagName(t) == s)?.Id ?? DB.ElementId.InvalidElementId;
        }


        bool Commit()
        {
            CommitGrid();
            foreach(var field in numbers)if(!field.TryRead(out _)){Warn("Проверьте поле: "+field.Box.ToolTip);return false;}
            if (_dims && !(_cbDimRisers.IsChecked==true) && !(_cbDimHoriz.IsChecked==true))
            { Warn("Отметьте, что образмеривать: стояки и/или горизонтальные трубы."); return false; }
            if (_dims && !(_cbDimWalls.IsChecked==true) && !(_cbDimGrids.IsChecked==true))
            { Warn("Для размеров отметьте опоры: стены и колонны и/или оси."); return false; }
            if (_dims && !(_cbDimLinks.IsChecked==true) && !(_cbDimHost.IsChecked==true))
            { Warn("Для размеров отметьте, откуда брать опоры: из связей АР/КР и/или из основной модели."); return false; }
            var o = new AtOptions
            {
                AccessoryTag = _cmbAcc.SelectedIndex > 0 ? _accTags[_cmbAcc.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                Risers = (_cbRisers.IsChecked==true), Lifts = (_cbLifts.IsChecked==true), Horiz = (_cbHoriz.IsChecked==true), Accessories = (_cbAcc.IsChecked==true),
                LiftMaxLevels = (int)_nLift.Value, HorizMinLenMm = (double)_nMinLen.Value, HorizEveryN = (int)_nEvery.Value,
                HorizOncePerRun = (_cbOnce.IsChecked==true), Leader = (_cbLeader.IsChecked==true), Bundles = (_cbBundles.IsChecked==true), BundleGapMm = (double)_nGap.Value,
                SkipTagged = (_cbSkip.IsChecked==true), DeleteOld = (_cbDelete.IsChecked==true) && !(_cbSelected.IsChecked==true), SelectedOnly = (_cbSelected.IsChecked==true), AvoidModel = (_cbAvoid.IsChecked==true),
                RiserStacks = (_cbStack.IsChecked==true), RiserClusterMm = (double)_nCluster.Value,
                DimRisers = _dims && (_cbDimRisers.IsChecked==true), DimHoriz = _dims && (_cbDimHoriz.IsChecked==true),
                DimBundleGapMm = (double)_nDimGap.Value, DimRiserGroupMm = (double)_nDimRiserGroup.Value, DimFromLinks = (_cbDimLinks.IsChecked==true), DimFromHost = (_cbDimHost.IsChecked==true),
                DimMaxMm = (double)_nDimMax.Value, DimOffsetMm = (double)_nDimOff.Value,
                DimToWalls = (_cbDimWalls.IsChecked==true), DimToGrids = (_cbDimGrids.IsChecked==true), DimPriority = Math.Max(0, _cmbDimPrio.SelectedIndex),
                DimGridMaxMm = (double)_nGridMax.Value, DimOnly = _dims, DimSkipExisting = (_cbDimSkip.IsChecked==true),
                DimSkipJog = (_cbDimJog.IsChecked==true), DimJogMm = (double)_nJog.Value,
                DimTypeId = _cmbDimType.SelectedIndex > 0 ? _dimTypes[_cmbDimType.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                ShelfStyle = _cmbShelf.SelectedIndex >= 0 ? _lineStyles[_cmbShelf.SelectedIndex] : null
            };
            foreach (var r in rows)
            {
                var t = r.Pipe;
                o.ByPipeType[t.Id.Value] = new AtPipeTags { Riser = Sym(r.Riser, _pipeTags), Lift = Sym(r.Lift, _pipeTags), Horiz = Sym(r.Horiz, _pipeTags) };
            }
            Options = o;
            SaveSettings();
            return true;
        }

        // ------------------------------------------------------------ настройки

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "autotag.ini");

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            var savedRows = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var p = l.Split('\t');
                        if (p[0] == "Type" && p.Length >= 5) savedRows[p[1]] = p;
                        else if (p.Length >= 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            bool B(string k, bool def) => d.TryGetValue(k, out var v) ? v == "1" : def;
            decimal Nm(string k, NumberField n) => decimal.TryParse(S(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(n.Minimum, Math.Min(n.Maximum, v)) : n.Value;
            foreach (var r in rows)
            {
                var t = r.Pipe;
                if (!savedRows.TryGetValue(t.Name, out var p)) continue;
                if(tagNames.Contains(p[2]))r.Riser=p[2];if(tagNames.Contains(p[3]))r.Lift=p[3];if(tagNames.Contains(p[4]))r.Horiz=p[4];
            }
            int ai = _cmbAcc.Items.IndexOf(S("Acc", "\u0001")); if (ai >= 0) _cmbAcc.SelectedIndex = ai;
            int si = _cmbShelf.Items.IndexOf(S("Shelf", "\u0001")); if (si >= 0) _cmbShelf.SelectedIndex = si;
            _cbRisers.IsChecked = B("Risers", true); _cbLifts.IsChecked = B("Lifts", true); _cbHoriz.IsChecked = B("Horiz", true); _cbAcc.IsChecked = B("AccOn", true);
            _nLift.Value = Nm("LiftMax", _nLift); _nMinLen.Value = Nm("MinLen", _nMinLen); _nEvery.Value = Nm("Every", _nEvery); _nGap.Value = Nm("Gap", _nGap);
            _cbOnce.IsChecked = B("Once", false); _cbLeader.IsChecked = B("Leader", true); _cbBundles.IsChecked = B("Bundles", true);
            _cbSkip.IsChecked = true; _cbDelete.IsChecked = false; _cbAvoid.IsChecked = B("Avoid", true);
            _cbStack.IsChecked = B("Stack", true); _nCluster.Value = Nm("Cluster", _nCluster);
            _cbDimLinks.IsChecked = B("DimLinks", true); _cbDimHost.IsChecked = B("DimHost", true);
            _nDimMax.Value = Nm("DimMax", _nDimMax); _nDimOff.Value = Nm("DimOff", _nDimOff); _nGridMax.Value = Nm("GridMax", _nGridMax);
            _cbDimWalls.IsChecked = B("DimWalls", true); _cbDimGrids.IsChecked = B("DimGrids", true);
            _cbDimSkip.IsChecked = true;
            _nDimGap.Value = Nm("DimGap", _nDimGap); _nDimRiserGroup.Value = Nm("DimRiserGroup", _nDimRiserGroup);
            _cbDimRisers.IsChecked = B("DimRisers2", true); _cbDimHoriz.IsChecked = B("DimHoriz2", true);
            _cbDimJog.IsChecked = B("DimJog", true); _nJog.Value = Nm("DimJogMm", _nJog);
            int pr = int.TryParse(S("DimPrio", "0"), out int pv) ? pv : 0; _cmbDimPrio.SelectedIndex = Math.Max(0, Math.Min(2, pr));
            _cmbDimPrio.IsEnabled = (_cbDimWalls.IsChecked==true) && (_cbDimGrids.IsChecked==true);
            int dti = _cmbDimType.Items.IndexOf(S("DimType", "\u0001")); if (dti > 0) _cmbDimType.SelectedIndex = dti;
            _nEvery.Box.IsEnabled = !(_cbOnce.IsChecked==true);
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string Bv(bool b) => b ? "1" : "0";
                var inv = CultureInfo.InvariantCulture;
                var lines = new List<string>
                {
                    "Acc\t" + _cmbAcc.SelectedItem, "Shelf\t" + _cmbShelf.SelectedItem,
                    "Risers\t" + Bv((_cbRisers.IsChecked==true)), "Lifts\t" + Bv((_cbLifts.IsChecked==true)), "Horiz\t" + Bv((_cbHoriz.IsChecked==true)), "AccOn\t" + Bv((_cbAcc.IsChecked==true)),
                    "LiftMax\t" + _nLift.Value.ToString(inv), "MinLen\t" + _nMinLen.Value.ToString(inv), "Every\t" + _nEvery.Value.ToString(inv),
                    "Gap\t" + _nGap.Value.ToString(inv), "Once\t" + Bv((_cbOnce.IsChecked==true)), "Leader\t" + Bv((_cbLeader.IsChecked==true)),
                    "Bundles\t" + Bv((_cbBundles.IsChecked==true)), "Avoid\t" + Bv((_cbAvoid.IsChecked==true)),
                    "Stack\t" + Bv((_cbStack.IsChecked==true)), "Cluster\t" + _nCluster.Value.ToString(inv),
                    "DimRisers\t" + Bv((_cbDimRisers.IsChecked==true)), "DimHoriz\t" + Bv((_cbDimHoriz.IsChecked==true)),
                    "DimLinks\t" + Bv((_cbDimLinks.IsChecked==true)), "DimHost\t" + Bv((_cbDimHost.IsChecked==true)),
                    "DimMax\t" + _nDimMax.Value.ToString(inv), "DimOff\t" + _nDimOff.Value.ToString(inv),
                    "GridMax\t" + _nGridMax.Value.ToString(inv), "DimWalls\t" + Bv((_cbDimWalls.IsChecked==true)), "DimGrids\t" + Bv((_cbDimGrids.IsChecked==true)),
                    "DimPrio\t" + _cmbDimPrio.SelectedIndex,
                    "DimGap\t" + _nDimGap.Value.ToString(inv), "DimRiserGroup\t" + _nDimRiserGroup.Value.ToString(inv),
                    "DimRisers2\t" + Bv((_cbDimRisers.IsChecked==true)), "DimHoriz2\t" + Bv((_cbDimHoriz.IsChecked==true)),
                    "DimJog\t" + Bv((_cbDimJog.IsChecked==true)), "DimJogMm\t" + _nJog.Value.ToString(inv), "DimType\t" + _cmbDimType.SelectedItem
                };
                foreach (var r in rows)
                    lines.Add($"Type\t{r.Pipe.Name}\t{r.Riser}\t{r.Lift}\t{r.Horiz}");
                File.WriteAllLines(FilePath, lines, Encoding.UTF8);
            }
            catch { }
        }


    }
}
