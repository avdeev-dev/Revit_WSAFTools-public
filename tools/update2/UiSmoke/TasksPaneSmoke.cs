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
        factory=()=>{throw new InvalidOperationException("test");};
        Check(!page.TryPopulate()&&errors==1&&host.Children.Count==1,"factory failure retains placeholder");
        var foreign=new Grid();var child=new TextBlock();foreign.Children.Add(child);
        factory=()=>child;
        Check(!page.TryPopulate()&&errors==2&&foreign.Children.Contains(child),"refuse reparenting");
        var first=new TextBlock{Text="test"};
        factory=()=>{calls++;return first;};
        Check(page.TryPopulate()&&host.Children.Count==1&&ReferenceEquals(host.Children[0],first),"single persistent WPF child");
        factory=()=>throw new Exception("must not recreate");
        Check(page.TryPopulate()&&calls==1&&ReferenceEquals(page.Content,host)&&host.Children.Contains(first),"new factory never replaces session view");
        var r=new DeferredPaneOpen();
        r.Request(0,false);
        Check(r.Step(1,true,false,false,false)==PaneDecision.Wait,"registered missing pane waits");
        r.Request(8,false);
        Check(r.Step(9,true,true,false,false)==PaneDecision.Show,"later native creation shows once");
        Check(r.Step(9.1,true,true,false,false)==PaneDecision.Wait,"no duplicate native Show");
        Check(r.Step(9.2,true,true,true,true)==PaneDecision.Ready,"shown and ready");
        r.Complete();
        Check(!r.Pending&&!r.Floating,"successful completion");
        r.Request(10,false);
        r.Request(19,false);
        Check(r.Step(20,true,false,false,false)==PaneDecision.Floating,"repeated clicks do not extend deadline");
        r.UseFloating();r.Complete();r.Request(21,false);
        Check(r.Step(21,true,true,true,true)==PaneDecision.Floating,"fallback sticky within session");
        r=new DeferredPaneOpen();r.Request(0,true);
        Check(r.Step(0,true,true,false,false)==PaneDecision.Floating,"explicit floating bypasses native show");
        r=new DeferredPaneOpen();r.Request(0,false);
        Check(r.Step(0,false,false,false,false)==PaneDecision.Floating,"unregistered pane falls back");
        r=new DeferredPaneOpen();r.Request(0,false);
        Check(r.Step(11,true,true,true,false)==PaneDecision.Floating,"visible but not ready times out");
        Console.WriteLine("WPF and lifecycle smoke only; native Revit docking not tested.");
    }
}
