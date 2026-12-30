using System;
using System.Windows;
using System.Windows.Controls;
using VKiPT.Utilities;

internal static partial class Program
{
    static void CheckCompactTab(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Настройка ленты",400,430,350,380,FluentPaletteFactory.Make(dark));
        try
        {
            var panel=new StackPanel();var check=d.Check("Компактная вкладка — 💧 вместо полного названия",false);panel.Children.Add(check);
            var full=d.Text(RibbonCaptionPolicy.FullName);var drop=d.Text(RibbonCaptionPolicy.Drop);
            full.HorizontalAlignment=drop.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(full);panel.Children.Add(drop);
            d.SetBody(d.Scroll(panel));d.Show();Pump(d);
            Require(check.IsChecked==false,"compact setting off by default");
            Require(drop.ActualWidth>0&&full.ActualWidth>drop.ActualWidth*2,"single drop glyph narrower than full title in WPF");
            check.IsChecked=true;Pump(d);ColorEqual(Part<Border>(check,"CheckFrame").Background,d.Accent,"compact preference checkbox uses actual accent");
            Console.WriteLine("PASS "+Theme(dark)+" — compact tab option, glyph layout and Fluent check state (not Revit native tab)");
        }
        finally{d.Close();}
    }
}
