using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
using VKiPT.Utilities.Network;

namespace VKiPT.Utilities
{
    internal sealed class NetworkGapForm : IDisposable
    {
        readonly GapResult _result;
        readonly int _excluded;
        FluentDialog _window;
        bool closed;
        internal List<long> Picked{get;private set;}=new List<long>();
        internal NetworkGapForm(GapResult result,int excluded){_result=result;_excluded=excluded;}
        static string Num(double d)=>d.ToString("0.##",CultureInfo.CurrentCulture);
        public sealed class Row
        {
            internal GapPair Pair;
            public string A=>Pair.A.Id.ToString(CultureInfo.InvariantCulture);
            public int PortA=>Pair.A.Port;
            public string B=>Pair.B.Id.ToString(CultureInfo.InvariantCulture);
            public int PortB=>Pair.B.Port;
            public string Distance=>Num(Pair.Distance);
            public string Offset=>Num(Pair.Offset);
            public string Angle=>Num(Pair.Angle);
            public string Alternatives=>Pair.Ambiguous?"Несколько: "+Pair.AlternativesA+"/"+Pair.AlternativesB:"Одна пара";
        }
        internal Forms.DialogResult ShowDialog(Forms.IWin32Window owner)
        {
            if(_window!=null)throw new InvalidOperationException("Окно уже было открыто.");
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Возможные разрывы — Alpha",960,550,540,410);
            _window.Closed+=(o,e)=>closed=true;
            var root=new DockPanel{LastChildFill=true};
            var summary=new StackPanel();
            var title=_window.Text("Кандидаты на разрывы",17);title.FontWeight=FontWeights.SemiBold;summary.Children.Add(title);
            summary.Children.Add(_window.Text("Открытые торцы прямых труб одного типа системы. Расстояние ≤ 100 мм; смещение осей ≤ 3 мм; разница диаметров ≤ 1 мм; угол ≤ 5°.",12,_window.Muted));
            summary.Children.Add(_window.Text("Пригодных торцов: "+_result.Eligible+" · Исключено: "+(_excluded+_result.Skipped)+" · "+(_result.Limited?"Лимит поиска превышен. Выберите меньший участок.":"Пар: "+_result.Pairs.Count+" · Неоднозначных: "+_result.Pairs.Count(p=>p.Ambiguous))));
            summary.Children.Add(_window.Text("Кандидаты не являются подтверждёнными ошибками. Соединение не выполняется.",12,_window.Muted));
            var card=_window.Panel(summary);DockPanel.SetDock(card,Dock.Top);root.Children.Add(card);
            var grid=FluentTable.Create(_window);grid.IsReadOnly=true;grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Single;
            string[] headers={"ID A","Порт A","ID B","Порт B","Зазор, мм","Смещение, мм","Угол, °","Варианты"};
            string[] props={nameof(Row.A),nameof(Row.PortA),nameof(Row.B),nameof(Row.PortB),nameof(Row.Distance),nameof(Row.Offset),nameof(Row.Angle),nameof(Row.Alternatives)};
            double[] widths={120,70,120,70,110,120,90,150};
            for(int i=0;i<headers.Length;i++){var col=FluentTable.TextColumn(_window,headers[i],props[i],1,true,widths[i]);col.Width=new DataGridLength(widths[i]);grid.Columns.Add(col);}
            grid.ItemsSource=_result.Pairs.Select(p=>new Row{Pair=p}).ToList();
            var actions=new WrapPanel();var select=_window.MakeButton("Выделить обе трубы",true);select.IsEnabled=false;
            grid.SelectionChanged+=(o,e)=>select.IsEnabled=grid.SelectedItem is Row;
            select.Click+=(o,e)=>{if(grid.SelectedItem is Row row){Picked=new List<long>{row.Pair.A.Id,row.Pair.B.Id};_window.DialogResult=true;}};
            var close=_window.MakeButton("Закрыть");close.IsCancel=true;close.Click+=(o,e)=>_window.Close();
            actions.Children.Add(select);actions.Children.Add(close);DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
            root.Children.Add(grid);_window.SetBody(root);
            return _window.ShowDialog()==true?Forms.DialogResult.OK:Forms.DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
    }
}
