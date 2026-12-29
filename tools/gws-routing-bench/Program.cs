using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using VKiPT.Utilities.GwsLength;

static class Program
{
    static RoutePoint P(double x,double y)=>new RoutePoint(x,y);
    static RouteObstacle O(double x0,double y0,double x1,double y1,string name,bool own=false)
        =>new RouteObstacle(RouteFootprint.FromRect(new RouteRect(x0,y0,x1,y1)),name,own);
    static void Check(bool value,string label)
    {
        if(!value)throw new Exception("FAIL: "+label);
        Console.WriteLine("PASS: "+label);
    }

    static void VerticalCacheTests()
    {
        var cache=new VerticalAxisProbeCache();
        int calls=0;
        VerticalAxisProbe Probe(){calls++;return new VerticalAxisProbe(true,true);}
        bool consistent=true;
        for(int i=0;i<500;i++)
        {
            // Same physical query, classified differently for each current
            // shaft. The raw intersection, not the verdict, is reused.
            var result=cache.Get(i%5,0,800,4000,Probe);
            var expected=i%2==0?VerticalAxisEvidence.Unknown:VerticalAxisEvidence.Blocked;
            consistent&=GwsRoutePlanner.ClassifyVerticalAxis(result.Complete,result.Intersects,false,i%2==0)==expected;
        }
        Check(consistent&&calls==5,"500 exact vertical-axis requests reuse 5 proven geometry queries without sharing verdict");
        Console.WriteLine($"VERTICAL: {calls} probe invocations vs 500 uncached, synthetic callback count only");
        cache.Get(1+1e-10,0,800,4000,Probe);
        cache.Get(1,0,800,4000+1e-10,Probe);
        Check(calls==7,"changed XY or Z never rounds into cached evidence");
        int failures=0;
        VerticalAxisProbe Unreliable(){failures++;return new VerticalAxisProbe(failures>2,false);}
        var a=cache.Get(99,0,800,4000,Unreliable);
        var b=cache.Get(99,0,800,4000,Unreliable);
        var c=cache.Get(99,0,800,4000,Unreliable);
        var d=cache.Get(99,0,800,4000,Unreliable);
        Check(!a.Complete&&!b.Complete&&c.Complete&&d.Complete&&failures==3,"incomplete geometry is retried and never cached as proof");
        bool cancelled=false;
        try{cache.Get(999,0,800,4000,()=>throw new OperationCanceledException());}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&cache.Get(999,0,800,4000,Probe).Intersects,"cancelled probe propagates and leaves no cache entry");
        var bounded=new VerticalAxisProbeCache();int capacityCalls=0;
        VerticalAxisProbe CapacityProbe(){capacityCalls++;return new VerticalAxisProbe(true,false);}
        for(int i=0;i<260;i++)bounded.Get(i,0,800,4000,CapacityProbe);
        bounded.Get(0,0,800,4000,CapacityProbe);
        bounded.Get(259,0,800,4000,CapacityProbe);
        Check(capacityCalls==261,"bounded per-obstacle cache probes normally after capacity");
        var budget=new VerticalAxisCacheBudget(2);
        var first=new VerticalAxisProbeCache(budget);
        var second=new VerticalAxisProbeCache(budget);
        int globalCalls=0;
        VerticalAxisProbe SharedProbe(){globalCalls++;return new VerticalAxisProbe(true,true);}
        first.Get(0,0,800,4000,SharedProbe);
        second.Get(0,0,800,4000,()=>new VerticalAxisProbe(false,false)); // no reservation
        second.Get(0,0,800,4000,SharedProbe); // retry, uses last slot
        first.Get(0,0,800,4000,SharedProbe);
        second.Get(0,0,800,4000,SharedProbe);
        first.Get(1,0,800,4000,SharedProbe); // full: probe uncached
        first.Get(1,0,800,4000,SharedProbe);
        Check(globalCalls==4,"operation-wide budget shared across obstacles, incomplete probe does not spend slot");
        var realBudget=new VerticalAxisCacheBudget();int totalCalls=0;
        VerticalAxisProbe RealProbe(){totalCalls++;return new VerticalAxisProbe(true,false);}
        var caches=Enumerable.Range(0,65).Select(_=>new VerticalAxisProbeCache(realBudget)).ToArray();
        foreach(var obstacle in caches)for(int i=0;i<256;i++)obstacle.Get(i,0,800,4000,RealProbe);
        caches[0].Get(0,0,800,4000,RealProbe);
        caches[63].Get(255,0,800,4000,RealProbe);
        caches[64].Get(0,0,800,4000,RealProbe);
        Check(totalCalls==65*256+1,"default run-wide 16384-entry budget retains earlier results and probes remaining obstacles");


    }

    static List<RouteObstacle> Heavy()
    {
        // The tall structural wall blocks every permitted endpoint pair.
        // Far-away obstacles still require expansion under the original
        // prefilter ordering; repeated pairs must not rebuild each polygon.
        var obstacles=new List<RouteObstacle>{O(400,-5000,600,5000,"wall")};
        for(int i=0;i<1400;i++)
        {
            double x=500+(i%70)*40,y=10000+(i/70)*100;
            obstacles.Add(O(x,y,x+20,y+40,"far "+i));
        }
        return obstacles;
    }

    static RoutePoint[] Starts()=>Enumerable.Range(0,6).Select(i=>P(0,i*20)).ToArray();
    static RoutePoint[] Ends()=>Enumerable.Range(0,5).Select(i=>P(1000,-i*20)).ToArray();
    static bool Equal(RoutePlan a,RoutePlan b)=>a.Success==b.Success&&Math.Abs(a.LengthMm-b.LengthMm)<1e-8&&
        a.SearchLimited==b.SearchLimited&&a.VisitedNodes==b.VisitedNodes&&a.EndpointTransitions==b.EndpointTransitions&&
        a.EndpointPairsTried==b.EndpointPairsTried&&a.EndpointPairsLimited==b.EndpointPairsLimited&&
        a.ShortestWithinSearchProven==b.ShortestWithinSearchProven&&a.Error==b.Error&&
        a.EndpointAllowanceMm==b.EndpointAllowanceMm&&a.Points.Select(p=>(p.X,p.Y)).SequenceEqual(b.Points.Select(p=>(p.X,p.Y)));

    static IEnumerable<(List<RouteObstacle> Source,int Cap)> Cases(RouteObstacle[] own,RouteObstacle[] foreign)
    {
        var random=new Random(983);
        for(int test=0;test<40;test++)
        {
            var source=new List<RouteObstacle>();
            for(int i=0;i<35;i++)
            {
                double x=random.Next(-500,1500),y=random.Next(-700,700);
                source.Add(O(x,y,x+random.Next(20,170),y+random.Next(20,170),"case "+i));
            }
            if(test%2==0)source.AddRange(own);
            if(test%3==0)source.AddRange(foreign);
            yield return(source,test%5==0?2:1000);
        }
    }

    // Every RoutePlan field, ordered points and null-vs-empty error included.
    // IEEE-754 bits use fixed hexadecimal encoding, independent of UI locale.
    static string Canonical(bool success,double length,bool limited,int visited,bool transitions,
        int tried,int capped,bool proven,string error,double allowance,double grid,IEnumerable<(double X,double Y)> points)
    {
        string Bits(double v)=>BitConverter.DoubleToInt64Bits(v).ToString("x16",CultureInfo.InvariantCulture);
        var text=new StringBuilder();
        text.Append(success?'1':'0').Append('|').Append(Bits(length)).Append('|').Append(limited?'1':'0')
            .Append('|').Append(visited.ToString(CultureInfo.InvariantCulture)).Append('|').Append(transitions?'1':'0')
            .Append('|').Append(tried.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(capped.ToString(CultureInfo.InvariantCulture)).Append('|').Append(proven?'1':'0')
            .Append('|').Append(error==null?"null":"text:"+Convert.ToBase64String(Encoding.UTF8.GetBytes(error)))
            .Append('|').Append(Bits(allowance)).Append('|').Append(Bits(grid));
        foreach(var point in points)text.Append('|').Append(Bits(point.X)).Append(',').Append(Bits(point.Y));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    static string Signature(RoutePlan route)=>Canonical(route.Success,route.LengthMm,route.SearchLimited,
        route.VisitedNodes,route.EndpointTransitions,route.EndpointPairsTried,route.EndpointPairsLimited,
        route.ShortestWithinSearchProven,route.Error,route.EndpointAllowanceMm,route.GridStepMm,
        route.Points.Select(p=>(p.X,p.Y)));

    static void GoldenTests(RoutePoint[] starts,RoutePoint[] ends,RouteObstacle[] own,RouteObstacle[] foreign)
    {
        if(GoldenSignatures.Values.Length!=40)throw new Exception("FAIL: missing expected 4.8.43 golden signatures");
        int ordinal=0;
        foreach(var test in Cases(own,foreign))
        {
            var current=GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,test.Source,20,1800,maxNodes:test.Cap);
            if(ordinal>=GoldenSignatures.Values.Length||Signature(current)!=GoldenSignatures.Values[ordinal])
                throw new Exception("FAIL: 4.8.43 golden signature changed for case "+ordinal+"; current="+Signature(current));
            ordinal++;
        }
        Check(ordinal==GoldenSignatures.Values.Length,
            "all 40 checked-in 4.8.43 canonical signatures reproduced without baseline source");
    }

    static void RouteTests()
    {
        var obstacles=Heavy();var starts=Starts();var ends=Ends();
        var metrics=new RouteExpansionMetrics();
        var plan=GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,obstacles,25,2200,null,1000,metrics);
        Check(!plan.Success&&plan.EndpointPairsTried==30,"heavy blocked fixture retains all 30 endpoint-pair attempts");
        Check(metrics.Created==obstacles.Count&&metrics.Reused==obstacles.Count*29,
            "one exact halo expansion per obstacle in heavy repeated search");
        Console.WriteLine($"EXPANSIONS: {obstacles.Count} obstacles × {plan.EndpointPairsTried} pairs = {metrics.Created+metrics.Reused} original expansions; {metrics.Created} created, {metrics.Reused} reused");
        bool repeat=true;
        var watch=Stopwatch.StartNew();
        for(int i=0;i<3;i++)repeat&=Equal(plan,GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,obstacles,25,2200));
        Check(repeat,"heavy repeated search preserves result, graph limit and failure details");
        Console.WriteLine($"CURRENT: 3 searches in {watch.Elapsed.TotalMilliseconds:F2} ms");
        var own=new[]{O(-100,-100,100,100,"own",true),O(400,-50,600,50,"wall")};
        Check(GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,own,20,1800).Success,"own start opening unchanged");
        var foreign=own.Concat(new[]{O(-50,-150,50,150,"foreign")}).ToArray();
        Check(!GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,foreign,20,1800).Success,"foreign overlapping shaft remains blocked");
        int polls=0;bool cancelled=false;
        try{GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,obstacles,25,2200,()=>++polls>9000);}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"cancellation propagates during reused obstacle expansion");
        GoldenTests(starts,ends,own,foreign);
