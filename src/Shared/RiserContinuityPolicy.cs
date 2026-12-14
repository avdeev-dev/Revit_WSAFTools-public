using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    internal sealed class RiserNumberAnchor
    {
        internal readonly long Id;
        internal readonly double Z;
        internal readonly string Value;
        internal RiserNumberAnchor(long id,double z,string value){Id=id;Z=z;Value=value?.Trim();}
    }

    internal sealed class RiserNumberRequest
    {
        internal readonly int Id;
        internal readonly int? Existing;
        internal readonly double AnchorZ;
        internal RiserNumberRequest(int id,int? existing,double z){Id=id;Existing=existing;AnchorZ=z;}
    }

    internal static class RiserContinuityPolicy
    {
        internal static RiserNumberAnchor LowestAnchor(IEnumerable<RiserNumberAnchor> candidates)
            =>candidates.Where(a=>!string.IsNullOrWhiteSpace(a.Value)&&!double.IsNaN(a.Z)&&!double.IsInfinity(a.Z))
                .OrderBy(a=>a.Z).ThenBy(a=>a.Id).FirstOrDefault();

        internal static List<Tuple<long,long>> UniqueContinuations(IEnumerable<Tuple<long,long>> candidates)
        {
            var edges=candidates.Where(e=>e.Item1!=e.Item2).Distinct().ToList();
            var lower=edges.GroupBy(e=>e.Item1).ToDictionary(g=>g.Key,g=>g.Count());
            var upper=edges.GroupBy(e=>e.Item2).ToDictionary(g=>g.Key,g=>g.Count());
            return edges.Where(e=>lower[e.Item1]==1&&upper[e.Item2]==1)
                .OrderBy(e=>e.Item1).ThenBy(e=>e.Item2).ToList();
        }

        internal static Dictionary<int,int> AssignNumbers(IList<RiserNumberRequest> ordered,IEnumerable<int> reserved,int start,bool preserve)
        {
            var taken=new HashSet<int>(reserved.Where(x=>x>0));
            var output=new Dictionary<int,int>();
            long next=Math.Max(1,start);
            if(preserve)
            {
                // Respect the lowest numbered anchor first, not the order
                // of visible objects on the selected storey.
                long max=taken.Concat(ordered.Where(r=>r.Existing.HasValue).Select(r=>r.Existing.Value)).DefaultIfEmpty(0).Max();
                next=Math.Max(next,max+1);
                foreach(var r in ordered.OrderBy(x=>x.AnchorZ).ThenBy(x=>x.Id))
                    if(r.Existing.HasValue&&r.Existing.Value>0&&taken.Add(r.Existing.Value))
                        output.Add(r.Id,r.Existing.Value);
            }
            foreach(var r in ordered)
            {
                if(output.ContainsKey(r.Id))continue;
                while(next<=int.MaxValue&&taken.Contains((int)next))next++;
                if(next>int.MaxValue)throw new InvalidOperationException("Исчерпан диапазон номеров стояков.");
                int number=(int)next++;
                taken.Add(number);output.Add(r.Id,number);
            }
            return output;
        }
    }
}
