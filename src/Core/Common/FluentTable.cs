using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace VKiPT.Utilities
{
    // Local resource scope. Native WPF DataGrid editing, selection and virtualization remain in use.
    internal static class FluentTable
    {
        internal static Binding EditBinding(string path)=>new Binding(path){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged};
        // One explicit template for both selection-only and editable lists. Never
        // patch a native template after Loaded: its state triggers can paint white again.
        internal static Style ComboStyle(FluentDialog d)
        {
            if(d.Resources.Contains(typeof(ComboBox)))return (Style)d.Resources[typeof(ComboBox)];
            var s=new Style(typeof(ComboBox));
            s.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));
            s.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));
            s.Setters.Add(new Setter(Control.BorderBrushProperty,d.BorderBrushSoft));
            s.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
            s.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,4,7,4)));
            s.Setters.Add(new Setter(FrameworkElement.MinHeightProperty,28.0));
            s.Setters.Add(new Setter(ComboBox.MaxDropDownHeightProperty,300.0));
            if(!SystemParameters.HighContrast)
            {
                const string xaml=@"<ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""{x:Type ComboBox}"">
<Grid><Border x:Name=""Frame"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""6""/>
<Grid Margin=""1""><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width=""28""/></Grid.ColumnDefinitions>
<ToggleButton x:Name=""Drop"" Grid.ColumnSpan=""2"" Focusable=""False"" IsChecked=""{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}"" ClickMode=""Press"" Background=""Transparent"" Foreground=""{TemplateBinding Foreground}"">
<ToggleButton.Template><ControlTemplate TargetType=""{x:Type ToggleButton}""><Border Background=""{TemplateBinding Background}""><TextBlock Text=""⌄"" FontSize=""15"" Foreground=""{TemplateBinding Foreground}"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,9,0""/></Border></ControlTemplate></ToggleButton.Template></ToggleButton>
<ContentPresenter x:Name=""Display"" IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}"" ContentTemplateSelector=""{TemplateBinding ItemTemplateSelector}"" ContentStringFormat=""{TemplateBinding SelectionBoxItemStringFormat}"" Margin=""7,3,0,3"" VerticalAlignment=""Center""/>
<TextBox x:Name=""PART_EditableTextBox"" Style=""{x:Null}"" Visibility=""Collapsed"" Background=""{TemplateBinding Background}"" Foreground=""{TemplateBinding Foreground}"" BorderThickness=""0"" IsReadOnly=""{TemplateBinding IsReadOnly}"" CaretBrush=""{TemplateBinding Foreground}"" SelectionBrush=""{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"" SelectionTextBrush=""{DynamicResource {x:Static SystemColors.HighlightTextBrushKey}}"" SelectionOpacity=""1"" Padding=""7,4"" VerticalContentAlignment=""Center"">
<TextBox.Template><ControlTemplate TargetType=""{x:Type TextBox}""><Border x:Name=""EditorSurface"" Background=""{TemplateBinding Background}"" CornerRadius=""5""><ScrollViewer x:Name=""PART_ContentHost"" Background=""Transparent"" Focusable=""False"" Margin=""{TemplateBinding Padding}"" HorizontalScrollBarVisibility=""Hidden"" VerticalScrollBarVisibility=""Hidden""/></Border></ControlTemplate></TextBox.Template></TextBox></Grid>
<Popup x:Name=""PART_Popup"" Placement=""Bottom"" AllowsTransparency=""True"" IsOpen=""{TemplateBinding IsDropDownOpen}"" Focusable=""False""><Border x:Name=""DropSurface"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""6"" Padding=""4"" MinWidth=""{TemplateBinding ActualWidth}""><ScrollViewer MaxHeight=""{TemplateBinding MaxDropDownHeight}"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"" CanContentScroll=""True""><ItemsPresenter KeyboardNavigation.DirectionalNavigation=""Contained""/></ScrollViewer></Border></Popup></Grid>
<ControlTemplate.Triggers>
<Trigger Property=""IsEditable"" Value=""True""><Setter TargetName=""Display"" Property=""Visibility"" Value=""Collapsed""/><Setter TargetName=""PART_EditableTextBox"" Property=""Visibility"" Value=""Visible""/><Setter TargetName=""Drop"" Property=""Grid.Column"" Value=""1""/><Setter TargetName=""Drop"" Property=""Grid.ColumnSpan"" Value=""1""/></Trigger>
<Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.55""/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
                s.Setters.Add(new Setter(Control.TemplateProperty,(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml)));
                s.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty,ItemStyle(d,true)));
                var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};
                focus.Setters.Add(new Setter(Control.BorderBrushProperty,d.Accent));s.Triggers.Add(focus);
            }
            return s;
        }

        internal static Style TextBoxStyle(FluentDialog d)
        {
            if(d.Resources.Contains(typeof(TextBox)))return (Style)d.Resources[typeof(TextBox)];
            var s=new Style(typeof(TextBox));
            s.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));
            s.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));
            s.Setters.Add(new Setter(Control.BorderBrushProperty,d.BorderBrushSoft));
            s.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
            s.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,4,7,4)));
            s.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
            s.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty,d.Ink));
            s.Setters.Add(new Setter(TextBoxBase.SelectionBrushProperty,d.Selected));
            s.Setters.Add(new Setter(TextBoxBase.SelectionTextBrushProperty,SystemParameters.HighContrast?d.OnAccent:d.Ink));
            s.Setters.Add(new Setter(TextBoxBase.SelectionOpacityProperty,1.0));
            if(!SystemParameters.HighContrast)
                s.Setters.Add(new Setter(Control.TemplateProperty,StripFluentStyle.TextBoxTemplate(d.Accent)));
            return s;
        }

        internal static ComboBox Combo(FluentDialog d,IEnumerable values,bool editable=false,bool textSearch=false)
        {
            var combo=new ComboBox{ItemsSource=values,Style=ComboStyle(d),IsEditable=editable,
                IsTextSearchEnabled=!editable||textSearch,MinHeight=editable?30:28,Margin=new Thickness(3),MinWidth=100};
            combo.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Text"){RelativeSource=new RelativeSource(RelativeSourceMode.Self)});
            return combo;
        }

        private static Style ItemStyle(FluentDialog d,bool combo)
        {
            var type=combo?typeof(ComboBoxItem):typeof(ListBoxItem);
            var item=new Style(type);
            item.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));
            item.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));
            var frame=new FrameworkElementFactory(typeof(Border),"ItemFrame");
            frame.SetBinding(Border.BackgroundProperty,new Binding("Background"){RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)});
            frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
            var cp=new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty,new Thickness(7,5,7,5));frame.AppendChild(cp);
            var template=new ControlTemplate(type){VisualTree=frame};
            foreach(var property in new[]{combo?ComboBoxItem.IsHighlightedProperty:UIElement.IsMouseOverProperty,Selector.IsSelectedProperty})
            {
                var trigger=new Trigger{Property=property,Value=true};
                trigger.Setters.Add(new Setter(Border.BackgroundProperty,d.Selected,"ItemFrame"));template.Triggers.Add(trigger);
            }
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.55));template.Triggers.Add(disabled);
            item.Setters.Add(new Setter(Control.TemplateProperty,template));return item;
        }

        internal static void ApplyDialogResources(FluentDialog d)
        {
            if(!SystemParameters.HighContrast)
            {
                d.Resources[typeof(ComboBoxItem)]=ItemStyle(d,true);
                d.Resources[typeof(ListBoxItem)]=ItemStyle(d,false);
            }
            d.Resources[typeof(ComboBox)]=ComboStyle(d);
            d.Resources[typeof(TextBox)]=TextBoxStyle(d);
            if(!SystemParameters.HighContrast)
            {
                var tip=new Style(typeof(ToolTip));
                tip.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));
                tip.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));
                tip.Setters.Add(new Setter(Control.BorderBrushProperty,d.BorderBrushSoft));
                tip.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,5,8,5)));
                tip.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty,480.0));
                tip.Setters.Add(new Setter(ContentControl.ContentTemplateSelectorProperty,new StringTipTemplateSelector()));
                d.Resources[typeof(ToolTip)]=tip;
            }
            ThemeResources(d,d);
        }

        private sealed class StringTipTemplateSelector : DataTemplateSelector
        {
            private readonly DataTemplate text;
            internal StringTipTemplateSelector()
            {
                var label=new FrameworkElementFactory(typeof(TextBlock));
                label.SetBinding(TextBlock.TextProperty,new Binding());
                label.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
                text=new DataTemplate{VisualTree=label};
            }
            public override DataTemplate SelectTemplate(object item,DependencyObject container)=>
                item is string?text:base.SelectTemplate(item,container);
        }

        internal static void ThemeResources(FrameworkElement element,FluentDialog d)
        {
            element.Resources[SystemColors.WindowBrushKey]=d.Card;
            element.Resources[SystemColors.WindowTextBrushKey]=d.Ink;
            element.Resources[SystemColors.HighlightBrushKey]=d.Selected;
            element.Resources[SystemColors.HighlightTextBrushKey]=SystemParameters.HighContrast?d.OnAccent:d.Ink;
            element.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=d.Selected;
            element.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=SystemParameters.HighContrast?d.OnAccent:d.Ink;
            if(element!=d && d.Resources.Contains(typeof(ScrollBar)))
                element.Resources[typeof(ScrollBar)]=d.Resources[typeof(ScrollBar)];
            else if(element==d)
            {
                var scroll=new ScrollViewer();FluentScroll.Apply(scroll,d.Card,d.BorderBrushSoft,d.Accent);
                if(scroll.Resources.Contains(typeof(ScrollBar)))element.Resources[typeof(ScrollBar)]=scroll.Resources[typeof(ScrollBar)];
            }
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
            var selected=new Trigger{Property=DataGridCell.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BackgroundProperty,d.Selected));selected.Setters.Add(new Setter(Control.ForegroundProperty,SystemParameters.HighContrast?d.OnAccent:d.Ink));cell.Triggers.Add(selected);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};focus.Setters.Add(new Setter(Control.BorderBrushProperty,d.Accent));cell.Triggers.Add(focus);grid.CellStyle=cell;
            return grid;
        }
        // Opt-in for tables with variable-height rows. Preserve the standard compact
        // row height elsewhere, and give every truncated value its full tooltip.
        internal static void WrapHeaders(DataGrid grid)
        {
            grid.ColumnHeaderHeight=double.NaN;
            var style=new Style(typeof(DataGridColumnHeader),grid.ColumnHeaderStyle);
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty,34.0));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding("Content"){RelativeSource=new RelativeSource(RelativeSourceMode.Self)}));
            var label=new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty,new Binding());
            label.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
            style.Setters.Add(new Setter(ContentControl.ContentTemplateProperty,new DataTemplate{VisualTree=label}));
            grid.ColumnHeaderStyle=style;
        }
        internal static DataGridTextColumn TextColumn(FluentDialog d,string title,string path,double weight,bool readOnly=false,double min=70,bool wrap=false)
        {
            var col=new DataGridTextColumn{Header=title,Binding=readOnly?new Binding(path):EditBinding(path),Width=new DataGridLength(weight,DataGridLengthUnitType.Star),MinWidth=min,IsReadOnly=readOnly};
            var text=new Style(typeof(TextBlock));text.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));text.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(6,wrap?4:0,6,wrap?4:0)));text.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,wrap?TextTrimming.None:TextTrimming.CharacterEllipsis));text.Setters.Add(new Setter(TextBlock.TextWrappingProperty,wrap?TextWrapping.Wrap:TextWrapping.NoWrap));text.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(path)));col.ElementStyle=text;
            var editor=new Style(typeof(TextBox),TextBoxStyle(d));editor.Setters.Add(new Setter(Control.BackgroundProperty,d.Card));editor.Setters.Add(new Setter(Control.ForegroundProperty,d.Ink));editor.Setters.Add(new Setter(Control.BorderBrushProperty,d.Accent));editor.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(6,3,6,3)));editor.Setters.Add(new Setter(TextBoxBase.VerticalContentAlignmentProperty,VerticalAlignment.Center));col.EditingElementStyle=editor;return col;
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
