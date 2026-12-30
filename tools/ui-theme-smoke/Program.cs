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
internal static partial class Program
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
    private sealed class LayoutRow { public string Value { get; set; } }
    private static void CheckLayout(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Длинные названия — проверка макета",420,390,400,320,FluentPaletteFactory.Make(dark));
        const string label="Очень длинное название семейства сантехнического прибора из связанной модели АР, которое должно быть читаемо при малой ширине окна";
        var root=new DockPanel{LastChildFill=true};
        var controls=new StackPanel();
        var check=d.Check(label,true);check.Width=195;check.HorizontalAlignment=HorizontalAlignment.Left;
        controls.Children.Add(check);
        for(int i=0;i<8;i++)controls.Children.Add(d.Text("Дополнительные настройки № "+i));
        var section=d.ScrollSection(controls,root,0.40);DockPanel.SetDock(section,Dock.Top);root.Children.Add(section);
        var grid=FluentTable.Create(d);grid.RowHeight=double.NaN;grid.MinRowHeight=34;FluentTable.WrapHeaders(grid);
        var first=FluentTable.TextColumn(d,"Длинный заголовок таблицы",nameof(LayoutRow.Value),1,true,90,true);
        grid.Columns.Add(first);
        var row=new LayoutRow{Value=label};grid.ItemsSource=new[]{row};root.Children.Add(grid);
        d.SetBody(root);d.SetActions("Продолжить",()=>true);
        d.Show();d.UpdateLayout();d.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        d.UpdateLayout();
        var caption=check.Content as TextBlock;
        Require(caption!=null&&caption.Text==label&&caption.TextWrapping==TextWrapping.Wrap&&caption.ActualHeight>30,"long checkbox label must wrap within its finite width");
        ColorEqual(Part<Border>(check,"CheckFrame").Background,d.Accent,"checked mark uses accent");
        Require(section.ExtentHeight>section.ViewportHeight&&section.ActualHeight<=root.ActualHeight*0.40+2,"dense controls scroll without taking the entire dialog");
        Require(grid.ActualHeight>50,"table retains visible viewport");
        Require(double.IsNaN(grid.ColumnHeaderHeight),"header height can grow for wrapped captions");
        grid.ScrollIntoView(row);d.UpdateLayout();
        var value=first.GetCellContent(row) as TextBlock;
        Require(value!=null&&value.Text==label&&value.TextWrapping==TextWrapping.Wrap&&Equals(value.ToolTip,label),"long table cell wraps and has full-value tooltip");
        d.Close();
        Console.WriteLine("PASS "+(dark?"dark":"light")+" — constrained WPF checkbox, scrolling, wrapped table header and full-value tooltip");
    }
    private static void CheckToastPlacement()
    {
        var area=new System.Drawing.Rectangle(-1920,0,1920,1080);
        var layout=new ToastStackLayout(area,12,8);
        var slots=new System.Collections.Generic.List<System.Drawing.Rectangle>();
        while(layout.TryReserve(390,680,out var slot))
        {
            Require(area.Contains(slot),"toast must be inside secondary-monitor work area");
            foreach(var prior in slots)Require(!prior.IntersectsWith(slot),"toast slots must not overlap");
            slots.Add(slot);Require(slots.Count<=4,"bounded monitor capacity");
        }
        Require(slots.Count==4,"full columns reserved before queuing overflow");
        var narrow=new ToastStackLayout(new System.Drawing.Rectangle(0,-700,240,160),10,8);
        Require(!narrow.TryReserve(100,200,out _),"oversized window deferred");
        Require(narrow.TryReserve(100,60,out var first)&&first.X==130&&first.Y==-610,"failed attempt does not consume space");
        Require(narrow.TryReserve(100,60,out var second)&&second.Y==-678&&!first.IntersectsWith(second),"vertical stack is non-overlapping");
        Require(narrow.TryReserve(100,60,out var third)&&third.X==22&&!third.IntersectsWith(first),"next column uses remaining width");
        Console.WriteLine("PASS native-pixel toast reservations, negative origins, bounded capacity and reversible refusal");
    }
    [STAThread]
    private static int Main()
    {
        try
        {
            CheckToastPlacement();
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
                CheckLayout(dark);
                CheckInteractionMatrix(dark);
                CheckStripCheckbox(dark);
                CheckWorksetStrip(dark);
                CheckSheetNamingPane(dark);
                CheckMeasure3DPanel(dark);
                CheckCompactTab(dark);
                CheckDataGridEditing(dark);
                CheckNativeScroll(dark);
                foreach(double scale in new[]{1.0,1.25,1.5,2.0})CheckDialogLayoutMatrix(dark,scale);
                CheckModalFooter(dark);
            }
            app.Shutdown();return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
