using System;
using VKiPT.Utilities;

internal static class OpeningBoxBoundsTests
{
    internal static void Run(Action<bool,string> check)
    {
        var b=OpeningBoxBounds.Oriented(10,20,30,20,40,60,Math.PI/2);
        check(b.Valid&&Math.Abs(b.MinX+10)<1e-8&&Math.Abs(b.MaxX-30)<1e-8&&Math.Abs(b.MinY-10)<1e-8&&Math.Abs(b.MaxY-30)<1e-8, "rotated opening broad-phase bounds");
        var repeat=OpeningBoxBounds.Oriented(10,20,30,20,40,60,Math.PI/2);
        check(b.Overlaps(repeat,0.5)&&b.SameCenter(repeat,0.5), "repeat opening detected at same center");
        var next=OpeningBoxBounds.Oriented(50,20,30,20,40,60,Math.PI/2);
        check(!b.Overlaps(next,0.5), "touching opening boxes not treated as identical");
        var adjacent=OpeningBoxBounds.Oriented(25,20,30,20,40,60,Math.PI/2);
        check(b.Overlaps(adjacent,0.5)&&!b.SameCenter(adjacent,5), "overlapping adjacent opening cannot be auto-replaced");
        var resized=OpeningBoxBounds.Oriented(10,20,30,30,50,60,Math.PI/2);
        check(b.SameCenter(resized,5)&&b.Overlaps(resized,0.5), "one matching center may be resized only with explicit permission");
        check(!new OpeningBoxBounds(0,0,0,1,1,0).Valid, "invalid prior geometry blocks automatic placement");
    }
}
