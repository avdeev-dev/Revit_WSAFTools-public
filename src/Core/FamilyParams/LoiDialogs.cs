using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace VKiPT.Utilities
{
    internal static class LoiDialogs
    {
        internal static (bool accepted,bool remember) ChooseSystems(IntPtr owner,List<LoiSystemChoice> rows)
        {
            var d=new FluentDialog(owner,"Выбор системы — LOI ОПР",1010,570,680,360);
            var root=new DockPanel();
            var text=d.Text("Выберите одно значение для каждого элемента с несколькими системами.",14);
            DockPanel.SetDock(text,Dock.Top);root.Children.Add(text);
            var remember=d.Check("Запомнить выбор до изменения «Сокращение для системы»",true);
            DockPanel.SetDock(remember,Dock.Bottom);root.Children.Add(remember);
            var table=FluentTable.Create(d);
            table.Columns.Add(FluentTable.TextColumn(d,"ID",nameof(LoiSystemChoice.Id),0.6,true,85));
            table.Columns.Add(FluentTable.TextColumn(d,"Семейство",nameof(LoiSystemChoice.Family),1.2,true,130));
            table.Columns.Add(FluentTable.TextColumn(d,"Тип",nameof(LoiSystemChoice.Type),1.1,true,130));
            table.Columns.Add(FluentTable.TextColumn(d,"Сокращение для системы",nameof(LoiSystemChoice.Source),1.1,true,150));
            var factory=new FrameworkElementFactory(typeof(ComboBox));
            factory.SetValue(FrameworkElement.StyleProperty,FluentTable.ComboStyle(d));
            factory.SetValue(FrameworkElement.MarginProperty,new Thickness(3));
            factory.SetBinding(ItemsControl.ItemsSourceProperty,new Binding(nameof(LoiSystemChoice.Options)));
            factory.SetBinding(Selector.SelectedItemProperty,FluentTable.EditBinding(nameof(LoiSystemChoice.Selected)));
            table.Columns.Add(new DataGridTemplateColumn{Header="SMNX_Имя системы",MinWidth=160,Width=new DataGridLength(1,DataGridLengthUnitType.Star),CellTemplate=new DataTemplate{VisualTree=factory}});
            table.ItemsSource=rows;FluentTable.ThemeResources(table,d);
            root.Children.Add(table);d.SetBody(root);
            d.SetActions("Применить",()=>{
                table.CommitEdit(DataGridEditingUnit.Cell,true);table.CommitEdit(DataGridEditingUnit.Row,true);
                int missing=rows.Count(r=>!r.Options.Contains(r.Selected,StringComparer.Ordinal));
                if(missing==0)return true;
                MessageBox.Show(d,"Выберите систему ещё для "+missing+" элементов.",d.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
                return false;
            });
            return (d.ShowDialog()==true,remember.IsChecked==true);
        }

        internal static List<FpParam> ChooseParameters(IntPtr owner,List<FpParam> choices)
        {
            var d=new FluentDialog(owner,"Перенести параметры во вложенные семейства",700,600,490,370);
            var root=new DockPanel();
            var note=d.Text("Выберите исходные параметры родительских семейств. Значения будут записаны в соответствующие параметры экземпляров общих вложенных семейств.",13,d.Muted);
            DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
            var search=d.Edit("",150);search.ToolTip="Поиск параметра";
            DockPanel.SetDock(search,Dock.Top);root.Children.Add(search);
            var list=new StackPanel();
            var boxes=choices.Select(p=>(param:p,box:d.Check(p.Display,false))).ToList();
            foreach(var pair in boxes)list.Children.Add(pair.box);
            search.TextChanged+=(s,e)=>{foreach(var pair in boxes)pair.box.Visibility=pair.param.Display.IndexOf(search.Text,StringComparison.CurrentCultureIgnoreCase)>=0?Visibility.Visible:Visibility.Collapsed;};
            root.Children.Add(d.Scroll(list));d.SetBody(root);
            d.SetActions("Перенести",()=>{
                if(boxes.Any(p=>p.box.IsChecked==true))return true;
                MessageBox.Show(d,"Выберите хотя бы один параметр.",d.Title,MessageBoxButton.OK,MessageBoxImage.Warning);return false;
            });
            return d.ShowDialog()==true?boxes.Where(p=>p.box.IsChecked==true).Select(p=>p.param).ToList():null;
        }
    }
}
