using System;
using System.Collections.Generic;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;

namespace VKiPT.Utilities.Shared
{
    // Detached view-plane profiles, not 3D minimum distances. A straight
    // element's projected lateral envelope is finite at both axis endpoints.
    internal static class PipeGapProjection
    {
        internal readonly struct Profile
        {
            internal readonly G.Segment Axis;
            internal readonly double HalfWidth;
            internal readonly long Link;
            internal Profile(G.Segment axis,double halfWidth,long link=0)
            {Axis=axis;HalfWidth=halfWidth;Link=link;}
            internal bool Valid=>Axis.Valid&&G.Finite(HalfWidth)&&HalfWidth>0;
            internal Profile Shift(G.Point d)=>new Profile(Axis.Shift(d),HalfWidth,Link);
        }
        internal readonly struct Gap
        {
            internal readonly G.Point A,B;
            internal readonly double Distance;
            internal readonly long Id,Link;
            internal Gap(G.Point a,G.Point b,double distance,Profile p)
            {A=a;B=b;Distance=distance;Id=p.Axis.Id;Link=p.Link;}
        }
        static bool Clip(double origin,double direction,double min,double max,ref double lo,ref double hi)
        {
            if(Math.Abs(direction)<1e-10)return origin>=min-1e-9&&origin<=max+1e-9;
            double a=(min-origin)/direction,b=(max-origin)/direction;
            lo=Math.Max(lo,Math.Min(a,b));hi=Math.Min(hi,Math.Max(a,b));
            return lo<=hi+1e-9;
        }
        // Ray along normal to the moved element. Every target is its finite
        // projected band, including skew and crossing runs. Select one
        // closest visible surface on each side at the mouse station.
        internal static Gap[] Nearest(Profile moving,IList<Profile> others,G.Point cursor,double maximum,bool axisOnly)
        {
            if(!moving.Valid||others==null||!cursor.Valid||!G.Finite(maximum)||maximum<=0)return Array.Empty<Gap>();
            var u=moving.Axis.Direction;var n=new G.Point(-u.Y,u.X);
            var station=moving.Axis.A+u*Math.Max(0,Math.Min((moving.Axis.B-moving.Axis.A).Length,(cursor-moving.Axis.A).Dot(u)));
            var result=new List<Gap>(2);
            foreach(int sign in new[]{-1,1})
            {
                var ray=n*sign;double offset=axisOnly?0:moving.HalfWidth;
                var start=station+ray*offset;
                bool found=false;Gap best=default(Gap);
                foreach(var target in others)
                {
                    if(!target.Valid||target.Axis.Id==moving.Axis.Id&&target.Link==moving.Link)continue;
                    var tangent=target.Axis.Direction;var normal=new G.Point(-tangent.Y,tangent.X);
                    var rel=station-target.Axis.A;
                    double lo=double.NegativeInfinity,hi=double.PositiveInfinity,width=axisOnly?0:target.HalfWidth;
                    if(!Clip(rel.Dot(tangent),ray.Dot(tangent),0,(target.Axis.B-target.Axis.A).Length,ref lo,ref hi)||
                       !Clip(rel.Dot(normal),ray.Dot(normal),-width,width,ref lo,ref hi))continue;
                    // If the target does not enter this half-ray, ignore it.
                    // An overlap with the moved lateral envelope is zero projected clearance.
                    if(hi<0||!G.Finite(lo)||!G.Finite(hi))continue;
                    double gap=Math.Max(0,lo-offset);
                    if(!G.Finite(gap)||gap>maximum||found&&(gap>best.Distance||
                        gap==best.Distance&&(target.Link>best.Link||target.Link==best.Link&&target.Axis.Id>=best.Id)))continue;
                    var end=start+ray*gap;
                    found=true;best=new Gap(start,end,gap,target);
                }
                if(found)result.Add(best);
            }
            return result.ToArray();
        }
    }
}
