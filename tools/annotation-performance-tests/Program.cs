using System.Diagnostics;
using VKiPT.Utilities;
using VKiPT.Utilities.Documentation;
using Ownership = VKiPT.Utilities.AutoTagOwnershipPolicy;

static void Check(bool value,string label)
{
    if(!value)throw new Exception("FAIL "+label);
    Console.WriteLine("PASS "+label);
}
// Former production HitFace bounding check, in its exact iteration order.
static List<int> Brute(AnnotationBounds[] boxes,AnnotationBounds query)
{
    var hits=new List<int>();
    for(int i=0;i<boxes.Length;i++)
    {
        var b=boxes[i];
        if(b.X1<query.X0||b.X0>query.X1||b.Y1<query.Y0||b.Y0>query.Y1)continue;
        hits.Add(i);
    }
    return hits;
}
static void Equivalence(AnnotationBounds[] boxes, IEnumerable<AnnotationBounds> queries, string label)
{
    var index=new AnnotationBoundsIndex(boxes);
    foreach(var q in queries)if(!index.Query(q).SequenceEqual(Brute(boxes,q)))
        throw new Exception("FAIL exact order "+label);
    Check(true,label);
}
var rng=new Random(4244);
var random=Enumerable.Range(0,2000).Select(i=>{
    double x=rng.NextDouble()*20000-10000,y=rng.NextDouble()*20000-10000;
    return new AnnotationBounds(x,y,x+rng.NextDouble()*3000,y+rng.NextDouble()*3000);
}).ToArray();
var queryRandom=Enumerable.Range(0,1000).Select(i=>{
    double x=rng.NextDouble()*24000-12000,y=rng.NextDouble()*24000-12000;
    return i%2==0?new AnnotationBounds(x,y,x+500,y):new AnnotationBounds(x,y,x,y+7000);
}).ToArray();
Equivalence(random,queryRandom,"1000 randomized exact ray candidate sets and original tie order");
var irregular=new [] {
    new AnnotationBounds(0,0,10,10),
    new AnnotationBounds(10,10,12,12), // touch must be included by original ray bbox check
    new AnnotationBounds(0,0,10,10),  // same bbox different actual face: preserve original order
    new AnnotationBounds(4,4,4,4),    // point bbox
    new AnnotationBounds(double.NaN,0,5,5),
    new AnnotationBounds(9,0,1,1),
    new AnnotationBounds(double.NegativeInfinity,double.NegativeInfinity,double.PositiveInfinity,double.PositiveInfinity),
    new AnnotationBounds(double.MaxValue/2,-1,double.MaxValue,1)
};
Equivalence(irregular,new [] {
    new AnnotationBounds(10,10,10,10),new AnnotationBounds(-1,-1,50,50),
    new AnnotationBounds(double.NaN,0,1,1),new AnnotationBounds(5,5,1,1),
    new AnnotationBounds(double.MaxValue/2,0,double.MaxValue,0)
},"touching/duplicate/invalid/extreme boxes and invalid queries preserve former predicate");
Equivalence(Array.Empty<AnnotationBounds>(),queryRandom.Take(12),"empty face index");
var dense=Enumerable.Repeat(new AnnotationBounds(-100,-100,100,100),5000).ToArray();
Equivalence(dense,new [] {new AnnotationBounds(0,0,0,0),new AnnotationBounds(200,200,300,300)},
    "dense coincident candidates retained in original order without approximation");
Check(!new AnnotationBoundsIndex(dense).TryQuery(new AnnotationBounds(0,0,0,0),out _,out _),
    "dense candidate roster uses direct original scan, avoiding hash/sort overhead");
var vertical=Enumerable.Range(0,20000).Select(i=>new AnnotationBounds(0,i*20,20,i*20+5)).ToArray();
Equivalence(vertical,Enumerable.Range(0,200).Select(i=>new AnnotationBounds(-5,i*1600,25,i*1600)),
    "20k support boxes with identical X ranges still prune by Y and preserve all results");

