using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace VKiPT.Utilities.Loader
{
    // Fluent settings for the detached WPF live preview.
    internal static class GapPreviewSettingsDialog
    {
        internal static bool TryShow(IntPtr owner,string title,double current,bool axis,bool links,out double distance,out bool axisOnly,out bool includeLinks)
        {
            var palette=FluentPaletteFactory.Make(App.Dark);
            bool hc=SystemParameters.HighContrast;
            Brush B(System.Drawing.Color c)=>StripFluentStyle.BrushOf(c);
            var bg=hc?SystemColors.WindowBrush:B(palette.Bg);
            var card=hc?SystemColors.WindowBrush:B(palette.Card);
            var ink=hc?SystemColors.WindowTextBrush:B(palette.Text);
            var muted=hc?ink:B(palette.Text2);
            var border=hc?ink:B(palette.Border);
            var accent=hc?SystemColors.HighlightBrush:B(palette.Accent);
            var onAccent=hc?SystemColors.HighlightTextBrush:B(palette.OnAccent);
            var window=new Window{Title=title,Width=480,SizeToContent=SizeToContent.Height,MinWidth=400,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=owner==IntPtr.Zero?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner,
                ShowInTaskbar=false,Background=bg,Foreground=ink,FontFamily=new FontFamily("Segoe UI"),FontSize=13,
                UseLayoutRounding=true,SnapsToDevicePixels=true};
            if(owner!=IntPtr.Zero)new WindowInteropHelper(window).Owner=owner;
            var panel=new StackPanel{Margin=new Thickness(16)};
            window.Content=panel;
            TextBlock Label(string value,Brush color)=>new TextBlock{Text=value,Foreground=color,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
            panel.Children.Add(Label("Максимальный зазор поиска, мм",ink));
            var field=new TextBox{MinHeight=32,VerticalContentAlignment=VerticalAlignment.Center,Text=current.ToString("0.#",CultureInfo.CurrentCulture)};
            StripFluentStyle.StyleSearch(field,card,ink,border,accent);
            var row=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,10)};
            Button ButtonFor(string caption,bool primary=false)
            {
                return new Button{Content=caption,Foreground=primary?onAccent:ink,Background=primary?accent:card,
                    BorderBrush=primary?accent:border,BorderThickness=new Thickness(1),MinHeight=32,Padding=new Thickness(12,4,12,4),
                    Margin=new Thickness(4,0,0,0),Template=StripFluentStyle.ButtonTemplate(accent)};
            }
            bool Parse(out double result)
            {
                var text=field.Text.Trim();
                if(!double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out result)&&
                   !double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out result))return false;
                return !double.IsNaN(result)&&!double.IsInfinity(result)&&result>=10&&result<=100000;
            }
            void Step(double difference)
            {
                if(!Parse(out double value))value=current;
                field.Text=Math.Max(10,Math.Min(100000,value+difference)).ToString("0.#",CultureInfo.CurrentCulture);
            }
            var increase=ButtonFor("+");increase.ToolTip="+100 мм";increase.Click+=(s,e)=>Step(100);
            var decrease=ButtonFor("−");decrease.ToolTip="−100 мм";decrease.Click+=(s,e)=>Step(-100);
            DockPanel.SetDock(increase,Dock.Right);row.Children.Add(increase);
            DockPanel.SetDock(decrease,Dock.Right);row.Children.Add(decrease);
            row.Children.Add(field);panel.Children.Add(row);
            field.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Up||e.Key==Key.Down){Step(e.Key==Key.Up?100:-100);e.Handled=true;}};
            var axes=new CheckBox{Content="Межосевое расстояние вместо чистого зазора",IsChecked=axis,Foreground=ink,Margin=new Thickness(0,4,0,8)};
            var linked=new CheckBox{Content="Учитывать видимые связанные модели",IsChecked=links,Foreground=ink,Margin=new Thickness(0,0,0,8)};
            panel.Children.Add(axes);panel.Children.Add(linked);
            panel.Children.Add(Label("Выделите прямую трубу, затем перетащите её за тело на плане или разрезе. Зазоры до прямых инженерных трасс (и стен на плане) показываются с двух сторон. Значение приблизительное: в проекции вида, с учётом наружного профиля и изоляции, без изменения модели.",muted));
            var error=Label("Введите расстояние от 10 до 100 000 мм.",ink);
            error.Visibility=Visibility.Collapsed;panel.Children.Add(error);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=ButtonFor("Отмена");cancel.IsCancel=true;actions.Children.Add(cancel);
            var ok=ButtonFor("Сохранить",true);ok.IsDefault=true;actions.Children.Add(ok);panel.Children.Add(actions);
            double result=current;
            ok.Click+=(s,e)=>{if(!Parse(out double value)){error.Visibility=Visibility.Visible;field.Focus();return;}result=Math.Round(value,1);window.DialogResult=true;};
            field.TextChanged+=(s,e)=>error.Visibility=Visibility.Collapsed;
            window.Loaded+=(s,e)=>{field.Focus();field.SelectAll();};
            bool accepted=window.ShowDialog()==true;distance=result;axisOnly=accepted?axes.IsChecked==true:axis;includeLinks=accepted?linked.IsChecked==true:links;return accepted;
        }
    }
}
