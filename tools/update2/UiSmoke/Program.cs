using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WFAS.Update.Wpf;
static class Program
{
    static int checks;
    static void Assert(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static IEnumerable<T> Walk<T>(DependencyObject element) where T:DependencyObject
    {
        if(element is T item)yield return item;
        foreach(var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach(var nested in Walk<T>(child))yield return nested;
    }
    [STAThread]
    static int Main()
    {
        int checkedCount=0,installed=0,changed=0;
        var state=new UpdateViewState("WFAS_Tools","4.5.16","Stable","4.5.17","Доступно","12 / 50 МиБ","Сегодня",false,true,true);
        var window=new UpdateWindow(IntPtr.Zero,()=>state,()=>{
            checkedCount++;state=new UpdateViewState("WFAS_Tools","4.5.16","Stable","—","Проверка","12 / 50 МиБ","Сегодня",true,false,false);
        },()=>installed++,()=>{},channel=>{changed++;state=new UpdateViewState("WFAS_Tools","4.5.16",channel,"4.5.17","Доступно","12 / 50 МиБ","Сегодня",false,true,true,"Stable");});
        try{
            var buttons=Walk<Button>(window).ToDictionary(b=>b.Content.ToString());
            var selector=Walk<ComboBox>(window).Single(x=>x.Items.Contains("Stable"));
            Assert(selector.IsEnabled&&(string)selector.SelectedItem=="Stable","stable channel selected by default");
            selector.SelectedItem="Alpha";
            Assert(changed==1&&(string)selector.SelectedItem=="Alpha","explicit alpha selection");
            selector.SelectedItem="Stable";
            Assert(changed==2,"return to stable selection");
            Assert(buttons["Проверить"].IsEnabled&&buttons["Установить"].IsEnabled,"available update buttons");
            Assert(buttons["Вернуться к предыдущей версии"].IsEnabled,"rollback enabled");
            Assert(Walk<TextBlock>(window).Any(t=>t.Text=="4.5.17"),"available version displayed");
            buttons["Установить"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(installed==1,"explicit install callback");
            buttons["Проверить"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(checkedCount==1&&!buttons["Проверить"].IsEnabled&&!buttons["Установить"].IsEnabled&&!buttons["Вернуться к предыдущей версии"].IsEnabled,"busy disables all actions");
            Assert(!selector.IsEnabled,"busy locks channel selector");
            Assert(Walk<ProgressBar>(window).Single().Visibility==Visibility.Visible,"busy indicator");
        }finally{window.Close();}
        TasksPaneSmoke.Run();
        Console.WriteLine("PASS "+checks+" WPF UI state assertions; no live Revit or network.");
        return 0;
    }
}
