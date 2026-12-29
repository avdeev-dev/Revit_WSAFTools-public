using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using VKiPT.Utilities.Network;

internal static class Program
{
    static void Check(bool ok,string name)
    {if(!ok)throw new InvalidOperationException("FAIL "+name);Console.WriteLine("PASS: "+name);}
    static NetworkSnapshot Graph(int count,int componentSize,int seed)
    {
        var random=new Random(seed);
        var ordered=Enumerable.Range(0,count).Select(i=>new NetworkNode
        {
            Id=5000000000L+i*7,Ports=i%37==0?0:3,Open=i%11==0?1:0,Boundary=i%17==0?1:0,Unknown=i%43==0?1:0
        }).ToArray();
        void Add(int from,int to,bool reciprocal)
        {ordered[from].Links.Add(ordered[to].Id);if(reciprocal)ordered[to].Links.Add(ordered[from].Id);}
        for(int i=0;i<count;i++)
        {
            if(i%componentSize!=0&&i%13!=0)Add(i-1,i,i%5!=0);
            if(i%componentSize>=3&&i%7==0)Add(i,i-3,i%9!=0);
            if(i%29==0)ordered[i].Links.Add(ordered[i].Id);
            if(i%31==0)ordered[i].Links.Add(-123L);
        }
        // Additional deterministic edges never cross components.
        for(int i=0;i<count*2&&count>0;i++)
        {
            int from=random.Next(count),start=from/componentSize*componentSize;
            int to=random.Next(start,Math.Min(count,start+componentSize));
            if(from!=to)Add(from,to,random.Next(2)==0);
        }
        var snapshot=new NetworkSnapshot();snapshot.Nodes.AddRange(ordered.OrderBy(n=>random.Next()));return snapshot;
    }
    static string GraphSignature(NetworkSnapshot s)=>string.Join("|",s.Groups,s.Edges,s.Provisional,s.Incomplete,
        string.Join(";",s.Nodes.OrderBy(n=>n.Id).Select(n=>$"{n.Id},{n.Group},{n.OneSided},{n.Observation}")),
        string.Join(";",s.OneSidedPairs.Select(p=>$"{p.Item1},{p.Item2}")));
    static void CompareGraph(NetworkSnapshot s,string label)
    {
        LegacyNetworkGraph.Assign(s);var expected=GraphSignature(s);
        NetworkGraph.Assign(s);Check(GraphSignature(s)==expected,label);
        s.Nodes.Reverse();NetworkGraph.Assign(s);Check(GraphSignature(s)==expected,label+" repeated/reversed");
    }
    static GapEnd End(long id,int port,double x,double y,double z,double dir,long sys,double d)=>new GapEnd
        {Id=id,Port=port,Position=new Vec3(x,y,z),Direction=new Vec3(dir,0,0),SystemType=sys,Diameter=d};
    static List<GapEnd> Sparse(int n)=>Enumerable.Range(0,n).Select(i=>End(9000000000L+i,1,i%300*420,i/300*420,0,i%2==0?1:-1,1+i%9,50)).ToList();
    static List<GapEnd> Mixed(int pairs,int seed)
    {
        var r=new Random(seed);var list=new List<GapEnd>();
        for(int i=0;i<pairs;i++)
        {
            double x=i%30*400-10000,y=i/30*400-10000;
            var a=End(7000000000L+i*3,1,x,y,0,1,1+i%7,50);
            var b=End(a.Id+1,2,x+r.Next(101),y+r.Next(5),0,-1,a.SystemType+(i%11==0?1:0),50+(i%13==0?2:0));
            list.Add(a);list.Add(b);
            if(i%4==0)list.Add(End(a.Id+2,1,x+10,y,0,-1,a.SystemType,50));
            if(i%11==0)list.Add(a); // duplicate endpoint must stay skipped
        }
        list.Add(null);list.Add(End(99,1,double.NaN,0,0,1,1,50));list.Add(End(98,1,0,0,0,1,0,50));
        return list.OrderBy(x=>r.Next()).ToList();
    }
    static string Number(double d)=>d.ToString("R",CultureInfo.InvariantCulture);
    static string GapSignature(GapResult r)=>string.Join("|",r.Eligible,r.Skipped,r.Limited,string.Join(";",r.Pairs.Select(p=>
        $"{p.A.Id},{p.A.Port},{p.B.Id},{p.B.Port},{Number(p.Distance)},{Number(p.Offset)},{Number(p.Angle)},{p.AlternativesA},{p.AlternativesB},{p.Ambiguous}")));
    static void CompareGap(List<GapEnd> s,string label)
    {
        var expected=GapSignature(LegacyNetworkGapSearch.Find(s));
        Check(GapSignature(NetworkGapSearch.Find(s))==expected,label);
        s.Reverse();
        Check(GapSignature(NetworkGapSearch.Find(s))==GapSignature(LegacyNetworkGapSearch.Find(s)),label+" reversed");
    }
    static bool Stops(Action action){try{action();return false;}catch(TimeoutException){return true;}}

