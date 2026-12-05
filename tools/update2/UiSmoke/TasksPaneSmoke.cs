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
        int calls=0,errors=0,lifecycle=0;
        var pages=new TasksPanePageRegistry(()=>factory,_=>errors++,()=>lifecycle++);
        var page=pages.Create();
        var host=(Grid)page.Content;

        Check(page.DiagnosticSnapshot.Contains("HwndHostCount=") && page.DiagnosticSnapshot.Contains("DispatcherThread="),"pane root records dispatcher and native HWND inventory");
        Check(!page.TryPopulate()&&host.Children.Count==1,"missing service retains initial placeholder");
        factory=()=>{throw new InvalidOperationException("test");};
        Check(!page.TryPopulate()&&errors==1&&host.Children.Count==1,"factory failure retains placeholder");
        var foreign=new Grid();var child=new TextBlock();foreign.Children.Add(child);
        factory=()=>child;
        Check(!page.TryPopulate()&&errors==2&&foreign.Children.Contains(child),"refuse reparenting");

        var first=new TextBlock{Text="first"};
        factory=()=>{calls++;return first;};
        Check(page.TryPopulate()&&host.Children.Count==1&&ReferenceEquals(host.Children[0],first),"root owns one local WPF child");
        factory=()=>throw new Exception("must not recreate");
        Check(page.TryPopulate()&&calls==1&&ReferenceEquals(page.Content,host)&&host.Children.Contains(first),"attached session view is retained");

        // Revit's IFrameworkElementCreator contract must produce a new Page for
        // every native pane host construction, not return the previous WPF root.
        var secondPage=pages.Create();
        var secondHost=(Grid)secondPage.Content;
        var second=new TextBlock{Text="second"};
        factory=()=>{calls++;return second;};
        Check(pages.GetDiagnosticsSnapshot().Contains("PagesCreated=2"),"registry reports root count and snapshots");
        Check(!ReferenceEquals(page,secondPage),"each Revit host request receives a fresh WPF root");
        Check(secondPage.TryPopulate()&&calls==2&&secondHost.Children.Count==1&&ReferenceEquals(secondHost.Children[0],second),"fresh root creates its own child view");
        Check(page.HasContent&&secondPage.HasContent&&lifecycle>0,"old and current roots are tracked without sharing visuals");

        pages.ResetContent();
        Check(!page.HasContent&&!secondPage.HasContent&&host.Children.Count==1&&secondHost.Children.Count==1,"Core activation resets every live root");
        var third=new TextBlock{Text="new session"};
        factory=()=>{calls++;return third;};
        Check(pages.TryPopulateCurrent()&&calls==3&&ReferenceEquals(secondHost.Children[0],third),"current root repopulates from the new Core factory");
        Check(pages.CreatedCount==2,"root creation count is observable for diagnostics");

        var r=new DeferredPaneOpen();
        r.Request(0);
        Check(r.Step(1,true,false,false,false,true)==PaneDecision.Wait,"registered pane waits while Revit creates native window");
        Check(r.Step(2,true,true,false,false,true)==PaneDecision.Show,"native pane is shown only after PaneExists");
        Check(r.Step(2.1,true,true,false,false,true)==PaneDecision.Wait,"no duplicate native Show");
        Check(r.Step(2.2,true,true,true,true,true)==PaneDecision.Ready,"shown and ready");
        r.Complete();
        Check(!r.Pending,"successful completion");

        r.Request(10);
        r.Request(59);
        Check(r.Step(120,true,false,false,false,false)==PaneDecision.Wait,"no document does not consume the wait deadline");
        Check(r.Step(240,true,false,false,false,true)==PaneDecision.Wait,"long busy gap consumes at most one Idling second");
        PaneDecision last=PaneDecision.Wait;
        for(int i=241;i<=300;i++) last=r.Step(i,true,false,false,false,true);
        Check(last==PaneDecision.Failed,"timeout is bounded by active-document Idling time");
        r.Complete();

        r.Request(301);
        Check(r.Step(301,false,false,false,false,true)==PaneDecision.Failed,"unregistered pane fails without floating fallback");
        Console.WriteLine("WPF and deferred lifecycle smoke only; native Revit docking not tested.");
    }
}
