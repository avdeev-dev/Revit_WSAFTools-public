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
        internal static bool ConfirmModelCurrent(Autodesk.Revit.UI.UIDocument uidoc,IntPtr owner,string title,ParameterPreview preview)
        {
            var application=uidoc.Application;
            var doc=uidoc.Document;
            bool changed=false,accepted;
            // Fail closed on any committed document change while the owned modal dialog is open.
            // This also covers a changed linked document used for the LOI geometry.
            EventHandler<Autodesk.Revit.DB.Events.DocumentChangedEventArgs> handler=(sender,e)=>changed=true;
            application.Application.DocumentChanged+=handler;
            try{accepted=ConfirmPreview(owner,title,preview);}
            finally{application.Application.DocumentChanged-=handler;}
            if(accepted&&(changed||!doc.IsValidObject||application.ActiveUIDocument==null||!Equals(application.ActiveUIDocument.Document,doc)))
                throw new InvalidOperationException("Модель изменилась во время подтверждения. Повторите предпросмотр.");
            return accepted;
        }

        internal static bool ConfirmPreview(IntPtr owner,string title,ParameterPreview preview)
        {
            var d=new FluentDialog(owner,title,1080,620,660,430);
            var root=new DockPanel{LastChildFill=true};
            var summary=new StackPanel();
            summary.Children.Add(d.Text($"Рассмотрено элементов: {preview.SourceCount}; кандидатов записи: {preview.Candidates}; без изменений: {preview.Same}; пропущено непустых: {preview.NotEmpty}; неопределённых/недоступных: {preview.Issues}.",14));
            foreach(var note in preview.Notes)summary.Children.Add(d.Text(note,12,d.Muted));
            if(preview.HasTypeWrites)
                summary.Children.Add(d.Text($"Внимание: параметр типа изменяет все экземпляры типа в проекте. Типов с обращениями к параметрам (включая пропуски): {preview.TypeCount}; экземпляров этих типов: {preview.TypeInstances}, из них вне рассмотренных: {preview.OutsideInstances}.",14,d.Ink));
            if(preview.Repeated>0||preview.Conflicts>0)
                summary.Children.Add(d.Text($"Повторных обращений в один параметр: {preview.Repeated}, с разными значениями: {preview.RepeatedDifferent}; конфликтов значений типов по строкам: {preview.Conflicts}. Порядок выполнения и правило «только пустые» сохранены; итог проверяется при записи.",13,d.Muted));
            summary.Children.Add(d.Text("Предпросмотр не изменяет модель. Числовые преобразования, повторные записи, ограничения проекта и окончательный результат проверяются Revit при заполнении. В таблице показано "+preview.Rows.Count+" из "+preview.Total+" обращений; при большом объёме список ограничен, сводные счётчики — полные.",12,d.Muted));
            CheckBox approval=null;
            if(preview.HasTypeWrites){approval=d.Check("Подтверждаю возможное изменение всех экземпляров указанных типов, включая экземпляры вне выбранной области",false);summary.Children.Add(approval);}
            var top=d.ScrollSection(d.Panel(summary),root,0.45);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
            var table=FluentTable.Create(d);table.IsReadOnly=true;
            table.Columns.Add(FluentTable.TextColumn(d,"ID элемента",nameof(PreviewRow.Source),0.7,true,80));
            table.Columns.Add(FluentTable.TextColumn(d,"ID владельца",nameof(PreviewRow.Owner),0.7,true,90));
            table.Columns.Add(FluentTable.TextColumn(d,"Область",nameof(PreviewRow.Scope),0.8,true,95));
            table.Columns.Add(FluentTable.TextColumn(d,"Параметр",nameof(PreviewRow.Name),1.3,true,130));
            table.Columns.Add(FluentTable.TextColumn(d,"Сейчас",nameof(PreviewRow.Current),1.1,true,110));
            table.Columns.Add(FluentTable.TextColumn(d,"Предлагается",nameof(PreviewRow.Proposed),1.1,true,110));
            table.Columns.Add(FluentTable.TextColumn(d,"Состояние",nameof(PreviewRow.Status),1.2,true,130));
            table.ItemsSource=preview.Rows;root.Children.Add(table);d.SetBody(root);
            d.SetActions("Заполнить",()=>{
                if(approval==null||approval.IsChecked==true)return true;
                MessageBox.Show(d,"Подтвердите изменение параметров типа или отмените операцию.",d.Title,MessageBoxButton.OK,MessageBoxImage.Warning);return false;
            });
            return d.ShowDialog()==true;
        }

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
