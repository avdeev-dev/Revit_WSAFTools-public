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
        // Detached runtime measurement, -1 for an unmeasured test snapshot.
        internal long ReadMilliseconds=-1, GraphMilliseconds=-1, GapMilliseconds=-1;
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
        internal static void Assign(NetworkSnapshot s, Action checkBudget = null)
        {
            // Each input node already owns a deduplicated directed set. Union
            // the observed undirected edges without building duplicate adjacency
            // HashSets for every node. Reciprocal observations count once.
            int count=s.Nodes.Count;
            var index=new Dictionary<long,int>(count);
            var parent=new int[count];
            var rank=new byte[count];
            var component=new int[count];
            for(int i=0;i<count;i++)
            {
                if((i&255)==0)checkBudget?.Invoke();
                index.Add(s.Nodes[i].Id,i);
                parent[i]=i;
            }
            int Find(int i)
            {
                while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}
                return i;
            }
            void Union(int first,int second)
            {
                int a=Find(first),b=Find(second);
                if(a==b)return;
                if(rank[a]<rank[b])parent[a]=b;
                else
                {
                    parent[b]=a;
                    if(rank[a]==rank[b])rank[a]++;
                }
            }

            s.OneSidedPairs.Clear();
            s.Groups=0;s.Edges=0;
            foreach(var n in s.Nodes){n.OneSided=0;n.Group=0;}
            int checks=0;
            for(int i=0;i<count;i++)
            {
                if((i&255)==0)checkBudget?.Invoke();
                var n=s.Nodes[i];
                foreach(long id in n.Links)
                {
                    if((++checks&4095)==0)checkBudget?.Invoke();
                    if(id==n.Id||!index.TryGetValue(id,out int peer))continue;
                    var other=s.Nodes[peer];
                    bool reciprocal=other.Links.Contains(n.Id);
                    if(reciprocal)
                    {
                        if(n.Id>id)continue; // reciprocal pair already counted from its lower ID
                    }
                    else
                    {
                        s.OneSidedPairs.Add(Tuple.Create(n.Id,id));
                        n.OneSided++;other.OneSided++;
                    }
                    checked{s.Edges++;}
                    Union(i,peer);
                }
            }
            s.OneSidedPairs.Sort((a,b)=>a.Item1!=b.Item1?a.Item1.CompareTo(b.Item1):a.Item2.CompareTo(b.Item2));
            // Preserve historic deterministic group numbers: first (smallest
            // element ID) encountered in each undirected component defines it.
            int ordered=0;
            foreach(var n in s.Nodes.OrderBy(n=>n.Id))
            {
                if((ordered++&255)==0)checkBudget?.Invoke();
                int root=Find(index[n.Id]);
                if(component[root]==0)component[root]=++s.Groups;
                n.Group=component[root];
            }
            checkBudget?.Invoke();
        }
    }
}
