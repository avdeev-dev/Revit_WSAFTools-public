using System;
using System.Collections.Generic;

namespace VKiPT.Utilities.Documentation
{
    internal sealed class DimensionCoverage
    {
        readonly Dictionary<long,List<Tuple<double,double,bool>>> _items = new Dictionary<long,List<Tuple<double,double,bool>>>();
        static bool Normalize(ref double x, ref double y)
        {
            double n=Math.Sqrt(x*x+y*y);
            if(n<1e-9 || double.IsNaN(n) || double.IsInfinity(n))return false;
            x/=n;y/=n;return true;
        }
        internal void Add(long id,double x,double y,bool anchored)
        {
            if(!Normalize(ref x,ref y))return;
            if(!_items.TryGetValue(id,out var list))_items[id]=list=new List<Tuple<double,double,bool>>();
            list.Add(Tuple.Create(x,y,anchored));
        }
        internal bool Has(long id,double x,double y,bool requireAnchor=false)
        {
            if(!Normalize(ref x,ref y)||!_items.TryGetValue(id,out var list))return false;
            foreach(var p in list)
                if((!requireAnchor||p.Item3)&&Math.Abs(p.Item1*x+p.Item2*y)>=0.9998)return true;
            return false;
        }
    }

    internal static class DimensionPlacement
    {
        // Offsets from the positive edge of a group, interleaving both sides.
        internal static IEnumerable<double> Offsets(double first,double step,double spread)
        {
            if(first<=0||step<=0||spread<0||double.IsNaN(first+step+spread)||double.IsInfinity(first+step+spread))yield break;
            for(int i=0;i<6;i++)
            {
                double d=first+i*step;
                yield return d;
                yield return -d-spread;
            }
        }
        internal static bool PreferFirst(int rankA,double distA,int rankB,double distB)
            =>rankA<rankB||(rankA==rankB&&distA<=distB);
    }
}
