using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Documentation
{
    // Pure immutable candidate index. Coordinates and exact inclusive predicate
    // are the caller's original face-box test; never a geometry approximation.
    internal readonly struct AnnotationBounds
    {
        internal readonly double X0, Y0, X1, Y1;
        internal AnnotationBounds(double x0,double y0,double x1,double y1)
        { X0=x0; Y0=y0; X1=x1; Y1=y1; }
        static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
        internal bool Valid=>Finite(X0)&&Finite(Y0)&&Finite(X1)&&Finite(Y1)&&X0<=X1&&Y0<=Y1;
        internal bool Intersects(AnnotationBounds q)=>!(X1<q.X0||X0>q.X1||Y1<q.Y0||Y0>q.Y1);
        internal static AnnotationBounds Union(AnnotationBounds a,AnnotationBounds b)=>
            new AnnotationBounds(Math.Min(a.X0,b.X0),Math.Min(a.Y0,b.Y0),Math.Max(a.X1,b.X1),Math.Max(a.Y1,b.Y1));
    }

    internal sealed class AnnotationBoundsIndex
    {
        const int MaxCellsPerFace=16, MaxCellsPerQuery=4096;
        readonly AnnotationBounds[] boxes;
        readonly Dictionary<(long,long),List<int>> cells;
        readonly List<int> irregular=new List<int>();
        readonly double originX,originY,cellX,cellY;
        static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);

        internal AnnotationBoundsIndex(IEnumerable<AnnotationBounds> source)
        {
            boxes=source.ToArray();
            // Derive cell dimensions in the caller's coordinate units. Mean face
            // extent avoids degenerate cells on long narrow models; global span
            // limits bucket count for sparse/numerous very small boxes.
            int n=0;double sx=0,sy=0;
            AnnotationBounds overall=default;
            foreach(var b in boxes)
            {
                double w=b.X1-b.X0,h=b.Y1-b.Y0;
                if(!b.Valid||!Finite(w)||!Finite(h))continue;
                overall=n==0?b:AnnotationBounds.Union(overall,b);
                n++;sx+=(w-sx)/n;sy+=(h-sy)/n;
            }
            if(n==0)return;
            originX=overall.X0;originY=overall.Y0;
            double spanX=overall.X1-overall.X0,spanY=overall.Y1-overall.Y0;
            if(!Finite(spanX)||!Finite(spanY))return;
            double side=Math.Sqrt(n);
            cellX=Math.Max(sx,spanX/side);cellY=Math.Max(sy,spanY/side);
            if(cellX<=0)cellX=1;if(cellY<=0)cellY=1;
            if(!Finite(cellX)||!Finite(cellY))return;
            var grid=new Dictionary<(long,long),List<int>>();
            for(int i=0;i<boxes.Length;i++)
            {
                if(!Range(boxes[i],MaxCellsPerFace,out var x0,out var y0,out var x1,out var y1))
                {irregular.Add(i);continue;}
                for(long x=x0;x<=x1;x++)
                    for(long y=y0;y<=y1;y++)
                    {
                        if(!grid.TryGetValue((x,y),out var bucket))grid[(x,y)]=bucket=new List<int>();
                        bucket.Add(i);
                    }
            }
            // Index memory remains O(N) even for giant/overlapping faces. If
            // almost all boxes require fallback, retain the exact direct scan.
            if(irregular.Count<=boxes.Length/2)cells=grid;
        }

        bool Cell(double value,double origin,double size,out long cell)
        {
            cell=0;double v=(value-origin)/size;
            if(!Finite(v)||Math.Abs(v)>1e15)return false;
            cell=(long)Math.Floor(v);return true;
        }

        bool Range(AnnotationBounds b,int limit,out long x0,out long y0,out long x1,out long y1)
        {
            x0=y0=x1=y1=0;
            if(!b.Valid||!Cell(b.X0,originX,cellX,out x0)||!Cell(b.Y0,originY,cellY,out y0)||
                !Cell(b.X1,originX,cellX,out x1)||!Cell(b.Y1,originY,cellY,out y1))return false;
            return (double)(x1-x0+1)*(y1-y0+1)<=limit;
        }

        internal List<int> Query(AnnotationBounds query)=>Query(query,out _);
        // Diagnostics include cell probes, ordinal bucket visits and primitive
        // tests; not just the number of returned candidates.
        internal List<int> Query(AnnotationBounds query,out int checks)
        {
            if(TryQuery(query,out var result,out checks))return result;
            // Pure reference/fallback used by tests. Production returns its original
            // face list instead, avoiding a candidate allocation/recheck on dense rays.
            result=new List<int>();
            for(int i=0;i<boxes.Length;i++)
                if(boxes[i].Intersects(query))result.Add(i);
            checks+=boxes.Length;
            return result;
        }

        internal bool TryQuery(AnnotationBounds query,out List<int> result,out int checks)
        {
            result=null;checks=0;
            if(cells==null||!Range(query,MaxCellsPerQuery,out var x0,out var y0,out var x1,out var y1))
                return false;
            var buckets=new List<List<int>>();
            long visits=irregular.Count;
            for(long x=x0;x<=x1;x++)
                for(long y=y0;y<=y1;y++)
                {
                    checks++;
                    if(!cells.TryGetValue((x,y),out var bucket))continue;
                    visits+=bucket.Count;
                    // In a dense or oversized query, the original single pass
                    // is cheaper than hashing/sorting an almost-full candidate set.
                    if(visits>boxes.Length/2)return false;
                    buckets.Add(bucket);
                }
            if(visits>boxes.Length/2)return false;
            var hits=new List<int>();
            int work=checks;
            void Test(int ordinal)
            {
                work++;
                if(boxes[ordinal].Intersects(query))hits.Add(ordinal);
            }
            var visited=new HashSet<int>();
            foreach(var bucket in buckets)
                foreach(int i in bucket)
                {
                    work++;
                    if(visited.Add(i))Test(i);
                }
            foreach(int i in irregular)Test(i);
            // Old scan order decides equal-distance support tie-breaks.
            hits.Sort();
            result=hits;checks=work;return true;
        }
    }

    // One irreversible-to-index decision per FaceIndex instance, based on the
    // cumulative number of exact primitive checks already requested. No clock,
    // machine-specific tuning, model/API object or change to query semantics.
    internal sealed class AnnotationIndexGate
    {
        internal const int MinFaces=512;
        // Build cost scales with face count. On the synthetic 40k-face grid
        // the cheap hash needed about 360 former scans to amortize setup;
        // choose a conservative 400 scans plus a fixed small-input floor.
        internal const int LinearScansBeforeIndex=400;
        internal const long MinimumLinearChecksBeforeIndex=2000000;
        long linearChecks;
        bool indexed;
        internal bool UseIndex(int count)
        {
            if(indexed)return true;
            if(count<MinFaces)return false;
            long threshold=Math.Max(MinimumLinearChecksBeforeIndex,(long)count*LinearScansBeforeIndex);
            if(linearChecks>=threshold)return indexed=true;
            linearChecks=Math.Min(threshold,linearChecks+(long)count);
            return false;
        }
    }
}
