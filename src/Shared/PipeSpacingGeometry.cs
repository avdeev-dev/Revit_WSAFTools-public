using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Shared
{
    internal static class PipeSpacingGeometry
    {
        internal struct Point
        {
            internal readonly double X,Y;
            internal Point(double x,double y){X=x;Y=y;}
            internal double Dot(Point b)=>X*b.X+Y*b.Y;
            internal double Length=>Math.Sqrt(Dot(this));
            internal bool Valid=>Finite(X)&&Finite(Y);
            public static Point operator +(Point a,Point b)=>new Point(a.X+b.X,a.Y+b.Y);
            public static Point operator -(Point a,Point b)=>new Point(a.X-b.X,a.Y-b.Y);
            public static Point operator *(Point a,double t)=>new Point(a.X*t,a.Y*t);
        }
        internal struct Segment
        {
            internal readonly long Id;
            internal readonly Point A,B;
            internal Segment(long id,Point a,Point b){Id=id;A=a;B=b;}
            internal Point Mid=>(A+B)*0.5;
            internal bool Valid=>A.Valid&&B.Valid&&(B-A).Length>1e-8&&Finite((B-A).Length);
            internal Point Direction=>(B-A)*(1/(B-A).Length);
            internal Segment Shift(Point d)=>new Segment(Id,A+d,B+d);
        }
        internal struct Move
        {
            internal long Id;
            internal double Offset,Target;
        }
        internal struct Measurement
        {
            internal long Id;
            internal Point A,B;
            internal double Distance;
        }
        internal static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        internal static Point Normal(Segment s)
        {
            if(!s.Valid)throw new ArgumentException("Неверная ось трубы.");
            var d=s.Direction;var n=new Point(-d.Y,d.X);
            // Increasing coordinate: to screen right; for a horizontal axis, downward.
            if(n.X < -1e-9 || (Math.Abs(n.X)<=1e-9&&n.Y>0))n=n*(-1);
            return n;
        }
        internal static bool Parallel(Segment a,Segment b)
        {
            if(!a.Valid||!b.Valid)return false;
            var u=a.Direction;var v=b.Direction;
            return Math.Abs(u.X*v.Y-u.Y*v.X)<=1e-6;
        }
        internal static List<Move> Plan(IList<Segment> pipes,double gap,out Point normal)
        {
            if(pipes==null||pipes.Count<2||pipes.Count>200||!Finite(gap)||gap<=0)
                throw new ArgumentException("Выберите от 2 до 200 труб и положительный зазор.");
            var first=pipes[0];
            if(pipes.Any(p=>!Parallel(first,p))||pipes.Select(p=>p.Id).Distinct().Count()!=pipes.Count)
                throw new ArgumentException("Нужны разные прямые параллельные трубы.");
            var n=Normal(first);normal=n;
            var ordered=pipes.Select(p=>new{p.Id,Offset=p.Mid.Dot(n)}).OrderBy(p=>p.Offset).ThenBy(p=>p.Id).ToArray();
            double start=ordered[0].Offset;
            return ordered.Select((p,i)=>new Move{Id=p.Id,Offset=start+i*gap-p.Offset,Target=start+i*gap}).ToList();
        }
        internal static double DistanceToSegment(Point p,Segment s,out double fraction)
        {
            var v=s.B-s.A;
            fraction=s.Valid?Math.Max(0,Math.Min(1,(p-s.A).Dot(v)/v.Dot(v))):0;
            return (p-(s.A+v*fraction)).Length;
        }
        internal static bool Nearest(Segment moving,IList<Segment> others,Point pointer,double max,out Measurement m)
        {
            m=default(Measurement);
            if(!moving.Valid||!pointer.Valid||!Finite(max)||max<=0)return false;
            var u=moving.Direction;var n=Normal(moving);
            double off=moving.Mid.Dot(n),a0=Math.Min(moving.A.Dot(u),moving.B.Dot(u)),a1=Math.Max(moving.A.Dot(u),moving.B.Dot(u));
            double best=max;bool found=false;
            foreach(var p in others)
            {
                if(p.Id==moving.Id||!Parallel(moving,p))continue;
                double b0=Math.Min(p.A.Dot(u),p.B.Dot(u)),b1=Math.Max(p.A.Dot(u),p.B.Dot(u));
                double lo=Math.Max(a0,b0),hi=Math.Min(a1,b1);
                if(hi-lo<=1e-8)continue;
                double other=p.Mid.Dot(n),d=Math.Abs(other-off);
                if(d>best||found&&d==best&&p.Id>=m.Id)continue;
                double t=Math.Max(lo,Math.Min(hi,pointer.Dot(u)));
                m=new Measurement{Id=p.Id,A=u*t+n*off,B=u*t+n*other,Distance=d};best=d;found=true;
            }
            return found;
        }
    }
}
