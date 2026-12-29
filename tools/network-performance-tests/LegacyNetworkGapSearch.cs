using System;
using System.Collections.Generic;
using System.Linq;
namespace VKiPT.Utilities.Network
{
    // Reference algorithm from 4.8.43 (synthetic regression oracle only).
    internal static class LegacyNetworkGapSearch
    {
        internal const double Radius = 100, Lateral = 3, DiameterTolerance = 1, AngleTolerance = 5;
        internal const int MaxChecks = 250000, MaxPairs = 2000;
        static readonly double MinCos = Math.Cos(AngleTolerance * Math.PI / 180);
        static Tuple<long,long,long> Cell(Vec3 p) => Tuple.Create(
            (long)Math.Floor(p.X / Radius), (long)Math.Floor(p.Y / Radius), (long)Math.Floor(p.Z / Radius));

        internal static GapResult Find(IEnumerable<GapEnd> ends)
        {
            var r = new GapResult();
            var buckets = new Dictionary<Tuple<long,long,long>, List<GapEnd>>();
            var valid = new List<GapEnd>();
            var seen = new HashSet<Tuple<long,int>>();
            foreach (var e in ends)
            {
                if (e == null || !e.Valid || !seen.Add(Tuple.Create(e.Id,e.Port))) { r.Skipped++; continue; }
                valid.Add(e);
            }
            r.Eligible = valid.Count;
            int checks = 0;
            foreach (var a in valid.OrderBy(x => x.Id).ThenBy(x => x.Port))
            {
                var key = Cell(a.Position);
                for (int dx=-1; dx<=1; dx++)
                for (int dy=-1; dy<=1; dy++)
                for (int dz=-1; dz<=1; dz++)
                {
                    var k = Tuple.Create(key.Item1+dx,key.Item2+dy,key.Item3+dz);
                    if (!buckets.TryGetValue(k,out var others)) continue;
                    foreach (var b in others)
                    {
                        if (++checks > MaxChecks) return Limited(r);
                        var pair = Match(b,a);
                        if (pair == null) continue;
                        r.Pairs.Add(pair);
                        if (r.Pairs.Count > MaxPairs) return Limited(r);
                    }
                }
                if (!buckets.TryGetValue(key,out var own)) buckets[key] = own = new List<GapEnd>();
                own.Add(a);
            }
            var degrees = new Dictionary<GapEnd,int>();
            foreach (var p in r.Pairs)
            {
                degrees[p.A] = degrees.TryGetValue(p.A,out var na) ? na+1 : 1;
                degrees[p.B] = degrees.TryGetValue(p.B,out var nb) ? nb+1 : 1;
            }
            foreach (var p in r.Pairs) { p.AlternativesA=degrees[p.A]; p.AlternativesB=degrees[p.B]; }
            r.Pairs.Sort((a,b) => {
                int c=a.Distance.CompareTo(b.Distance); if(c!=0)return c;
                c=a.A.Id.CompareTo(b.A.Id); if(c!=0)return c;
                c=a.A.Port.CompareTo(b.A.Port); if(c!=0)return c;
                c=a.B.Id.CompareTo(b.B.Id); return c!=0?c:a.B.Port.CompareTo(b.B.Port);
            });
            return r;
        }

        static GapResult Limited(GapResult r) { r.Pairs.Clear(); r.Limited=true; return r; }

        static GapPair Match(GapEnd a, GapEnd b)
        {
            if(a.Id==b.Id || a.SystemType!=b.SystemType || Math.Abs(a.Diameter-b.Diameter)>DiameterTolerance) return null;
            double cos=-a.Direction.Dot(b.Direction);
            if(cos<MinCos) return null;
            var delta=Vec3.Sub(b.Position,a.Position);
            double distance=delta.Length;
            if(distance>Radius) return null;
            double pa=delta.Dot(a.Direction), pb=-delta.Dot(b.Direction);
            // Reject overlapping/back-to-back ends; coincident end faces may be a real missing join.
            if(pa < -0.1 || pb < -0.1) return null;
            double offset=Math.Max(Math.Sqrt(Math.Max(0,distance*distance-pa*pa)),
                                   Math.Sqrt(Math.Max(0,distance*distance-pb*pb)));
            if(offset>Lateral) return null;
            return new GapPair { A=a,B=b,Distance=distance,Offset=offset,
                Angle=Math.Acos(Math.Max(-1,Math.Min(1,cos)))*180/Math.PI };
        }
    }
}
