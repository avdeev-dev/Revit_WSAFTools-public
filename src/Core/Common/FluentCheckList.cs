using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    // Keep typed values distinct from display labels. Local resources only.
    internal sealed class FluentCheckList : ScrollViewer
    {
        private readonly FluentDialog dialog;
        private readonly StackPanel panel=new StackPanel();
        private readonly List<Tuple<object,CheckBox>> rows=new List<Tuple<object,CheckBox>>();
        internal event Action Changed;
        internal FluentCheckList(FluentDialog dialog)
        {
            this.dialog=dialog;Content=panel;VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            FluentScroll.Apply(this,dialog.Card,dialog.BorderBrushSoft,dialog.Accent);
        }
        internal int Count=>rows.Count;
        internal IEnumerable<object> CheckedItems=>rows.Where(r=>r.Item2.IsChecked==true).Select(r=>r.Item1);
        internal bool GetItemChecked(int i)=>rows[i].Item2.IsChecked==true;
        internal void SetItemChecked(int i,bool value)=>rows[i].Item2.IsChecked=value;
        internal void SetAll(bool value){foreach(var row in rows)row.Item2.IsChecked=value;}
        internal void Clear(){rows.Clear();panel.Children.Clear();}
        internal void Add(object value,string caption,bool selected)
        {
            var box=dialog.Check("",selected);
            box.Content=new TextBlock{Text=caption,TextWrapping=TextWrapping.Wrap,Foreground=dialog.Ink};
            box.ToolTip=caption;
            System.Windows.Automation.AutomationProperties.SetName(box,caption);
            rows.Add(Tuple.Create(value,box));panel.Children.Add(box);
            box.Checked+=(o,e)=>Changed?.Invoke();box.Unchecked+=(o,e)=>Changed?.Invoke();
        }
    }
}
