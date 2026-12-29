using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace VKiPT.Utilities
{
    // Local to the strip/flyout. The native WPF CheckBox template is independent
    // of the Revit theme and can render a white box; never replace global styles.
    internal static class StripCheckBoxStyle
    {
        internal static CheckBox Create(string text,bool value,Brush card,Brush ink,Brush border,
            Brush accent,Brush onAccent,Thickness margin)
        {
            var cb=new CheckBox{Content=new TextBlock{Text=text??"",TextWrapping=TextWrapping.Wrap,
                Foreground=ink,VerticalAlignment=VerticalAlignment.Center},Foreground=ink,IsChecked=value,
                Margin=margin,VerticalContentAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(cb,text??"");
            var panel=new FrameworkElementFactory(typeof(DockPanel));
            panel.SetValue(DockPanel.LastChildFillProperty,true);
            panel.SetValue(Panel.BackgroundProperty,Brushes.Transparent);
            var frame=new FrameworkElementFactory(typeof(Border),"StripCheckFrame");
            frame.SetValue(Border.WidthProperty,18.0);frame.SetValue(Border.HeightProperty,18.0);
            frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));frame.SetValue(Border.BackgroundProperty,card);
            frame.SetValue(Border.BorderBrushProperty,border);frame.SetValue(Border.BorderThicknessProperty,new Thickness(1));
            frame.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            var mark=new FrameworkElementFactory(typeof(TextBlock),"StripCheckMark");
            mark.SetValue(TextBlock.TextProperty,"✓");mark.SetValue(TextBlock.ForegroundProperty,onAccent);
            mark.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);
            mark.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            mark.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            mark.SetValue(UIElement.VisibilityProperty,Visibility.Collapsed);
            frame.AppendChild(mark);frame.SetValue(DockPanel.DockProperty,Dock.Left);panel.AppendChild(frame);
            var content=new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.MarginProperty,new Thickness(7,0,0,0));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            panel.AppendChild(content);
            var template=new ControlTemplate(typeof(CheckBox)){VisualTree=panel};
            var checkedTrigger=new Trigger{Property=ToggleButton.IsCheckedProperty,Value=true};
            checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty,accent,"StripCheckFrame"));
            checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible,"StripCheckMark"));
            template.Triggers.Add(checkedTrigger);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};
            focus.Setters.Add(new Setter(Border.BorderBrushProperty,ink,"StripCheckFrame"));
            focus.Setters.Add(new Setter(Border.BorderThicknessProperty,new Thickness(2),"StripCheckFrame"));
            template.Triggers.Add(focus);
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.5));template.Triggers.Add(disabled);
            cb.Template=template;
            return cb;
        }
    }
}