    // Measure only the detached computation, not fixture construction, Revit
    // collection or rendering. Wall-clock time is informative, never a flaky gate.
    readonly struct Sample
    {
        internal readonly double Ms;
        internal readonly long Bytes;
        internal Sample(double ms,long bytes){Ms=ms;Bytes=bytes;}
    }
    static Sample Measure(Action action)
    {
        action();action(); // warmup
        var times=new List<double>();var bytes=new List<long>();
        for(int i=0;i<5;i++)
        {
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            long before=GC.GetAllocatedBytesForCurrentThread();
            var watch=Stopwatch.StartNew();action();watch.Stop();
            bytes.Add(GC.GetAllocatedBytesForCurrentThread()-before);times.Add(watch.Elapsed.TotalMilliseconds);
        }
        times.Sort();bytes.Sort();return new Sample(times[2],bytes[2]);
    }
    static void Report(string label,Action legacy,Action current)
    {
        var before=Measure(legacy);var after=Measure(current);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,"MEASURE {0}: baseline median {1:F3} ms / {2} B; current median {3:F3} ms / {4} B; allocations reduction {5:F1}%",label,before.Ms,before.Bytes,after.Ms,after.Bytes,100.0*(before.Bytes-after.Bytes)/before.Bytes));
        Check(after.Bytes<before.Bytes,label+" reduced managed allocation (not a wall-clock threshold)");
    }
    static void Main()
    {
        Console.WriteLine("ENV .NET "+Environment.Version+" "+Environment.OSVersion+"; median of 5 warmed detached runs; real Revit performance not measured");
        CompareGraph(Graph(0,1,1),"empty graph");
        for(int seed=1;seed<=12;seed++)CompareGraph(Graph(150+seed*3,10+seed,seed),"random directed graph seed "+seed);
        var bounded=Graph(10000,47,17);CompareGraph(bounded,"10k graph at Revit analysis limit");
        var stress=Graph(100000,500,18);CompareGraph(stress,"100k graph detached stress only, not a change to Revit limit");
        var repeat=Graph(50,9,20);LegacyNetworkGraph.Assign(repeat);foreach(var n in repeat.Nodes)n.Links.Clear();
        CompareGraph(repeat,"changed graph clears old edges and observations");
        var sparse=Sparse(20000);CompareGap(sparse,"20k separated endpoints");
        for(int seed=1;seed<=8;seed++)CompareGap(Mixed(73,seed),"mixed gap geometry seed "+seed);
        CompareGap(Mixed(1000,18),"1000 pair clusters");
        var dense=Enumerable.Range(0,800).Select(i=>End(500000L+i,1,0,0,0,1,1,50)).ToList();
        CompareGap(dense,"dense limit retained");
        Check(NetworkGapSearch.Find(dense).Limited&&NetworkGapSearch.Find(dense).Pairs.Count==0,"dense limit never returns partial report");
        int checkpoints=0;
        Check(Stops(()=>NetworkGraph.Assign(bounded,()=>{if(++checkpoints==3)throw new TimeoutException();}))&&checkpoints==3,"graph budget stops between safe units");
        checkpoints=0;Check(Stops(()=>NetworkGapSearch.Find(sparse,()=>{if(++checkpoints==5)throw new TimeoutException();}))&&checkpoints==5,"gap budget stops during detached processing");
        CompareGraph(bounded,"fresh graph after cancelled computation");
        int projections=0;
        var rows=new NetworkReportRows<long>(bounded.Nodes,n=>{projections++;return n.Id;});
        var oldAll=bounded.Nodes.OrderBy(n=>n.Group).ThenBy(n=>n.Id).Select(n=>n.Id).ToArray();
        var oldObservations=bounded.Nodes.Where(n=>n.Observation).OrderBy(n=>n.Group).ThenBy(n=>n.Id).Select(n=>n.Id).ToArray();
        Check(rows.Visible(false).SequenceEqual(oldAll)&&rows.Visible(true).SequenceEqual(oldObservations),"10k report indexes preserve historic full/filter ordering");
        for(int i=0;i<100;i++)
            if(!ReferenceEquals(rows.Visible(i%2==0),i%2==0?rows.Observations:rows.All))throw new Exception("filter rebuilt report rows");
        Check(projections==bounded.Nodes.Count,"100 repeated filter toggles project each row exactly once");
        Report("graph 10k",()=>LegacyNetworkGraph.Assign(bounded),()=>NetworkGraph.Assign(bounded));
        Report("graph 100k stress",()=>LegacyNetworkGraph.Assign(stress),()=>NetworkGraph.Assign(stress));
        Report("gap 20k separated endpoints",()=>LegacyNetworkGapSearch.Find(sparse),()=>NetworkGapSearch.Find(sparse));
    }
}
