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

namespace VKiPT.Utilities
{
    internal static class SheetDialogFields
    {
        internal static void Label(FluentDialog d,StackPanel p,string text){var t=d.Text(text,12,d.Muted);t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);}
        internal static TextBox Edit(FluentDialog d,StackPanel p,string label,string value){Label(d,p,label);var t=d.Edit(value,int.MaxValue);p.Children.Add(t);return t;}
        internal static ComboBox Combo(FluentDialog d,StackPanel p,string label,IEnumerable<string> values,bool editable=false)
        {
            Label(d,p,label);
            var c=FluentTable.Combo(d,null,editable);
            foreach(var v in values)c.Items.Add(v);p.Children.Add(c);return c;
        }
    }
    public class ViewsToSheetForm:IDisposable
    {
        readonly DB.Document _doc;
        readonly List<DB.View> _views;
        readonly List<DB.FamilySymbol> _tbs;
        readonly List<DB.ElementType> _vpTypes;
        FluentDialog window;
        ComboBox _cmbFamily,_cmbType,_cmbVp,_cmbGroupVal,_cmbSetVal;
        TextBox _tbNumber,_tbName,_tbGroup,_tbSet,_nL,_nR,_nT,_nB,_nGap;
        FluentChoice _mode;
        CheckBox _cbOpen,_cbRepeat;
        bool closed;
        public SheetOptions Options{get;private set;}
        public ViewsToSheetForm(DB.Document doc,List<DB.View> views)
        {
            _doc = doc; _views = views;
            _tbs = new DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).OfClass(typeof(DB.FamilySymbol))
                .Cast<DB.FamilySymbol>().OrderBy(t => t.FamilyName, NaturalComparer.Instance).ThenBy(t => t.Name, NaturalComparer.Instance).ToList();
            _vpTypes = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.ElementType)).Cast<DB.ElementType>()
                .Where(t => t.FamilyName == "Видовой экран" || t.FamilyName == "Viewport").OrderBy(t => t.Name, NaturalComparer.Instance).ToList();


        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Разместить виды на новом листе — "+VersionInfo.Full,760,790,480,450);
            window.Closed+=(o,e)=>closed=true;Build();LoadSettings();
            return window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(window!=null&&!closed)window.Close();}
        void Build()
        {
            var body=new StackPanel();
            var view=new StackPanel();view.Children.Add(window.Text($"Виды ({_views.Count})",15));
            var names=new StackPanel();foreach(var v in _views)names.Children.Add(window.Text(v.Name+(v is DB.ViewSchedule?" (спецификация)":""),13));
            var scroll=window.Scroll(names);scroll.MaxHeight=120;view.Children.Add(scroll);body.Children.Add(window.Panel(view));
            var sheet=new StackPanel();sheet.Children.Add(window.Text("Лист",15));
            _cmbFamily=SheetDialogFields.Combo(window,sheet,"Рамка (семейство)",_tbs.Select(t=>t.FamilyName).Distinct());
            _cmbType=SheetDialogFields.Combo(window,sheet,"Формат (типоразмер)",Array.Empty<string>());
            _cmbFamily.SelectionChanged+=(o,e)=>FillTypes(null);
            _mode=new FluentChoice(window,new[]{"Все на один лист","Каждый на свой лист","Автоматически по листам"},0);sheet.Children.Add(_mode);
            _cbRepeat=window.Check("Разрешить повторное размещение легенд и спецификаций",false);
            _cbRepeat.ToolTip="Только для выбранных легенд и спецификаций. Включите также для спецификаций с фильтрацией по листу: Revit создаёт производные виды. По умолчанию повтор не выполняется.";
            sheet.Children.Add(_cbRepeat);
            _tbNumber=SheetDialogFields.Edit(window,sheet,"Номер первого листа",SheetsService.SuggestStart(_doc));
            _tbName=SheetDialogFields.Edit(window,sheet,"Имя листа",_views.Count==1?"{view}":_views[0].Name);
            SheetDialogFields.Label(window,sheet,"{view} — имя вида, {n} — номер.");
            _tbGroup=SheetDialogFields.Edit(window,sheet,"Параметр группы","SMNX_Группа вида");
            _cmbGroupVal=SheetDialogFields.Combo(window,sheet,"Значение группы",Array.Empty<string>(),true);
            _tbSet=SheetDialogFields.Edit(window,sheet,"Параметр комплекта","SMNX_Комплект");
            _cmbSetVal=SheetDialogFields.Combo(window,sheet,"Значение комплекта",Array.Empty<string>(),true);
            _tbGroup.LostKeyboardFocus+=(o,e)=>FillValues();_tbSet.LostKeyboardFocus+=(o,e)=>FillValues();body.Children.Add(window.Panel(sheet));
            var layout=new StackPanel();layout.Children.Add(window.Text("Раскладка видов",15));
            _cmbVp=SheetDialogFields.Combo(window,layout,"Тип видового экрана",new[]{"<по умолчанию>"}.Concat(_vpTypes.Select(t=>t.Name)));_cmbVp.SelectedIndex=0;
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
            var a=new StackPanel();var b=new StackPanel();Grid.SetColumn(b,1);grid.Children.Add(a);grid.Children.Add(b);
            _nL=SheetDialogFields.Edit(window,a,"Слева, мм","25");_nR=SheetDialogFields.Edit(window,b,"Справа, мм","10");
            _nT=SheetDialogFields.Edit(window,a,"Сверху, мм","10");_nB=SheetDialogFields.Edit(window,b,"Снизу, мм","60");layout.Children.Add(grid);
            _nGap=SheetDialogFields.Edit(window,layout,"Зазор между видами, мм","10");_cbOpen=window.Check("Открыть лист",true);layout.Children.Add(_cbOpen);
            body.Children.Add(window.Panel(layout));window.SetBody(window.Scroll(body));window.SetActions("Проверить",Commit);
        }
        static bool Read(TextBox t,out double n){string v=t.Text.Trim();return (double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out n)||double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))&&!double.IsNaN(n)&&!double.IsInfinity(n)&&n>=0&&n<=300;}
        void Warn(string text)=>MessageBox.Show(window,text,window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
        void FillTypes(string prefer)
        {
            _cmbType.Items.Clear();
            string fam = _cmbFamily.SelectedItem as string;
            foreach (var t in _tbs.Where(t => t.FamilyName == fam)) _cmbType.Items.Add(t.Name);
            int i = prefer != null ? _cmbType.Items.IndexOf(prefer) : -1;
            if (_cmbType.Items.Count > 0) _cmbType.SelectedIndex = Math.Max(0, i);
        }

        void FillValues()
        {
            foreach (var (tb, cmb) in new[] { (_tbGroup, _cmbGroupVal), (_tbSet, _cmbSetVal) })
            {
                string keep = cmb.Text;
                var vals = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.ViewSheet s in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.ViewSheet)))
                {
                    var p=SheetsService.UniqueParameter(s,tb.Text);
                    string v=p?.StorageType==DB.StorageType.String?p.AsString():null;
                    if (!string.IsNullOrWhiteSpace(v)) vals.Add(v);
                }
                cmb.Items.Clear();
                foreach (var v in vals) cmb.Items.Add(v);
                cmb.Text = keep;
            }
        }


        bool Commit()
        {
            var tb = _tbs.FirstOrDefault(t => t.FamilyName == (_cmbFamily.SelectedItem as string) && t.Name == (_cmbType.SelectedItem as string));
            if (tb == null) { Warn("Выберите рамку и формат."); return false; }
            if(!Read(_nL,out var ml)||!Read(_nR,out var mr)||!Read(_nT,out var mt)||!Read(_nB,out var mb)||!Read(_nGap,out var gap)){Warn("Отступы и зазор должны быть числами от 0 до 300 мм.");return false;}
            Options = new SheetOptions
            {
                TitleBlockTypeId = tb.Id, NumberStart = _tbNumber.Text.Trim(), NameMask = _tbName.Text.Trim(), OnePerView = (_mode.SelectedIndex==1), AutoSplit = (_mode.SelectedIndex==2), Gap = gap,
                RepeatMultiPlace = _cbRepeat.IsChecked==true,
                GroupParam = _tbGroup.Text.Trim(), GroupValue = _cmbGroupVal.Text.Trim(), SetParam = _tbSet.Text.Trim(), SetValue = _cmbSetVal.Text.Trim(),
                ViewportTypeId = _cmbVp.SelectedIndex > 0 ? _vpTypes[_cmbVp.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                Open = (_cbOpen.IsChecked==true),
                MarginLeft = ml, MarginRight = mr, MarginTop = mt, MarginBottom = mb
            };
            SaveSettings();
            return true;
        }


        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "views_to_sheet.ini");

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try { if (File.Exists(FilePath)) foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8)) { var p = l.Split(new[] { '\t' }, 2); if (p.Length == 2) d[p[0]] = p[1]; } } catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            int fi = _cmbFamily.Items.IndexOf(S("Family", "\u0001"));
            if (_cmbFamily.Items.Count > 0) _cmbFamily.SelectedIndex = Math.Max(0, fi);
            FillTypes(S("Type", null));
            _mode.Select(S("AutoSplit","0")=="1"?2:S("Each","0")=="1"?1:0);
            _tbGroup.Text = S("GroupParam", _tbGroup.Text); _tbSet.Text = S("SetParam", _tbSet.Text);
            FillValues();
            _cmbGroupVal.Text = S("GroupValue", ""); _cmbSetVal.Text = S("SetValue", "");
            int vi = _cmbVp.Items.IndexOf(S("Viewport", "\u0001")); if (vi > 0) _cmbVp.SelectedIndex = vi;
            void Nm(string k,TextBox n){if(double.TryParse(S(k,""),NumberStyles.Float,CultureInfo.InvariantCulture,out var v)&&!double.IsNaN(v)&&!double.IsInfinity(v))n.Text=Math.Max(0,Math.Min(300,v)).ToString(CultureInfo.CurrentCulture);}
            Nm("ML",_nL); Nm("MR",_nR); Nm("MT",_nT); Nm("MB",_nB); Nm("Gap",_nGap);
            _cbOpen.IsChecked = S("Open", "1") == "1";
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var inv = CultureInfo.InvariantCulture;
                File.WriteAllLines(FilePath, new[]
                {
                    "Family\t" + _cmbFamily.SelectedItem, "Type\t" + _cmbType.SelectedItem, "Each\t" + ((_mode.SelectedIndex==1) ? 1 : 0), "AutoSplit\t" + ((_mode.SelectedIndex==2) ? 1 : 0), "Gap\t" + Options.Gap.ToString(inv),
                    "GroupParam\t" + _tbGroup.Text, "GroupValue\t" + _cmbGroupVal.Text, "SetParam\t" + _tbSet.Text, "SetValue\t" + _cmbSetVal.Text,
                    "Viewport\t" + _cmbVp.SelectedItem, "ML\t" + Options.MarginLeft.ToString(inv), "MR\t" + Options.MarginRight.ToString(inv),
                    "MT\t" + Options.MarginTop.ToString(inv), "MB\t" + Options.MarginBottom.ToString(inv), "Open\t" + ((_cbOpen.IsChecked==true) ? 1 : 0)
                }, Encoding.UTF8);
            }
            catch { }
        }


    }
    public class RenameViewsForm:IDisposable
    {
        readonly DB.Document _doc;
        readonly List<DB.View> _views;
        FluentDialog window;
        TextBox _tbMask,_tbFind,_tbRepl,_nStart,_nDigits;
        ComboBox _cmbSort;
        DataGrid grid;
        TextBlock status;
        bool closed,ready;
        List<(DB.View v,string newName,string note)> _plan=new List<(DB.View,string,string)>();
        public List<(DB.View v,string newName,string note)> Plan=>_plan;
        public RenameViewsForm(DB.Document doc,List<DB.View> views){_doc=doc;_views=views;}
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Переименовать виды по маске — "+VersionInfo.Full,1000,760,620,470);
            window.Closed+=(o,e)=>closed=true;Build();LoadSettings();ready=true;Preview();window.Closing+=(o,e)=>SaveSettings();
            return window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(window!=null&&!closed)window.Close();}
        void Build()
        {
            var root=new DockPanel{LastChildFill=true};var input=new StackPanel();
            _tbMask=SheetDialogFields.Edit(window,input,"Новое имя","{name}");
            SheetDialogFields.Label(window,input,"{name} имя · {n} номер · {level} уровень · {type} тип · {scale} масштаб · {sheet} лист · {p:Параметр}");
            var fields=new Grid();fields.ColumnDefinitions.Add(new ColumnDefinition());fields.ColumnDefinitions.Add(new ColumnDefinition());
            var a=new StackPanel();var b=new StackPanel();Grid.SetColumn(b,1);fields.Children.Add(a);fields.Children.Add(b);
            _tbFind=SheetDialogFields.Edit(window,a,"Найти","");_tbRepl=SheetDialogFields.Edit(window,b,"Заменить на","");
            _nStart=SheetDialogFields.Edit(window,a,"Начальный номер","1");_nDigits=SheetDialogFields.Edit(window,b,"Количество цифр","2");
            input.Children.Add(fields);
            _cmbSort=SheetDialogFields.Combo(window,input,"Порядок нумерации",new[]{"По имени","По уровню (снизу вверх)","По номеру листа"});_cmbSort.SelectedIndex=0;
            status=window.Text("",12,window.Muted);input.Children.Add(status);
            var top=window.Panel(input);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
            grid=FluentTable.Create(window);grid.IsReadOnly=true;grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Single;
            grid.Columns.Add(FluentTable.TextColumn(window,"Было",nameof(Row.Before),2,true,150));
            grid.Columns.Add(FluentTable.TextColumn(window,"Станет",nameof(Row.After),2,true,150));
            grid.Columns.Add(FluentTable.TextColumn(window,"Примечание",nameof(Row.Note),1,true,110));
            root.Children.Add(grid);
            foreach(var t in new[]{_tbMask,_tbFind,_tbRepl,_nStart,_nDigits})t.TextChanged+=(o,e)=>Preview();
            _cmbSort.SelectionChanged+=(o,e)=>Preview();
            window.SetBody(root);window.SetActions("Переименовать",()=>{Preview();if(_plan.Count!=_views.Count){MessageBox.Show(window,"Предпросмотр не сформирован.",window.Title);return false;}return true;});
        }
        public sealed class Row{public string Before{get;set;}public string After{get;set;}public string Note{get;set;}}
        void Preview()
        {
            if(!ready)return;
            _plan.Clear();grid.ItemsSource=null;
            if(!int.TryParse(_nStart.Text,out int start)||start<0||start>100000||!int.TryParse(_nDigits.Text,out int digits)||digits<1||digits>6){status.Text="Начальный номер: 0–100000; количество цифр: 1–6.";return;}
            try{
                _plan=SheetsService.Preview(_doc,_views,new SheetsService.RenameRule{Mask=_tbMask.Text,Find=_tbFind.Text,Replace=_tbRepl.Text,Start=start,Digits=digits,Sort=_cmbSort.SelectedIndex});
                grid.ItemsSource=_plan.Select(p=>new Row{Before=p.v.Name,After=p.newName,Note=p.note}).ToList();
                status.Text=$"Видов: {_plan.Count}; изменений: {_plan.Count(p=>p.v.Name!=p.newName)}.";
            }catch(Exception ex){_plan.Clear();grid.ItemsSource=null;status.Text="Предпросмотр недоступен: "+ex.Message;}
        }
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "rename_views.ini");

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
                if (d.TryGetValue("Mask", out var m)) _tbMask.Text = m;
                if (d.TryGetValue("Find", out var f)) _tbFind.Text = f;
                if (d.TryGetValue("Repl", out var r)) _tbRepl.Text = r;
                if (d.TryGetValue("Digits", out var g) && int.TryParse(g, out int gi)) _nDigits.Text = Math.Max(1, Math.Min(6, gi)).ToString(CultureInfo.InvariantCulture);
                if (d.TryGetValue("Sort", out var s) && int.TryParse(s, out int si)) _cmbSort.SelectedIndex = Math.Max(0, Math.Min(2, si));
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                if(!int.TryParse(_nDigits.Text,out int digits)||digits<1||digits>6)return;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[] { "Mask\t" + _tbMask.Text, "Find\t" + _tbFind.Text, "Repl\t" + _tbRepl.Text,
                    "Digits\t" + digits, "Sort\t" + _cmbSort.SelectedIndex }, Encoding.UTF8);
            }
            catch { }
        }

    }
}
