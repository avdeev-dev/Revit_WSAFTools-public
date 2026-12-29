using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    /// <summary>Rank the physical candidate parent paths without inventing a winner between indistinguishable different parents.</summary>
    internal static class RiserParentPolicy
    {
        // Existing path ranking uses distance first and the lower connection when
        // distances agree within this tolerance (in the model's internal units).
        private const double RankTolerance=1e-6;

        internal sealed class Candidate<T>
        {
            internal readonly T Parent;
            internal readonly double Z,Distance;
            internal Candidate(T parent,double z,double distance){Parent=parent;Z=z;Distance=distance;}
        }

        internal static bool Better(double distance,double z,double oldDistance,double oldZ)
            =>distance<oldDistance||(Math.Abs(distance-oldDistance)<RankTolerance&&z<oldZ);

        internal static List<Candidate<T>> Best<T>(IEnumerable<Candidate<T>> candidates)
        {
            var list=candidates.Where(x=>!double.IsNaN(x.Distance)&&!double.IsInfinity(x.Distance)&&
                !double.IsNaN(x.Z)&&!double.IsInfinity(x.Z)).ToList();
            if(list.Count==0)return list;
            double distance=list.Min(x=>x.Distance);
            var nearest=list.Where(x=>Math.Abs(x.Distance-distance)<RankTolerance).ToList();
            double lower=nearest.Min(x=>x.Z);
            // Repeated paths from the same parent remain one parent. Distinct
            // equally-ranked parents must not become a guessed branch owner.
            return nearest.Where(x=>Math.Abs(x.Z-lower)<RankTolerance)
                .GroupBy(x=>x.Parent).Select(g=>g.First()).ToList();
        }
    }
}
