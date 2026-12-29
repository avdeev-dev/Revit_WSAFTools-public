using System;
using VKiPT.Utilities;

internal static class FindSelectedBoundsTests
{
    internal static void Run(Action<bool,string> check)
    {
        var e = new FindSelectedBounds();
        check(!e.TryGet(1,true,out _,out _), "empty zoom bounds fail closed");
        check(!e.Add(double.NaN,0,0) && !e.Add(0,double.PositiveInfinity,0), "non-finite zoom corners are rejected");
        var b = new FindSelectedBounds();
        b.Add(-5,-2,-1000); b.Add(3,4,1000);
        check(b.TryGet(1,true,out var a,out var c) && a==(-7d,-4d,0d) && c==(5d,6d,0d),
              "orthographic zoom bounds exclude irrelevant view depth");
        check(b.TryGet(1,false,out a,out c) && a==(-505d,-502d,-1500d) && c==(503d,504d,1500d),
              "perspective retains padded world extents");
        var one = new FindSelectedBounds(); one.Add(-4,-7,8);
        check(one.TryGet(1,true,out a,out c) && a==(-5d,-8d,8d) && c==(-3d,-6d,8d), "single point gets minimum zoom margin");
        // A 45-degree rotated host viewport: endpoints are close in the projected x coordinate,
        // so the rectangle must encompass every projected corner, not only a world AABB diagonal.
        var rotated = new FindSelectedBounds(); double q = Math.Sqrt(0.5);
        foreach (var x in new[] { -2d, 2d }) foreach (var y in new[] { -2d, 2d }) rotated.Add((x+y)*q,(y-x)*q,0);
        check(rotated.TryGet(1,true,out a,out c) && a.x < -2.8 && a.y < -2.8 && c.x > 2.8 && c.y > 2.8,
              "rotated viewport contains all transformed corners");
    }
}
