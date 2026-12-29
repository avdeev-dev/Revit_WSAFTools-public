using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using VKiPT.Utilities.Network;

namespace VKiPT.Utilities
{
    // Read-only snapshot UI. Revit selection happens only after the command
    // receives Picked and the modal window has closed.
    internal sealed class NetworkReportForm : IDisposable
    {
        readonly NetworkSnapshot _snapshot;
        readonly NetworkReportRows<Row> _rows;
        FluentDialog _window;
        DataGrid _grid;
        CheckBox _filter;
        TextBlock _count;
        bool closed;
        internal List<long> Picked{get;private set;}=new List<long>();
        static readonly string[] Headers={"Группа","ID элемента","Категория","Имя","Порты","Открытые","Границы","Не определено","Односторонние"};
        internal NetworkReportForm(NetworkSnapshot s){_snapshot=s;_rows=new NetworkReportRows<Row>(s.Nodes,n=>new Row{Node=n});}
        internal Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Анализ сетей — Тест",1050,650,560,440);
            _window.Closed+=(o,e)=>closed=true;
            Build();
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Build()
        {
            var s=_snapshot;
            var root=new DockPanel{LastChildFill=true};
            var top=new StackPanel();
            var heading=_window.Text("Сводка анализа",17);heading.FontWeight=FontWeights.SemiBold;top.Children.Add(heading);
            top.Children.Add(_window.Text(s.Scope,12,_window.Muted));
            top.Children.Add(_window.Text("Элементов: "+s.Nodes.Count+" · Групп: "+s.Groups+" · Связей: "+s.Edges+" · Открытых концов: "+s.Nodes.Sum(n=>n.Open)+" · Границ: "+s.Nodes.Sum(n=>n.Boundary)));
            if(s.ReadMilliseconds>=0&&s.GraphMilliseconds>=0&&s.GapMilliseconds>=0)
                top.Children.Add(_window.Text($"Время: сбор из Revit {s.ReadMilliseconds} мс · граф {s.GraphMilliseconds} мс · разрывы {s.GapMilliseconds} мс.",12,_window.Muted));
            top.Children.Add(_window.Text((s.Provisional?"Неполные или односторонние данные: группы предварительные. ":"")+"Граф соседства, не расчёт потоков. Открытый конец может быть допустимым.",12,_window.Muted));
            if(s.OneSidedPairs.Count>0)top.Children.Add(_window.Text("Односторонне прочитанных связей: "+s.OneSidedPairs.Count+". Взаимность не подтверждена; это не доказанный разрыв.",12,_window.Muted));
            var filters=new DockPanel();
            _count=_window.Text("",12,_window.Muted);DockPanel.SetDock(_count,Dock.Right);filters.Children.Add(_count);
            _filter=_window.Check("Только наблюдения",false);filters.Children.Add(_filter);top.Children.Add(filters);
            var summary=_window.ScrollSection(_window.Panel(top),root,0.40);DockPanel.SetDock(summary,Dock.Top);root.Children.Add(summary);
            var actions=new WrapPanel();
            actions.Children.Add(MakeButton("Выделить элемент",()=>Choose(false),true));
            actions.Children.Add(MakeButton("Выделить группу",()=>Choose(true)));
            var gaps=MakeButton("Возможные разрывы…",ShowGaps);gaps.IsEnabled=s.Gaps!=null;actions.Children.Add(gaps);
            actions.Children.Add(MakeButton("Выгрузить Excel…",Export));
            var close=MakeButton("Закрыть",()=>_window.Close());close.IsCancel=true;actions.Children.Add(close);
            DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
            _grid=FluentTable.Create(_window);_grid.IsReadOnly=true;_grid.CanUserSortColumns=false;_grid.SelectionMode=DataGridSelectionMode.Single;
            string[] props={nameof(Row.Group),nameof(Row.Id),nameof(Row.Category),nameof(Row.Name),nameof(Row.Ports),nameof(Row.Open),nameof(Row.Boundary),nameof(Row.Unknown),nameof(Row.OneSided)};
            double[] widths={70,116,150,240,76,90,84,120,112};
            for(int i=0;i<Headers.Length;i++)
            {
                var col=FluentTable.TextColumn(_window,Headers[i],props[i],1,true,widths[i]);col.Width=new DataGridLength(widths[i]);
                var style=new Style(typeof(TextBlock),col.ElementStyle);
                style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding(props[i])));
                col.ElementStyle=style;_grid.Columns.Add(col);
            }
            root.Children.Add(_grid);_window.SetBody(root);
            _filter.Checked+=(o,e)=>RefreshRows();_filter.Unchecked+=(o,e)=>RefreshRows();RefreshRows();
        }
        public sealed class Row
        {
            internal NetworkNode Node;
            public int Group=>Node.Group;
            public string Id=>Node.Id.ToString(CultureInfo.InvariantCulture);
            public string Category=>Node.Category;
            public string Name=>Node.Name;
            public int Ports=>Node.Ports;
            public int Open=>Node.Open;
            public int Boundary=>Node.Boundary;
            public int Unknown=>Node.Unknown;
            public int OneSided=>Node.OneSided;
        }
        Button MakeButton(string title,Action action,bool primary=false)
        {
            var b=_window.MakeButton(title,primary);
            b.Click+=(o,e)=>{try{action();}catch(Exception ex){CrashLog.Write(ex,"анализ сетей: окно");MessageBox.Show(_window,ex.Message,_window.Title);}};
            return b;
        }
        static object[] Cells(NetworkNode n)=>new object[]{n.Group,n.Id.ToString(CultureInfo.InvariantCulture),n.Category,n.Name,n.Ports,n.Open,n.Boundary,n.Unknown,n.OneSided};
        void RefreshRows()
        {
            var rows=_rows.Visible(_filter.IsChecked==true);
            _grid.ItemsSource=rows;_grid.SelectedIndex=-1;_count.Text="Показано: "+rows.Length+" / "+_snapshot.Nodes.Count;
        }
        void Choose(bool group)
        {
            if(!(_grid.SelectedItem is Row row)){MessageBox.Show(_window,"Выберите строку.",_window.Title);return;}
            var n=row.Node;
            Picked=group?_snapshot.Nodes.Where(x=>x.Group==n.Group).Select(x=>x.Id).ToList():new List<long>{n.Id};
            _window.DialogResult=true;
        }
        void ShowGaps()
        {
            if(_snapshot.Gaps==null)return;
            using(var dialog=new NetworkGapForm(_snapshot.Gaps,_snapshot.GapExcluded))
            {
                if(dialog.ShowDialog(new WindowWrapper(new WindowInteropHelper(_window).Handle))!=Forms.DialogResult.OK)return;
                Picked=dialog.Picked.ToList();_window.DialogResult=true;
            }
        }
        void Export()
        {
            using (var dialog = new Forms.SaveFileDialog { Filter = "Книга Excel (*.xlsx)|*.xlsx", FileName = "Анализ сетей.xlsx" })
            {
                if (dialog.ShowDialog(new WindowWrapper(new WindowInteropHelper(_window).Handle)) != Forms.DialogResult.OK) return;
                var summary = new XSheet { Name = "Сводка", Widths = new[] { 35.0, 100.0 } };
                summary.Add("Показатель", "Значение");
                summary.Add("Область", _snapshot.Scope);
                summary.Add("Элементов", _snapshot.Nodes.Count);
                summary.Add("Групп", _snapshot.Groups);
                summary.Add("Уникальных пар соседей", _snapshot.Edges);
                summary.Add("Открытых концов", _snapshot.Nodes.Sum(n => n.Open));
                summary.Add("Границ области", _snapshot.Nodes.Sum(n => n.Boundary));
                summary.Add("Неполные данные", _snapshot.Incomplete ? "Да" : "Нет");
                summary.Add("Односторонне прочитанные пары",_snapshot.OneSidedPairs.Count);
                summary.Add("Группы предварительные",_snapshot.Provisional?"Да":"Нет");
                if(_snapshot.ReadMilliseconds>=0&&_snapshot.GraphMilliseconds>=0&&_snapshot.GapMilliseconds>=0)
                {
                    summary.Add("Сбор данных Revit, мс",_snapshot.ReadMilliseconds);
                    summary.Add("Группировка графа, мс",_snapshot.GraphMilliseconds);
                    summary.Add("Поиск разрывов, мс",_snapshot.GapMilliseconds);
                }
                summary.Add("Ограничение", "Граф соседства, не гидравлическая связность. Открытые концы — наблюдения.");
                var nodes = new XSheet { Name = "Элементы", Widths = new[] { 10.0, 24, 25, 45, 12, 12, 12, 16, 16 } };
                nodes.Add(Headers.Cast<object>().ToArray());
                foreach (var n in _rows.All.Select(row=>row.Node))
                {
                    var cells = Cells(n);
                    cells[1] = new XCell(cells[1], XlsxWriter.Text);
                    nodes.Add(cells);
                }
                var notes = new XSheet { Name = "Коннекторы", Widths = new[] { 24.0, 24, 80, 16, 16, 16 } };
                notes.Add("ID элемента", "Статус", "Описание", "X, мм (внутр.)", "Y, мм (внутр.)", "Z, мм (внутр.)");
                foreach (var n in _snapshot.Notes)
                    notes.Add(new XCell(n.Id.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text), n.State, n.Detail, n.X, n.Y, n.Z);
                var edges = new XSheet { Name = "Связи", Widths = new[] { 24.0, 24.0, 64.0 } };
                edges.Add("ID A", "ID B", "Подтверждение");
                var oneSided=new HashSet<Tuple<long,long>>(_snapshot.OneSidedPairs);
                var ids = new HashSet<long>(_snapshot.Nodes.Select(n => n.Id));
                var pairs = new HashSet<Tuple<long, long>>();
                foreach (var n in _snapshot.Nodes)
                    foreach (long other in n.Links)
                        if (other != n.Id && ids.Contains(other)) pairs.Add(Tuple.Create(Math.Min(n.Id, other), Math.Max(n.Id, other)));
                foreach (var pair in pairs.OrderBy(p => p.Item1).ThenBy(p => p.Item2))
                {
                    string state=oneSided.Contains(pair)?"Односторонне прочитана A → B":
                        oneSided.Contains(Tuple.Create(pair.Item2,pair.Item1))?"Односторонне прочитана B → A":"Взаимная";
                    edges.Add(new XCell(pair.Item1.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text),new XCell(pair.Item2.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text),state);
                }
                var gaps = new XSheet { Name = "Возможные разрывы", Widths = new[] {24.0,12,24,12,16,16,16,16,16} };
                gaps.Add("ID A","Порт A","ID B","Порт B","Зазор, мм","Смещение, мм","Угол, °","Варианты A","Варианты B");
                var result = _snapshot.Gaps;
                if (result != null)
                {
                    summary.Add("Поиск разрывов", result.Limited ? "Лимит превышен; список не сформирован" : "Кандидатов: " + result.Pairs.Count);
                    summary.Add("Торцов для поиска", result.Eligible);
                    summary.Add("Исключено из поиска", _snapshot.GapExcluded + result.Skipped);
                    summary.Add("Допуски поиска", "100 мм / 3 мм / 1 мм / 5°; только один тип системы, прямые трубы");
                    foreach (var p in result.Pairs)
                        gaps.Add(new XCell(p.A.Id.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text),p.A.Port,
                            new XCell(p.B.Id.ToString(CultureInfo.InvariantCulture), XlsxWriter.Text),p.B.Port,
                            p.Distance,p.Offset,p.Angle,p.AlternativesA,p.AlternativesB);
                }
                XlsxWriter.Save(dialog.FileName, new List<XSheet> { summary, nodes, notes, edges, gaps });
            }
        }

    }
}
