using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Documentation
{
    internal sealed class AnnotationItem
    {
        internal long Id, Type, Target;
        internal string Kind = "";
        internal bool HasBounds;
        internal double X0,Y0,X1,Y1;
    }

    internal sealed class AnnotationFinding
    {
        internal long A,B;
        internal string Kind, Detail;
    }

    internal sealed class AnnotationReport
    {
        internal readonly List<AnnotationFinding> Findings = new List<AnnotationFinding>();
        internal int Items, MissingBounds;
        internal bool Limited;
    }

    // Projected rectangle screening only. No Revit types or model writes.
    internal static class AnnotationAudit
    {
        internal const int MaxChecks = 250000, MaxFindings = 5000;
        internal static bool Finite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
        internal static bool Bounds(AnnotationItem a) => a.HasBounds && Finite(a.X0) && Finite(a.X1) &&
            Finite(a.Y0) && Finite(a.Y1) && a.X1>a.X0 && a.Y1>a.Y0;

        internal static AnnotationReport Run(IEnumerable<AnnotationItem> items)
        {
            var all=items.OrderBy(a=>a.Id).ToList();
            var r=new AnnotationReport { Items=all.Count, MissingBounds=all.Count(a=>!Bounds(a)) };
            int checks=0;
            // Same type, same single local target. Multiple intentional tags are possible.
            foreach(var group in all.Where(a=>a.Target>0 && a.Type>0).GroupBy(a=>Tuple.Create(a.Target,a.Type)))
            {
                var tags=group.ToList();
                for(int i=0;i<tags.Count;i++)
                    for(int j=i+1;j<tags.Count;j++)
                    {
                        if(++checks>MaxChecks) return Limited(r);
                        Add(r,tags[i],tags[j],"Возможный дубль","Одна локальная цель и один тип марки.");
                        if(r.Findings.Count>MaxFindings) return Limited(r);
                    }
            }
            // Sweep X, expiring rectangles by right edge; a balanced
            // interval index on Y reports only strictly overlapping active
            // rectangles. Sparse vertical stacks no longer exhaust the cap
            // on millions of impossible pairs sharing the same X range.
            var ordered=all.Where(Bounds).OrderBy(x=>x.X0).ThenBy(x=>x.Id)
                .Select((item,ordinal)=>new Entry(item,ordinal)).ToList();
            var expires=ordered.OrderBy(x=>x.Item.X1).ThenBy(x=>x.Ordinal).ToList();
            var yStarts=ordered.Select(x=>x.Item.Y0).Distinct().OrderBy(y=>y).ToArray();
            var active=YIndex.Build(yStarts,0,yStarts.Length);
            int nextExpiry=0;
            foreach(var entry in ordered)
            {
                var a=entry.Item;
                // X1 > X0 for every valid bound, so an expired rectangle
                // has necessarily been inserted already.
                while(nextExpiry<expires.Count&&expires[nextExpiry].Item.X1<=a.X0)
                    active.Remove(expires[nextExpiry++]);
                foreach(var other in active.Overlaps(a))
                {
                    if(++checks>MaxChecks) return Limited(r);
                    Add(r,a,other.Item,"Возможное наложение","Пересечение габаритов в плоскости вида; выноски также могут входить в габарит.");
                    if(r.Findings.Count>MaxFindings) return Limited(r);
                }
                active.Insert(entry);
            }
            r.Findings.Sort((a,b)=> { int c=a.A.CompareTo(b.A); if(c!=0)return c;
                c=a.B.CompareTo(b.B); return c!=0?c:string.CompareOrdinal(a.Kind,b.Kind); });
            return r;
        }

        sealed class Entry
        {
            internal readonly AnnotationItem Item;
            internal readonly int Ordinal;
            internal Entry(AnnotationItem item,int ordinal){Item=item;Ordinal=ordinal;}
        }

        // Fixed balanced pivots from all lower endpoints. An interval is
        // assigned to exactly one node where Y0 <= pivot < Y1. Maintaining
        // both endpoint orders makes disjoint queries stop at the first miss.
        sealed class YIndex
        {
            readonly double pivot;
            readonly YIndex left,right;
            int count;
            readonly SortedSet<Entry> byStart=new SortedSet<Entry>(Comparer<Entry>.Create((a,b)=>
            {
                int c=a.Item.Y0.CompareTo(b.Item.Y0);
                return c!=0?c:a.Ordinal.CompareTo(b.Ordinal);
            }));
            readonly SortedSet<Entry> byEnd=new SortedSet<Entry>(Comparer<Entry>.Create((a,b)=>
            {
                int c=b.Item.Y1.CompareTo(a.Item.Y1);
                return c!=0?c:a.Ordinal.CompareTo(b.Ordinal);
            }));

            YIndex(double pivot,YIndex left,YIndex right){this.pivot=pivot;this.left=left;this.right=right;}
            internal static YIndex Build(double[] starts,int lo,int hi)
            {
                if(lo>=hi)return null;
                int mid=lo+(hi-lo)/2;
                return new YIndex(starts[mid],Build(starts,lo,mid),Build(starts,mid+1,hi));
            }

            internal void Insert(Entry e)
            {
                count++;
                if(e.Item.Y1<=pivot)left.Insert(e);
                else if(e.Item.Y0>pivot)right.Insert(e);
                else{byStart.Add(e);byEnd.Add(e);}
            }
            internal void Remove(Entry e)
            {
                count--;
                if(e.Item.Y1<=pivot)left.Remove(e);
                else if(e.Item.Y0>pivot)right.Remove(e);
                else{byStart.Remove(e);byEnd.Remove(e);}
            }

            internal IEnumerable<Entry> Overlaps(AnnotationItem query)
            {
                if(count==0)yield break;
                if(query.Y1<=pivot)
                {
                    foreach(var e in byStart)
                    {
                        if(e.Item.Y0>=query.Y1)break;
                        yield return e;
                    }
                    if(left!=null)foreach(var e in left.Overlaps(query))yield return e;
                }
                else if(query.Y0>=pivot)
                {
                    foreach(var e in byEnd)
                    {
                        if(e.Item.Y1<=query.Y0)break;
                        yield return e;
                    }
                    if(right!=null)foreach(var e in right.Overlaps(query))yield return e;
                }
                else
                {
                    foreach(var e in byStart)yield return e;
                    if(left!=null)foreach(var e in left.Overlaps(query))yield return e;
                    if(right!=null)foreach(var e in right.Overlaps(query))yield return e;
                }
            }
        }

        static void Add(AnnotationReport r,AnnotationItem a,AnnotationItem b,string kind,string detail)
        {
            if(a.Id==b.Id) return;
            r.Findings.Add(new AnnotationFinding { A=Math.Min(a.Id,b.Id), B=Math.Max(a.Id,b.Id),
                Kind=kind,Detail=detail+" ("+a.Kind+" / "+b.Kind+")." });
        }

        static AnnotationReport Limited(AnnotationReport r) { r.Findings.Clear(); r.Limited=true; return r; }
    }
}
