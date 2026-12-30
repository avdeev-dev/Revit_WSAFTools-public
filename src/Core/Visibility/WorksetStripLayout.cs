using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    // Measure real WPF content (including inherited font, marker, padding,
    // border and section heading) instead of a fixed two-star-column grid.
    // Keep each group's rows aligned to its own longest displayed label.
    internal static class WorksetStripLayout
    {
        internal static double Apply(Panel target,IReadOnlyList<StackPanel> sections,bool full,double maxWidth)
        {
            var host=new StackPanel{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Orientation=Orientation.Vertical};
            target.Children.Add(host);
            // Reserve the actual scrollbar allowance even before scrolling is
            // needed, so vertical overflow cannot hide the rightmost text.
            double scrollbar=SystemParameters.HighContrast?Math.Max(12,SystemParameters.VerticalScrollBarWidth):12;
            double reserve=target.Margin.Left+target.Margin.Right+scrollbar+2;
            double available=Math.Max(1,maxWidth-reserve),sum=0,widest=0;
            foreach(var section in sections)
            {
                host.Children.Add(section); // attach first: inherited Segoe UI/size
                section.HorizontalAlignment=HorizontalAlignment.Left;
                section.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                double margin=section.Margin.Left+section.Margin.Right;
                double width=Math.Min(available,Math.Ceiling(section.DesiredSize.Width)+2);
                section.Width=Math.Max(1,width-margin);
                sum+=width;
                widest=Math.Max(widest,width);
            }
            // Full mode places both natural-width groups alongside one another
            // only if they fit. In narrow or compact mode stack, preserving
            // readable wrapping rather than squeezing two long names.
            bool horizontal=full&&sections.Count>1&&sum<=available;
            host.Orientation=horizontal?Orientation.Horizontal:Orientation.Vertical;
            return Math.Min(maxWidth,Math.Max(290,(horizontal?sum:widest)+reserve));
        }
    }
}
