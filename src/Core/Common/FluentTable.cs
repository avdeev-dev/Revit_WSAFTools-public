using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    // Local resource scope. Native WPF DataGrid editing, selection and virtualization remain in use.
    internal static class FluentTable
    {
        internal static Binding EditBinding(string path)=>new Binding(path){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged};
        internal static Style ComboStyle(FluentDialog d)
        {
            var s=new Style(typeof(ComboBox));
            s.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));
            s.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));
            s.Setters.Add(new Setter(Control.BorderBrushProperty,d.BorderBrushSoft));
            s.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,4,7,4)));
            s.Setters.Add(new Setter(FrameworkElement.MinHeightProperty,28.0));
            s.Setters.Add(new Setter(ComboBox.MaxDropDownHeightProperty,300.0));
            if(!SystemParameters.HighContrast)
            {
                const string xaml=@"<ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""{x:Type ComboBox}"">
<Grid><ToggleButton x:Name=""Drop"" Focusable=""False"" IsChecked=""{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}"" ClickMode=""Press"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" Foreground=""{TemplateBinding Foreground}"">
<ToggleButton.Template><ControlTemplate TargetType=""{x:Type ToggleButton}""><Border x:Name=""Frame"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""6""><TextBlock Text=""⌄"" FontSize=""15"" Foreground=""{TemplateBinding Foreground}"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/></Border><ControlTemplate.Triggers><Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Frame"" Property=""Opacity"" Value=""0.85""/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
</ToggleButton><ContentPresenter IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}"" Margin=""8,3,26,3"" VerticalAlignment=""Center""/>
<Popup x:Name=""PART_Popup"" Placement=""Bottom"" AllowsTransparency=""True"" IsOpen=""{TemplateBinding IsDropDownOpen}"" Focusable=""False""><Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""6"" Padding=""4"" MinWidth=""{TemplateBinding ActualWidth}""><ScrollViewer MaxHeight=""{TemplateBinding MaxDropDownHeight}"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled""><ItemsPresenter/></ScrollViewer></Border></Popup></Grid>
<ControlTemplate.Triggers><Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.55""/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
                s.Setters.Add(new Setter(Control.TemplateProperty,(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml)));
            }
            return s;
        }
        internal static ComboBox Combo(FluentDialog d,IEnumerable values)
        {
            var combo=new ComboBox{ItemsSource=values,Style=ComboStyle(d),Margin=new Thickness(3),MinWidth=100};
            ThemeResources(combo,d);return combo;
        }
        internal static void ThemeResources(FrameworkElement element,FluentDialog d)
        {
            element.Resources[SystemColors.WindowBrushKey]=d.Card;
            element.Resources[SystemColors.WindowTextBrushKey]=d.Ink;
            element.Resources[SystemColors.HighlightBrushKey]=d.Selected;
            element.Resources[SystemColors.HighlightTextBrushKey]=d.Ink;
            element.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=d.Selected;
            element.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=d.Ink;
            if(element is ComboBox combo && combo.IsEditable)ThemeEditableComboBox(combo,d);
            var item=new Style(typeof(ComboBoxItem));
            item.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));
            item.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));
            item.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,5,7,5)));
            var frame=new FrameworkElementFactory(typeof(Border),"ItemFrame");
            frame.SetBinding(Border.BackgroundProperty,new Binding("Background"){RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)});
            frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
            var cp=new FrameworkElementFactory(typeof(ContentPresenter));cp.SetValue(FrameworkElement.MarginProperty,new Thickness(7,5,7,5));frame.AppendChild(cp);
            var template=new ControlTemplate(typeof(ComboBoxItem)){VisualTree=frame};
            foreach(var property in new[]{ComboBoxItem.IsHighlightedProperty,Selector.IsSelectedProperty})
            {
                var trigger=new Trigger{Property=property,Value=true};trigger.Setters.Add(new Setter(Border.BackgroundProperty,d.Selected,"ItemFrame"));template.Triggers.Add(trigger);
            }
            item.Setters.Add(new Setter(Control.TemplateProperty,template));element.Resources[typeof(ComboBoxItem)]=item;
            var scroll=new ScrollViewer();FluentScroll.Apply(scroll,d.Card,d.BorderBrushSoft,d.Accent);
            if(scroll.Resources.Contains(typeof(ScrollBar)))element.Resources[typeof(ScrollBar)]=scroll.Resources[typeof(ScrollBar)];
        }
        // The default WPF editable ComboBox template contains a separate PART_EditableTextBox
        // and a ToggleButton. ThemeResources used to theme only the outer ComboBox and its items,
        // leaving the native editor with the Windows light background in dark dialogs.
        private static void ThemeEditableComboBox(ComboBox combo,FluentDialog d)
        {
            combo.Background=d.Card;
            combo.Foreground=d.Ink;
            combo.BorderBrush=d.BorderBrushSoft;
            combo.Padding=new Thickness(7,4,7,4);

            void Apply()
            {
                combo.ApplyTemplate();
                if(combo.Template?.FindName("PART_EditableTextBox",combo) is TextBox editor)
                {
                    editor.Background=d.Card;
                    editor.Foreground=d.Ink;
                    editor.BorderBrush=Brushes.Transparent;
                    editor.BorderThickness=new Thickness(0);
                    editor.Padding=new Thickness(7,4,7,4);
                    editor.VerticalContentAlignment=VerticalAlignment.Center;
                    editor.CaretBrush=d.Ink;
                    editor.SelectionBrush=d.Selected;
                    editor.SelectionTextBrush=d.Ink;
                }

                var toggle=FindVisualChild<ToggleButton>(combo);
                if(toggle!=null)
                {
                    toggle.Background=d.Card;
                    toggle.Foreground=d.Ink;
                    toggle.BorderBrush=d.BorderBrushSoft;
                }
            }

            // Apply immediately when the template is already available, then once more after
            // Loaded so default theme templates created during attachment receive the same palette.
            Apply();
            if(combo.IsLoaded)
                combo.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Apply));
            else
            {
                RoutedEventHandler loaded=null;
                loaded=(sender,args)=>
                {
                    combo.Loaded-=loaded;
                    combo.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Apply));
                };
                combo.Loaded+=loaded;
            }
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                if(child is T match)return match;
                var nested=FindVisualChild<T>(child);
                if(nested!=null)return nested;
            }
            return null;
        }

        internal static DataGrid Create(FluentDialog d)
        {
            var grid=new DataGrid{AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,
                CanUserResizeRows=false,CanUserReorderColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,
                SelectionMode=DataGridSelectionMode.Extended,SelectionUnit=DataGridSelectionUnit.FullRow,
                Background=d.Card,Foreground=d.Ink,BorderBrush=d.BorderBrushSoft,BorderThickness=new Thickness(1),
                RowBackground=d.Card,AlternatingRowBackground=d.Alternate,AlternationCount=2,RowHeight=34,
                ColumnHeaderHeight=34,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=d.BorderBrushSoft,
                EnableRowVirtualization=true,EnableColumnVirtualization=true,Margin=new Thickness(3)};
            ThemeResources(grid,d);
            var header=new Style(typeof(DataGridColumnHeader));
            header.Setters.Add(new Setter(Control.BackgroundProperty,d.Surface));header.Setters.Add(new Setter(Control.ForegroundProperty,d.Muted));
            header.Setters.Add(new Setter(Control.BorderBrushProperty,d.BorderBrushSoft));header.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(0,0,1,1)));
            header.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,4,7,4)));grid.ColumnHeaderStyle=header;
            var cell=new Style(typeof(DataGridCell));
            cell.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));cell.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
            cell.Setters.Add(new Setter(Control.BorderBrushProperty,Brushes.Transparent));cell.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
            var selected=new Trigger{Property=DataGridCell.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BackgroundProperty,d.Selected));selected.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));cell.Triggers.Add(selected);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};focus.Setters.Add(new Setter(Control.BorderBrushProperty,d.Accent));cell.Triggers.Add(focus);grid.CellStyle=cell;
            return grid;
        }
        internal static DataGridTextColumn TextColumn(FluentDialog d,string title,string path,double weight,bool readOnly=false,double min=70)
        {
            var col=new DataGridTextColumn{Header=title,Binding=readOnly?new Binding(path):EditBinding(path),Width=new DataGridLength(weight,DataGridLengthUnitType.Star),MinWidth=min,IsReadOnly=readOnly};
            var text=new Style(typeof(TextBlock));text.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));text.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(6,0,6,0)));text.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));col.ElementStyle=text;
            var editor=new Style(typeof(TextBox));editor.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));editor.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));editor.Setters.Add(new Setter(Control.BorderBrushProperty,d.Accent));editor.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(6,3,6,3)));editor.Setters.Add(new Setter(TextBoxBase.VerticalContentAlignmentProperty,VerticalAlignment.Center));col.EditingElementStyle=editor;return col;
        }
        internal static DataGridTemplateColumn ComboColumn(FluentDialog d,string title,string path,IEnumerable items,double weight,double min=130)
        {
            var f=new FrameworkElementFactory(typeof(ComboBox));f.SetValue(ComboBox.ItemsSourceProperty,items);f.SetValue(FrameworkElement.StyleProperty,ComboStyle(d));f.SetValue(FrameworkElement.MarginProperty,new Thickness(3,2,3,2));f.SetBinding(Selector.SelectedItemProperty,EditBinding(path));
            return new DataGridTemplateColumn{Header=title,Width=new DataGridLength(weight,DataGridLengthUnitType.Star),MinWidth=min,CellTemplate=new DataTemplate{VisualTree=f}};
        }
        internal static DataGridTemplateColumn CheckColumn(FluentDialog d,string path)
        {
            var f=new FrameworkElementFactory(typeof(CheckBox));f.SetValue(Control.TemplateProperty,d.Check("",false).Template);f.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);f.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);f.SetBinding(ToggleButton.IsCheckedProperty,EditBinding(path));
            return new DataGridTemplateColumn{Header="✓",Width=new DataGridLength(44),CellTemplate=new DataTemplate{VisualTree=f}};
        }
    }
}
