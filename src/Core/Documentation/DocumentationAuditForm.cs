using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    internal sealed class DocumentationAuditForm:IDisposable
    {
        readonly AnnotationReport _report;
        readonly string _view;
        FluentDialog window;
        bool closed;
        internal List<long> Picked{get;private set;}=new List<long>();
        internal DocumentationAuditForm(AnnotationReport report,string view){_report=report;_view=view;}
        internal Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Проверка оформления — Alpha",980,610,560,420);
            window.Closed+=(o,e)=>closed=true;
            var root=new DockPanel{LastChildFill=true};
            var summary=new StackPanel();
            var title=window.Text(_view,16);title.FontWeight=FontWeights.SemiBold;summary.Children.Add(title);
            summary.Children.Add(window.Text("Проверено аннотаций: "+_report.Items+"; без пригодного габарита: "+_report.MissingBounds+". "+
                (_report.Limited?"Лимит проверки превышен. Список не сформирован. Выберите меньшую область.":"Наблюдений: "+_report.Findings.Count+".")));
            summary.Children.Add(window.Text("Пересечения габаритов (включая выноски) и одинаковые марки — кандидаты для ручной проверки, не доказанные ошибки.",12,window.Muted));
            var card=window.Panel(summary);DockPanel.SetDock(card,Dock.Top);root.Children.Add(card);
            var grid=FluentTable.Create(window);grid.IsReadOnly=true;grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Single;
            string[] headers={"Наблюдение","ID A","ID B","Описание"};
            string[] fields={nameof(Row.Kind),nameof(Row.A),nameof(Row.B),nameof(Row.Detail)};
            double[] widths={190,110,110,280};
            for(int i=0;i<headers.Length;i++)
            {
                var c=FluentTable.TextColumn(window,headers[i],fields[i],i==3?3:1,true,widths[i]);
                var st=new Style(typeof(TextBlock),c.ElementStyle);st.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding(fields[i])));c.ElementStyle=st;grid.Columns.Add(c);
            }
            grid.ItemsSource=_report.Findings.Select(f=>new Row{Finding=f}).ToList();
            var actions=new WrapPanel();
            var select=window.MakeButton("Выделить пару",true);select.IsEnabled=false;
            grid.SelectionChanged+=(o,e)=>select.IsEnabled=grid.SelectedItem is Row;
            select.Click+=(o,e)=>{if(grid.SelectedItem is Row row){Picked=new List<long>{row.Finding.A,row.Finding.B};window.DialogResult=true;}};
            var export=window.MakeButton("Выгрузить Excel…");export.Click+=(o,e)=>{try{Export();}catch(Exception ex){CrashLog.Write(ex,"проверка оформления: Excel");MessageBox.Show(window,ex.Message,window.Title);}};
            var close=window.MakeButton("Закрыть");close.IsCancel=true;close.Click+=(o,e)=>window.Close();
            actions.Children.Add(select);actions.Children.Add(export);actions.Children.Add(close);
            DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);root.Children.Add(grid);window.SetBody(root);
            return window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(window!=null&&!closed)window.Close();}
        public sealed class Row
        {
            internal AnnotationFinding Finding;
            public string Kind=>Finding.Kind;
            public string A=>Finding.A.ToString(CultureInfo.InvariantCulture);
            public string B=>Finding.B.ToString(CultureInfo.InvariantCulture);
            public string Detail=>Finding.Detail;
        }
        static string[] Cells(AnnotationFinding f)=>new[]{f.Kind,f.A.ToString(CultureInfo.InvariantCulture),f.B.ToString(CultureInfo.InvariantCulture),f.Detail};

        void Export()
        {
            using(var d=new Forms.SaveFileDialog{Filter="Книга Excel (*.xlsx)|*.xlsx",FileName="Проверка оформления.xlsx"})
            {
                if(d.ShowDialog(new WindowWrapper(new WindowInteropHelper(window).Handle))!=Forms.DialogResult.OK)return;
                var summary=new XSheet{Name="Сводка",Widths=new[]{30.0,90.0}};
                summary.Add("Показатель","Значение");summary.Add("Вид",_view);summary.Add("Аннотаций",_report.Items);
                summary.Add("Без габарита",_report.MissingBounds);summary.Add("Лимит превышен",_report.Limited?"Да — список не сформирован":"Нет");
                summary.Add("Ограничение","Габариты и дубли — кандидаты, включая возможные выноски.");
                var sheet=new XSheet{Name="Наблюдения",Widths=new[]{30.0,24,24,90}};
                sheet.Add("Наблюдение","ID A","ID B","Описание");
                foreach(var f in _report.Findings){var c=Cells(f);sheet.Add(c[0],new XCell(c[1],XlsxWriter.Text),new XCell(c[2],XlsxWriter.Text),c[3]);}
                XlsxWriter.Save(d.FileName,new List<XSheet>{summary,sheet});
            }
        }

    }
}
