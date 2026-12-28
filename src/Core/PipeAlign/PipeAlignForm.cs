using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    // Modeless window with detached analysis rows; all Revit operations run in ExternalEvent.
    public class PipeAlignForm : IDisposable
    {
        static readonly string[] SysParams={InsulationData.ParamAbbrev,"Имя системы","Классификация системы"};
        internal const string WindowSlot="VKiPT.PipeAlign.ModelessWindow";
        readonly TasksBridge _bridge;
        readonly DB.Document _doc;
        readonly List<(DB.ElementId Id,string Name)> _links;
        DB.ElementId _analyzedLink;
        DB.ElementId _analyzedView;
        bool _selectedOnly;
        List<Row> _rows=new List<Row>();
        FluentDialog _window;
        ComboBox _cmbLink,_cmbSys;
        FluentChoice _scope,_move;
        TextBox _nZone,_nGap,_nTol,_tbLog;
        CheckBox _cbFree,_cbSys,_cbPlan,_cbHeight,_cbGap,_cbShowOk;
        DataGrid _grid;
        TextBlock _lblSummary;
        bool closed,ready,running;
        AlignOptions _analyzed;
        public PipeAlignForm(UIDocument uidoc)
        {
            _doc = uidoc.Document;
            _links = new DB.FilteredElementCollector(_doc).OfClass(typeof(DB.RevitLinkInstance)).Cast<DB.RevitLinkInstance>()
                .Where(i => i.GetLinkDocument() != null).OrderBy(i => i.Name, NaturalComparer.Instance).Select(i=>(i.Id,i.Name)).ToList();
            _bridge=TasksBridge.Create();

        }
        public void Show(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Выравнивание труб по связям — "+VersionInfo.Full,1220,760,720,500);
            _window.Closed+=(o,e)=>{
                closed=true;
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(WindowSlot),_window))AppDomain.CurrentDomain.SetData(WindowSlot,null);
                _bridge.Dispose();
            };
            BuildUi();LoadSettings();ready=true;
            _window.Closing+=(o,e)=>{if(running){e.Cancel=true;return;}SaveSettings();};
            _window.Show();AppDomain.CurrentDomain.SetData(WindowSlot,_window);
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();else if(!running)_bridge.Dispose();}
        void RunApi(Action<UIDocument> work)
        {
            if(running||closed)return;
            running=true;_window.IsEnabled=false;_window.Cursor=Cursors.Wait;
            if(!_bridge.TryRun(app=>{
                try
                {
                    var current=app.ActiveUIDocument;
                    if(current==null||!_doc.IsValidObject||!Equals(current.Document,_doc))
                    {Log("Активен другой проект. Вернитесь в исходный проект.");return;}
                    work(current);
                }
                catch(Exception ex){CrashLog.Write(ex,"Выравнивание: внешнее событие");Log("ОШИБКА: "+ex.Message);}
                finally{running=false;_window.IsEnabled=true;_window.Cursor=null;}
            },out var error)){running=false;_window.IsEnabled=true;_window.Cursor=null;Log(error);}
        }
        Button ButtonFor(string text,Action run,bool primary=false)
        {
            var b=_window.MakeButton(text,primary);
            b.Click+=(o,e)=>{try{run();}catch(Exception ex){Log("ОШИБКА: "+ex.Message);}};
            return b;
        }
        void Heading(StackPanel panel,string text)
        {
            var h=_window.Text(text,15);h.FontWeight=FontWeights.SemiBold;h.Margin=new Thickness(3,6,3,4);panel.Children.Add(h);
        }
        void Label(StackPanel panel,string text)
        {
            var t=_window.Text(text,12,_window.Muted);t.Margin=new Thickness(3,4,3,2);panel.Children.Add(t);
        }
        TextBox Number(StackPanel panel,string label,double value,double min,double max)
        {
            Label(panel,label);var t=_window.Edit(value.ToString(CultureInfo.CurrentCulture),24);
            t.Margin=new Thickness(3);t.ToolTip="Допустимый диапазон: "+min+"–"+max+" мм";
            panel.Children.Add(t);t.TextChanged+=(o,e)=>Invalidate();return t;
        }
        CheckBox Check(StackPanel panel,string text,bool value)
        {
            var b=_window.Check("",value);
            b.Content=_window.Text(text);b.ToolTip=text;panel.Children.Add(b);return b;
        }
        void BuildUi()
        {
            var root=new DockPanel{LastChildFill=true};
            var footer=new DockPanel();
            var close=ButtonFor("Закрыть",()=>_window.Close());DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
            _tbLog=_window.Edit("",int.MaxValue);_tbLog.IsReadOnly=true;_tbLog.AcceptsReturn=true;_tbLog.TextWrapping=TextWrapping.Wrap;_tbLog.Height=82;
            _tbLog.VerticalContentAlignment=VerticalAlignment.Top;_tbLog.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;FluentTable.ThemeResources(_tbLog,_window);footer.Children.Add(_tbLog);
            var logCard=_window.Panel(footer);DockPanel.SetDock(logCard,Dock.Bottom);root.Children.Add(logCard);
            var split=new Grid();split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(285)});split.ColumnDefinitions.Add(new ColumnDefinition());
            var options=new StackPanel();
            Heading(options,"1. Связь и область");
            Label(options,"Связанная часть здания");
            _cmbLink=FluentTable.Combo(_window,_links.Select(l=>l.Name).ToList());if(_links.Count>0)_cmbLink.SelectedIndex=0;options.Children.Add(_cmbLink);
            _scope=new FluentChoice(_window,new[]{"Активный вид","Выбранные"},0);options.Children.Add(_scope);
            Label(options,"Имя системы из параметра");
            _cmbSys=new ComboBox{IsEditable=true,IsTextSearchEnabled=false,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,MinHeight=30,Margin=new Thickness(3)};
            FluentTable.ThemeResources(_cmbSys,_window);foreach(var p in SysParams)_cmbSys.Items.Add(p);_cmbSys.Text=SysParams[0];options.Children.Add(_cmbSys);
            Heading(options,"2. Поиск несовпадений");
            _nZone=Number(options,"Диаметр зоны поиска, мм",100,2,5000);
            _nGap=Number(options,"Максимальный зазор / нахлёст, мм",1500,1,20000);
            _nTol=Number(options,"Допуск совпадения, мм",1,0,50);
            _cbFree=Check(options,"Только свободные торцы",true);
            _cbSys=Check(options,"Сверять имя системы",true);
            options.Children.Add(ButtonFor("Найти",Analyze,true));
            Heading(options,"3. Что выравнивать");
            _cbPlan=Check(options,"По оси (в плане)",true);
            _cbHeight=Check(options,"По высоте (горизонтальные)",true);
            _cbGap=Check(options,"Сомкнуть торцы",true);
            _move=new FluentChoice(_window,new[]{"Весь прямой участок","Крайняя труба"},0);options.Children.Add(_move);
            var settingsCard=_window.Panel(_window.Scroll(options));split.Children.Add(settingsCard);
            var results=new DockPanel{LastChildFill=true};
            var top=new StackPanel();Heading(top,"Результаты анализа");
            _lblSummary=_window.Text("Нажмите «Найти».",13,_window.Muted);top.Children.Add(_lblSummary);
            _cbShowOk=Check(top,"Показывать совпадающие",false);
            DockPanel.SetDock(top,Dock.Top);results.Children.Add(top);
            var actions=new WrapPanel();
            actions.Children.Add(ButtonFor("Выделить в модели",SelectInModel));
            actions.Children.Add(ButtonFor("Выровнять отмеченные",DoAlign,true));
            DockPanel.SetDock(actions,Dock.Bottom);results.Children.Add(actions);
            _grid=FluentTable.Create(_window);_grid.CanUserSortColumns=false;_grid.SelectionMode=DataGridSelectionMode.Extended;
            _grid.Columns.Add(FluentTable.CheckColumn(_window,nameof(Row.Checked)));
            string[] names={"ID трубы","Тип","Система: модель / связь","Ø: модель / связь","В плане, мм","По высоте, мм","Зазор, мм","Проблемы"};
            string[] props={nameof(Row.Id),nameof(Row.Type),nameof(Row.System),nameof(Row.Diameter),nameof(Row.Plan),nameof(Row.Height),nameof(Row.Gap),nameof(Row.Problems)};
            double[] min={95,85,160,105,90,100,90,180};
            for(int i=0;i<names.Length;i++)
            {
                var c=FluentTable.TextColumn(_window,names[i],props[i],1,true,min[i]);
                c.Width=new DataGridLength(min[i]);var style=new Style(typeof(TextBlock),c.ElementStyle);
                style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding(props[i])));c.ElementStyle=style;_grid.Columns.Add(c);
            }
            results.Children.Add(_grid);var resultCard=_window.Panel(results);Grid.SetColumn(resultCard,1);split.Children.Add(resultCard);
            root.Children.Add(split);_window.SetBody(root);
            _cbShowOk.Checked+=(o,e)=>FillGrid();_cbShowOk.Unchecked+=(o,e)=>FillGrid();
            _cmbLink.SelectionChanged+=(o,e)=>Invalidate();_scope.Changed+=i=>Invalidate();
            _cmbSys.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((o,e)=>Invalidate()));
            _cmbSys.SelectionChanged+=(o,e)=>Invalidate();
            _cbFree.Checked+=(o,e)=>Invalidate();_cbFree.Unchecked+=(o,e)=>Invalidate();
            _cbSys.Checked+=(o,e)=>Invalidate();_cbSys.Unchecked+=(o,e)=>Invalidate();
            if(_links.Count==0)Log("Нет загруженных связанных моделей.");
        }
        static double Numeric(TextBox t,double min,double max)
        {
            string v=t.Text.Trim();
            if((!double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out var n)&&!double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))||double.IsNaN(n)||double.IsInfinity(n)||n<min||n>max)
            {t.Focus();throw new ArgumentException("Введите число от "+min+" до "+max+" мм.");}
            return n;
        }
        AlignOptions Options()=>new AlignOptions
        {
            ZoneDiameterMm=Numeric(_nZone,2,5000),MaxGapMm=Numeric(_nGap,1,20000),TolMm=Numeric(_nTol,0,50),
            FreeEndsOnly=_cbFree.IsChecked==true,CheckSystem=_cbSys.IsChecked==true,SystemParam=_cmbSys.Text.Trim()
        };
        void Invalidate()
        {
            if(!ready)return;
            _analyzed=null;_rows.Clear();_grid.ItemsSource=null;
            _lblSummary.Text="Параметры изменились. Нажмите «Найти» повторно.";
        }
        public sealed class Row
        {
            internal DB.ElementId HostId;
            internal string Fingerprint;
            internal bool Vertical,SysOk,DiamOk;
            internal double PlanMm,HeightMm,GapMm;
            internal bool Aligned(double tol)=>PlanMm<=tol&&HeightMm<=tol&&Math.Abs(GapMm)<=tol;
            public bool Checked{get;set;}
            public string Id{get;internal set;}
            public string Type=>Vertical?"стояк":"горизонт.";
            public string System{get;internal set;}
            public string Diameter{get;internal set;}
            public string Plan=>PlanMm.ToString("0.#");
            public string Height=>Vertical?"—":HeightMm.ToString("0.#");
            public string Gap=>GapMm.ToString("0.#");
            public string Problems{get;set;}
        }
        // Capture geometry and pair identity within the API event. Never use a
        // cached pipe/connector/XYZ from a WPF click or after the model changes.
        static string Fingerprint(AlignPair pair)
        {
            string D(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
            string P(DB.XYZ p)=>D(p.X)+","+D(p.Y)+","+D(p.Z);
            var line=PipeAlignService.LineOf(pair.Host);
            return string.Join("|",pair.Host.UniqueId,pair.LinkPipe.UniqueId,pair.End.ToString(CultureInfo.InvariantCulture),
                P(line.GetEndPoint(0)),P(line.GetEndPoint(1)),P(pair.F),D(pair.HostDmm),D(pair.LinkDmm),pair.HostSys,pair.LinkSys);
        }
        void Analyze()
        {
            if(_cmbLink.SelectedIndex<0){Log("Выберите связь.");return;}
            var o=Options();var linkId=_links[_cmbLink.SelectedIndex].Id;bool selected=_scope.SelectedIndex==1;
            RunApi(uidoc=>AnalyzeNow(uidoc,linkId,selected,o));
        }
        void AnalyzeNow(UIDocument uidoc,DB.ElementId linkId,bool selected,AlignOptions o)
        {
            _analyzed=null;_rows.Clear();_grid.ItemsSource=null;
            var link=_doc.GetElement(linkId) as DB.RevitLinkInstance;
            if(link==null||link.GetLinkDocument()==null){Log("Связь выгружена или удалена.");return;}
            var log=new List<string>();
            var pairs=PipeAlignService.Analyze(uidoc,link,selected,o,log);
            foreach(var l in log)Log(l);
            _rows=new List<Row>();
            foreach(var p in pairs.OrderByDescending(p=>!p.Aligned(o.TolMm)).ThenBy(p=>p.HostSys,NaturalComparer.Instance))
            {
                var probs=new List<string>();
                if(p.PlanMm>o.TolMm)probs.Add("ось");
                if(p.HeightMm>o.TolMm)probs.Add("привязка");
                if(Math.Abs(p.GapMm)>o.TolMm)probs.Add(p.GapMm>0?"зазор":"нахлёст");
                if(!p.SysOk)probs.Add("ДРУГАЯ СИСТЕМА");
                if(!p.DiamOk)probs.Add("другой диаметр");
                _rows.Add(new Row{HostId=p.Host.Id,Id=p.Host.Id.Value.ToString(CultureInfo.InvariantCulture),
                    Fingerprint=Fingerprint(p),Vertical=p.Vertical,SysOk=p.SysOk,DiamOk=p.DiamOk,
                    PlanMm=p.PlanMm,HeightMm=p.HeightMm,GapMm=p.GapMm,System=p.HostSys+" / "+p.LinkSys,
                    Diameter=$"{p.HostDmm:0} / {p.LinkDmm:0}",Checked=!p.Aligned(o.TolMm)&&(p.SysOk||!o.CheckSystem),
                    Problems=probs.Count==0?"совпадает":string.Join(", ",probs)});
            }
            _analyzed=o;_analyzedLink=linkId;_selectedOnly=selected;_analyzedView=uidoc.ActiveView.Id;
            FillGrid();
        }
        void CommitGrid(){_grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);}
        void FillGrid()
        {
            if(_analyzed==null)return;
            CommitGrid();var o=_analyzed;
            _grid.ItemsSource=_rows.Where(r=>_cbShowOk.IsChecked==true||!r.Aligned(o.TolMm)||!r.SysOk||!r.DiamOk).ToList();
            _lblSummary.Text=_rows.Count==0?"Пар не найдено. Проверьте зону поиска, зазор и свободные торцы.":$"Найдено: {_rows.Count}; не совпадают: {_rows.Count(p=>!p.Aligned(o.TolMm))}; другая система: {_rows.Count(p=>!p.SysOk)}; другой диаметр: {_rows.Count(p=>!p.DiamOk)}.";
        }
        List<Row> Checked()
        {
            CommitGrid();return _grid.ItemsSource==null?new List<Row>():_grid.ItemsSource.Cast<Row>().Where(r=>r.Checked).ToList();
        }
        void SelectInModel()
        {
            if(_analyzed==null){Log("Сначала выполните поиск.");return;}
            var rows=_grid.SelectedItems.Cast<Row>().ToList();if(rows.Count==0)rows=Checked();
            if(rows.Count==0)rows=_rows.Where(p=>!p.Aligned(_analyzed.TolMm)).ToList();
            var ids=rows.Select(p=>p.HostId).Distinct().ToList();if(ids.Count==0)return;
            RunApi(uidoc=>{
                var valid=ids.Where(id=>_doc.GetElement(id)!=null).ToList();
                if(valid.Count==0){Log("Элементы больше не найдены.");return;}
                uidoc.Selection.SetElementIds(valid);try{uidoc.ShowElements(valid);}catch{}Log($"Выделено труб в модели: {valid.Count}.");
            });
        }
        void DoAlign()
        {
            if(_analyzed==null){Log("Сначала выполните поиск.");return;}
            var rows=Checked();if(rows.Count==0){Log("Отметьте строки для выравнивания.");return;}
            bool plan=_cbPlan.IsChecked==true,height=_cbHeight.IsChecked==true,gap=_cbGap.IsChecked==true,whole=_move.SelectedIndex==0;
            if(!plan&&!height&&!gap){Log("Выберите, что выравнивать.");return;}
            if(MessageBox.Show(_window,$"Выровнять {rows.Count} труб основной модели по трубам связи?",_window.Title,MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            var o=_analyzed;var linkId=_analyzedLink;var viewId=_analyzedView;bool selected=_selectedOnly;
            RunApi(uidoc=>{
                if(!selected&&uidoc.ActiveView.Id!=viewId){Log("Активный вид изменился. Выполните поиск повторно.");return;}
                var link=_doc.GetElement(linkId) as DB.RevitLinkInstance;
                if(link==null||link.GetLinkDocument()==null){Log("Связь больше не доступна.");return;}
                // Recompute in current model. If the confirmed pair no longer
                // matches, reject the entire action, not silently change targets.
                var fresh=PipeAlignService.Analyze(uidoc,link,selected,o,new List<string>());
                var matches=fresh.ToLookup(Fingerprint);
                if(rows.Any(r=>matches[r.Fingerprint].Count()!=1))
                {Log("Модель или выбор изменились. Проверьте обновлённый анализ.");AnalyzeNow(uidoc,linkId,selected,o);return;}
                var confirmed=rows.Select(r=>matches[r.Fingerprint].Single()).ToList();
                foreach(var l in PipeAlignService.Align(_doc,confirmed,plan,height,gap,whole,o))Log(l);
                AnalyzeNow(uidoc,linkId,selected,o);
            });
        }
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "pipe_align.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var d = File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split(new[] { '\t' }, 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
                void N(string k,TextBox n,double min,double max)
                {
                    if(d.TryGetValue(k,out var v)&&double.TryParse(v,NumberStyles.Float,Inv,out var r)&&!double.IsNaN(r)&&!double.IsInfinity(r))
                        n.Text=Math.Max(min,Math.Min(max,r)).ToString(CultureInfo.CurrentCulture);
                }
                N("Zone",_nZone,2,5000);N("Gap",_nGap,1,20000);N("Tol",_nTol,0,50);
                if (d.TryGetValue("Sys", out var s)) _cmbSys.Text = s;
                if (d.TryGetValue("Free", out var f)) _cbFree.IsChecked = f == "1";
                if (d.TryGetValue("CheckSys", out var c)) _cbSys.IsChecked = c == "1";
                if (d.TryGetValue("Link", out var ln)) { int i = _cmbLink.Items.IndexOf(ln); if (i >= 0) _cmbLink.SelectedIndex = i; }
                if (d.TryGetValue("Plan", out var pl)) _cbPlan.IsChecked = pl == "1";
                if (d.TryGetValue("Height", out var hg)) _cbHeight.IsChecked = hg == "1";
                if (d.TryGetValue("CloseGap", out var cg)) _cbGap.IsChecked = cg == "1";
                if (d.TryGetValue("WholeRun", out var wr)) { _move.Select(wr=="1"?0:1); }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                sb.AppendLine("Zone\t" + Numeric(_nZone,2,5000).ToString(Inv));
                sb.AppendLine("Gap\t" + Numeric(_nGap,1,20000).ToString(Inv));
                sb.AppendLine("Tol\t" + Numeric(_nTol,0,50).ToString(Inv));
                sb.AppendLine("Sys\t" + _cmbSys.Text);
                sb.AppendLine("Free\t" + (_cbFree.IsChecked==true ? 1 : 0));
                sb.AppendLine("CheckSys\t" + (_cbSys.IsChecked==true ? 1 : 0));
                if (_cmbLink.SelectedItem is string ln) sb.AppendLine("Link\t" + ln);
                // для быстрой кнопки «Выровнять выделенные»: что выравнивать и как
                sb.AppendLine("Plan\t" + (_cbPlan.IsChecked==true ? 1 : 0));
                sb.AppendLine("Height\t" + (_cbHeight.IsChecked==true ? 1 : 0));
                sb.AppendLine("CloseGap\t" + (_cbGap.IsChecked==true ? 1 : 0));
                sb.AppendLine("WholeRun\t" + (_move.SelectedIndex==0 ? 1 : 0));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }


        void Log(string text){_tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");_tbLog.ScrollToEnd();}
    }
}
