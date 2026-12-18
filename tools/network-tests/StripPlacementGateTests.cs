using VKiPT.Utilities;

internal static class StripPlacementGateTests
{
    internal static void Run(System.Action<bool,string> check)
    {
        var gate=new StripPlacementGate();
        check(!gate.Observe("single")&&gate.Observe("single"),"strip waits for two identical layout samples");
        check(!gate.Observe("split-left")&&!gate.Observe("split-right")&&gate.Observe("split-right"),"strip hides when tiled view changes");
        check(!gate.Observe(null)&&!gate.Observe("split-right")&&gate.Observe("split-right"),"strip resumes only after stable geometry returns");
        gate.Reset();
        check(!gate.Observe("split-right"),"strip rebuild resets geometry gate");
        var main=new StripScreenRect(-1920,0,0,1080);
        var drawing=new StripScreenRect(-1800,200,-10,1000);
        var left=new StripScreenRect(-1800,200,-905,1000);
        var right=new StripScreenRect(-905,200,-10,1000);
        check(StripPlacementGate.TryFit(main,drawing,left,96,96,out var a)&&a.Right==-905,"strip fits left tiled view on negative-coordinate monitor");
        check(StripPlacementGate.TryFit(main,drawing,right,144,96,out var b)&&b.Left==-905,"strip fits right tiled view at 150 percent DPI");
        check(!StripPlacementGate.TryFit(main,drawing,new StripScreenRect(10,200,1000,900),96,96,out _),"strip suspends for floating view outside main window");
        check(!StripPlacementGate.TryFit(main,drawing,new StripScreenRect(-1200,200,-900,1000),144,96,out _),"strip suspends if tiled view is too narrow at DPI");
        check(!StripPlacementGate.TryFit(main,drawing,new StripScreenRect(-1800,300,-905,460),144,160,out _),"strip suspends if both strips cannot fit");
        check(!StripPlacementGate.TryFit(main,drawing,new StripScreenRect(-900,500,-900,600),96,96,out _),"strip rejects destroyed or empty view rectangle");
        check(StripPlacementGate.TryFit(main,drawing,new StripScreenRect(-1900,100,-900,1050),0,96,out var c)
            &&c.Left==-1800&&c.Top==200&&c.Bottom==1000,"strip clips to drawing bounds and defaults missing DPI to 96");
    }
}
