using System;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    // Preserve logical/keyboard order while positioning items down columns.
    internal static class ColumnMajorLayout
    {
        internal static void Apply(Grid grid,int columns)
        {
            grid.RowDefinitions.Clear();grid.ColumnDefinitions.Clear();
            int count=grid.Children.Count;
            columns=Math.Max(1,Math.Min(columns,Math.Max(1,count)));
            int rows=Math.Max(1,(count+columns-1)/columns);
            for(int c=0;c<columns;c++)grid.ColumnDefinitions.Add(new ColumnDefinition());
            for(int r=0;r<rows;r++)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            for(int i=0;i<count;i++)
            {
                Grid.SetRow(grid.Children[i],i%rows);
                Grid.SetColumn(grid.Children[i],i/rows);
            }
        }
    }
}
