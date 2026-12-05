using System;
using System.Windows;
using System.Windows.Controls;
using VKiPT.Utilities.Loader;

static class TasksPaneSmoke
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    internal static void Run()
    {
        Func<FrameworkElement> factory=null;
        int calls=0,errors=0;
        var page=new TasksPanePage(()=>factory,_=>errors++);
        var host=(Grid)page.Content;
        Check(!page.TryPopulate()&&host.Children.Count==1,"missing service retains initial placeholder");
        var first=new TextBlock{Text="test"};
        factory=()=>{calls++;return first;};
        Check(page.TryPopulate()&&host.Children.Count==1&&ReferenceEquals(host.Children[0],first),"single persistent WPF child");
        Check(page.TryPopulate()&&page.TryPopulate()&&calls==1&&ReferenceEquals(page.Content,host),"repeat show retains same view and host");
        factory=()=>{throw new InvalidOperationException("test");};
        Check(!page.TryPopulate()&&errors==1&&ReferenceEquals(host.Children[0],first),"factory failure retains current content");
        var foreign=new Grid();
        var child=new TextBlock();foreign.Children.Add(child);
        factory=()=>child;
        Check(!page.TryPopulate()&&errors==2&&foreign.Children.Contains(child)&&host.Children.Contains(first),"refuse reparenting");
        var second=new TextBlock();
        factory=()=>second;
        Check(page.TryPopulate()&&host.Children.Count==1&&ReferenceEquals(host.Children[0],second),"new service replaces child within same host only");
        Check(ReferenceEquals(page.Content,host),"Page content identity stays stable");
        Console.WriteLine("WPF lifetime smoke only; native Revit docking not tested.");
    }
}
