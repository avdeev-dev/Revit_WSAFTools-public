using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VKiPT.Utilities;

internal static partial class Program
{
    private static void CheckStripCheckbox(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Мультилента — проверка флажков",420,320,400,300,FluentPaletteFactory.Make(dark));
        try
        {
            var cb=StripCheckBoxStyle.Create(LongLabel,false,d.Card,d.Ink,d.BorderBrushSoft,d.Accent,d.OnAccent,new Thickness(5,3,5,3));
            cb.Width=190;cb.HorizontalAlignment=HorizontalAlignment.Left;
            var panel=new StackPanel();panel.Children.Add(cb);d.SetBody(d.Scroll(panel));d.Show();Pump(d);
            var frame=Part<Border>(cb,"StripCheckFrame");var mark=Part<TextBlock>(cb,"StripCheckMark");
            ColorEqual(frame.Background,d.Card,"strip unchecked actual surface");
            Require(mark.Visibility==Visibility.Collapsed,"strip unchecked glyph hidden");
            var caption=(TextBlock)cb.Content;
            Require(caption.Text==LongLabel&&caption.TextWrapping==TextWrapping.Wrap&&caption.ActualHeight>30,"strip long label wraps");
            Require(AutomationProperties.GetName(cb)==LongLabel,"strip accessible checkbox name");
            cb.IsChecked=true;Pump(d);
            ColorEqual(frame.Background,d.Accent,"strip checked actual surface");
            ColorEqual(mark.Foreground,d.OnAccent,"strip checked actual glyph contrast");
            Require(mark.Visibility==Visibility.Visible,"strip checked actual glyph visible");
            bool focused=TryKeyboardFocus(d,cb);
            if(focused)ColorEqual(frame.BorderBrush,d.Ink,"strip check keyboard focus actual border");
            cb.IsEnabled=false;Pump(d);
            Require(cb.Opacity<=0.51,"strip disabled visual state");
            Console.WriteLine("PASS "+Theme(dark)+" — actual multiribbon checkbox surface, long label, selection and disabled visual; keyboard focus: "+(focused?"executed":"SKIP (runner denied active desktop)"));
        }
        finally{d.Close();}
    }
}