#if BASELINE_COMPARE
        BaselineTests(obstacles,starts,ends,plan,own,foreign);
#endif
    }

#if BASELINE_COMPARE
    static VKiPT.Utilities.GwsLengthBaseline.RoutePoint BP(RoutePoint p)=>new VKiPT.Utilities.GwsLengthBaseline.RoutePoint(p.X,p.Y);
    static List<VKiPT.Utilities.GwsLengthBaseline.RouteObstacle> BO(IEnumerable<RouteObstacle> input)
        =>input.Select(o=>new VKiPT.Utilities.GwsLengthBaseline.RouteObstacle(
            VKiPT.Utilities.GwsLengthBaseline.RouteFootprint.FromPoints(o.Footprint.Points.Select(BP)),o.Identity,o.OwnOpening)).ToList();
    static bool Equal(RoutePlan a,VKiPT.Utilities.GwsLengthBaseline.RoutePlan b)=>a.Success==b.Success&&Math.Abs(a.LengthMm-b.LengthMm)<1e-8&&
        a.SearchLimited==b.SearchLimited&&a.VisitedNodes==b.VisitedNodes&&a.EndpointTransitions==b.EndpointTransitions&&
        a.EndpointPairsTried==b.EndpointPairsTried&&a.EndpointPairsLimited==b.EndpointPairsLimited&&
        a.ShortestWithinSearchProven==b.ShortestWithinSearchProven&&a.Error==b.Error&&
        a.EndpointAllowanceMm==b.EndpointAllowanceMm&&a.Points.Select(p=>(p.X,p.Y)).SequenceEqual(b.Points.Select(p=>(p.X,p.Y)));
    static string Signature(VKiPT.Utilities.GwsLengthBaseline.RoutePlan route)=>Canonical(route.Success,route.LengthMm,
        route.SearchLimited,route.VisitedNodes,route.EndpointTransitions,route.EndpointPairsTried,route.EndpointPairsLimited,
        route.ShortestWithinSearchProven,route.Error,route.EndpointAllowanceMm,route.GridStepMm,
        route.Points.Select(p=>(p.X,p.Y)));
    static void BaselineTests(List<RouteObstacle> heavy,RoutePoint[] starts,RoutePoint[] ends,RoutePlan expected,
        RouteObstacle[] own,RouteObstacle[] foreign)
    {
        var oldHeavy=BO(heavy);
        var oldStarts=starts.Select(BP).ToArray();var oldEnds=ends.Select(BP).ToArray();
        var old=VKiPT.Utilities.GwsLengthBaseline.GwsRoutePlanner.FindBestEndpointRoute(BP(P(0,0)),BP(P(1000,0)),oldStarts,oldEnds,oldHeavy,25,2200);
        Check(Equal(expected,old),"4.8.43 heavy route exact equivalence (all statuses and pair counts)");
        bool equivalent=true;int ordinal=0;
        foreach(var test in Cases(own,foreign))
        {
            var baseline=VKiPT.Utilities.GwsLengthBaseline.GwsRoutePlanner.FindBestEndpointRoute(BP(P(0,0)),BP(P(1000,0)),oldStarts,oldEnds,BO(test.Source),20,1800,maxNodes:test.Cap);
            var current=GwsRoutePlanner.FindBestEndpointRoute(P(0,0),P(1000,0),starts,ends,test.Source,20,1800,maxNodes:test.Cap);
            string digest=Signature(baseline);
            Console.WriteLine("GOLDEN: "+digest);
            equivalent&=Equal(current,baseline)&&Signature(current)==digest&&
                GoldenSignatures.Values[ordinal]==digest;
            ordinal++;
        }
        Check(equivalent,"4.8.43 exact equivalence on 40 deterministic obstacle sets including capped cases");
        var watch=Stopwatch.StartNew();
        for(int i=0;i<3;i++)VKiPT.Utilities.GwsLengthBaseline.GwsRoutePlanner.FindBestEndpointRoute(BP(P(0,0)),BP(P(1000,0)),oldStarts,oldEnds,oldHeavy,25,2200);
        Console.WriteLine($"BASELINE: 3 searches in {watch.Elapsed.TotalMilliseconds:F2} ms");
    }
#endif
    static void Main(){VerticalCacheTests();RouteTests();}
}
