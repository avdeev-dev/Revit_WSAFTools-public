using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using VKiPT.Utilities.Network;

namespace VKiPT.Utilities
{
    internal sealed class NetworkGapForm : Form
    {
        readonly GapResult _result;
        readonly DataGridView _grid;
        internal List<long> Picked { get; private set; } = new List<long>();
        static string Num(double d) => d.ToString("0.##", CultureInfo.CurrentCulture);

        internal NetworkGapForm(GapResult result, int excluded)
        {
            _result=result;
            Text="Возможные разрывы — Alpha";
            Font=new Font("Segoe UI",9f);
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(900,510);
            MinimumSize=new Size(390,350);
            ShowInTaskbar=false;
            MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent;
            var layout=new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(10), ColumnCount=1, RowCount=3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,126));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            var summary=new TextBox { Dock=DockStyle.Fill, Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Vertical, TabStop=false,
                Text="Открытые торцы прямых труб одного типа системы. Расстояние ≤ 100 мм; смещение осей ≤ 3 мм; разница диаметров ≤ 1 мм; угол ≤ 5°.\r\n"+
                "Пригодных торцов: "+result.Eligible+"; исключено из геометрического поиска: "+(excluded+result.Skipped)+". "+
                (result.Limited?"Лимит поиска превышен, результаты не выведены. Выберите меньший участок.":"Пар: "+result.Pairs.Count+"; неоднозначных: "+result.Pairs.Count(p=>p.Ambiguous)+".")+
                "\r\nКандидаты не являются подтверждёнными ошибками. Соединение не выполняется." };
            layout.Controls.Add(summary,0,0);
            _grid=new DataGridView { Dock=DockStyle.Fill, ReadOnly=true, RowHeadersVisible=false, AllowUserToAddRows=false,
                AllowUserToDeleteRows=false, AllowUserToResizeRows=false, MultiSelect=false, SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None, ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize };
            string[] headers={"ID A","Порт A","ID B","Порт B","Зазор, мм","Смещение, мм","Угол, °","Варианты"};
            int[] widths={120,70,120,70,110,120,90,150};
            for(int i=0;i<headers.Length;i++) _grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText=headers[i],Width=widths[i],SortMode=DataGridViewColumnSortMode.NotSortable});
            foreach(var p in result.Pairs)
                _grid.Rows.Add(p.A.Id.ToString(),p.A.Port,p.B.Id.ToString(),p.B.Port,Num(p.Distance),Num(p.Offset),Num(p.Angle),
                    p.Ambiguous ? "Несколько: "+p.AlternativesA+"/"+p.AlternativesB : "Одна пара");
            layout.Controls.Add(_grid,0,1);
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
            var select=new Button {Text="Выделить обе трубы",AutoSize=true,MinimumSize=new Size(150,32),Enabled=result.Pairs.Count>0};
            var close=new Button {Text="Закрыть",AutoSize=true,MinimumSize=new Size(90,32),DialogResult=DialogResult.Cancel};
            select.Click+=(o,e)=> {
                int index=_grid.CurrentCell?.RowIndex??-1;
                if(index<0||index>=_result.Pairs.Count||_grid.SelectedRows.Count==0) return;
                var p=_result.Pairs[index];
                Picked=new List<long>{p.A.Id,p.B.Id};
                DialogResult=DialogResult.OK; Close();
            };
            buttons.Controls.AddRange(new Control[]{select,close});
            layout.Controls.Add(buttons,0,2);
            CancelButton=close;
            FluentTheme.Apply(this);
        }
    }
}
