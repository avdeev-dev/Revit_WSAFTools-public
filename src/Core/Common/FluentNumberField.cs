using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    // Scoped to the owning dialog. Match the former numeric limits and precision.
    internal sealed class FluentNumberField
    {
        internal readonly TextBox Box;
        readonly double min,max;
        readonly int decimals;
        internal FluentNumberField(FluentDialog d,StackPanel p,string label,double value,double min,double max,int decimals=0)
        {
            this.min=min;this.max=max;this.decimals=decimals;
            p.Children.Add(d.Text(label,12,d.Muted));
            if(double.IsNaN(value)||double.IsInfinity(value))value=min;
            Box=d.Edit(Math.Round(Math.Max(min,Math.Min(max,value)),decimals).ToString(CultureInfo.CurrentCulture),24);
            Box.Margin=new Thickness(3);Box.ToolTip=label+" ("+min+"–"+max+")";
            System.Windows.Automation.AutomationProperties.SetName(Box,label);p.Children.Add(Box);
        }
        internal bool TryRead(out double n)
        {
            string v=Box.Text.Trim();
            return (double.TryParse(v,NumberStyles.Float,CultureInfo.CurrentCulture,out n)||double.TryParse(v.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n))&&!double.IsNaN(n)&&!double.IsInfinity(n)&&n>=min&&n<=max&&Math.Abs(n-Math.Round(n,decimals))<1e-8;
        }
        internal bool Validate(FluentDialog d,out double n)
        {
            if(TryRead(out n))return true;
            MessageBox.Show(d,"Проверьте поле: "+Box.ToolTip,d.Title,MessageBoxButton.OK,MessageBoxImage.Warning);Box.Focus();return false;
        }
    }
}
