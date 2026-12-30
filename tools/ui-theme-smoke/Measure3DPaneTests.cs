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
        MeasurementOptions request=null;MeasurementPreferences saved=null;int cleared=0,refresh=0,modeCleared=0;
        var pane=new MeasurementPanel(d,x=>request=x,()=>cleared++,()=>refresh++,()=>{},()=>modeCleared++,p=>saved=p);
        try
        {
            d.SetBody(pane);d.Show();Pump(d);
            Button B(string text)=>Visuals<Button>(pane).Single(x=>Equals(x.Content,text));
            void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(d);}
            var modes=Visuals<FluentChoice>(pane).Single();
            CheckBox C(string prefix)=>Visuals<CheckBox>(pane).Single(c=>c.Content is TextBlock t&&t.Text.StartsWith(prefix));
            Require(modes.SelectedIndex==0&&B("Выбрать две точки").IsEnabled,"3D point mode usable without links");
            var free=C("Свободное измерение");var direction=Visuals<ComboBox>(pane).Single(c=>c.Items.Contains("Только вертикальный Z"));
            Require(free.IsChecked==false&&direction.IsEnabled&&direction.SelectedIndex==0,"orthogonal auto default; free mode off");
            var side=Visuals<ComboBox>(pane).Single(c=>c.Items.Contains("Автоматически (обе поверхности)"));
            Require(side.SelectedIndex==0,"automatic two-surface perpendicular default");
            Require(Visuals<TextBlock>(pane).Any(t=>t.Text.Contains("в любом порядке")&&t.Text.Contains("аннотации не выбираются")),"point mode explains order and physical-only selection");
            Click(B("Выбрать две точки"));Require(request!=null&&request.Mode==0&&request.Direction==MeasurementDirection.Auto&&request.PickLinked&&request.PerpendicularFromFirst,"default auto two-surface request with links");
            side.SelectedItem="Ко второй опоре";Click(B("Выбрать две точки"));Require(!request.PerpendicularFromFirst,"second-target perpendicular retained");
            direction.SelectedItem="Только вертикальный Z";Click(B("Выбрать две точки"));Require(request.Direction==MeasurementDirection.Vertical,"explicit vertical request");
            direction.SelectedItem="Только горизонтальный";Click(B("Выбрать две точки"));Require(request.Direction==MeasurementDirection.Horizontal,"explicit horizontal request");
            direction.SelectedItem="Только по X";Click(B("Выбрать две точки"));Require(request.Direction==MeasurementDirection.X,"explicit X request");
            direction.SelectedItem="Только по Y";Click(B("Выбрать две точки"));Require(request.Direction==MeasurementDirection.Y,"explicit Y request");
            var linked=C("Выбирать также элементы из связей");linked.IsChecked=false;Pump(d);
            Click(B("Выбрать две точки"));Require(!request.PickLinked,"point mode host only override");
            free.IsChecked=true;Pump(d);Require(!direction.IsEnabled&&!side.IsEnabled,"free checkbox disables both perpendicular locks and direction");
            Click(B("Выбрать две точки"));Require(request.Direction==MeasurementDirection.Spatial,"free spatial mode is opt-in");
            free.IsChecked=false;Pump(d);Require(direction.IsEnabled&&side.IsEnabled,"orthogonal selection restored when unchecked");
            Require(!pane.HasResult,"fresh panel has no result for shortcut clear");
            pane.Result("Проверка очистки","Временный результат");
            Require(pane.HasResult,"result state becomes available");
            pane.ClearResult();pane.ClearResult();
            Require(!pane.HasResult&&Visuals<TextBlock>(pane).Any(t=>t.Text=="Нет измерений"),"clear result idempotent and resets availability");
            pane.Result("Старое измерение","Предыдущий замер");
            Require(pane.HasResult,"new result available after repeated clear");
            modes.Select(1);Pump(d);Click(B("Поставить размер"));Require(request.Mode==1&&!request.DimensionVertical,"local horizontal dimension default");
            Require(modeCleared==1&&!pane.HasResult&&Visuals<TextBlock>(pane).Any(t=>t.Text=="Нет измерений"),"switch mode clears stale graphical and numeric measurement");
            Require(Visuals<TextBlock>(pane).Any(t=>t.Text.Contains("штатный размер Revit")&&t.Text.Contains("временный размер")),"native vs temporary dimension clearly explained");
            var dimDirection=Visuals<ComboBox>(pane).Single(c=>c.Items.Contains("Вертикальный размер"));
            dimDirection.SelectedItem="Вертикальный размер";Click(B("Поставить размер"));Require(request.DimensionVertical,"explicit vertical local dimension");
            Require(linked.IsChecked==true,"dimension defaults to links plus host independent of point preference");
            var keep=C("Разрешить сохранить локальную рабочую плоскость");var axes=C("Размер по осям");
            Require(keep.IsChecked==false&&axes.IsChecked==false,"persistent working plane and axis mode explicit opt-in");
            keep.IsChecked=true;axes.IsChecked=true;Pump(d);Click(B("Поставить размер"));
            Require(request.PickLinked&&request.DimensionVertical&&request.DimensionKeepLocalPlane&&request.DimensionAxes,"dimension mode plane/axis opt-in selected");
            modes.Select(2);Pump(d);Require(modeCleared==2&&!B("Измерить высоту").IsEnabled,"height disabled without loaded role or manual link; stale measurement cleared");
            pane.SetLinks(new[]{new MeasurementLinkChoice{Id="AR1",Caption="Корпус АР · экз. 1",IsArchitecture=true,Worksets=new[]{"Чистый пол","Плита"}},new MeasurementLinkChoice{Id="AR2",Caption="Корпус AR · экз. 3",IsArchitecture=true,Worksets=new[]{"Другой пол","Плита"}},new MeasurementLinkChoice{Id="KR1",Caption="Корпус КР · экз. 2",IsStructural=true,Worksets=new[]{"Конструкции"}}});
            Pump(d);Require(B("Измерить высоту").IsEnabled,"multiple recognized AR links automatic");
            var combos=Visuals<ComboBox>(pane).ToArray();var link=combos.Single(c=>c.Items.Contains("Авто: все связи АР"));var workset=combos.Single(c=>c.Items.Contains("Все рабочие наборы"));
            Require(Equals(link.SelectedItem,"Авто: все связи АР")&&workset.Items.Contains("Чистый пол")&&workset.Items.Contains("Другой пол")&&!workset.Items.Contains("Конструкции"),"default auto and union of AR worksets only");
            Click(B("Измерить высоту"));Require(request.Mode==2&&request.LinkId==null&&!request.Structural&&request.FloorWorkset==""&&request.IncludeInsulation&&request.PickLinked,"automatic AR, mixed host/link inclusion, insulation default");
            linked.IsChecked=false;Pump(d);Click(B("Измерить высоту"));Require(!request.PickLinked,"unchecking links keeps host-only request");
            workset.SelectedItem="Чистый пол";Click(B("Измерить высоту"));Require(request.LinkId==null&&request.FloorWorkset=="Чистый пол"&&request.SearchMm==4500,"auto exact named workset");
            link.SelectedItem="Корпус АР · экз. 1";workset.SelectedItem="Чистый пол";Click(B("Измерить высоту"));Require(request.LinkId=="AR1"&&request.FloorWorkset=="Чистый пол","manual override with exact link and workset");
            var kr=C("КР —");kr.IsChecked=true;Pump(d);Require(Equals(link.SelectedItem,"Авто: все связи КР")&&workset.Items.Contains("Конструкции")&&!workset.Items.Contains("Чистый пол")&&workset.SelectedIndex==0,"KR toggle resets stale manual selection/workset");
            Click(B("Измерить высоту"));Require(request.Structural&&request.LinkId==null,"auto KR request");
            kr.IsChecked=false;Pump(d);Require(Equals(link.SelectedItem,"Авто: все связи АР"),"return to default role");
            var search=Visuals<TextBox>(pane).Single(t=>t.Text=="4500");search.Text="0";Pump(d);Require(!B("Измерить высоту").IsEnabled,"invalid search depth blocks measurement");
            search.Text="3000";pane.SetBusy(true);Pump(d);Require(!B("Измерить высоту").IsEnabled&&!B("Очистить").IsEnabled&&!modes.IsEnabled,"busy disables actions");
            pane.SetBusy(false);Click(B("Очистить"));Click(B("Обновить связи"));Require(cleared==1&&refresh==1,"clear and refresh actions distinct");
            pane.SetLinks(new[]{new MeasurementLinkChoice{Id="X1",Caption="Неизвестный источник"}});Pump(d);
            Require(link.SelectedIndex==0&&!B("Измерить высоту").IsEnabled,"unrecognized linked model never guessed");
            link.SelectedItem="Неизвестный источник";Pump(d);Require(B("Измерить высоту").IsEnabled,"manual override possible if name unrecognized");
            Click(B("Измерить высоту"));Require(request.LinkId=="X1","explicit override exact ID");
            pane.SetLinks(new[]{new MeasurementLinkChoice{Id="AR3",Caption="АР 3",IsArchitecture=true}});Pump(d);
            Require(link.SelectedIndex==0&&pane.SavedFloorUnavailable&&!B("Измерить высоту").IsEnabled,"removed manual link does not silently broaden");
            Click(B("Сбросить источник на авто"));Require(!pane.SavedFloorUnavailable&&B("Измерить высоту").IsEnabled,"explicit reset returns to automatic");
            Click(B("Сохранить настройки"));Require(saved!=null&&!saved.PerpendicularFromFirst&&!saved.PointsLinks&&saved.DimensionLinks&&!saved.FloorLinks&&saved.DimensionKeepLocalPlane&&saved.DimensionAxes&&saved.SearchMm==3000,"save captures independent modes and exact settings");
            pane.ApplyPreferences(new MeasurementPreferences{PointDirection=MeasurementDirection.X,PointsLinks=true,FloorLinks=true,SearchMm=5000,LinkId="missing",FloorWorkset="missing"});
            Pump(d);Require(pane.SavedFloorUnavailable&&!B("Измерить высоту").IsEnabled,"persisted unavailable link/workset blocks shortcut, no broadening");
            Click(B("Сбросить источник на авто"));Click(B("Сохранить настройки"));Require(saved.LinkId==""&&saved.FloorWorkset==""&&saved.SearchMm==5000,"explicit reset saves automatic settings");
            pane.ApplyPreferences(new MeasurementPreferences{PointDirection=MeasurementDirection.X,PointsLinks=true,FloorLinks=true,LinkId="AR3",SearchMm=8000});
            Pump(d);Click(B("Измерить высоту"));Require(request.LinkId=="AR3"&&request.SearchMm==8000&&request.PickLinked,"restored exact manual choice and linked default");
            pane.Result("Высота от пола АР: 1234.5 мм","Пол ID 15. Источник АР; проба по реальному телу, длинная строка для проверки переноса при узком окне.");
            d.Width=370;d.Height=430;Pump(d);
            var report=Visuals<TextBlock>(pane).First(x=>x.Text.StartsWith("Высота от пола АР: 1234.5"));
            Require(report.ActualWidth>0&&report.ActualHeight>0&&report.TextWrapping==TextWrapping.Wrap,"narrow results remain readable");
            var bodyScrolls=Visuals<ScrollViewer>(pane).Where(s=>s.Content is Border).ToArray();
            Require(bodyScrolls.Length>=2&&bodyScrolls.All(s=>s.ActualHeight>0),"options and results independently scroll at narrow dimensions");
            foreach(int size in new[]{16,32})
            {
                BitmapSource icon=FluentRibbonIcons.Get("measure3d"+size+".png",dark,"Инструменты");
                Require(icon!=null&&icon.IsFrozen&&icon.PixelWidth==size&&icon.PixelHeight==size,"measurement icon dimensions and frozen cache");
                byte[] pixels=new byte[size*size*4];icon.CopyPixels(pixels,size*4,0);Require(pixels.Where((_,i)=>i%4==3).Count(x=>x>16)>=size,"measurement icon is visible");
            }
            Console.WriteLine("PASS "+Theme(dark)+" — measurement WPF modes, first/second normal lock and free, local dimension plane/axis opt-in, mixed pick, saved settings and guarded floor override, busy/validation, narrow scroll, native ribbon icon");
        }
        finally{d.Close();}
    }
}