var large=Enumerable.Range(0,40000).Select(i=>{
    int x=i%200,y=i/200;return new AnnotationBounds(x*100,y*100,x*100+10,y*100+10);
}).ToArray();
var rays=Enumerable.Range(0,1500).Select(i=>{
    int x=(i*17)%196,y=(i*29)%196;return i%2==0?
        new AnnotationBounds(x*100+5,y*100+5,x*100+305,y*100+5):
        new AnnotationBounds(x*100+5,y*100+5,x*100+5,y*100+305);
}).ToArray();
_ = Brute(large,rays[0]);_ = new AnnotationBoundsIndex(large).Query(rays[0]);
var watch=Stopwatch.StartNew();
var baseline=rays.Select(q=>Brute(large,q)).ToArray();
long bruteMs=watch.ElapsedMilliseconds;
watch.Restart();var candidateIndex=new AnnotationBoundsIndex(large);long buildMs=watch.ElapsedMilliseconds;
long checks=0;watch.Restart();
for(int i=0;i<rays.Length;i++)
{
    var hits=candidateIndex.Query(rays[i],out int work);checks+=work;
    if(!hits.SequenceEqual(baseline[i]))throw new Exception("FAIL heavy exact candidate order");
}
long lookupMs=watch.ElapsedMilliseconds;
long oldChecks=(long)large.Length*rays.Length;
Check(checks<oldChecks/10,"40k sparse model /1500 rays >10x fewer rectangle tests with exact ordered candidates");
Console.WriteLine($"BENCH bounds: {oldChecks:N0} brute rectangle checks -> {checks:N0} cell/bucket/rectangle checks; brute {bruteMs} ms, build {buildMs} ms, indexed queries {lookupMs} ms; synthetic geometry only");

// Production gate: the first 400 full scans on a large face set pay no
// index allocation; any later query builds once. Small N never builds at all.
// Timings are diagnostic, not CI pass/fail thresholds.
long Adaptive(int count,out int built,out long work)
{
    var gate=new AnnotationIndexGate();
    AnnotationBoundsIndex index=null;
    long total=0;int builds=0;
    var timer=Stopwatch.StartNew();
    for(int q=0;q<count;q++)
    {
        List<int> hits;
        if(!gate.UseIndex(large.Length))
        {
            hits=Brute(large,rays[q]);total+=large.Length;
        }
        else
        {
            if(index==null){index=new AnnotationBoundsIndex(large);builds++;}
            if(index.TryQuery(rays[q],out hits,out int steps))
                // production HitFace retains the original rectangle guard on each candidate
                total+=steps+hits.Count;
            else { hits=Brute(large,rays[q]);total+=steps+large.Length; }
        }
        if(!hits.SequenceEqual(baseline[q]))throw new Exception("FAIL adaptive order");
    }
    built=builds;work=total;
    return timer.ElapsedMilliseconds;
}
long Old(int count)
{
    var timer=Stopwatch.StartNew();
    for(int q=0;q<count;q++)if(!Brute(large,rays[q]).SequenceEqual(baseline[q]))throw new Exception("FAIL brute");
    return timer.ElapsedMilliseconds;
}
static long Median(long[] samples)=>samples.OrderBy(x=>x).ElementAt(samples.Length/2);
foreach(int n in new[]{10,100,1500})
{
    var times=new long[3];var oldTimes=new long[3];long work=0;int builds=0;
    for(int trial=0;trial<3;trial++){oldTimes[trial]=Old(n);times[trial]=Adaptive(n,out builds,out work);}
    if(n<=100)
        Check(builds==0&&work==(long)n*large.Length,$"{n} rays on 40k faces use exact original scan, no index built");
    else
        Check(builds==1&&work<(long)n*large.Length/2,"1500 rays trigger one lazy build, reduce actual checks >2x");
    Console.WriteLine($"BENCH adaptive {n} rays: builds {builds}; {(long)n*large.Length:N0} -> {work:N0} checks including repeated exact guard; former median {Median(oldTimes)} ms, complete adaptive median {Median(times)} ms (includes build)");
}
var tinyGate=new AnnotationIndexGate();
Check(Enumerable.Range(0,10000).All(_=>!tinyGate.UseIndex(100)), "small face set never pays index construction");
var adaptiveGate=new AnnotationIndexGate();
Check(Enumerable.Range(0,400).All(_=>!adaptiveGate.UseIndex(40000))&&adaptiveGate.UseIndex(40000)&&adaptiveGate.UseIndex(40000),
    "adaptive activation exactly after cumulative threshold and never resets");

