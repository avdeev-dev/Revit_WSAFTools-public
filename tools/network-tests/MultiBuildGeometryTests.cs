using System;
using VKiPT.Utilities;
using P=VKiPT.Utilities.MultiBuildGeometry.Point;
internal static class MultiBuildGeometryTests
{
    static P At(double x,double y,double z=0)=>new P(x,y,z);
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-7;
    internal static void Run(Action<bool,string> check)
    {
        // Three staggered pipes, turn left; outer and inner lengths differ, axes remain parallel.
        var left=MultiBuildGeometry.Calculate(At(0,0),At(1000,0),At(1100,100),At(1100,1600),
            At(0,200),At(750,200),false,30,2000);
        var right=MultiBuildGeometry.Calculate(At(0,0),At(1000,0),At(1100,100),At(1100,1600),
            At(0,-200),At(850,-200),false,30,2000);
        check(Near(left.Start.X,900)&&Near(right.Start.X,1300),"MultiBuild signed offsets on turn");
        check(Near(left.Start.X,left.End.X)&&Near(right.Start.X,right.End.X),"MultiBuild both followers parallel");
        check(Near(left.Corner.Y,200)&&Near(right.Corner.Y,-200),"MultiBuild original axes retained");
        var straight=MultiBuildGeometry.Calculate(At(0,0),At(1000,0),At(1100,0),At(2200,0),
            At(0,200),At(750,200),false,30,2000);
        check(Near(straight.Start.X,1100)&&Near(straight.Start.Y,200)&&Near(straight.End.Y,200),"MultiBuild staggered straight ends");
        var slope=MultiBuildGeometry.Calculate(At(0,0,1000),At(1000,0,1100),At(1100,100,1110),At(1100,1600,1260),
            At(0,200,1000),At(750,200,1075),false,30,2000);
        check(Near((slope.End.Z-slope.Start.Z)/(slope.End.Y-slope.Start.Y),0.1),"MultiBuild preserves slope at shifted corner");
        var keep=MultiBuildGeometry.Calculate(At(0,0,1000),At(1000,0,1100),At(1100,0,1110),At(2200,0,1220),
            At(0,200,1200),At(750,200,1275),true,30,2000);
        check(Near(keep.Start.Z,1310)&&Near(keep.End.Z,1420),"MultiBuild preserves relative elevation at same station");
        bool fail=false;
        try{MultiBuildGeometry.Calculate(At(0,0),At(1000,0),At(1000,100),At(1000,150),
            At(0,200),At(750,200),false,30,2000);}catch(InvalidOperationException){fail=true;}
        check(fail,"MultiBuild rejects inner route shorter than minimum");
        fail=false;
        try{MultiBuildGeometry.Calculate(At(0,0),At(1000,0),At(1000,0),At(0,0),
            At(0,200),At(750,200),false,30,2000);}catch(InvalidOperationException){fail=true;}
        check(fail,"MultiBuild rejects reversal");
        var ownSlope=MultiBuildGeometry.Calculate(At(0,0,1000),At(1000,0,1000),At(1100,100,1000),At(1100,1600,1000),
            At(0,200,1000),At(750,200,1075),true,30,2000,true);
        check(Near(ownSlope.Start.Z,ownSlope.Corner.Z),"MultiBuild connected corner retains individual elevation");
        check(Near((ownSlope.End.Z-ownSlope.Start.Z)/(ownSlope.End.Y-ownSlope.Start.Y),0.1),"MultiBuild independent uphill slope through bend");
        var downhill=MultiBuildGeometry.Calculate(At(0,0,1000),At(1000,0,1000),At(1100,0,1000),At(2200,0,1000),
            At(0,-200,1200),At(750,-200,1125),true,30,2000,true);
        check(Near((downhill.End.Z-downhill.Start.Z)/(downhill.End.X-downhill.Start.X),-0.1),"MultiBuild independent downhill slope straight extension");
        check(!MultiBuildGeometry.OnAxis(At(20,0,15),At(0,0),At(100,0),1),"MultiBuild rejects fitting-induced 3D deviation");
        check(MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(0,0),At(1800,0),1,30,out bool atB,out var end)&&atB&&Near(end.X,1800),"MultiBuild native extension on same axis");
        check(MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(1000,0),At(-800,0),1,30,out atB,out end)&&!atB&&Near(end.X,-800),"MultiBuild reverse endpoint order");
        check(MultiBuildGeometry.TryExtension(At(0,0,100),At(1000,0,200),At(0,0,100),At(2000,0,300),1,30,out atB,out end)&&atB,"MultiBuild native sloped extension");
        check(!MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(100,0),At(1800,0),1,30,out atB,out end),"MultiBuild refuses moved opposite endpoint");
        check(!MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(0,0),At(1800,40),1,30,out atB,out end),"MultiBuild refuses rotated replacement");
        check(!MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(0,0),At(800,0),1,30,out atB,out end),"MultiBuild ignores native trim");
        check(!MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(0,0),At(1000,0),1,30,out atB,out end),"MultiBuild ignores repeated notification");
        check(!MultiBuildGeometry.TryExtension(At(0,0),At(1000,0),At(0,0),At(1020,0),1,30,out atB,out end),"MultiBuild ignores too short native extension");
    }
}
