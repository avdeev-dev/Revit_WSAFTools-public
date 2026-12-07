using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace VKiPT.Utilities
{
    // Per-view resources only. Preserve the native ScrollViewer and Track
    // input, range, wheel, page, automation and thumb-drag behavior.
    internal static class FluentScroll
    {
        private static Binding Parent(string name)=>new Binding(name){RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)};
        internal static ScrollViewer Create(UIElement child,Brush surface,Brush thumb,Brush accent,double maxHeight=double.PositiveInfinity)
        {
            var scroll=new ScrollViewer{Content=child,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false,MaxHeight=maxHeight};
            Apply(scroll,surface,thumb,accent);return scroll;
        }
        internal static void Apply(ScrollViewer scroll,Brush surface,Brush thumb,Brush accent)
        {
            if(SystemParameters.HighContrast)return;
            var style=new Style(typeof(ScrollBar));
            style.Setters.Add(new Setter(Control.BackgroundProperty,surface));
            style.Setters.Add(new Setter(Control.ForegroundProperty,thumb));
            style.Setters.Add(new Setter(FrameworkElement.WidthProperty,12.0));
            style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty,12.0));
            style.Setters.Add(new Setter(Control.TemplateProperty,Template(surface,thumb,accent)));
            var horizontal=new Trigger{Property=ScrollBar.OrientationProperty,Value=Orientation.Horizontal};
            horizontal.Setters.Add(new Setter(FrameworkElement.WidthProperty,double.NaN));
            horizontal.Setters.Add(new Setter(FrameworkElement.MinWidthProperty,0.0));
            horizontal.Setters.Add(new Setter(FrameworkElement.HeightProperty,12.0));
            horizontal.Setters.Add(new Setter(FrameworkElement.MinHeightProperty,12.0));
            style.Triggers.Add(horizontal);
            scroll.Resources[typeof(ScrollBar)]=style;
        }
        private static ControlTemplate Template(Brush surface,Brush thumb,Brush accent)
        {
            // XAML property elements explicitly populate the three Track slots.
            const string markup=@"<ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""{x:Type ScrollBar}"">
<Border Background=""{TemplateBinding Background}"" Padding=""2"">
<Track x:Name=""PART_Track"" Orientation=""{TemplateBinding Orientation}"" Minimum=""{TemplateBinding Minimum}"" Maximum=""{TemplateBinding Maximum}"" ViewportSize=""{TemplateBinding ViewportSize}"" Value=""{Binding Value, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}"" IsDirectionReversed=""True"">
<Track.DecreaseRepeatButton><RepeatButton x:Name=""PageBefore"" Command=""ScrollBar.PageUpCommand"" Focusable=""False""><RepeatButton.Template><ControlTemplate TargetType=""{x:Type RepeatButton}""><Border Background=""Transparent""/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
<Track.Thumb><Thumb x:Name=""Slider"" Background=""{TemplateBinding Foreground}"" MinHeight=""18""><Thumb.Template><ControlTemplate TargetType=""{x:Type Thumb}""><Border x:Name=""Shape"" Background=""{TemplateBinding Background}"" CornerRadius=""4""/><ControlTemplate.Triggers><Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Shape"" Property=""Opacity"" Value=""0.72""/></Trigger><Trigger Property=""IsDragging"" Value=""True""><Setter TargetName=""Shape"" Property=""Opacity"" Value=""0.6""/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
<Track.IncreaseRepeatButton><RepeatButton x:Name=""PageAfter"" Command=""ScrollBar.PageDownCommand"" Focusable=""False""><RepeatButton.Template><ControlTemplate TargetType=""{x:Type RepeatButton}""><Border Background=""Transparent""/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
</Track></Border>
<ControlTemplate.Triggers><Trigger Property=""Orientation"" Value=""Horizontal""><Setter TargetName=""PART_Track"" Property=""IsDirectionReversed"" Value=""False""/><Setter TargetName=""PageBefore"" Property=""Command"" Value=""ScrollBar.PageLeftCommand""/><Setter TargetName=""PageAfter"" Property=""Command"" Value=""ScrollBar.PageRightCommand""/><Setter TargetName=""Slider"" Property=""MinHeight"" Value=""0""/><Setter TargetName=""Slider"" Property=""MinWidth"" Value=""18""/></Trigger></ControlTemplate.Triggers>
</ControlTemplate>";
            return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(markup);
        }
    }
}
