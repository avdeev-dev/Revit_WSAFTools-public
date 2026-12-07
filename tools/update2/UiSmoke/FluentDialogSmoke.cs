using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VKiPT.Utilities;

// Revit theme adapter only; actual dialog, palette, WPF templates and mode guard are source linked.
namespace VKiPT.Utilities { internal static class FluentTheme { internal static bool RevitDark()=>false; } }
static class FluentDialogSmoke
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    internal static void Run()
    {
        const string key="VKiPT.Ribbon.ExperimentalReady";
        var old=AppDomain.CurrentDomain.GetData(key);
        try{
            AppDomain.CurrentDomain.SetData(key,null);Check(!ExperimentalMode.Enabled,"missing loader mode fails closed");
            AppDomain.CurrentDomain.SetData(key,false);Check(!ExperimentalMode.Enabled,"work mode blocks updater");
            AppDomain.CurrentDomain.SetData(key,true);Check(ExperimentalMode.Enabled,"test mode permits updater");
            AppDomain.CurrentDomain.SetData(key,false);Check(!ExperimentalMode.Enabled,"return to work blocks updater");
        }finally{AppDomain.CurrentDomain.SetData(key,old);}
        foreach(int count in new[]{0,1,2,7,15,31})
        foreach(int columns in new[]{1,2,3,5})
        {
            var grid=new Grid();
            for(int i=0;i<count;i++)grid.Children.Add(new TextBlock{Text=i.ToString()});
            ColumnMajorLayout.Apply(grid,columns);
            int rows=grid.RowDefinitions.Count;
            for(int i=0;i<count;i++)Check(Grid.GetRow(grid.Children[i])==i%rows&&Grid.GetColumn(grid.Children[i])==i/rows,"column order "+count+"/"+columns+"/"+i);
        }
        foreach(bool dark in new[]{false,true})
        {
            var p=FluentPaletteFactory.Make(dark);
            var d=new FluentDialog(IntPtr.Zero,"Smoke",650,540,470,380,p);
            try
            {
                var layout=new StackPanel();
                var check=d.Check("Показывать",false);layout.Children.Add(check);
                var edit=d.Edit("АР",80);layout.Children.Add(edit);
                var choice=new FluentChoice(d,new[]{"Сверху","Снизу"},0);layout.Children.Add(choice);
                int changed=-1;choice.Changed+=i=>changed=i;
                var scroll=d.Scroll(layout);
                if(!SystemParameters.HighContrast)
                {
                    var bar=new System.Windows.Controls.Primitives.ScrollBar{Orientation=Orientation.Vertical,Style=(Style)scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]};
                    bar.ApplyTemplate();
                    var track=bar.Template.FindName("PART_Track",bar) as System.Windows.Controls.Primitives.Track;
                    Check(track!=null&&track.Thumb!=null&&track.DecreaseRepeatButton!=null&&track.IncreaseRepeatButton!=null,"fluent scrollbar track "+dark);
                    Check(track.IsDirectionReversed,"vertical scroll direction "+dark);
                }
                d.SetBody(scroll);d.SetActions("Применить",()=>false);
                d.ApplyTemplate();layout.Measure(new Size(450,380));layout.Arrange(new Rect(0,0,450,380));layout.UpdateLayout();
                Check(check.ApplyTemplate()||check.Template!=null,"checkbox template "+dark);
                check.IsChecked=true;check.UpdateLayout();Check(check.IsChecked==true,"checkbox state "+dark);
                Check(edit.Template!=null&&edit.Text=="АР"&&edit.MaxLength==80,"alias editor "+dark);
                ((Button)choice.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(choice.SelectedIndex==1&&changed==1,"independent choice event "+dark);
                Check(d.MinWidth==470&&d.MinHeight==380,"minimum dialog size "+dark);
                if(!SystemParameters.HighContrast)Check(((SolidColorBrush)d.Surface).Color.R==p.Bg.R,"actual palette "+dark);
            }finally{d.Close();}
        }
    }
}
