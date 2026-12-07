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
    public class SectionForm:IDisposable
    {
        readonly DB.Document _doc;
        readonly List<DB.ViewFamilyType> _types;
        readonly List<DB.View> _templates;
        readonly List<LinkInfo> _links;
        readonly List<DB.Workset> _worksets;
        readonly List<DB.TextNoteType> _textTypes;
        readonly List<DB.GraphicsStyle> _lineStyles;
        readonly List<LinkRow> linkRows=new List<LinkRow>();
        FluentDialog _window;
        ComboBox _cmbType,_cmbTemplate,_cmbScale,_cmbGroupVal,_cmbSetVal,_cmbMode,_cmbText,_cmbLine;
        TextBox _tbMask,_tbGroupParam,_tbSetParam,_tbTextMask,_nBottom,_nTop,_nDepth;
        CheckBox _cbFlip,_cbOpen,_cbMarks,_cbMeasure,_cbHost;
        FluentChoice _measureTarget;
        DataGrid _gridLinks;
        FluentCheckList _lbWorksets;
        bool closed;
        public SectionOptions Options{get;private set;}
        public SectionForm(DB.Document doc)
        {
            _doc = doc;
            _types = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.ViewFamilyType)).Cast<DB.ViewFamilyType>()
                .Where(t => t.ViewFamily == DB.ViewFamily.Section).OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
            _templates = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v => v.IsTemplate && v.ViewType == DB.ViewType.Section).OrderBy(v => v.Name, NaturalComparer.Instance).ToList();
            _links = LinkService.ReadLinks(doc, LinkSettings.Load());
            _worksets = doc.IsWorkshared
                ? new DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset).OrderBy(w => w.Name, NaturalComparer.Instance).ToList()
                : new List<DB.Workset>();
            _textTypes = SystemLegendService.TextTypes(doc);
            _lineStyles = SystemLegendService.LineStyles(doc);

        }
        public Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Построение разреза — "+VersionInfo.Full,1080,750,620,460);
            _window.Closed+=(o,e)=>closed=true;
            BuildUi();LoadSettings();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Label(StackPanel p,string text,bool title=false)
        {
            var t=_window.Text(text,title?15:12,title?_window.Ink:_window.Muted);
            if(title)t.FontWeight=FontWeights.SemiBold;t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);
        }
        StackPanel Section(StackPanel parent,string title){var p=new StackPanel();Label(p,title,true);parent.Children.Add(_window.Panel(p));return p;}
        ComboBox Combo(StackPanel p,string label,IEnumerable<string> items,bool editable=false)
        {
            Label(p,label);
            var c=editable?new ComboBox{IsEditable=true,IsTextSearchEnabled=false,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,MinHeight=30,Margin=new Thickness(3)}:FluentTable.Combo(_window,null);
            if(editable)FluentTable.ThemeResources(c,_window);
            foreach(var i in items)c.Items.Add(i);p.Children.Add(c);return c;
        }
        TextBox Edit(StackPanel p,string label,string value){Label(p,label);var t=_window.Edit(value,int.MaxValue);t.Margin=new Thickness(3);p.Children.Add(t);return t;}
        CheckBox Check(StackPanel p,string text,bool value){var c=_window.Check("",value);c.Content=_window.Text(text);c.ToolTip=text;p.Children.Add(c);return c;}
        static bool Number(TextBox t,double min,double max,out double n)
        {
            string v=t.Text.Trim();
            return (double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out n)||double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))&&!double.IsNaN(n)&&!double.IsInfinity(n)&&n>=min&&n<=max;
        }
        public sealed class LinkRow
        {
            public string TypeName{get;set;}
            public string Name{get;set;}
            public string Group{get;set;}
            public bool Hide{get;set;}
            public bool Halftone{get;set;}
            public bool HideGrids{get;set;}
            public bool Arch{get;set;}
            public bool Mep{get;set;}
        }
        void BuildUi()
        {
            var root=new DockPanel{LastChildFill=true};
            var nav=new FluentChoice(_window,new[]{"Разрез и параметры","Связи и видимость","Расстояния и подписи"},0);
            DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
            var hint=_window.Text("После продолжения укажите две точки или используйте заранее выделенные элементы.",12,_window.Muted);
            DockPanel.SetDock(hint,Dock.Bottom);root.Children.Add(hint);
            var host=new ContentControl();root.Children.Add(host);
            var basic=new StackPanel();var a=Section(basic,"Геометрия и оформление разреза");
            _cmbType=Combo(a,"Тип разреза",_types.Select(t=>t.Name));
            _tbMask=Edit(a,"Имя по маске","Разрез {n}");Label(a,"{n} — номер, {level} — уровень, {view} — план, {date} — дата.");
            _cmbTemplate=Combo(a,"Шаблон вида",new[]{"<без шаблона>"}.Concat(_templates.Select(t=>t.Name)));
            _cmbScale=Combo(a,"Масштаб 1:",new[]{"20","25","50","75","100","200"},true);
            var dims=new Grid();for(int i=0;i<3;i++)dims.ColumnDefinitions.Add(new ColumnDefinition());
            var d0=new StackPanel();_nDepth=Edit(d0,"Глубина, мм","1000");dims.Children.Add(d0);
            var d1=new StackPanel();_nBottom=Edit(d1,"Низ от уровня, мм","-500");Grid.SetColumn(d1,1);dims.Children.Add(d1);
            var d2=new StackPanel();_nTop=Edit(d2,"Верх от уровня, мм","4000");Grid.SetColumn(d2,2);dims.Children.Add(d2);a.Children.Add(dims);
            _cbFlip=Check(a,"Развернуть направление взгляда",false);_cbOpen=Check(a,"Открыть разрез после создания",true);
            var b=Section(basic,"Параметры вида");
            _tbGroupParam=Edit(b,"Параметр группы","SMNX_Группа вида");_cmbGroupVal=Combo(b,"Значение группы",Array.Empty<string>(),true);
            _tbSetParam=Edit(b,"Параметр комплекта","SMNX_Комплект");_cmbSetVal=Combo(b,"Значение комплекта",Array.Empty<string>(),true);
            _tbGroupParam.LostKeyboardFocus+=(o,e)=>FillParamValues();_tbSetParam.LostKeyboardFocus+=(o,e)=>FillParamValues();

            var vis=new StackPanel();var c=Section(vis,"Рабочие наборы основной модели");
            _lbWorksets=new FluentCheckList(_window){Height=170};
            foreach(var w in _worksets)_lbWorksets.Add(w.Id,w.Name,false);
            if(_worksets.Count==0)Label(c,"Модель без рабочих наборов");else c.Children.Add(_lbWorksets);
            _cbMarks=Check(c,"Скрыть разрезы, фасады, выноски и высотные отметки",false);
            var l=Section(vis,"Связанные файлы");
            _gridLinks=FluentTable.Create(_window);_gridLinks.Height=290;_gridLinks.CanUserSortColumns=false;
            _gridLinks.Columns.Add(FluentTable.TextColumn(_window,"Связь",nameof(LinkRow.Name),2.5,true,170));
            _gridLinks.Columns.Add(FluentTable.TextColumn(_window,"Раздел",nameof(LinkRow.Group),1,true,75));
            string[] heads={"Скрыть","Полутон","Оси и уровни","АР: пол / потолок","Инженерия (низ)"};
            string[] fields={nameof(LinkRow.Hide),nameof(LinkRow.Halftone),nameof(LinkRow.HideGrids),nameof(LinkRow.Arch),nameof(LinkRow.Mep)};
            for(int i=0;i<heads.Length;i++){var col=FluentTable.CheckColumn(_window,fields[i]);col.Header=heads[i];col.Width=new DataGridLength(i<2?80:145);_gridLinks.Columns.Add(col);}
            l.Children.Add(_gridLinks);Label(l,"Оси и уровни скрываются командой Revit. Их можно вернуть в «Связанные файлы» → «Показать скрытые».");

            var measure=new StackPanel();var m=Section(measure,"Расстояние от самого низкого элемента до конструкции АР");
            _cbMeasure=Check(m,"Проставить расстояние на разрезе",false);
            _measureTarget=new FluentChoice(_window,new[]{"До пола","До потолка"},0);m.Children.Add(_measureTarget);
            _cbHost=Check(m,"Учитывать элементы основной модели",true);
            _cmbMode=Combo(m,"Способ",new[]{"Размер Revit, если возможно, иначе линия с подписью","Всегда линия с подписью"});
            _tbTextMask=Edit(m,"Подпись","{h}");Label(m,"{h} — расстояние, мм.");
            _cmbText=Combo(m,"Тип текста",_textTypes.Select(t=>$"{t.Name}  ({SystemLegendService.TextSizeMm(t):0.##} мм)"));
            _cmbLine=Combo(m,"Стиль линии",_lineStyles.Select(t=>t.Name));
            Label(m,"Элементы — из связей с отметкой «Инженерия»; пол или потолок — из связей «АР». Размер Revit возможен только к плоскому низу (воздуховод, лоток).");
            var pages=new UIElement[]{_window.Scroll(basic),_window.Scroll(vis),_window.Scroll(measure)};
            nav.Changed+=i=>host.Content=pages[i];host.Content=pages[0];
            _window.SetBody(root);_window.SetActions("Продолжить…",Commit);
        }
        void FillParamValues()
        {
            foreach (var (tb, cmb) in new[] { (_tbGroupParam, _cmbGroupVal), (_tbSetParam, _cmbSetVal) })
            {
                string keep = cmb.Text;
                cmb.Items.Clear();
                var vals = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
                foreach (DB.View v in new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.View)))
                {
                    var p = v.LookupParameter(tb.Text.Trim());
                    string s = p?.AsString();
                    if (!string.IsNullOrWhiteSpace(s)) vals.Add(s);
                }
                foreach (var s in vals) cmb.Items.Add(s);
                cmb.Text = keep;
            }
        }


        bool Commit()
        {
            if (_cmbType.SelectedIndex < 0) { Warn("В проекте нет типов разрезов."); return false; }
            if (!int.TryParse(_cmbScale.Text.Trim(), out int scale) || scale <= 0) { Warn("Неверный масштаб."); return false; }
            if(!Number(_nTop,-50000,100000,out var top)||!Number(_nBottom,-50000,50000,out var bottom)||!Number(_nDepth,10,100000,out var depth)){Warn("Проверьте размеры разреза: глубина 10–100000, низ −50000–50000, верх −50000–100000 мм.");return false;}
            if (top <= bottom) { Warn("Верх разреза должен быть выше низа."); return false; }
            _gridLinks.CommitEdit(DataGridEditingUnit.Cell,true);_gridLinks.CommitEdit(DataGridEditingUnit.Row,true);
            var rows=linkRows.Select(r=>new SectionLinkRow{TypeName=r.TypeName,Hide=r.Hide,Halftone=r.Halftone,HideGrids=r.HideGrids,Arch=r.Arch,Mep=r.Mep}).ToList();
            if ((_cbMeasure.IsChecked==true) && (!rows.Any(r => r.Arch) || (!rows.Any(r => r.Mep) && !(_cbHost.IsChecked==true))))
            { Warn("Для расстояния отметьте связь АР и связи с инженерией (или «Учитывать элементы основной модели»)."); return false; }
            if ((_cbMeasure.IsChecked==true) && (_cmbText.SelectedIndex < 0 || _cmbLine.SelectedIndex < 0)) { Warn("Выберите тип текста и стиль линии."); return false; }

            Options = new SectionOptions
            {
                SectionTypeId = _types[_cmbType.SelectedIndex].Id,
                NameMask = string.IsNullOrWhiteSpace(_tbMask.Text) ? "Разрез {n}" : _tbMask.Text.Trim(),
                TemplateId = _cmbTemplate.SelectedIndex > 0 ? _templates[_cmbTemplate.SelectedIndex - 1].Id : DB.ElementId.InvalidElementId,
                Scale = scale, BottomMm = bottom, TopMm = top, DepthMm = depth,
                Flip = (_cbFlip.IsChecked==true), Open = (_cbOpen.IsChecked==true),
                GroupParam = _tbGroupParam.Text.Trim(), GroupValue = _cmbGroupVal.Text.Trim(),
                SetParam = _tbSetParam.Text.Trim(), SetValue = _cmbSetVal.Text.Trim(),
                Links = rows,
                HideWorksets = _worksets.Where((w, i) => _lbWorksets.GetItemChecked(i)).Select(w => w.Id).ToList(),
                HideMarks = (_cbMarks.IsChecked==true),
                Measure = (_cbMeasure.IsChecked==true), ToCeiling = (_measureTarget.SelectedIndex==1), MeasureHost = (_cbHost.IsChecked==true),
                MeasureMode = Math.Max(0, _cmbMode.SelectedIndex),
                TextTypeId = _cmbText.SelectedIndex >= 0 ? _textTypes[_cmbText.SelectedIndex].Id : DB.ElementId.InvalidElementId,
                LineStyle = _cmbLine.SelectedIndex >= 0 ? _lineStyles[_cmbLine.SelectedIndex] : null,
                TextMask = string.IsNullOrWhiteSpace(_tbTextMask.Text) ? "{h}" : _tbTextMask.Text.Trim()
            };
            SaveSettings();
            return true;
        }


        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "section.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        void LoadSettings()
        {
            var d = new Dictionary<string, string>();
            var linkRows = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p[0] == "Link" && p.Length >= 7) linkRows[p[1]] = p;
                        else if (p.Length >= 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            string S(string k, string def) => d.TryGetValue(k, out var v) ? v : def;
            bool B(string k, bool def) => d.TryGetValue(k, out var v) ? v == "1" : def;
            int Idx(ComboBox c, string name, int def) { int i = c.Items.Cast<object>().Select(x => x.ToString()).ToList().FindIndex(x => x == name || x.StartsWith(name + "  (")); return i >= 0 ? i : def; }
            void N(string k,TextBox t,double min,double max)
            {
                if(double.TryParse(S(k,""),NumberStyles.Float,Inv,out var v)&&!double.IsNaN(v)&&!double.IsInfinity(v))t.Text=Math.Max(min,Math.Min(max,v)).ToString(CultureInfo.CurrentCulture);
            }

            if (_cmbType.Items.Count > 0) _cmbType.SelectedIndex = Idx(_cmbType, S("Type", ""), 0);
            _tbMask.Text = S("Mask", _tbMask.Text);
            _cmbTemplate.SelectedIndex = Idx(_cmbTemplate, S("Template", ""), 0);
            _cmbScale.Text = S("Scale", "50");
            N("Depth",_nDepth,10,100000);N("Bottom",_nBottom,-50000,50000);N("Top",_nTop,-50000,100000);
            _cbFlip.IsChecked = B("Flip", false); _cbOpen.IsChecked = B("Open", true);
            _tbGroupParam.Text = S("GroupParam", _tbGroupParam.Text); _tbSetParam.Text = S("SetParam", _tbSetParam.Text);
            FillParamValues();
            _cmbGroupVal.Text = S("GroupValue", ""); _cmbSetVal.Text = S("SetValue", "");
            _cbMarks.IsChecked = B("Marks", false);
            var wsSaved = new HashSet<string>(S("Worksets", "").Split('|').Where(x => x.Length > 0));
            for (int i = 0; i < _worksets.Count; i++) _lbWorksets.SetItemChecked(i, wsSaved.Contains(_worksets[i].Name));
            _cbMeasure.IsChecked = B("Measure", false);
            _measureTarget.Select(B("Ceiling",false)?1:0);
            _cbHost.IsChecked = B("Host", true);
            _cmbMode.SelectedIndex = int.TryParse(S("Mode", "0"), out int m) ? Math.Max(0, Math.Min(1, m)) : 0;
            _tbTextMask.Text = S("TextMask", "{h}");
            int bestText = _textTypes.Select((t, i) => (i, dd: Math.Abs(SystemLegendService.TextSizeMm(t) - 2.5))).OrderBy(x => x.dd).Select(x => x.i).DefaultIfEmpty(-1).First();
            if (_cmbText.Items.Count > 0) _cmbText.SelectedIndex = Idx(_cmbText, S("TextType", "\u0001"), Math.Max(0, bestText));
            int thin = _lineStyles.FindIndex(g => g.Name.IndexOf("Тонк", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0);
            if (_cmbLine.Items.Count > 0) _cmbLine.SelectedIndex = Idx(_cmbLine, S("LineStyle", "\u0001"), Math.Max(0, thin));

            foreach (var l in _links)
            {
                bool isAr = l.Group == "АР", isKr = l.Group == "КР";
                bool[] v = linkRows.TryGetValue(l.TypeName, out var p)
                    ? p.Skip(2).Take(5).Select(x => x == "1").ToArray()
                    : new[] { false, false, false, isAr, !isAr && !isKr };
                this.linkRows.Add(new LinkRow{TypeName=l.TypeName,Name=l.TypeName+(l.Loaded?"":" (выгружена)"),Group=l.Group,Hide=v[0],Halftone=v[1],HideGrids=v[2],Arch=v[3],Mep=v[4]});
            }
            _gridLinks.ItemsSource=this.linkRows;
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ');
                string Bv(bool b) => b ? "1" : "0";
                var sb = new StringBuilder();
                var o = Options;
                sb.AppendLine("Type\t" + T(_cmbType.Text)); sb.AppendLine("Mask\t" + T(o.NameMask)); sb.AppendLine("Template\t" + T(_cmbTemplate.Text));
                sb.AppendLine("Scale\t" + o.Scale); sb.AppendLine("Depth\t" + o.DepthMm.ToString(Inv));
                sb.AppendLine("Bottom\t" + o.BottomMm.ToString(Inv)); sb.AppendLine("Top\t" + o.TopMm.ToString(Inv));
                sb.AppendLine("Flip\t" + Bv(o.Flip)); sb.AppendLine("Open\t" + Bv(o.Open));
                sb.AppendLine("GroupParam\t" + T(o.GroupParam)); sb.AppendLine("GroupValue\t" + T(o.GroupValue));
                sb.AppendLine("SetParam\t" + T(o.SetParam)); sb.AppendLine("SetValue\t" + T(o.SetValue));
                sb.AppendLine("Marks\t" + Bv(o.HideMarks));
                sb.AppendLine("Worksets\t" + T(string.Join("|", _worksets.Where((w, i) => _lbWorksets.GetItemChecked(i)).Select(w => w.Name))));
                sb.AppendLine("Measure\t" + Bv(o.Measure)); sb.AppendLine("Ceiling\t" + Bv(o.ToCeiling)); sb.AppendLine("Host\t" + Bv(o.MeasureHost));
                sb.AppendLine("Mode\t" + o.MeasureMode); sb.AppendLine("TextMask\t" + T(o.TextMask));
                if (_cmbText.SelectedIndex >= 0) sb.AppendLine("TextType\t" + T(_textTypes[_cmbText.SelectedIndex].Name));
                if (_cmbLine.SelectedIndex >= 0) sb.AppendLine("LineStyle\t" + T(_lineStyles[_cmbLine.SelectedIndex].Name));
                foreach (var r in o.Links)
                    sb.AppendLine($"Link\t{T(r.TypeName)}\t{Bv(r.Hide)}\t{Bv(r.Halftone)}\t{Bv(r.HideGrids)}\t{Bv(r.Arch)}\t{Bv(r.Mep)}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }


        void Warn(string text)=>MessageBox.Show(_window,text,_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}
