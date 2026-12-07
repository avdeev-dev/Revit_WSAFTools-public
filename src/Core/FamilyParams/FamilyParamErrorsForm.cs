using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using DB=Autodesk.Revit.DB;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    public class FamilyParamErrorsForm:IDisposable
    {
        readonly UIDocument _uidoc;
        readonly List<FpError> _errors;
        FluentDialog _window;
        DataGrid _grid;
        bool closed;
        public FamilyParamErrorsForm(UIDocument uidoc,List<FpError> errors){_uidoc=uidoc;_errors=errors;}
        public void ShowDialog(Forms.IWin32Window owner)
        {
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Ошибки заполнения параметров ("+_errors.Count+")",1100,600,620,420);
            _window.Closed+=(o,e)=>closed=true;
            var root=new DockPanel{LastChildFill=true};
            var hint=_window.Text("Выберите строки для выделения или копирования. Без выделения используются все ошибки.",12,_window.Muted);
            DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);
            var actions=new WrapPanel();
            void Add(string name,Action action,bool primary=false){var b=_window.MakeButton(name,primary);b.Click+=(o,e)=>action();actions.Children.Add(b);}
            Add("Выделить в модели",SelectInModel,true);Add("Копировать",Copy);Add("Сохранить в Excel…",SaveExcel);
            var close=_window.MakeButton("Закрыть");close.IsCancel=true;close.Click+=(o,e)=>_window.Close();actions.Children.Add(close);
            DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
            _grid=FluentTable.Create(_window);_grid.IsReadOnly=true;_grid.CanUserSortColumns=false;_grid.RowHeight=double.NaN;_grid.MinRowHeight=34;
            string[] labels={"Семейство","Тип","ID","Где","Параметр","Причина"};
            string[] props={nameof(Row.Family),nameof(Row.Type),nameof(Row.Id),nameof(Row.Where),nameof(Row.What),nameof(Row.Reason)};
            double[] weights={1.3,1,0.7,1.3,1,2.5};
            for(int i=0;i<labels.Length;i++)
            {
                var c=FluentTable.TextColumn(_window,labels[i],props[i],weights[i],true,80);
                var style=new Style(typeof(TextBlock),c.ElementStyle);style.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.None));c.ElementStyle=style;_grid.Columns.Add(c);
            }
            _grid.ItemsSource=_errors.Select(e=>new Row{Error=e}).ToList();
            root.Children.Add(_grid);_window.SetBody(root);_window.ShowDialog();
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        public sealed class Row
        {
            internal FpError Error;
            public string Family=>Error.Family;
            public string Type=>Error.Type;
            public long Id=>Error.Id;
            public string Where=>Error.Where;
            public string What=>Error.What;
            public string Reason=>Error.Reason;
        }
        IEnumerable<FpError> Chosen(){var rows=_grid.SelectedItems.Cast<Row>().Select(r=>r.Error).ToList();return rows.Count>0?rows:_errors;}
        void SelectInModel()
        {
            var ids = Chosen().Select(e => new DB.ElementId(e.Id)).Distinct()
                .Where(id => _uidoc.Document.GetElement(id) != null).ToList();
            if (ids.Count == 0) return;
            try
            {
                _uidoc.Selection.SetElementIds(ids);
                MessageBox.Show(_window, $"Выделено элементов: {ids.Count}. Они останутся выделенными после закрытия окон.", _window.Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show(_window, ex.Message, _window.Title); }
        }

        void Copy()
        {
            var sb = new StringBuilder("Семейство\tТип\tID\tГде\tПараметр\tПричина\r\n");
            foreach (var e in Chosen()) sb.Append($"{e.Family}\t{e.Type}\t{e.Id}\t{e.Where}\t{e.What}\t{e.Reason}\r\n");
            try { Clipboard.SetText(sb.ToString()); } catch { }
        }

        void SaveExcel()
        {
            using (var d = new Forms.SaveFileDialog { Filter = "Книга Excel (*.xlsx)|*.xlsx", FileName = $"Ошибки заполнения параметров {DateTime.Now:yyyy-MM-dd HH-mm}.xlsx" })
            {
                if (d.ShowDialog(new WindowWrapper(new WindowInteropHelper(_window).Handle)) != Forms.DialogResult.OK) return;
                var sh = new XSheet { Name = "Ошибки", Widths = new[] { 30.0, 24, 10, 34, 22, 70 } };
                sh.Add("Семейство", "Тип", "ID", "Где", "Параметр", "Причина");
                foreach (var e in _errors) sh.Add(e.Family, e.Type, e.Id, e.Where, e.What, new XCell(e.Reason, XlsxWriter.Text));
                try { XlsxWriter.Save(d.FileName, new List<XSheet> { sh }); }
                catch (Exception ex) { MessageBox.Show(_window, "Не удалось сохранить: " + ex.Message, _window.Title); }
            }
        }

    }
}
