using System;
using System.Linq;
using VKiPT.Utilities.GwsLength;

internal static class GwsRoutePlannerTests
{
    static RoutePoint P(double x, double y) => new RoutePoint(x, y);
    static RouteRect R(double x0, double y0, double x1, double y1) => new RouteRect(x0, y0, x1, y1);

    internal static void Run(Action<bool, string> check)
    {
        check(GwsRoutePlanner.ExpandedSlabSearchUpper(23300,24000,20250,10000,600)==24600,"GWS high room fallback includes actual 24000 slab");
        check(GwsRoutePlanner.ExpandedSlabSearchUpper(23300,24000,20250,3400,600)==23650,"GWS expanded cap respects configured distance");
        check(GwsRoutePlanner.ExpandedSlabSearchUpper(25000,24000,20250,10000,600)==25000,"GWS no shrinking initial valid band");
        var pairs=new[]{(shaft:3184231L,fixture:2931692L,length:10440d,rank:0),(shaft:3204512L,fixture:2931692L,length:11410d,rank:0),
            (shaft:3184231L,fixture:2931693L,length:10320d,rank:0),(shaft:3204512L,fixture:2931693L,length:11930d,rank:0)};
        var winners=GwsRoutePlanner.BestPerFixture(pairs,x=>x.fixture,x=>x.rank,x=>x.length,x=>x.shaft);
        check(winners.Count==2&&winners.All(x=>x.shaft==3184231L),"GWS report reproduction no duplicate serving shafts");
        var farthest=GwsRoutePlanner.FarthestPerShaft(winners,x=>x.shaft,x=>x.length,x=>x.fixture);
        check(farthest.Count==1&&farthest[0].fixture==2931692L,"GWS report reproduction only farthest assigned valid route 10.44 m");
        var diagnostic=GwsRoutePlanner.BestPerFixture(new[]{(shaft:1L,fixture:10L,length:15000d,rank:0),(shaft:2L,fixture:10L,length:13000d,rank:0),(shaft:3L,fixture:10L,length:12001d,rank:2)},x=>x.fixture,x=>x.rank,x=>x.length,x=>x.shaft);
        check(diagnostic.Count==1&&diagnostic[0].shaft==2,"GWS diagnostic selects one shortest confirmed path rather than unbuilt estimate");
        // Reproduces the 4.8.34 endpoint regression with independent linked representations.
        var source=RouteFootprint.FromRect(R(-100,-100,100,100));
        var envelope=RouteFootprint.FromRect(R(-135,-135,135,135));
        var rotated=RouteFootprint.FromPoints(new[]{P(500,-100),P(600,0),P(500,100),P(400,0)});
        var neighbor=RouteFootprint.FromRect(R(150,-100,350,100));
        check(GwsRoutePlanner.SameOpening(source,envelope,true)&&!GwsRoutePlanner.SameOpening(source,envelope,false),
            "GWS same architectural shaft envelope vs different linked type");
        check(GwsRoutePlanner.SameOpening(source,source,false)&&!GwsRoutePlanner.SameOpening(source,neighbor,true)&&
            !GwsRoutePlanner.SameOpening(source,RouteFootprint.FromRect(R(-400,-400,400,400)),true),
            "GWS no waiver for distinct or oversized shafts");
        check(!rotated.Contains(P(410,90))&&rotated.Contains(P(500,0)),
            "GWS rotated shaft empty AABB corner is not solid");
        var shapeRoute=GwsRoutePlanner.FindShortestFootprints(P(410,90),P(450,90),
            new[]{new RouteObstacle(rotated,"linked rotated")},0,50);
        check(shapeRoute.Success&&Math.Abs(shapeRoute.LengthMm-40)<1e-6,"GWS route using free corner of rotated shaft");
        var linked=new[]{new RouteObstacle(source,"selected",true),new RouteObstacle(envelope,"AR envelope",true),
            new RouteObstacle(rotated,"foreign")};
        var linkedRoute=GwsRoutePlanner.FindShortestFootprints(P(0,0),P(1000,0),linked,25,2000);
        check(linkedRoute.Success&&linkedRoute.LengthMm>1000&&linkedRoute.EndpointTransitions,
            "GWS selected shaft can exit own co-located envelope and detour another shaft");
        check(linkedRoute.Success&&Enumerable.Range(1,linkedRoute.Points.Count-1).All(i=>
            !rotated.Expand(25).Clip(linkedRoute.Points[i-1],linkedRoute.Points[i],out _,out _)),
            "GWS linked foreign shaft and clearance never crossed");
        check(linkedRoute.Success&&Enumerable.Range(2,Math.Max(0,linkedRoute.Points.Count-2)).All(i=>
            !envelope.Clip(linkedRoute.Points[i-1],linkedRoute.Points[i],out _,out _)),
            "GWS own envelope never re-entered");
        var overlap=RouteFootprint.FromRect(R(-200,-200,20,200));
        var foreignBlockers=new[]{new RouteObstacle(source,"selected",true),new RouteObstacle(overlap,"foreign 42")};
        check(!GwsRoutePlanner.FindShortestFootprints(P(0,0),P(1000,0),foreignBlockers,20,2000).Success&&
            GwsRoutePlanner.BlockingAt(P(0,0),foreignBlockers,true)=="foreign 42","GWS true foreign collision reported, never waived");
        var shifted=GwsRoutePlanner.EndpointOptions(P(0,0),source.Samples(),foreignBlockers,true,source,1000);
        check(shifted.Count>0&&shifted.All(p=>source.Contains(p)&&!overlap.Contains(p))&&
            GwsRoutePlanner.FindShortestFootprints(shifted[0],P(1000,0),foreignBlockers,20,2000).Success,
            "GWS alternate point confined to physical source footprint");
        // Detached worker search preserves the former endpoint-pair loop.
        var singlePair=GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),
            new[]{P(0,0)},new[]{P(1000,0)},linked,25,2000);
        check(singlePair.Success==linkedRoute.Success&&Math.Abs(singlePair.LengthMm-linkedRoute.LengthMm)<1e-6&&
            singlePair.Points.SequenceEqual(linkedRoute.Points),"GWS detached single pair identical to accepted solver");
        var shiftedPair=GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),
            new[]{P(0,100),P(0,200)},new[]{P(1000,0)},new RouteObstacle[0],0,2000);
        check(shiftedPair.Success&&Math.Abs(shiftedPair.EndpointAllowanceMm-100)<1e-6&&
            Math.Abs(shiftedPair.LengthMm-(100+Math.Sqrt(1000*1000+100*100)))<1e-6,
            "GWS detached pair selects shortest endpoint-adjusted route and includes allowance");
        check(!GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),
            new RoutePoint[0],new[]{P(1000,0)},new RouteObstacle[0],0,2000).Success,
            "GWS detached search never fabricates absent endpoint");
        bool cancelled=false;
        try{GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),
            new[]{P(0,0)},new[]{P(1000,0)},linked,25,2000,()=>true);}
        catch(OperationCanceledException){cancelled=true;}
        check(cancelled,"GWS detached search honours immediate cancellation");
        var dense=Enumerable.Range(0,2000).Select(i=>new RouteObstacle(
            RouteFootprint.FromRect(R(500+i*10,1000,505+i*10,1005)),"dense "+i)).ToList();
        int polls=0;cancelled=false;
        try{GwsRoutePlanner.FindShortestFootprints(P(0,0),P(1000,0),dense,25,2000,
            cancelRequested:()=>++polls>=30);}
        catch(OperationCanceledException){cancelled=true;}
        check(cancelled&&polls==30,"GWS dense obstacle prefilter is cooperatively cancellable");
        check(GwsRoutePlanner.ClassifyVerticalAxis(true,true,false,false)==VerticalAxisEvidence.Blocked&&
              GwsRoutePlanner.ClassifyVerticalAxis(false,true,false,false)==VerticalAxisEvidence.Blocked,
            "GWS positive vertical Solid hit rejects route independently from incomplete geometry");
        check(GwsRoutePlanner.ClassifyVerticalAxis(false,false,false,false)==VerticalAxisEvidence.Unknown&&
              GwsRoutePlanner.ClassifyVerticalAxis(true,false,false,false)==VerticalAxisEvidence.Clear,
            "GWS unavailable obstacle geometry is not proof of clear vertical axis");
        check(GwsRoutePlanner.ClassifyVerticalAxis(true,true,true,false)==VerticalAxisEvidence.Clear&&
              GwsRoutePlanner.ClassifyVerticalAxis(true,true,false,true)==VerticalAxisEvidence.Unknown,
            "GWS own shaft exception is distinct from unproven linked enclosure");
        var nodeLimited=GwsRoutePlanner.FindShortestFootprints(P(0,0),P(1000,0),
            new[]{new RouteObstacle(RouteFootprint.FromRect(R(400,-100,600,100)),"wall")},0,2000,maxNodes:2);
        check(!nodeLimited.Success&&nodeLimited.SearchLimited,"GWS exhausted graph explicitly distinguished from blocked route");
        check(singlePair.EndpointPairsTried==1&&singlePair.ShortestWithinSearchProven&&!singlePair.SearchLimited,
            "GWS completed endpoint pair reports bounded search evidence");
        var cappedThenSuccess=GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),
            new[]{P(0,0),P(0,200)},new[]{P(1000,0)},
            new[]{new RouteObstacle(RouteFootprint.FromRect(R(400,-30,600,30)),"wall")},0,2000,maxNodes:2);
        check(cappedThenSuccess.Success&&cappedThenSuccess.SearchLimited&&cappedThenSuccess.EndpointPairsLimited==1&&
            !cappedThenSuccess.ShortestWithinSearchProven,
            "GWS later successful pair does not hide an earlier capped shorter candidate");


        var endpoint=RouteFootprint.FromRect(R(900,-30,1050,30));
        var terminalBlockers=new[]{new RouteObstacle(endpoint,"fixture obstacle")};
        var approaches=GwsRoutePlanner.EndpointOptions(P(1000,0),new[]{P(1000,80),P(1000,1000)},terminalBlockers,false,null,500);
        check(approaches.Count==1&&!endpoint.Contains(approaches[0]),"GWS local fixture approach, not distant relocation");
        var unresolved=GwsRoutePlanner.NearestDiagnostics(new[]{(shaft:1L,fixture:10L,length:8150d,rank:2),
            (shaft:2L,fixture:10L,length:16420d,rank:0),(shaft:2L,fixture:11L,length:9000d,rank:2)},
            x=>x.fixture,x=>x.length,x=>x.rank,x=>x.shaft);
        check(unresolved.Count==2&&unresolved.Single(x=>x.fixture==10L).shaft==1,
            "GWS nearby unresolved shaft not replaced by farther overlong route");
        var diagonal=GwsRoutePlanner.FindShortest(P(0,0),P(3000,4000),new RouteRect[0],100,5000);
        check(diagonal.Success&&diagonal.Points.Count==2&&Math.Abs(diagonal.LengthMm-5000)<1e-6,"GWS diagonal route exact 3-4-5");
        var detour=GwsRoutePlanner.FindShortest(P(0,0),P(1000,0),new[]{R(400,-100,600,100)},0,1100);
        check(detour.Success&&detour.LengthMm>1000&&detour.LengthMm<1100,"GWS arbitrary-angle detour shorter than orthogonal");
        bool collision=false;
        for(int k=1;k<detour.Points.Count;k++)collision|=GwsRoutePlanner.IntersectsRectangle(detour.Points[k-1],detour.Points[k],R(400,-100,600,100));
        check(!collision,"GWS diagonal detour never intersects physical rectangle");
        check(!GwsRoutePlanner.FindShortest(P(0,0),P(1000,0),new[]{R(400,-5000,600,5000)},0,2000).Success,"GWS wall cannot be bypassed inside budget");
        check(!GwsRoutePlanner.FindShortest(P(0,0),P(1000,0),new[]{R(-10,-10,10,10)},0,2000).Success,"GWS endpoint inside actual obstacle not waived");
        check(!GwsRoutePlanner.FindShortest(P(0,0),P(1000,0),new[]{R(-50,-50,-25,50)},50,2000).Success&&
            GwsRoutePlanner.FindShortest(P(0,0),P(1000,0),new[]{R(-50,-50,-25,50)},0,2000).Success,"GWS clearance-only failure distinguishable from collision");
        check(GwsRoutePlanner.PreferredShaftLot(new[]{"A"},new[]{"A","B","MOP"})=="A","GWS shaft center wins over adjacent rooms");
        check(GwsRoutePlanner.PreferredShaftLot(new string[0],new[]{"A","B"})==null,"GWS internal ambiguity not guessed");
        check(GwsRoutePlanner.PreferredShaftLot(new string[0],new[]{"A","a"})=="A","GWS single interior lot preferred");
        check(GwsRoutePlanner.IsShaftName("SMNX_GM_т_Шахта инж.коммуникаций","ОВ-в",null)&&
            GwsRoutePlanner.IsShaftName(null,"ШАХТЫ",null)&&!GwsRoutePlanner.IsShaftName("Стена",null,null),
            "GWS linked generic shaft identification independent of material");
        var own=R(-100,-100,100,100);
        var other=R(400,-100,600,100);
        var exit=GwsRoutePlanner.FindShortestWithEndpoints(P(0,0),P(1000,0),new[]{other},own,50,2000);
        check(exit.Success&&exit.EndpointTransitions&&exit.LengthMm>1000,"GWS own shaft exit, detour foreign shaft");
        check(exit.Success&&Enumerable.Range(1,exit.Points.Count-1).All(i=>!GwsRoutePlanner.IntersectsRectangle(exit.Points[i-1],exit.Points[i],other.Inflate(50))),
            "GWS foreign shaft and clearance never crossed");
        check(exit.Success&&Enumerable.Range(2,Math.Max(0,exit.Points.Count-2)).All(i=>!GwsRoutePlanner.IntersectsRectangle(exit.Points[i-1],exit.Points[i],own)),
            "GWS own shaft never re-entered");
        check(!GwsRoutePlanner.FindShortestWithEndpoints(P(0,0),P(1000,0),new[]{R(-10,-10,10,10)},own,50,2000).Success,
            "GWS selected shaft exception cannot waive overlapping foreign shaft");
        check(!GwsRoutePlanner.FindShortestWithEndpoints(P(0,0),P(500,0),new[]{other},own,50,2000).Success,
            "GWS terminal inside foreign shaft refused");
        var nearWall=R(-100,-10000,-25,10000);
        var approach=GwsRoutePlanner.FindShortestWithEndpoints(P(1000,0),P(0,0),new[]{nearWall},null,50,2000);
        check(approach.Success&&approach.EndpointTransitions&&Math.Abs(approach.LengthMm-1000)<1e-6,
            "GWS fixture within clearance halo accepts only physical-free local approach");
        var longWall=R(-100,-10000,-25,10000);
        var parallel=GwsRoutePlanner.FindShortestWithEndpoints(P(0,0),P(0,1000),new[]{longWall},null,50,2000);
        check(parallel.Success&&parallel.LengthMm>1000&&parallel.Points.Any(p=>p.X>25),
            "GWS endpoint exception never authorizes entire route along clearance halo");
        check(!GwsRoutePlanner.FindShortestWithEndpoints(P(0,0),P(1000,0),new[]{R(400,-10000,600,10000)},own,50,2000).Success,
            "GWS no straight fallback through physical obstacle");
        foreach(var example in new[]{(3840d,5920d),(3680d,6240d),(3400d,6800d),(3800d,6000d),
            (4500d,4600d),(4600d,4400d),(4700d,4200d),(4900d,3800d)})
            check(GwsRoutePlanner.HorizontalBudget(12000,0,example.Item1-800,example.Item1-800)==example.Item2,
                "GWS example height to permissible horizontal length "+example.Item1);
        var clear = GwsRoutePlanner.Find(P(0, 0), P(1000, 1000), new RouteRect[0], 0, 100, 2500);
        check(clear.Success && Math.Abs(clear.LengthMm - 2000) < 1e-6, "GWS direct orthogonal route");
        check(clear.Points.Count >= 2 && clear.Points[0].X == 0 && clear.Points[0].Y == 0 &&
              clear.Points[clear.Points.Count - 1].X == 1000 && clear.Points[clear.Points.Count - 1].Y == 1000,
              "GWS exact endpoints");
        for (int i = 1; i < clear.Points.Count; i++)
            check(Math.Abs(clear.Points[i - 1].X - clear.Points[i].X) < 1e-6 ||
                  Math.Abs(clear.Points[i - 1].Y - clear.Points[i].Y) < 1e-6, "GWS orthogonal segments");

        var around = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -100, 600, 100) }, 0, 100, 2000);
        check(around.Success && around.LengthMm > 1000 && around.LengthMm <= 2000, "GWS obstacle detour");
        bool crosses = false;
        for (int i = 1; i < around.Points.Count; i++)
        {
            RoutePoint a = around.Points[i - 1], b = around.Points[i];
            if (Math.Abs(a.Y - b.Y) < 1e-6 && a.Y >= -100 && a.Y <= 100 &&
                Math.Max(Math.Min(a.X, b.X), 400) <= Math.Min(Math.Max(a.X, b.X), 600) + 1e-6) crosses = true;
            if (Math.Abs(a.X - b.X) < 1e-6 && a.X >= 400 && a.X <= 600 &&
                Math.Max(Math.Min(a.Y, b.Y), -100) <= Math.Min(Math.Max(a.Y, b.Y), 100) + 1e-6) crosses = true;
        }
        check(!crosses, "GWS detour does not cross obstacle");

        var tooShort = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -100, 600, 100) }, 0, 100, 1200);
        check(!tooShort.Success, "GWS detour respects max length");

        var blocked = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -5000, 600, 5000) }, 0, 100, 2000);
        check(!blocked.Success, "GWS solid wall blocks route");

        var clearance = GwsRoutePlanner.Find(P(0, 0), P(1000, 0),
            new[] { R(400, -100, 600, 100) }, 150, 100, 2000);
        check(clearance.Success && clearance.LengthMm > around.LengthMm, "GWS configurable obstacle clearance");

        var same = GwsRoutePlanner.Find(P(0, 0), P(0, 0), new RouteRect[0], 0, 100, 100);
        check(same.Success && same.LengthMm == 0 && same.Points.Count == 1, "GWS coincident endpoints");

        var tiny = GwsRoutePlanner.Find(P(0,0),P(1000,0),new[]{R(450,20,470,40)},0,100,1000);
        check(tiny.Success&&Math.Abs(tiny.LengthMm-1000)<1e-6,"GWS narrow off-axis obstacle does not block free route");
        check(GwsRoutePlanner.LevelMatches(19450,19450,600),"GWS same transformed floor");
        check(GwsRoutePlanner.LevelMatches(19800,19450,600),"GWS architecture floor offset");
        check(!GwsRoutePlanner.LevelMatches(15950,19450,600)&&!GwsRoutePlanner.LevelMatches(22950,19450,600),"GWS adjacent stories rejected");
        check(!GwsRoutePlanner.LevelMatches(double.NaN,19450,600),"GWS rejects invalid transformed elevation");
        check(GwsRoutePlanner.SingleLotKey(new[]{"A","a"})=="A","GWS same lot duplicate rooms");
        check(GwsRoutePlanner.SingleLotKey(new[]{"A","B"})==null,"GWS overlapping sample does not select arbitrary lot");
        check(GwsRoutePlanner.SingleLotKey(new[]{"A"})=="A"&&GwsRoutePlanner.SingleLotKey(new[]{"B"})=="B","GWS separate shaft-side samples confirm both lots independently");
        check(GwsRoutePlanner.SlabSearchUpper(19450,21450,22300,new[]{19450d,22950d,26450d},21050,10000,600)==23550,"GWS real upper AR storey overrides auxiliary host level");
        check(GwsRoutePlanner.SlabSearchUpper(19450,21450,22450,new double[0],21050,10000,600)==23050,"GWS room height fallback without next occupied level");
        check(GwsRoutePlanner.SlabSearchUpper(19450,21450,22450,new[]{19450d,22950d,26450d},21050,1800,600)==22850,"GWS configured slab search maximum");
        check(GwsRoutePlanner.ResolveShaftLot(new[]{"A","a"},null)=="A","GWS unique lot is automatically assigned");
        check(GwsRoutePlanner.ResolveShaftLot(new[]{"A","B"},null)==null,"GWS boundary shaft never assigned to multiple lots");
        check(GwsRoutePlanner.ResolveShaftLot(new[]{"A","B"},"B")=="B","GWS boundary shaft explicit single lot");
        check(GwsRoutePlanner.ResolveShaftLot(new[]{"A","B"},"C")==null,"GWS invalid lot choice rejected");
        check(GwsRoutePlanner.ResolveShaftLot(new[]{"A"},null)=="A"&&GwsRoutePlanner.ResolveShaftLot(new[]{"A"},null)=="A","GWS two shafts may serve one lot");
        check(GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,false,800,out double offDrop,out double offRise)&&offDrop==0&&offRise==2150,"GWS unchecked starts at independent 800 mm");
        check(GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,true,800,out double onDrop,out double onRise)&&onDrop==800&&onRise==2150,"GWS checked starts at same 800 mm");
        check(GwsRoutePlanner.RouteLength(onDrop,onRise,6000,2150)==11100&&GwsRoutePlanner.RouteLength(offDrop,offRise,6000,2150)==10300,"GWS only optional down-leg changes total");
        check(GwsRoutePlanner.HorizontalBudget(12000,onDrop,onRise,2150)==6900&&GwsRoutePlanner.HorizontalBudget(12000,offDrop,offRise,2150)==7700,"GWS optional drop included in horizontal budget");
        check(GwsRoutePlanner.TryShaftVerticalLengths(1800,2950,true,800,out double tallDrop,out double tallRise)&&tallDrop==1000&&tallRise==2150,"GWS changing meter height does not shift start");
        check(GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,true,1000,out double customDrop,out double customRise)&&customDrop==600&&customRise==1950,"GWS configurable independent rise origin");
        check(GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,false,1000,out double customOffDrop,out double customOffRise)&&customOffDrop==0&&customOffRise==1950,"GWS configurable start when unchecked");
        check(!GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,true,1700,out _,out _),"GWS down-leg cannot run upward");
        check(GwsRoutePlanner.TryShaftVerticalLengths(200,2950,false,800,out _,out double independentRise)&&independentRise==2150,"GWS unchecked meter height is irrelevant");
        check(!GwsRoutePlanner.TryShaftVerticalLengths(1600,1500,true,800,out _,out _),"GWS checked slab route above meter");
        check(!GwsRoutePlanner.TryShaftVerticalLengths(1600,800,false,800,out _,out _),"GWS positive rise required");
        check(!GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,false,-1,out _,out _),"GWS start below finished floor rejected");
        check(GwsRoutePlanner.TryShaftVerticalLengths(1600,2950,true,1600,out double zeroDrop,out double zeroRise)&&zeroDrop==0&&zeroRise==1350,"GWS same heights produce zero drop");
        check(GwsRoutePlanner.SlabSearchStart(1600,800,false)==800&&GwsRoutePlanner.SlabSearchStart(1600,800,true)==1600,"GWS slab search covers required upper connection");
        check(GwsRoutePlanner.CanMarkTooLong(3,3,false),"GWS all three lower bounds exceed limit");
        check(!GwsRoutePlanner.CanMarkTooLong(3,2,false),"GWS unknown pair is not proof of excess");
        check(!GwsRoutePlanner.CanMarkTooLong(0,0,false),"GWS empty lot is not proof of excess");
        check(!GwsRoutePlanner.CanMarkTooLong(3,3,true),"GWS ambiguous lot membership is not proof of excess");
        check(GwsRoutePlanner.TryInteriorProbe(19450,19450,22300,50,out double roomProbe)&&roomProbe>19450&&roomProbe<19500,"GWS floor-mounted fixture nudged inside its actual room only");
        check(!GwsRoutePlanner.TryInteriorProbe(22950,19450,22300,50,out _),"GWS other storey never projected into room");
        check(!GwsRoutePlanner.TryInteriorProbe(19000,19450,22300,50,out _),"GWS fixture below room rejected");
        check(GwsRoutePlanner.SurfaceWithinBand(19450,18850,20050,0.001),"GWS real floor top within room level band");
        check(!GwsRoutePlanner.SurfaceWithinBand(20100,18850,20050,0.001),"GWS floor top beyond ray boundary rejected");
        check(GwsRoutePlanner.SlabIntersectsBand(22000,22300,20250,23550,0.001),"GWS actual slab within search band");
        check(GwsRoutePlanner.SlabIntersectsBand(20000,20500,20250,23550,0.001),"GWS slab spanning start exposes true underside");
        check(!GwsRoutePlanner.SlabIntersectsBand(19000,19450,20250,23550,0.001),"GWS current floor not treated as upper slab");
        check(!GwsRoutePlanner.SlabIntersectsBand(24000,24300,20250,23550,0.001),"GWS next storey slab outside search band");
        check(GwsRoutePlanner.DiagnosticSearchLimit(12000,12000)==24000&&GwsRoutePlanner.DiagnosticSearchLimit(40000,50000)==50000,"GWS bounded diagnostic length");
        var longer=GwsRoutePlanner.Find(P(0,0),P(13000,0),new RouteRect[0],0,100,17000);
        check(longer.Success&&Math.Abs(longer.LengthMm-13000)<1e-6,"GWS diagnostic route beyond 12 m");
        var invalid = GwsRoutePlanner.Find(P(double.NaN, 0), P(1, 1), new RouteRect[0], 0, 100, 1000);
        check(!invalid.Success, "GWS rejects non-finite coordinates");

        var limited = GwsRoutePlanner.Find(P(0, 0), P(1000, 0), new RouteRect[0], 0, 25, 1000, 100);
        check(!limited.Success, "GWS bounds search memory");
    }
}
