using System;
using VKiPT.Utilities;

internal static class AdaptiveLayoutPolicyTests
{
    internal static void Run(Action<bool,string> check)
    {
        var left=new StripScreenRect(-1200,100,-600,900);
        var right=new StripScreenRect(-600,100,0,900);
        var bottom=new StripScreenRect(0,500,600,900);
        var top=new StripScreenRect(0,100,600,500);
        check(AdaptiveLayoutPolicy.Supported("2024","20241105_1515(x64)")&&
            AdaptiveLayoutPolicy.Supported("2024","24.3.10.22")&&!AdaptiveLayoutPolicy.Supported("2025","24.3.10.22")&&
            !AdaptiveLayoutPolicy.Supported("2024","unknown"),"adaptive exact build allowlist");
        check(AdaptiveLayoutPolicy.TryActive(left,new[]{left},out var i)&&i==0,"adaptive one pane");
        check(AdaptiveLayoutPolicy.TryActive(right,new[]{left,right},out i)&&i==1,"adaptive two panes negative desktop coordinates");
        check(AdaptiveLayoutPolicy.TryActive(bottom,new[]{right,top,bottom},out i)&&i==2,"adaptive three panes");
        check(!AdaptiveLayoutPolicy.TryActive(new StripScreenRect(-1200,100,0,900),new[]{left,right},out i)&&i==-1,"adaptive reject view spanning two panes");
        check(!AdaptiveLayoutPolicy.TryActive(left,new[]{left,left},out _),"adaptive reject overlapping panes");
        check(!AdaptiveLayoutPolicy.TryActive(new StripScreenRect(1000,100,1600,900),new[]{left,right},out _),"adaptive reject floating view");
        check(!AdaptiveLayoutPolicy.ValidLayout(new[]{default(StripScreenRect)})&&
            !AdaptiveLayoutPolicy.ValidLayout(new StripScreenRect[7]),"adaptive bounded valid layout");
        check(AdaptiveLayoutPolicy.Compact(2,1000)&&AdaptiveLayoutPolicy.Compact(3,350)&&
            !AdaptiveLayoutPolicy.Compact(1,1000)&&AdaptiveLayoutPolicy.Compact(1,500),"adaptive density by pane count and width");
        var gate=new AdaptiveAttachGate();
        gate.Suspend(0);
        check(!gate.Observe("A",999)&&!gate.Observe("A",1000)&&!gate.Observe("A",1999)&&gate.Observe("A",2000),"adaptive cooldown and stable samples");
        check(!gate.Observe("B",2250)&&!gate.Observe("B",3249)&&gate.Observe("B",3250),"adaptive changed layout must settle");
        gate.Suspend(3300);
        check(!gate.Observe("B",4299)&&!gate.Observe("B",4300)&&!gate.Observe("B",5299)&&gate.Observe("B",5300),"adaptive gesture resets stability");
        check(!gate.Observe(null,5500)&&!gate.Observe("B",6500),"adaptive invalid sample resets gate");
    }
}
