using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Data;

namespace VKiPT.Utilities
{
    // WPF adapter for the existing WFAS palette; no additional theme DLL.
    internal static class StripFluentStyle
    {
        internal static readonly CornerRadius ControlRadius=new CornerRadius(6);
        internal static readonly CornerRadius FlyoutRadius=new CornerRadius(10);
        internal static Brush BrushOf(System.Drawing.Color c)
        {
            var b=new SolidColorBrush(Color.FromArgb(c.A,c.R,c.G,c.B));b.Freeze();return b;
        }
        internal static Brush SubtleFill(Brush surface,bool dark)
        {
            if(SystemParameters.HighContrast)return SystemColors.ControlBrush;
            if(!(surface is SolidColorBrush solid))return surface;
            var c=solid.Color;double amount=dark?0.10:0.065;int target=dark?255:0;
            byte Mix(byte value)=>(byte)System.Math.Round(value+(target-value)*amount);
            var brush=new SolidColorBrush(Color.FromRgb(Mix(c.R),Mix(c.G),Mix(c.B)));brush.Freeze();return brush;
        }
        private static Binding Parent(string name)=>new Binding(name){RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)};
        internal static ControlTemplate ButtonTemplate(Brush accent)
        {
#if WFAS_LOADER
            var frame=new FrameworkElementFactory(typeof(Border));
#else
            var frame=new FrameworkElementFactory(typeof(Border),"ButtonSurface");
#endif
            frame.SetValue(Border.CornerRadiusProperty,ControlRadius);
            frame.SetBinding(Border.BackgroundProperty,Parent("Background"));
            frame.SetBinding(Border.BorderBrushProperty,Parent("BorderBrush"));
            frame.SetBinding(Border.BorderThicknessProperty,Parent("BorderThickness"));
            var body=new FrameworkElementFactory(typeof(ContentPresenter));
            body.SetBinding(FrameworkElement.MarginProperty,Parent("Padding"));
            body.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            body.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            frame.AppendChild(body);
            var template=new ControlTemplate(typeof(Button)){VisualTree=frame};
            var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
            hover.Setters.Add(new Setter(UIElement.OpacityProperty,0.86));template.Triggers.Add(hover);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
#if WFAS_LOADER
            focus.Setters.Add(new Setter(Control.BorderBrushProperty,accent));
#else
            // Surface setter wins even when the button itself has a local BorderBrush.
            focus.Setters.Add(new Setter(Border.BorderBrushProperty,accent,"ButtonSurface"));
#endif
            template.Triggers.Add(focus);
            var press=new Trigger{Property=ButtonBase.IsPressedProperty,Value=true};press.Setters.Add(new Setter(UIElement.OpacityProperty,0.82));template.Triggers.Add(press);
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.5));template.Triggers.Add(disabled);
            return template;
        }
        internal static void StyleSearch(TextBox box,Brush surface,Brush ink,Brush border,Brush accent)
        {
            box.Background=surface;box.Foreground=ink;box.CaretBrush=ink;box.BorderBrush=border;
            box.BorderThickness=new Thickness(1);box.Padding=new Thickness(7,4,7,4);
            box.SelectionBrush=accent;
            box.SelectionTextBrush=SystemParameters.HighContrast?SystemColors.HighlightTextBrush:surface;
            box.SelectionOpacity=1;
            if(!SystemParameters.HighContrast)box.Template=TextBoxTemplate(accent);
        }
        internal static ControlTemplate TextBoxTemplate(Brush accent)
        {
            var frame=new FrameworkElementFactory(typeof(Border),"InputSurface");
            frame.SetValue(Border.CornerRadiusProperty,ControlRadius);
            frame.SetBinding(Border.BackgroundProperty,Parent("Background"));
            frame.SetBinding(Border.BorderBrushProperty,Parent("BorderBrush"));
            frame.SetBinding(Border.BorderThicknessProperty,Parent("BorderThickness"));
            var content=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
            content.SetValue(Control.BackgroundProperty,Brushes.Transparent);
            content.SetValue(UIElement.FocusableProperty,false);
            content.SetBinding(FrameworkElement.MarginProperty,Parent("Padding"));
            content.SetBinding(ScrollViewer.VerticalScrollBarVisibilityProperty,new Binding{Path=new PropertyPath("(0)",ScrollViewer.VerticalScrollBarVisibilityProperty),RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)});
            content.SetBinding(ScrollViewer.HorizontalScrollBarVisibilityProperty,new Binding{Path=new PropertyPath("(0)",ScrollViewer.HorizontalScrollBarVisibilityProperty),RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)});
            frame.AppendChild(content);
            var template=new ControlTemplate(typeof(TextBox)){VisualTree=frame};
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};
#if WFAS_LOADER
            focus.Setters.Add(new Setter(Control.BorderBrushProperty,accent));
#else
            // StyleSearch sets BorderBrush locally; painting the surface avoids
            // the local-value precedence that hid the keyboard focus indicator.
            focus.Setters.Add(new Setter(Border.BorderBrushProperty,accent,"InputSurface"));
#endif
            template.Triggers.Add(focus);
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.55));template.Triggers.Add(disabled);
            return template;
        }
    }
}