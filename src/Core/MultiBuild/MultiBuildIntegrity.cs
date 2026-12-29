using System;
using System.Collections.Generic;
using System.Linq;
using P=VKiPT.Utilities.MultiBuildGeometry.Point;

namespace VKiPT.Utilities
{
    // Detached topology and geometric postconditions; no Revit references.
    internal static class MultiBuildIntegrity
    {
        internal struct PortLink : IEquatable<PortLink>
        {
            internal readonly long Owner,Peer;
            internal readonly int Port,PeerPort;
            internal PortLink(long owner,int port,long peer,int peerPort)
            {Owner=owner;Port=port;Peer=peer;PeerPort=peerPort;}
            internal PortLink Reverse=>new PortLink(Peer,PeerPort,Owner,Port);
            public bool Equals(PortLink b)=>Owner==b.Owner&&Port==b.Port&&Peer==b.Peer&&PeerPort==b.PeerPort;
            public override bool Equals(object obj)=>obj is PortLink b&&Equals(b);
            public override int GetHashCode()=>unchecked(Owner.GetHashCode()*397^Port*31^Peer.GetHashCode()*17^PeerPort);
        }
        // A successful graph search alone allows an unexpected branch or cycle.
        // Require an exact acyclic serial chain: each internal fitting/vertical
        // segment has two distinct physical links; both open ends have degree 1.
        internal static bool IsSimplePath(IEnumerable<long> pieces,long first,long last,IEnumerable<PortLink> physical)
        {
            var ids=new HashSet<long>(pieces);
            if(first==last||ids.Count<2||!ids.Contains(first)||!ids.Contains(last))return false;
            var links=new HashSet<PortLink>(physical);
            if(links.Count!=2*(ids.Count-1)||links.Any(x=>x.Owner==x.Peer||!ids.Contains(x.Owner)||!ids.Contains(x.Peer)||!links.Contains(x.Reverse)))return false;
            foreach(var id in ids)
            {
                var outgoing=links.Where(x=>x.Owner==id).ToArray();
                int degree=id==first||id==last?1:2;
                if(outgoing.Length!=degree||outgoing.Select(x=>x.Port).Distinct().Count()!=degree||outgoing.Select(x=>x.Peer).Distinct().Count()!=degree)return false;
            }
            var seen=new HashSet<long>();var queue=new Queue<long>();queue.Enqueue(first);
            while(queue.Count>0)
            {
                long id=queue.Dequeue();if(!seen.Add(id))continue;
                foreach(var e in links.Where(x=>x.Owner==id))queue.Enqueue(e.Peer);
            }
            return seen.Count==ids.Count;
        }
        static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        static double Dot(P a,P b)=>a.X*b.X+a.Y*b.Y;
        internal static double Slope(P from,P to)
        {
            var d=to-from;double len=d.PlanLength;
            return !Finite(len)||len<=1e-10?double.NaN:d.Z/len;
        }
        internal static bool MatchesIndividualSlope(P a,P b,P forward,double expected,double slopeTolerance=0.0001)
        {
            var axis=b-a;double len=axis.PlanLength;double toLen=forward.PlanLength;
            double dot=Dot(axis,forward);
            if(!Finite(len)||!Finite(toLen)||len<=1e-10||toLen<=1e-10||!Finite(dot)||Math.Abs(dot)/(len*toLen)<0.999999)return false;
            if(dot<0)axis=axis*(-1);
            double actual=Slope(new P(),axis);
            return Finite(expected)&&Finite(actual)&&Finite(slopeTolerance)&&slopeTolerance>=0&&Math.Abs(actual-expected)<=slopeTolerance;
        }
        internal static bool MatchesOffset(P a,P b,P leadStart,P leadEnd,double offset,double tolerance)
        {
            var d=leadEnd-leadStart;double len=d.PlanLength;
            if(!Finite(len)||len<=1e-10||!Finite(offset)||!Finite(tolerance)||tolerance<0)return false;
            var normal=new P(-d.Y/len,d.X/len);
            var follower=b-a;double followerLen=follower.PlanLength;
            if(!Finite(followerLen)||followerLen<=1e-10||Math.Abs(Dot(d,follower))/(len*followerLen)<0.999999)return false;
            return Math.Abs(Dot(a-leadStart,normal)-offset)<=tolerance&&Math.Abs(Dot(b-leadStart,normal)-offset)<=tolerance;
        }
        internal static bool SameUnorientedSegment(P a,P b,P oldA,P oldB,double tolerance)
            =>((a-oldA).Length<=tolerance&&(b-oldB).Length<=tolerance)||((a-oldB).Length<=tolerance&&(b-oldA).Length<=tolerance);
    }
}
