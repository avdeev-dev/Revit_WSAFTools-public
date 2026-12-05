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
        Check(page.TryPopulate()&&calls==1&&ReferenceEquals(page.Content,host)&&host.Children.Contains(first),"attached session view is retained");
        host.Children.Remove(first);
        Check(!page.HasContent,"detached WPF child is detected");
        var second=new TextBlock{Text="restored"};
        factory=()=>{calls++;return second;};
        Check(page.TryPopulate()&&calls==2&&host.Children.Count==1&&ReferenceEquals(host.Children[0],second),"detached WPF child is recreated in stable host");
        page.ResetContent();
        Check(!page.HasContent&&host.Children.Count==1,"new core session resets old view to placeholder");
        var third=new TextBlock{Text="new session"};
        factory=()=>{calls++;return third;};
        Check(page.TryPopulate()&&calls==3&&ReferenceEquals(host.Children[0],third),"new core session creates a fresh WPF view");

        var r=new DeferredPaneOpen();
        r.Request(0);
        Check(r.Step(1,true,false,false,false)==PaneDecision.Wait,"registered missing pane waits");
        Check(r.Step(2,true,true,false,false)==PaneDecision.Show,"later native creation shows once");
        Check(r.Step(2.1,true,true,false,false)==PaneDecision.Wait,"no duplicate native Show");
        Check(r.Step(2.2,true,true,true,true)==PaneDecision.Ready,"shown and ready");
        r.Complete();
        Check(!r.Pending,"successful completion");
        r.Request(10);
        r.Request(59);
        Check(r.Step(69.9,true,false,false,false)==PaneDecision.Wait,"repeat clicks do not extend wait deadline");
        Check(r.Step(70,true,false,false,false)==PaneDecision.Failed,"native pane timeout reports failure without floating fallback");
        r.Complete();
        r.Request(71);
        Check(r.Step(71,false,false,false,false)==PaneDecision.Failed,"unregistered pane fails without floating fallback");
        Console.WriteLine("WPF and lifecycle smoke only; native Revit docking not tested.");
    }
}
