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
        private static Binding Parent(string name)=>new Binding(name){RelativeSource=new RelativeSource(RelativeSourceMode.TemplatedParent)};
        internal static ControlTemplate ButtonTemplate(Brush accent)
        {
            var frame=new FrameworkElementFactory(typeof(Border));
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
            foreach(var property in new[]{UIElement.IsMouseOverProperty,UIElement.IsKeyboardFocusedProperty})
            {
                var t=new Trigger{Property=property,Value=true};t.Setters.Add(new Setter(Control.BorderBrushProperty,accent));template.Triggers.Add(t);
            }
            var press=new Trigger{Property=ButtonBase.IsPressedProperty,Value=true};press.Setters.Add(new Setter(UIElement.OpacityProperty,0.82));template.Triggers.Add(press);
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.5));template.Triggers.Add(disabled);
            return template;
        }
        internal static void StyleSearch(TextBox box,Brush surface,Brush ink,Brush border,Brush accent)
        {
            box.Background=surface;box.Foreground=ink;box.CaretBrush=ink;box.BorderBrush=border;
            box.BorderThickness=new Thickness(1);box.Padding=new Thickness(7,4,7,4);
            var frame=new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty,ControlRadius);
            frame.SetBinding(Border.BackgroundProperty,Parent("Background"));
            frame.SetBinding(Border.BorderBrushProperty,Parent("BorderBrush"));
            frame.SetBinding(Border.BorderThicknessProperty,Parent("BorderThickness"));
            var content=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
            content.SetBinding(FrameworkElement.MarginProperty,Parent("Padding"));
            frame.AppendChild(content);
            var template=new ControlTemplate(typeof(TextBox)){VisualTree=frame};
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};
            focus.Setters.Add(new Setter(Control.BorderBrushProperty,accent));template.Triggers.Add(focus);
            box.Template=template;
        }
    }
}