static Ownership.Group MakeGroup(int count)
{
    var g=new Ownership.Group{ViewId="view",Dimension=false};
    for(int i=0;i<count;i++)g.Entries.Add(new Ownership.Entry{
        UniqueId="uid"+i,TypeId="type"+(i%4),Fingerprint="digest"+i,Coverage=i%2==0?"T:"+i:""});
    return g;
}
static bool FormerMatch(Ownership.Group a,Ownership.Group b,out long probes)
{
    long count=0;
    bool ok=a!=null&&b!=null&&a.Valid&&b.Valid&&a.ViewId==b.ViewId&&a.Dimension==b.Dimension&&
        a.Entries.Count==b.Entries.Count&&a.Entries.All(e=>b.Entries.Any(x=>{count++;return Ownership.Matches(e,x);}));
    probes=count;return ok;
}
var g1=MakeGroup(4000);var g2=MakeGroup(4000);g2.Entries.Reverse();
watch.Restart();bool former=FormerMatch(g1,g2,out long priorProbes);long formerMs=watch.ElapsedMilliseconds;
watch.Restart();bool current=Ownership.GroupMatches(g1,g2);long currentMs=watch.ElapsedMilliseconds;
Check(former&&current&&priorProbes==4000L*4001/2,"4000-entry reordered ownership matches exactly; former probe count quadratic");
Console.WriteLine($"BENCH ownership: {priorProbes:N0} former exact entry comparisons -> {g1.Entries.Count:N0} indexed lookups plus exact comparisons; former {formerMs} ms, indexed {currentMs} ms");
g2.Entries[2000].Fingerprint="manual edit";
Check(!FormerMatch(g1,g2,out _)&&!Ownership.GroupMatches(g1,g2),"large group manual fingerprint mismatch still rejected");
g2=MakeGroup(4000);g2.Entries[0].UniqueId=g2.Entries[1].UniqueId;
Check(!FormerMatch(g1,g2,out _)&&!Ownership.GroupMatches(g1,g2),"duplicate unique IDs still rejected before dictionary lookup");
g2=MakeGroup(4000);g2.Entries.RemoveAt(0);
Check(!FormerMatch(g1,g2,out _)&&!Ownership.GroupMatches(g1,g2),"missing annotation still rejected");

var rows=Enumerable.Range(0,30000).Select(i=>(Group:"g"+(i%600),Value:i)).ToList();
var keys=rows.Select(x=>x.Group).Distinct().ToList();
watch.Restart();
var before=keys.Select(k=>rows.Where(x=>x.Group==k).Select(x=>x.Value).ToArray()).ToArray();
long priorMs=watch.ElapsedMilliseconds;
watch.Restart();
var lookup=TagAlignOwnershipPolicy.IndexGroups(rows,x=>x.Group);
var after=keys.Select(k=>lookup[k].Select(x=>x.Value).ToArray()).ToArray();
long indexMs=watch.ElapsedMilliseconds;
Check(lookup.Select(g=>g.Key).SequenceEqual(keys)&&before.Zip(after).All(t=>t.First.SequenceEqual(t.Second)),
    "30k tags/600 groups preserve first group and encounter member order");
Console.WriteLine($"BENCH grouped tags: {(long)rows.Count*keys.Count:N0} full-roster filter key checks -> {rows.Count:N0} index keys + {keys.Count:N0} lookup requests; {priorMs} ms vs {indexMs} ms; pure data only");
var odd=new [] {(Group:"A",Value:1),(Group:"a",Value:2),(Group:"A",Value:3),(Group:(string)null,Value:4)};
var oddKeys=odd.Select(x=>x.Group).Distinct().ToArray();var oddLookup=TagAlignOwnershipPolicy.IndexGroups(odd,x=>x.Group);
Check(oddLookup.Select(g=>g.Key).SequenceEqual(oddKeys)&&oddKeys.All(k=>oddLookup[k].SequenceEqual(odd.Where(x=>x.Group==k))),
    "group keys remain ordinal/case-sensitive including malformed null key");
var caseInsensitive=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"tag"};
Check(!TagAlignOwnershipPolicy.FullSelection(new[]{"TAG"},caseInsensitive)&&
      TagAlignOwnershipPolicy.FullSelection(new[]{"TAG"},new HashSet<string>(StringComparer.Ordinal){"TAG"}),
    "selection membership retains ordinal comparison and existing guard semantics");
