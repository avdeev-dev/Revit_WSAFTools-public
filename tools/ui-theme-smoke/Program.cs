using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using VKiPT.Utilities;

namespace VKiPT.Utilities
{
    // Tests explicitly inject the palette; this stub never contacts Revit.
    internal static class FluentTheme { internal static bool RevitDark()=>false; }
}
internal static class Program
{
    private static void Require(bool result,string name)
    {
        if(!result)throw new InvalidOperationException(name);
    }
    private static void ColorEqual(Brush actual,Brush expected,string name)
    {
        Require(actual is SolidColorBrush a&&expected is SolidColorBrush e&&a.Color==e.Color,name);
    }
    private static T Part<T>(Control control,string name) where T:DependencyObject
    {
        control.ApplyTemplate();
        var part=control.Template.FindName(name,control) as T;
        Require(part!=null,"Missing template part "+name);return part;
    }
    private static void CheckCombo(ComboBox combo,FluentDialog d)
    {
        var frame=Part<Border>(combo,"Frame");
        var editor=Part<TextBox>(combo,"PART_EditableTextBox");
        var popup=Part<Popup>(combo,"PART_Popup");
        ColorEqual(frame.Background,d.Card,"combo frame");
        ColorEqual(editor.Background,d.Card,"combo editor background");
        ColorEqual(editor.Foreground,d.Ink,"combo editor text");
        ColorEqual(Part<Border>(editor,"EditorSurface").Background,d.Card,"actual editor surface");
        Part<ScrollViewer>(editor,"PART_ContentHost");
        ColorEqual(((Border)popup.Child).Background,d.Card,"popup actual background");
        Require(editor.Visibility==(combo.IsEditable?Visibility.Visible:Visibility.Collapsed),"editable mode");
    }
    [STAThread]
    private static int Main()
    {
        try
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            if(SystemParameters.HighContrast)throw new InvalidOperationException("CI must use a normal Windows contrast theme");
            foreach(bool dark in new[]{true,false})
            {
                var d=new FluentDialog(IntPtr.Zero,"Theme smoke",640,480,400,300,FluentPaletteFactory.Make(dark));
                var panel=new StackPanel();
                var editable=FluentTable.Combo(d,new[]{"Alpha","Beta"},true,true);
                var plain=FluentTable.Combo(d,new[]{"Alpha","Beta"});
                var edit=d.Edit("input",100);
                var gridEditor=new TextBox{Style=FluentTable.TextColumn(d,"Value","Value",1).EditingElementStyle,Text="cell"};
                var search=new TextBox{Text="Search"};
                StripFluentStyle.StyleSearch(search,d.Card,d.Ink,d.BorderBrushSoft,d.Accent);
                panel.Children.Add(editable);panel.Children.Add(plain);panel.Children.Add(edit);panel.Children.Add(gridEditor);panel.Children.Add(search);
                d.SetBody(panel);
                d.Show();d.UpdateLayout();
                CheckCombo(editable,d);CheckCombo(plain,d);
                editable.SelectedIndex=1;Require(editable.Text=="Beta","selection updates editable text");
                editable.Text="custom";Require(Part<TextBox>(editable,"PART_EditableTextBox").Text=="custom","custom editable text");
                editable.IsReadOnly=true;Require(Part<TextBox>(editable,"PART_EditableTextBox").IsReadOnly,"read-only propagates");
                editable.IsReadOnly=false;editable.IsEnabled=false;CheckCombo(editable,d);
                editable.IsEnabled=true;plain.IsEditable=true;d.UpdateLayout();CheckCombo(plain,d);
                foreach(var field in new[]{edit,gridEditor,search})
                {
                    ColorEqual(Part<Border>(field,"InputSurface").Background,d.Card,"actual input surface");
                    Part<ScrollViewer>(field,"PART_ContentHost");
                    field.IsReadOnly=true;field.IsEnabled=false;
                    ColorEqual(Part<Border>(field,"InputSurface").Background,d.Card,"disabled input surface");
                }
                plain.IsDropDownOpen=true;d.UpdateLayout();
                d.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                CheckCombo(plain,d);plain.IsDropDownOpen=false;
                d.Close();
                Console.WriteLine("PASS "+(dark?"dark":"light")+" — native WPF templates, selection, editing, popup and disabled states");
            }
            app.Shutdown();return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
