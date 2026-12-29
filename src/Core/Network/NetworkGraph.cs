using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Network
{
    internal sealed class NetworkNode
    {
        public long Id;
        public string Category = "", Name = "";
        public int Ports, Open, Boundary, Unknown, Group, OneSided;
        public readonly HashSet<long> Links = new HashSet<long>();
        public bool Observation => Open > 0 || Unknown > 0 || Ports == 0 || OneSided > 0;
    }

    internal sealed class NetworkSnapshot
    {
        public string Scope = "";
        public readonly List<NetworkNode> Nodes = new List<NetworkNode>();
        public readonly List<NetworkNote> Notes = new List<NetworkNote>();
        public int Groups, Edges;
        public readonly List<Tuple<long,long>> OneSidedPairs=new List<Tuple<long,long>>();
        internal readonly List<GapEnd> GapEnds = new List<GapEnd>();
        internal int GapExcluded;
        internal GapResult Gaps;
        public bool Incomplete => Nodes.Any(n => n.Unknown > 0 || n.Ports == 0);
        // Retain historical undirected grouping, but do not claim a one-sided
        // connector observation is proof of reciprocal element connectivity.
        public bool Provisional=>Incomplete||OneSidedPairs.Count>0;
    }

    internal sealed class NetworkNote
    {
        public long Id;
        public string State, Detail;
        public double? X, Y, Z;
    }

    // Undirected element adjacency, not a hydraulic graph. No Revit API.
    internal static class NetworkGraph
    {
        internal static void Assign(NetworkSnapshot s)
        {
            var nodes = s.Nodes.ToDictionary(n => n.Id);
            var adjacency = nodes.Keys.ToDictionary(id => id, id => new HashSet<long>());
            s.OneSidedPairs.Clear();
            foreach(var n in s.Nodes)n.OneSided=0;
            foreach (var n in s.Nodes)
            {
                n.Group = 0;
                foreach (long id in n.Links)
                {
                    if (id == n.Id || !nodes.ContainsKey(id)) continue;
                    adjacency[n.Id].Add(id);
                    adjacency[id].Add(n.Id);
                    if(!nodes[id].Links.Contains(n.Id))
                    {
                        s.OneSidedPairs.Add(Tuple.Create(n.Id,id));
                        n.OneSided++;nodes[id].OneSided++;
                    }
                }
            }
            s.OneSidedPairs.Sort((a,b)=>a.Item1!=b.Item1?a.Item1.CompareTo(b.Item1):a.Item2.CompareTo(b.Item2));
            s.Groups = 0;
            s.Edges = adjacency.Values.Sum(a => a.Count) / 2;
            var q = new Queue<long>();
            foreach (var root in s.Nodes.OrderBy(n => n.Id))
            {
                if (root.Group != 0) continue;
                root.Group = ++s.Groups;
                q.Enqueue(root.Id);
                while (q.Count > 0)
                    foreach (long next in adjacency[q.Dequeue()])
                    {
                        if (nodes[next].Group != 0) continue;
                        nodes[next].Group = root.Group;
                        q.Enqueue(next);
                    }
            }
        }
    }
}
