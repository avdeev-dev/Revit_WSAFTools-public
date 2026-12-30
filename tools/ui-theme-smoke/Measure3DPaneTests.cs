using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using VKiPT.Utilities;

internal static partial class Program
{
    private static void CheckMeasure3DPanel(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Измерения 3D",530,600,370,430,FluentPaletteFactory.Make(dark));
        MeasurementOptions request=null;int cleared=0,refresh=0;
        var pane=new MeasurementPanel(d,x=>request=x,()=>cleared++,()=>refresh++,()=>{});
        try
        {
            d.SetBody(pane);d.Show();Pump(d);
            Button B(string text)=>Visuals<Button>(pane).Single(x=>Equals(x.Content,text));
            void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(d);}
            var modes=Visuals<FluentChoice>(pane).Single();
            Require(modes.SelectedIndex==0&&B("Выбрать две точки").IsEnabled,"3D point mode usable without links");
            Click(B("Выбрать две точки"));Require(request!=null&&request.Mode==0&&request.Components,"point request includes horizontal and vertical components");
            modes.Select(1);Pump(d);Click(B("Выбрать элемент"));Require(request.Mode==1&&request.IncludeInsulation,"element request with insulation default");
            modes.Select(2);Pump(d);Require(!B("Измерить высоту").IsEnabled,"height requires explicit AR link");
            pane.SetLinks(new[]{new MeasurementLinkChoice{Id="AR1",Caption="Корпус АР · экз. 1",IsArchitecture=true,Worksets=new[]{"Чистый пол","Плита"}},new MeasurementLinkChoice{Id="KR1",Caption="Корпус КР · экз. 2",IsArchitecture=false}});
            Pump(d);Require(B("Измерить высоту").IsEnabled,"single recognized AR link selected visibly");
            var combos=Visuals<ComboBox>(pane).ToArray();var link=combos.Single(c=>c.Items.Contains("Выберите связь АР…"));var workset=combos.Single(c=>c.Items.Contains("Все рабочие наборы"));
            Require(Equals(link.SelectedItem,"Корпус АР · экз. 1")&&workset.Items.Contains("Чистый пол"),"visible source identity and workset options");
            workset.SelectedItem="Чистый пол";Click(B("Измерить высоту"));Require(request.Mode==2&&request.LinkId=="AR1"&&request.FloorWorkset=="Чистый пол"&&request.SearchMm==4500,"height request uses exact link and floor workset");
            var search=Visuals<TextBox>(pane).Single(t=>t.Text=="4500");search.Text="0";Pump(d);Require(!B("Измерить высоту").IsEnabled,"invalid search depth blocks measurement");
            search.Text="3000";pane.SetBusy(true);Pump(d);Require(!B("Измерить высоту").IsEnabled&&!B("Очистить").IsEnabled&&!modes.IsEnabled,"busy disables actions");
            pane.SetBusy(false);Click(B("Очистить"));Click(B("Обновить связи"));Require(cleared==1&&refresh==1,"clear and refresh actions distinct");
            pane.SetLinks(new[]{new MeasurementLinkChoice{Id="AR2",Caption="АР 2",IsArchitecture=true},new MeasurementLinkChoice{Id="AR3",Caption="АР 3",IsArchitecture=true}});Pump(d);
            Require(link.SelectedIndex==0&&!B("Измерить высоту").IsEnabled,"ambiguous AR instances never guessed");
            pane.Result("Высота от пола АР: 1234.5 мм","Пол ID 15. Источник АР; проба по реальному телу, длинная строка для проверки переноса при узком окне.");
            d.Width=370;d.Height=430;Pump(d);
            var report=Visuals<TextBlock>(pane).First(x=>x.Text.StartsWith("Высота от пола АР: 1234.5"));
            Require(report.ActualWidth>0&&report.ActualHeight>0&&report.TextWrapping==TextWrapping.Wrap,"narrow results remain readable");
            var bodyScrolls=Visuals<ScrollViewer>(pane).Where(s=>s.Content is Border).ToArray();
            Require(bodyScrolls.Length>=2&&bodyScrolls.All(s=>s.ActualHeight>0),"options and results independently scroll at narrow dimensions");
            foreach(int size in new[]{16,32})
            {
                BitmapSource icon=FluentRibbonIcons.Get("measure3d"+size+".png",dark,"Измерения — тест");
                Require(icon!=null&&icon.IsFrozen&&icon.PixelWidth==size&&icon.PixelHeight==size,"measurement icon dimensions and frozen cache");
                byte[] pixels=new byte[size*size*4];icon.CopyPixels(pixels,size*4,0);Require(pixels.Where((_,i)=>i%4==3).Count(x=>x>16)>=size,"measurement icon is visible");
            }
            Console.WriteLine("PASS "+Theme(dark)+" — measurement WPF modes, explicit AR link/workset, busy/validation, narrow scroll, native ribbon icon");
        }
        finally{d.Close();}
    }
}
