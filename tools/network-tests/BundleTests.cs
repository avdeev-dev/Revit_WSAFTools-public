using System;
using System.Collections.Generic;
using System.Linq;
using VKiPT.Utilities.Documentation;

internal static class BundleTests
{
    const double Cos=0.9986,Gap=600,Common=300;
    static BundleSegment Segment(double x,double y,double len,double angle)
    {
        double ux=Math.Cos(angle),uy=Math.Sin(angle);
        return new BundleSegment(x,y,x+len*ux,y+len*uy,ux,uy,len);
    }

    // Independent transcription of the former all-pairs and greedy split.
    static List<List<int>> Brute(IList<BundleSegment> a)
    {
        var parents=Enumerable.Range(0,a.Count).ToArray();
        int Root(int i){while(parents[i]!=i)i=parents[i]=parents[parents[i]];return i;}
        Tuple<double,double> Span(BundleSegment s,BundleSegment axis)
        {
            double x=s.Ax*axis.Ux+s.Ay*axis.Uy,y=s.Bx*axis.Ux+s.By*axis.Uy;
            return Tuple.Create(Math.Min(x,y),Math.Max(x,y));
        }
        for(int i=0;i<a.Count;i++)
        for(int j=i+1;j<a.Count;j++)
        {
            var p=a[i];var q=a[j];
            if(Math.Abs(p.Ux*q.Ux+p.Uy*q.Uy)<Cos)continue;
            double dx=(q.Ax+q.Bx-p.Ax-p.Bx)/2,dy=(q.Ay+q.By-p.Ay-p.By)/2;
            if(Math.Abs(-dx*p.Uy+dy*p.Ux)>Gap)continue;
            var s=Span(p,p);var t=Span(q,p);
            if(Math.Min(s.Item2,t.Item2)-Math.Max(s.Item1,t.Item1)<Common)continue;
            parents[Root(i)]=Root(j);
        }
        var result=new List<List<int>>();
        foreach(var component in Enumerable.Range(0,a.Count).GroupBy(Root))
        {
            var rest=component.OrderByDescending(i=>a[i].Length).ToList();
            var axis=a[rest[0]];
            while(rest.Count>0)
            {
                int seed=rest[0];rest.RemoveAt(0);
                var span=Span(a[seed],axis);double lo=span.Item1,hi=span.Item2;
                var group=new List<int>{seed};
                bool grew;
                do
                {
                    grew=false;
                    foreach(int i in rest.ToList())
                    {
                        var s=Span(a[i],axis);
                        double l=Math.Max(lo,s.Item1),h=Math.Min(hi,s.Item2);
                        if(h-l<Common)continue;
                        group.Add(i);rest.Remove(i);lo=l;hi=h;grew=true;
                    }
                }while(grew);
                result.Add(group);
            }
        }
        return result;
    }

    static string Key(IEnumerable<List<int>> groups)=>string.Join("|",groups.Select(g=>string.Join(",",g)));
    static void Equivalent(IList<BundleSegment> segments,Action<bool,string> check,string title)
    {
        var actual=BundleSearch.Find(segments,Gap,Common,Cos);
        check(Key(actual.Groups)==Key(Brute(segments)),title);
    }
    internal static void Run(Action<bool,string> check)
    {
        Equivalent(new List<BundleSegment>(),check,"empty bundles");
        Equivalent(new[]{Segment(0,0,1000,0),Segment(1000,600,1000,Math.PI),Segment(700,0,1000,0)},check,"opposite directions and common interval");
        Equivalent(new[]{Segment(-10000,-2000,20000,0),Segment(-10000,-2500,20000,0.05),Segment(-9000,-2050,15000,-0.01)},check,"long skew segments");
        var random=new Random(457);
        for(int run=0;run<100;run++)
        {
            var items=new List<BundleSegment>();
            for(int i=0;i<80;i++)
            {
                double angle=(i%4)*Math.PI/2+(random.NextDouble()-0.5)*0.12;
                if(run%3==0)angle+=0.6;
                items.Add(Segment(random.Next(-5000,5001),random.Next(-5000,5001),random.Next(100,20000),angle));
            }
            Equivalent(items,check,"bundle reference equivalence "+run);
        }
        foreach(double angle in new[]{0,Math.PI/2})
        {
            var sparse=Enumerable.Range(0,10000).Select(i=>Segment(angle==0?0:i*3000.0,angle==0?i*3000.0:0,1000,angle)).ToArray();
            var r=BundleSearch.Find(sparse,Gap,Common,Cos);
            check(r.Groups.Count==10000&&r.Candidates==0&&r.ExactChecks==0,"10000 sparse segments");
            Console.WriteLine("Bundle sparse: "+sparse.Length+" segments, "+r.Candidates+" candidate checks; full pairs="+((long)sparse.Length*(sparse.Length-1)/2));
        }
        bool limited=false;
        try{BundleSearch.Find(Enumerable.Range(0,3200).Select(i=>Segment(0,0,1000,0)).ToArray(),Gap,Common,Cos);}
        catch(InvalidOperationException){limited=true;}
        check(limited,"dense bundle work limit");
    }
}
