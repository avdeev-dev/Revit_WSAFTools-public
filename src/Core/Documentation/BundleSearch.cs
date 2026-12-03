using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Documentation
{
    // Immutable numeric snapshot: no Revit objects, units remain those of the caller.
    internal struct BundleSegment
    {
        internal readonly double Ax,Ay,Bx,By,Ux,Uy,Length;
        internal BundleSegment(double ax,double ay,double bx,double by,double ux,double uy,double length)
        { Ax=ax;Ay=ay;Bx=bx;By=by;Ux=ux;Uy=uy;Length=length; }
        internal double Cx=>(Ax+Bx)/2;
        internal double Cy=>(Ay+By)/2;
        internal void Span(double ux,double uy,out double lo,out double hi)
        {
            double a=Ax*ux+Ay*uy,b=Bx*ux+By*uy;
            lo=Math.Min(a,b);hi=Math.Max(a,b);
        }
        internal bool Valid=>DocumentationSafety.Finite(Ax)&&DocumentationSafety.Finite(Ay)&&
            DocumentationSafety.Finite(Bx)&&DocumentationSafety.Finite(By)&&DocumentationSafety.Finite(Length)&&Length>0&&
            DocumentationSafety.Finite(Ux)&&DocumentationSafety.Finite(Uy)&&Math.Abs(Ux*Ux+Uy*Uy-1)<1e-8;
    }

    internal sealed class BundleResult
    {
        internal List<List<int>> Groups;
        internal long Candidates, ExactChecks, SplitChecks;
    }

    internal static class BundleSearch
    {
        internal const long MaxWork=5000000;
        struct Bounds
        {
            internal double X0,X1,Y0,Y1;
            internal double Min(bool y)=>y?Y0:X0;
            internal double Max(bool y)=>y?Y1:X1;
        }

        // The old exact predicate is asymmetric for slightly nonparallel segments;
        // always call it with the original lower index first.
        internal static bool Match(BundleSegment a,BundleSegment b,double gap,double minCommon,double cos)
        {
            if(Math.Abs(a.Ux*b.Ux+a.Uy*b.Uy)<cos)return false;
            if(Math.Abs((b.Cx-a.Cx)*(-a.Uy)+(b.Cy-a.Cy)*a.Ux)>gap)return false;
            a.Span(a.Ux,a.Uy,out double a0,out double a1);
            b.Span(a.Ux,a.Uy,out double b0,out double b1);
            return Math.Min(a1,b1)-Math.Max(a0,b0)>=minCommon;
        }

        static long AxisPairs(Bounds[] boxes,bool y)
        {
            var starts=boxes.Select(b=>b.Min(y)).OrderBy(v=>v).ToArray();
            var ends=boxes.Select(b=>b.Max(y)).OrderBy(v=>v).ToArray();
            long count=0;int expired=0;
            for(int i=0;i<starts.Length;i++)
            {
                while(expired<ends.Length&&ends[expired]<starts[i])expired++;
                count+=i-expired;
            }
            return count;
        }

        internal static BundleResult Find(IList<BundleSegment> segments,double gap,double minCommon,double cos)
        {
            if(!DocumentationSafety.Finite(gap)||gap<0||!DocumentationSafety.Finite(minCommon)||minCommon<=0||
                !DocumentationSafety.Finite(cos)||cos<=0||cos>1)
                throw new ArgumentException("Некорректные параметры пучков.");
            int n=segments.Count;
            var boxes=new Bounds[n];
            var parent=Enumerable.Range(0,n).ToArray();
            int FindRoot(int i){while(parent[i]!=i)i=parent[i]=parent[parent[i]];return i;}
            double sin=Math.Sqrt(Math.Max(0,1-cos*cos));
            for(int i=0;i<n;i++)
            {
                var s=segments[i];
                if(!s.Valid)throw new ArgumentException("Некорректная геометрия трубы.");
                // If projections overlap and the centre is within gap of the first axis,
                // some point on the second segment is within gap + half-length*sin(theta).
                // Expanding both boxes conservatively cannot discard a matching pair.
                double pad=gap+s.Length*sin/2+1e-7*Math.Max(1,Math.Max(Math.Abs(s.Cx),Math.Abs(s.Cy)));
                boxes[i]=new Bounds{X0=Math.Min(s.Ax,s.Bx)-pad,X1=Math.Max(s.Ax,s.Bx)+pad,
                    Y0=Math.Min(s.Ay,s.By)-pad,Y1=Math.Max(s.Ay,s.By)+pad};
                if(!DocumentationSafety.Finite(boxes[i].X0)||!DocumentationSafety.Finite(boxes[i].X1)||
                   !DocumentationSafety.Finite(boxes[i].Y0)||!DocumentationSafety.Finite(boxes[i].Y1))
                    throw new ArgumentException("Некорректные габариты трубы.");
            }
            bool y=AxisPairs(boxes,true)<AxisPairs(boxes,false);
            var order=Enumerable.Range(0,n).OrderBy(i=>boxes[i].Min(y)).ThenBy(i=>i).ToArray();
            var result=new BundleResult{Groups=new List<List<int>>()};
            for(int k=0;k<n;k++)
            {
                int a=order[k];
                for(int l=k+1;l<n;l++)
                {
                    int b=order[l];
                    if(boxes[b].Min(y)>boxes[a].Max(y))break;
                    if(++result.Candidates>MaxWork)throw new InvalidOperationException("Слишком плотная область пучков. Выберите меньший участок.");
                    if(boxes[a].Max(!y)<boxes[b].Min(!y)||boxes[b].Max(!y)<boxes[a].Min(!y))continue;
                    int ra=FindRoot(a),rb=FindRoot(b);
                    if(ra==rb)continue;
                    result.ExactChecks++;
                    if(Match(segments[Math.Min(a,b)],segments[Math.Max(a,b)],gap,minCommon,cos))parent[ra]=rb;
                }
            }
            // Preserve component and member order. The old greedy split uses the
            // longest member's direction for the entire component, not each seed.
            foreach(var component in Enumerable.Range(0,n).GroupBy(FindRoot))
            {
                var rest=new LinkedList<int>(component.OrderByDescending(i=>segments[i].Length));
                if(rest.Count==1){result.Groups.Add(new List<int>{rest.First.Value});continue;}
                var axis=segments[rest.First.Value];
                var spans=new Dictionary<int,Tuple<double,double>>();
                foreach(int i in rest)
                {
                    segments[i].Span(axis.Ux,axis.Uy,out double lo,out double hi);
                    spans.Add(i,Tuple.Create(lo,hi));
                }
                while(rest.Count>0)
                {
                    int seed=rest.First.Value;rest.RemoveFirst();
                    double s0=spans[seed].Item1,s1=spans[seed].Item2;
                    var group=new List<int>{seed};
                    // Intersection only shrinks: a rejected interval cannot fit later
                    // in the same group, so a second scan is redundant.
                    for(var node=rest.First;node!=null;)
                    {
                        var next=node.Next;
                        if(++result.SplitChecks>MaxWork)throw new InvalidOperationException("Слишком сложная группа пучков. Выберите меньший участок.");
                        var span=spans[node.Value];
                        double lo=Math.Max(s0,span.Item1),hi=Math.Min(s1,span.Item2);
                        if(hi-lo>=minCommon){group.Add(node.Value);rest.Remove(node);s0=lo;s1=hi;}
                        node=next;
                    }
                    result.Groups.Add(group);
                }
            }
            return result;
        }
    }
}
