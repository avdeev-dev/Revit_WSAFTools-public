using System;
using VKiPT.Utilities;
using VKiPT.Utilities.Documentation;

internal static class LegendPlacementGuardTests
{
    internal static void Run(Action<bool,string> check)
    {
        var table = new SheetRect(-100,-100,100,100);
        check(LegendPlacementGuard.Intrudes(table,new SheetRect(-100,-100,100,100),0.5),"repeat legend in same area blocked");
        check(LegendPlacementGuard.Intrudes(table,new SheetRect(20,30,130,160),0.5),"overlapping viewport or annotation blocks table");
        check(!LegendPlacementGuard.Intrudes(table,new SheetRect(100,-20,130,20),0.5),"touching legend edge not overlap");
        check(LegendPlacementGuard.Intrudes(table,new SheetRect(0,-200,0,200),0.5),"vertical detail line crosses legend");
        check(LegendPlacementGuard.Intrudes(table,new SheetRect(-200,0,200,0),0.5),"horizontal detail line crosses legend");
        check(!LegendPlacementGuard.Intrudes(table,new SheetRect(120,-200,120,200),0.5),"outside detail line allowed");
        check(!LegendPlacementGuard.IsReadable(new SheetRect(double.NaN,0,1,1))&&!LegendPlacementGuard.IsReadable(new SheetRect(3,0,2,1)),"invalid occupied bounds rejected");
    }
}
