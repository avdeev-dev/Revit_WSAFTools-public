using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    internal sealed class DocumentationAuditForm : Form
    {
        readonly AnnotationReport _report;
        readonly string _view;
        readonly DataGridView _grid;
        internal List<long> Picked { get; private set; } = new List<long>();

        internal DocumentationAuditForm(AnnotationReport report,string view)
        {
            _report=report;_view=view;
            Text="Проверка оформления — Alpha";
            Font=new Font("Segoe UI",9f);
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(900,540);
            MinimumSize=new Size(390,340);
            MinimizeBox=false;ShowInTaskbar=false;
            StartPosition=FormStartPosition.CenterParent;
            var layout=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(10),ColumnCount=1,RowCount=3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,120));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            var summary=new TextBox { Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,TabStop=false,
                Text=view+"\r\nПроверено аннотаций: "+report.Items+"; без пригодного габарита: "+report.MissingBounds+". "+
                    (report.Limited?"Лимит проверки превышен. Список не сформирован. Выберите меньшую область.":"Наблюдений: "+report.Findings.Count+".")+
                    "\r\nПересечения габаритов (включая выноски) и одинаковые марки — кандидаты для ручной проверки, не доказанные ошибки." };
            layout.Controls.Add(summary,0,0);
            _grid=new DataGridView { Dock=DockStyle.Fill,ReadOnly=true,VirtualMode=true,RowHeadersVisible=false,AllowUserToAddRows=false,
                AllowUserToDeleteRows=false,AllowUserToResizeRows=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize };
            string[] headers={"Наблюдение","ID A","ID B","Описание"};
            int[] widths={200,120,120,550};
            for(int i=0;i<headers.Length;i++) _grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText=headers[i],Width=widths[i],SortMode=DataGridViewColumnSortMode.NotSortable});
            _grid.CellValueNeeded+=(o,e)=>{ if(e.RowIndex>=0&&e.RowIndex<report.Findings.Count&&e.ColumnIndex>=0&&e.ColumnIndex<4) e.Value=Cells(report.Findings[e.RowIndex])[e.ColumnIndex]; };
            _grid.CellToolTipTextNeeded+=(o,e)=>{ if(e.RowIndex>=0&&e.RowIndex<report.Findings.Count&&e.ColumnIndex>=0&&e.ColumnIndex<4) e.ToolTipText=Cells(report.Findings[e.RowIndex])[e.ColumnIndex]; };
            _grid.RowCount=report.Findings.Count;
            layout.Controls.Add(_grid,0,1);
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
            var select=new Button {Text="Выделить пару",AutoSize=true,MinimumSize=new Size(135,32),Enabled=report.Findings.Count>0};
            var export=new Button {Text="Выгрузить Excel…",AutoSize=true,MinimumSize=new Size(135,32)};
            var close=new Button {Text="Закрыть",AutoSize=true,MinimumSize=new Size(90,32),DialogResult=DialogResult.Cancel};
            select.Click+=(o,e)=> {
                int i=_grid.CurrentCell?.RowIndex??-1;
                if(i<0||i>=report.Findings.Count||_grid.SelectedRows.Count==0)return;
                var f=report.Findings[i];Picked=new List<long>{f.A,f.B};DialogResult=DialogResult.OK;Close();
            };
            export.Click+=(o,e)=>{try{Export();}catch(Exception ex){CrashLog.Write(ex,"проверка оформления: Excel");MessageBox.Show(this,ex.Message,Text);}};
            buttons.Controls.AddRange(new Control[]{select,export,close});layout.Controls.Add(buttons,0,2);
            CancelButton=close;FluentTheme.Apply(this);
        }

        static string[] Cells(AnnotationFinding f)=>new[]{f.Kind,f.A.ToString(CultureInfo.InvariantCulture),f.B.ToString(CultureInfo.InvariantCulture),f.Detail};

        void Export()
        {
            using(var d=new SaveFileDialog{Filter="Книга Excel (*.xlsx)|*.xlsx",FileName="Проверка оформления.xlsx"})
            {
                if(d.ShowDialog(this)!=DialogResult.OK)return;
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
