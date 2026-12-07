using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public class SystemLegendForm:IDisposable
    {
        readonly DB.Document _doc;
        readonly List<DB.View> _views;
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<DB.GraphicsStyle> _lineStyles;
        List<LegendRow> _rows=new List<LegendRow>();
        FluentDialog _window;
        TextBlock _gs;
        Button _btnViews;
        ComboBox _cmbDes,_cmbName,_cmbTitleT,_cmbHeadT,_cmbBodyT,_cmbFrame,_cmbSample,_cmbColorMode;
        TextBox _tbTitle,_tbH1,_tbH2,_tbLog,_nC1,_nC2,_nHead,_nRow;
        CheckBox _cbGroup;
        FluentChoice _widthMode;
        DataGrid _grid;
        bool closed;
        public List<LegendRow> Rows=>_rows.Where(r=>r.Use).ToList();
        public LegendStyle Style{get;private set;}
        public SystemLegendForm(DB.Document doc,List<DB.View> views)
        {
            _doc = doc;
            _views = views.ToList();
            _textTypes = SystemLegendService.TextTypes(doc);
            _lineStyles = SystemLegendService.LineStyles(doc);

        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Условные обозначения систем — "+VersionInfo.Full,1100,760,640,470);
            _window.Closed+=(o,e)=>closed=true;BuildUi();LoadSettings();Analyze();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Label(StackPanel p,string text){var t=_window.Text(text,12,_window.Muted);t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);}
        ComboBox Combo(StackPanel p,string title,IEnumerable<string> values,bool editable=false)
        {
            Label(p,title);var c=editable?new ComboBox{IsEditable=true,IsTextSearchEnabled=false,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,Margin=new Thickness(3),MinHeight=30}:FluentTable.Combo(_window,null);
            if(editable)FluentTable.ThemeResources(c,_window);foreach(var v in values)c.Items.Add(v);p.Children.Add(c);return c;
        }
        TextBox Edit(StackPanel p,string title,string value){Label(p,title);var t=_window.Edit(value,int.MaxValue);p.Children.Add(t);return t;}
        Button Btn(string name,Action action){var b=_window.MakeButton(name);b.Click+=(o,e)=>{try{action();}catch(Exception ex){Log("ОШИБКА: "+ex.Message);}};return b;}
        void BuildUi()
        {
            var root=new DockPanel{LastChildFill=true};
            var nav=new FluentChoice(_window,new[]{"Системы на видах","Оформление таблицы"},0);DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
            _tbLog=_window.Edit("",int.MaxValue);_tbLog.IsReadOnly=true;_tbLog.AcceptsReturn=true;_tbLog.TextWrapping=TextWrapping.Wrap;_tbLog.Height=75;_tbLog.VerticalContentAlignment=VerticalAlignment.Top;_tbLog.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;FluentTable.ThemeResources(_tbLog,_window);
            DockPanel.SetDock(_tbLog,Dock.Bottom);root.Children.Add(_tbLog);
            var host=new ContentControl();root.Children.Add(host);
            var systems=new DockPanel{LastChildFill=true};
            var top=new StackPanel();_gs=_window.Text(ViewsTitle(),15);top.Children.Add(_gs);
            var sources=new Grid();sources.ColumnDefinitions.Add(new ColumnDefinition());sources.ColumnDefinitions.Add(new ColumnDefinition());
            var l=new StackPanel();_cmbDes=Combo(l,"Обозначение из",SystemLegendService.DesignationSources,true);sources.Children.Add(l);
            var r=new StackPanel();_cmbName=Combo(r,"Наименование из",SystemLegendService.NameSources,true);Grid.SetColumn(r,1);sources.Children.Add(r);top.Children.Add(sources);
            var actions=new WrapPanel();actions.Children.Add(Btn("Обновить",()=>{SaveGrid();Analyze();}));_btnViews=Btn($"Виды ({_views.Count})…",PickViews);actions.Children.Add(_btnViews);
            actions.Children.Add(Btn("Выше",()=>MoveRow(-1)));actions.Children.Add(Btn("Ниже",()=>MoveRow(1)));actions.Children.Add(Btn("А → Я",()=>{SaveGrid();_rows=_rows.OrderBy(x=>x.Designation,NaturalComparer.Instance).ToList();FillGrid();}));top.Children.Add(actions);
            DockPanel.SetDock(top,Dock.Top);systems.Children.Add(top);
            _grid=FluentTable.Create(_window);_grid.SelectionMode=DataGridSelectionMode.Single;_grid.CanUserSortColumns=false;_grid.RowHeight=double.NaN;_grid.MinRowHeight=34;
            _grid.Columns.Add(FluentTable.CheckColumn(_window,nameof(Row.Use)));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Обозначение",nameof(Row.Designation),1,false,105));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Наименование системы",nameof(Row.Name),3,false,180));
            var color=new FrameworkElementFactory(typeof(TextBlock));color.SetBinding(TextBlock.TextProperty,new Binding(nameof(Row.Rgb)));color.SetBinding(TextBlock.BackgroundProperty,new Binding(nameof(Row.Background)));color.SetBinding(TextBlock.ForegroundProperty,new Binding(nameof(Row.Foreground)));color.SetValue(TextBlock.PaddingProperty,new Thickness(5));color.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
            _grid.Columns.Add(new DataGridTemplateColumn{Header="Цвет",Width=new DataGridLength(100),IsReadOnly=true,CellTemplate=new DataTemplate{VisualTree=color}});
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Откуда цвет",nameof(Row.ColorSource),1.5,true,130));_grid.Columns.Add(FluentTable.TextColumn(_window,"Труб",nameof(Row.Pipes),0.5,true,60));
            systems.Children.Add(_grid);
            var format=new StackPanel();_tbTitle=Edit(format,"Заголовок","Условные обозначения");_tbH1=Edit(format,"Шапка: обозначение","Обозначение");_tbH2=Edit(format,"Шапка: наименование","Наименование системы");
            var texts=_textTypes.Select(t=>$"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)").ToList();
            _cmbTitleT=Combo(format,"Текст заголовка",texts);_cmbHeadT=Combo(format,"Текст шапки",texts);_cmbBodyT=Combo(format,"Текст строк",texts);
            var lines=_lineStyles.Select(g=>g.Name).ToList();_cmbFrame=Combo(format,"Линии таблицы",lines);_cmbSample=Combo(format,"Линия-образец",lines);
            _cmbColorMode=Combo(format,"Цвет образца",new[]{"Стиль того же цвета, иначе переопределить","Всегда переопределять на листе","Только существующий стиль"});
            _nC1=Edit(format,"Ширина первой колонки, мм","60");_nC2=Edit(format,"Ширина второй колонки, мм","125");_nHead=Edit(format,"Высота шапки, мм","15");_nRow=Edit(format,"Минимальная высота строки, мм","10");
            _widthMode=new FluentChoice(_window,new[]{"Фиксированная ширина","Вписать в выделенную область"},0);format.Children.Add(_widthMode);
            _cbGroup=_window.Check("Сгруппировать таблицу (группа узлов)",false);format.Children.Add(_cbGroup);
            Label(format,"Таблица из линий детализации и текстов на листе. Длинный текст переносится; высота строки подстраивается. Новые типы линий не создаются.");
            var pages=new UIElement[]{_window.Panel(systems),_window.Scroll(_window.Panel(format))};nav.Changed+=i=>host.Content=pages[i];host.Content=pages[0];
            _window.SetBody(root);_window.SetActions("Разместить на листе…",Commit);
        }
        public sealed class Row
        {
            internal LegendRow Data;
            public bool Use{get=>Data.Use;set=>Data.Use=value;}
            public string Designation{get=>Data.Designation;set=>Data.Designation=value??"";}
            public string Name{get=>Data.Name;set=>Data.Name=value??"";}
            public string Rgb=>$"{Data.Color.Red},{Data.Color.Green},{Data.Color.Blue}";
            public Brush Background=>new SolidColorBrush(Color.FromRgb(Data.Color.Red,Data.Color.Green,Data.Color.Blue));
            public Brush Foreground=>(Data.Color.Red*299+Data.Color.Green*587+Data.Color.Blue*114)/1000>140?Brushes.Black:Brushes.White;
            public string ColorSource=>Data.ColorSource;
            public int Pipes=>Data.Pipes;
        }
        void Analyze()
        {
            var log = new List<string>();
            _window.Cursor=Cursors.Wait;
            // правки пользователя (галочки, наименования) сохраняются при пересчёте — по обозначению
            var prev = _rows.GroupBy(r => r.Designation, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            try
            {
                _rows = SystemLegendService.AnalyzeMany(_doc, _views, _cmbDes.Text.Trim(), _cmbName.Text.Trim(), log);
                foreach (var r in _rows)
                    if (prev.TryGetValue(r.Designation, out var old)) { r.Use = old.Use; if (old.Name.Length > 0) r.Name = old.Name; }
            }
            catch (Exception ex) { log.Add("ОШИБКА: " + ex.Message); _rows = new List<LegendRow>(); }
            finally { _window.Cursor=null; }
            foreach (var l in log) Log(l);
            Log($"Найдено систем: {_rows.Count}.");
            FillGrid();
        }


        void FillGrid(){_grid.ItemsSource=_rows.Select(r=>new Row{Data=r}).ToList();}
        void SaveGrid(){_grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);foreach(var r in _rows){r.Designation=r.Designation.Trim();r.Name=r.Name.Trim();}}
        void MoveRow(int d){SaveGrid();int i=_grid.SelectedIndex,j=i+d;if(i<0||j<0||j>=_rows.Count)return;var t=_rows[i];_rows[i]=_rows[j];_rows[j]=t;FillGrid();_grid.SelectedIndex=j;_grid.ScrollIntoView(_grid.SelectedItem);}
        static bool Read(TextBox t,double min,double max,out double n){string v=t.Text.Trim();return (double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out n)||double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))&&!double.IsNaN(n)&&!double.IsInfinity(n)&&n>=min&&n<=max;}
        string ViewsTitle() => _views.Count == 1 ? $"Системы на виде «{_views[0].Name}»" : $"Системы на видах ({_views.Count}): " +
            string.Join(", ", _views.Take(3).Select(v => $"«{v.Name}»")) + (_views.Count > 3 ? " …" : "");

        void PickViews()
        {
            SaveGrid();
            var all = ViewPicker.GraphicViews(_doc, false);
            var sel = new HashSet<long>(_views.Select(v => v.Id.Value));
            if (!ViewPicker.Show(new WindowInteropHelper(_window).Handle, all, sel, "Виды для условных обозначений")) return;
            if (sel.Count == 0) { Log("Нужен хотя бы один вид."); return; }
            _views.Clear();
            _views.AddRange(all.Where(v => sel.Contains(v.Id.Value)));
            _gs.Text = ViewsTitle();
            _btnViews.Content = $"Виды ({_views.Count})…";
            Analyze();
        }


        bool Commit()
        {
            SaveGrid();
            if (Rows.Count == 0) { Log("Отметьте хотя бы одну систему."); return false; }
            if (_cmbBodyT.SelectedIndex < 0 || _cmbHeadT.SelectedIndex < 0 || _cmbTitleT.SelectedIndex < 0) { Log("Выберите типы текста."); return false; }
            if (_cmbFrame.SelectedIndex < 0 || _cmbSample.SelectedIndex < 0) { Log("Выберите стили линий."); return false; }
            if(!Read(_nC1,10,500,out var c1)||!Read(_nC2,20,1000,out var c2)||!Read(_nHead,4,100,out var head)||!Read(_nRow,4,100,out var row)){Log("Проверьте размеры таблицы.");return false;}
            Style = new LegendStyle
            {
                Title = _tbTitle.Text.Trim(), HeaderDesignation = _tbH1.Text.Trim(), HeaderName = _tbH2.Text.Trim(),
                TitleTextType = _textTypes[_cmbTitleT.SelectedIndex].Id, HeaderTextType = _textTypes[_cmbHeadT.SelectedIndex].Id,
                BodyTextType = _textTypes[_cmbBodyT.SelectedIndex].Id,
                FrameStyle = _lineStyles[_cmbFrame.SelectedIndex], SampleStyle = _lineStyles[_cmbSample.SelectedIndex],
                ColorMode = Math.Max(0, _cmbColorMode.SelectedIndex),
                Col1Mm = c1, Col2Mm = c2, HeaderMm = head, RowMinMm = row,
                FitWidth = (_widthMode.SelectedIndex==1), Group = (_cbGroup.IsChecked==true)
            };
            SaveSettings();
            return true;
        }


        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "system_legend.ini");

        int TextIndexBySize(double mm)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < _textTypes.Count; i++)
            {
                double d = Math.Abs(SystemLegendService.TextSizeMm(_textTypes[i]) - mm);
                if (d < bd) { bd = d; best = i; }
            }
            return _textTypes.Count > 0 ? best : -1;
        }

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(FilePath))
                    d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2)
                         .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            void Pick(ComboBox c, string savedName, int fallback)
            {
                int i = -1;
                for (int k = 0; k < c.Items.Count; k++)
                    if (c.Items[k].ToString() == savedName || c.Items[k].ToString().StartsWith(savedName + "  (")) { i = k; break; }
                if (i < 0) i = fallback;
                if (i >= 0 && i < c.Items.Count) c.SelectedIndex = i;
            }
            int thin = _lineStyles.FindIndex(g => g.Name.IndexOf("Тонк", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);

            _cmbDes.Text = S("Des", SystemLegendService.DesignationSources[0]);
            _cmbName.Text = S("Name", SystemLegendService.NameSources[0]);
            _tbTitle.Text = S("Title", _tbTitle.Text);
            _tbH1.Text = S("H1", _tbH1.Text);
            _tbH2.Text = S("H2", _tbH2.Text);
            // стандартные высоты: заголовок «Условные обозначения» — 3,5 мм, шапка и строки — 2,5 мм.
            // Сохранённые типы текста из прошлых версий (до смены стандартов) не используем.
            bool newDefaults = S("DefaultsV", "1") == "2";
            Pick(_cmbTitleT, newDefaults ? S("TitleT", "\u0001") : "\u0001", TextIndexBySize(3.5));
            Pick(_cmbHeadT, newDefaults ? S("HeadT", "\u0001") : "\u0001", TextIndexBySize(2.5));
            Pick(_cmbBodyT, newDefaults ? S("BodyT", "\u0001") : "\u0001", TextIndexBySize(2.5));
            Pick(_cmbFrame, S("Frame", "\u0001"), thin >= 0 ? thin : 0);
            Pick(_cmbSample, S("Sample", "\u0001"), thin >= 0 ? thin : 0);
            _cmbColorMode.SelectedIndex = int.TryParse(S("ColorMode", "0"), out int cm) ? Math.Max(0, Math.Min(2, cm)) : 0;
            void N(string k,TextBox t,double min,double max){if(double.TryParse(S(k,""),NumberStyles.Float,CultureInfo.InvariantCulture,out var v)&&!double.IsNaN(v)&&!double.IsInfinity(v))t.Text=Math.Max(min,Math.Min(max,v)).ToString(CultureInfo.CurrentCulture);}
            N("C1",_nC1,10,500);N("C2",_nC2,20,1000);N("Head",_nHead,4,100);N("Row",_nRow,4,100);
            _widthMode.Select(S("WidthMode","fixed")=="fit"?1:0);
            _cbGroup.IsChecked = S("Group", "0") == "1";
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string Name(ComboBox c, bool text) => c.SelectedIndex < 0 ? "" : text ? _textTypes[c.SelectedIndex].Name : _lineStyles[c.SelectedIndex].Name;
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendLine("DefaultsV\t2");
                sb.AppendLine("Des\t" + _cmbDes.Text); sb.AppendLine("Name\t" + _cmbName.Text);
                sb.AppendLine("Title\t" + _tbTitle.Text); sb.AppendLine("H1\t" + _tbH1.Text); sb.AppendLine("H2\t" + _tbH2.Text);
                sb.AppendLine("TitleT\t" + Name(_cmbTitleT, true)); sb.AppendLine("HeadT\t" + Name(_cmbHeadT, true)); sb.AppendLine("BodyT\t" + Name(_cmbBodyT, true));
                sb.AppendLine("Frame\t" + Name(_cmbFrame, false)); sb.AppendLine("Sample\t" + Name(_cmbSample, false));
                sb.AppendLine("ColorMode\t" + _cmbColorMode.SelectedIndex);
                sb.AppendLine("C1\t" + Style.Col1Mm.ToString(inv)); sb.AppendLine("C2\t" + Style.Col2Mm.ToString(inv));
                sb.AppendLine("Head\t" + Style.HeaderMm.ToString(inv)); sb.AppendLine("Row\t" + Style.RowMinMm.ToString(inv));
                sb.AppendLine("WidthMode\t" + ((_widthMode.SelectedIndex==1) ? "fit" : "fixed")); sb.AppendLine("Group\t" + ((_cbGroup.IsChecked==true) ? 1 : 0));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }


        void Log(string text){_tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");_tbLog.ScrollToEnd();}
    }
}
