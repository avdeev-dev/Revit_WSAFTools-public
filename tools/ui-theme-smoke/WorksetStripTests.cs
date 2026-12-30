using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using VKiPT.Utilities;

internal static partial class Program
{
    private static void CheckWorksetStrip(bool dark)
    {
        var palette=FluentPaletteFactory.Make(dark);
        Brush BrushFor(System.Drawing.Color c)=>new SolidColorBrush(Color.FromArgb(c.A,c.R,c.G,c.B));
        var window=new Window{Width=1200,Height=440,ShowInTaskbar=false};
        var root=new Grid();root.SetValue(TextElement.FontFamilyProperty,new FontFamily("Segoe UI"));root.SetValue(TextElement.FontSizeProperty,12.0);
        window.Content=root;
        var target=new Grid{Margin=new Thickness(4,2,4,4)};
        var scroll=new ScrollViewer{Content=target,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalAlignment=HorizontalAlignment.Left,MaxHeight=280};
        FluentScroll.Apply(scroll,BrushFor(palette.Card),BrushFor(palette.Border),BrushFor(palette.Accent));root.Children.Add(scroll);
        StackPanel Section(string title,params string[] names)
        {
            var group=new StackPanel{Margin=new Thickness(4)};
            group.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,4,4,6),TextWrapping=TextWrapping.Wrap});
            foreach(var name in names)group.Children.Add(new Border{Padding=new Thickness(6,2,6,2),Margin=new Thickness(1),BorderThickness=new Thickness(1),MinHeight=24,BorderBrush=BrushFor(palette.Border),Background=BrushFor(palette.Sel),Child=new TextBlock{Text="✓  "+name,TextWrapping=TextWrapping.Wrap}});
            return group;
        }
        StackPanel Build(bool full,double limit,params StackPanel[] groups)
        {
            target.Children.Clear();scroll.Width=WorksetStripLayout.Apply(target,groups,full,limit);Pump(window);
            var host=(StackPanel)target.Children[0];
            Require(scroll.Width<=limit+0.1,"workset list respects screen width");
            foreach(var group in groups){Require(group.ActualWidth>0&&group.ActualWidth+group.Margin.Left+group.Margin.Right<=scroll.ViewportWidth+2,"section fits viewport");foreach(var row in group.Children.OfType<Border>()){Require(Math.Abs(row.ActualWidth+row.Margin.Left+row.Margin.Right-group.ActualWidth)<2,"rows align to own section width");Require(((TextBlock)row.Child).ActualHeight>0,"label laid out");}}
            return host;
        }
        try
        {
            window.Show();
            var links=Section("Рабочие наборы связей",new[]{"0_Связи DWG","0_Связи АР_89-ОПР-Э01.00-К99.С01-C02-АР"}.Concat(Enumerable.Repeat("0_Связи ОВ",20)).ToArray());
            var model=Section("Рабочие наборы модели","1_Боксы","1_Вспомогательные элементы","2_Канализация");
            var host=Build(true,1100,links,model);
            Require(host.Orientation==Orientation.Horizontal&&scroll.Width<720,"natural-width groups next to each other on wide monitor");
            Require(links.ActualWidth>model.ActualWidth+30,"each group width follows its longest name, not equal stars");
            Separate(links,model,host,"workset columns");
            Require(scroll.ComputedVerticalScrollBarVisibility==Visibility.Visible,"large lists retain vertical scroll");
            double wide=scroll.Width;
            foreach(double scale in new[]{1.25,1.5,2.0})
            {
                var longText=string.Concat(Enumerable.Repeat("Очень длинное наименование рабочего набора инженерной сети ",4));
                var a=Section("Рабочие наборы связей",longText);var b=Section("Рабочие наборы модели","1_Боксы");
                host=Build(true,700/scale,a,b);
                Require(host.Orientation==Orientation.Vertical,"narrow logical viewport stacks long columns "+scale);
                Require(((TextBlock)((Border)a.Children[1]).Child).ActualHeight>20,"very long name wraps instead of truncating "+scale);
                Separate(a,b,host,"stacked groups");
            }
            host=Build(false,650,Section("Рабочие наборы связей","АР"),Section("Рабочие наборы модели","ВК"));
            Require(host.Orientation==Orientation.Vertical&&scroll.Width<wide,"compact list remains one column sized to labels");
            host=Build(true,1100,Section("Рабочие наборы модели","2_Канализация"));
            Require(host.Children.Count==1&&host.Orientation==Orientation.Vertical&&scroll.Width<wide,"filtered single group shrinks with no empty column");
            Console.WriteLine("PASS "+Theme(dark)+" — natural workset widths, narrow wrapping, scroll, compact and filtered group");
        }
        finally{window.Close();}
    }
}
