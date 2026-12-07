using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VKiPT.Utilities
{
    internal static class FluentColorPicker
    {
        internal static bool Show(IntPtr owner,string title,byte r,byte g,byte b,out byte resultR,out byte resultG,out byte resultB)
        {
            resultR=r;resultG=g;resultB=b;
            var dialog=new FluentDialog(owner,title,440,360,360,300);
            try
            {
                var body=new StackPanel();
                body.Children.Add(dialog.Text("Введите значения RGB или измените их по отдельности. Исходный цвет не изменится, пока вы не подтвердите выбор.",12,dialog.Muted));
                var preview=new Border{Height=76,CornerRadius=new CornerRadius(8),BorderBrush=dialog.BorderBrushSoft,BorderThickness=new Thickness(1),Margin=new Thickness(4,12,4,8)};
                var previewText=dialog.Text("",16);previewText.FontWeight=FontWeights.SemiBold;previewText.HorizontalAlignment=HorizontalAlignment.Center;previewText.VerticalAlignment=VerticalAlignment.Center;preview.Child=previewText;body.Children.Add(preview);
                var fields=new Grid{Margin=new Thickness(0,4,0,4)};
                fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                var red=new StackPanel();var green=new StackPanel();var blue=new StackPanel();
                var rf=new FluentNumberField(dialog,red,"Красный",r,0,255);
                var gf=new FluentNumberField(dialog,green,"Зелёный",g,0,255);
                var bf=new FluentNumberField(dialog,blue,"Синий",b,0,255);
                rf.Box.Width=90;gf.Box.Width=90;bf.Box.Width=90;
                fields.Children.Add(red);Grid.SetColumn(green,1);fields.Children.Add(green);Grid.SetColumn(blue,2);fields.Children.Add(blue);
                body.Children.Add(fields);
                void Refresh()
                {
                    if(!rf.TryRead(out var rv)||!gf.TryRead(out var gv)||!bf.TryRead(out var bv))return;
                    var c=Color.FromRgb((byte)rv,(byte)gv,(byte)bv);
                    preview.Background=new SolidColorBrush(c);
                    previewText.Text=$"#{c.R:X2}{c.G:X2}{c.B:X2}  ·  {c.R}, {c.G}, {c.B}";
                    previewText.Foreground=(c.R*299+c.G*587+c.B*114)/1000>140?Brushes.Black:Brushes.White;
                }
                rf.Box.TextChanged+=(s,e)=>Refresh();gf.Box.TextChanged+=(s,e)=>Refresh();bf.Box.TextChanged+=(s,e)=>Refresh();
                Refresh();
                byte rr=r,gg=g,bb=b;
                dialog.SetBody(dialog.Scroll(body));
                dialog.SetActions("Выбрать цвет",()=>{
                    if(!rf.Validate(dialog,out var rv)||!gf.Validate(dialog,out var gv)||!bf.Validate(dialog,out var bv))return false;
                    rr=(byte)rv;gg=(byte)gv;bb=(byte)bv;return true;
                });
                if(dialog.ShowDialog()!=true)return false;
                resultR=rr;resultG=gg;resultB=bb;return true;
            }
            finally{dialog.Close();}
        }
    }
}