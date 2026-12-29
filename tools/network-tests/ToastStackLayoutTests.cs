using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using VKiPT.Utilities;

internal static class ToastStackLayoutTests
{
    internal static void Run(Action<bool,string> check)
    {
        var area=new Rectangle(-1920,-120,1920,1080);
        var layout=new ToastStackLayout(area,12,8);
        var slots=new List<Rectangle>();
        while(layout.TryReserve(390,680,out var slot))
        {
            check(area.Contains(slot)&&slots.All(prior=>!prior.IntersectsWith(slot)), "toast slot inside negative-origin monitor and disjoint");
            slots.Add(slot);
            if(slots.Count>4)throw new InvalidOperationException("toast reservation exceeded monitor capacity");
        }
        check(slots.Count==4,"toast screen capacity bounded with overflow deferred");
        var small=new ToastStackLayout(new Rectangle(0,-700,240,160),10,8);
        check(!small.TryReserve(100,200,out _)&&!small.TryReserve(0,30,out _),"oversize or invalid toast deferred");
        check(small.TryReserve(100,60,out var first)&&first.X==130&&first.Y==-610,"failed toast reservation never consumes space");
        check(small.TryReserve(100,60,out var second)&&second.Y==-678&&!first.IntersectsWith(second),"toast vertical stacking disjoint");
        check(small.TryReserve(100,60,out var third)&&third.X==22&&!third.IntersectsWith(first),"toast next column disjoint");
    }
}
