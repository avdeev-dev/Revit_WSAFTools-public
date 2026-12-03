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
            var active=new List<AnnotationItem>();
            foreach(var a in all.Where(Bounds).OrderBy(x=>x.X0).ThenBy(x=>x.Id))
            {
                for(int i=active.Count-1;i>=0;i--)
                {
                    if(++checks>MaxChecks) return Limited(r);
                    var b=active[i];
                    if(b.X1<=a.X0) { active.RemoveAt(i); continue; }
                    if(a.Y1<=b.Y0 || b.Y1<=a.Y0) continue;
                    Add(r,a,b,"Возможное наложение","Пересечение габаритов в плоскости вида; выноски также могут входить в габарит.");
                    if(r.Findings.Count>MaxFindings) return Limited(r);
                }
                active.Add(a);
            }
            r.Findings.Sort((a,b)=> { int c=a.A.CompareTo(b.A); if(c!=0)return c;
                c=a.B.CompareTo(b.B); return c!=0?c:string.CompareOrdinal(a.Kind,b.Kind); });
            return r;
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
