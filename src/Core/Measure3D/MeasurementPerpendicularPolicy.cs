using System;
using System.Collections.Generic;

namespace VKiPT.Utilities
{
    internal readonly struct MeasurementLockedHit
    {
        internal readonly MeasurePoint Point;
        internal readonly bool Inside;
        internal MeasurementLockedHit(MeasurePoint point,bool inside){Point=point;Inside=inside;}
    }

    internal readonly struct MeasurementSurfaceCandidate
    {
        internal readonly MeasurePoint Point,Direction;
        internal readonly bool Face,Planar;
        internal MeasurementSurfaceCandidate(MeasurePoint point,MeasurePoint direction,bool face,bool planar)
        {Point=point;Direction=direction;Face=face;Planar=planar;}
    }
    internal enum MeasurementSurfaceStatus { Confirmed, Missing, Ambiguous }

    internal enum MeasurementPerpendicularStatus { Confirmed, Invalid, OutsideTarget, NotPerpendicular, WrongDirection }

    // The target's exact finite-geometry membership is obtained from Revit,
    // never from a bounding box. This detached policy verifies the resulting
    // segment against its actual normal (face) or tangent (edge/curve).
    internal static class MeasurementPerpendicularPolicy
    {
        const double ContactFeet=.0001/MeasurementMath.FeetToMm;
        const double LinearTolerance=.1/MeasurementMath.FeetToMm;
        const double AngularTolerance=.0001;
        static MeasurePoint Difference(MeasurePoint a,MeasurePoint b)=>new MeasurePoint(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        static double Length(MeasurePoint a)=>MeasurementMath.Distance(new MeasurePoint(0,0,0),a).Spatial;
        static MeasurePoint Unit(MeasurePoint p)
        {
            double length=Length(p);
            if(length<1e-12)return new MeasurePoint(0,0,0);
            return new MeasurePoint(p.X/length,p.Y/length,p.Z/length);
        }
        static double Dot(MeasurePoint a,MeasurePoint b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        static MeasurePoint Cross(MeasurePoint a,MeasurePoint b)=>new MeasurePoint(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        static bool DirectionMatches(MeasurePoint unit,double magnitude,MeasurementDirection direction)
        {
            double residual;
            switch(direction)
            {
                case MeasurementDirection.Auto:return true;
                case MeasurementDirection.Horizontal:residual=Math.Abs(unit.Z);break;
                case MeasurementDirection.Vertical:residual=Length(new MeasurePoint(unit.X,unit.Y,0));break;
                case MeasurementDirection.X:residual=Length(new MeasurePoint(0,unit.Y,unit.Z));break;
                case MeasurementDirection.Y:residual=Length(new MeasurePoint(unit.X,0,unit.Z));break;
                default:return false;
            }
            return residual<=AngularTolerance&&residual*magnitude<=LinearTolerance;
        }
        static MeasurePoint Along(MeasurePoint origin,MeasurePoint unit,double t)
            =>new MeasurePoint(origin.X+unit.X*t,origin.Y+unit.Y*t,origin.Z+unit.Z*t);

        internal const double ClickTolerance=3.0/MeasurementMath.FeetToMm;

        // Native adapter supplies only verified finite near-click geometry.
        // Select closest evidence; within 0.1mm ties require equivalent
        // coplanar faces. Edge/corner ambiguity is never guessed.
        internal static MeasurementSurfaceStatus ChooseNearSurface(MeasurePoint click,IList<MeasurementSurfaceCandidate> candidates,
            out List<int> indices)
        {
            indices=new List<int>();
            if(!click.Finite||candidates==null||candidates.Count>128)return MeasurementSurfaceStatus.Missing;
            double best=double.PositiveInfinity;
            try
            {
                for(int i=0;i<candidates.Count;i++)
                {
                    var c=candidates[i];
                    if(!c.Point.Finite||!c.Direction.Finite||Length(c.Direction)<1e-12)continue;
                    double d=Length(Difference(c.Point,click));
                    if(d<=ClickTolerance&&d<best)best=d;
                }
                if(double.IsInfinity(best))return MeasurementSurfaceStatus.Missing;
                for(int i=0;i<candidates.Count;i++)
                {
                    var c=candidates[i];
                    if(!c.Point.Finite||!c.Direction.Finite||Length(c.Direction)<1e-12)continue;
                    double d=Length(Difference(c.Point,click));
                    if(d<=ClickTolerance&&d<=best+LinearTolerance)indices.Add(i);
                }
                if(indices.Count>1)
                {
                    var first=candidates[indices[0]];var n=Unit(first.Direction);
                    foreach(var i in indices)
                    {
                        var c=candidates[i];var unit=Unit(c.Direction);
                        if(!first.Face||!first.Planar||!c.Face||!c.Planar||Length(Cross(n,unit))>AngularTolerance||
                            Math.Abs(Dot(Difference(c.Point,first.Point),n))>LinearTolerance)
                        {indices.Clear();return MeasurementSurfaceStatus.Ambiguous;}
                    }
                }
                return indices.Count>0?MeasurementSurfaceStatus.Confirmed:MeasurementSurfaceStatus.Missing;
            }
            catch(ArgumentException){indices.Clear();return MeasurementSurfaceStatus.Missing;}
        }

        // Local station on the actual cylindrical axis. A search seed
        // only; the native face intersections provide both endpoints.
        internal static bool TryAxisSeed(MeasurePoint click,MeasurePoint axisOrigin,MeasurePoint axisDirection,out MeasurePoint seed)
        {
            seed=default;
            if(!click.Finite||!axisOrigin.Finite||!axisDirection.Finite)return false;
            try
            {
                var unit=Unit(axisDirection);if(Length(unit)<.9)return false;
                seed=Along(axisOrigin,unit,Dot(Difference(click,axisOrigin),unit));
                return seed.Finite;
            }
            catch(ArgumentException){return false;}
        }

        // A straight MEPCurve station must lie within its actual finite
        // centerline. This is a query seed, not a dimension endpoint.
        internal static bool TrySegmentSeed(MeasurePoint click,MeasurePoint a,MeasurePoint b,out MeasurePoint seed)
        {
            seed=default;
            if(!click.Finite||!a.Finite||!b.Finite)return false;
            try
            {
                var delta=Difference(b,a);double length=Length(delta);
                if(length<1e-12)return false;
                var unit=Unit(delta);double t=Dot(Difference(click,a),unit);
                if(t< -LinearTolerance||t>length+LinearTolerance)return false;
                seed=Along(a,unit,Math.Max(0,Math.Min(length,t)));
                return seed.Finite;
            }
            catch(ArgumentException){return false;}
        }

        // These extents only bound the native intersection query. They never
        // supply a measured hit: only actual finite-geometry intersections do.
        internal static bool TryBoundedAxis(MeasurePoint first,MeasurePoint normal,IEnumerable<MeasurePoint> extentCorners,
            double margin,out MeasurePoint start,out MeasurePoint end)
        {
            start=end=default;
            if(!first.Finite||!normal.Finite||extentCorners==null||!MeasurementMath.Finite(margin)||margin<=0)return false;
            try
            {
                var unit=Unit(normal);if(Length(unit)<.9)return false;
                double min=double.PositiveInfinity,max=double.NegativeInfinity;
                int count=0;
                foreach(var corner in extentCorners)
                {
                    if(!corner.Finite||++count>8)return false;
                    double t=Dot(Difference(corner,first),unit);
                    if(!MeasurementMath.Finite(t))return false;
                    min=Math.Min(min,t);max=Math.Max(max,t);
                }
                if(count!=8)return false;
                start=Along(first,unit,min-margin);end=Along(first,unit,max+margin);
                return start.Finite&&end.Finite&&Length(Difference(end,start))>0;
            }
            catch(ArgumentException){return false;}
        }

        // Lock the normal of the FIRST face. Both signs are valid normal
        // directions; the second click indicates the intended side and,
        // among genuine hits, the nearest intersection. Equal scores are
        // resolved by nearest start, then positive normal, then coordinates.
        internal static MeasurementPerpendicularStatus ChooseLockedHit(MeasurePoint first,MeasurePoint normal,
            MeasurePoint click,IEnumerable<MeasurementLockedHit> hits,MeasurementDirection direction,out MeasurePoint foot,out double magnitude,bool nearestOrigin=false)
        {
            foot=default;magnitude=0;
            if(!first.Finite||!normal.Finite||!click.Finite||hits==null||direction==MeasurementDirection.Spatial)
                return MeasurementPerpendicularStatus.Invalid;
            try
            {
                var unit=Unit(normal);if(Length(unit)<.9)return MeasurementPerpendicularStatus.Invalid;
                if(!DirectionMatches(unit,0,direction))return MeasurementPerpendicularStatus.WrongDirection;
                double guide=Dot(Difference(click,first),unit);
                double bestDistance=double.PositiveInfinity,bestT=0;bool found=false;
                MeasurementPerpendicularStatus failure=MeasurementPerpendicularStatus.OutsideTarget;
                foreach(var candidate in hits)
                {
                    var p=candidate.Point;
                    var status=Validate(first,p,normal,true,candidate.Inside,direction,out var d);
                    if(status!=MeasurementPerpendicularStatus.Confirmed)
                    {
                        if(status==MeasurementPerpendicularStatus.WrongDirection||status==MeasurementPerpendicularStatus.NotPerpendicular)
                            failure=status;
                        continue;
                    }
                    double t=Dot(Difference(p,first),unit);
                    if((guide>LinearTolerance&&t< -LinearTolerance)||(guide< -LinearTolerance&&t>LinearTolerance))continue;
                    double distance=nearestOrigin?d:Length(Difference(p,click));
                    bool better=!found||distance<bestDistance-1e-10;
                    if(!better&&Math.Abs(distance-bestDistance)<=1e-10)
                    {
                        if(d<magnitude-1e-10)better=true;
                        else if(Math.Abs(d-magnitude)<=1e-10)
                        {
                            if(t>bestT+1e-10)better=true;
                            else if(Math.Abs(t-bestT)<=1e-10)
                                better=p.X<foot.X||(p.X==foot.X&&(p.Y<foot.Y||(p.Y==foot.Y&&p.Z<foot.Z)));
                        }
                    }
                    if(better){found=true;foot=p;magnitude=d;bestDistance=distance;bestT=t;}
                }
                return found?MeasurementPerpendicularStatus.Confirmed:failure;
            }
            catch(ArgumentException){foot=default;magnitude=0;return MeasurementPerpendicularStatus.Invalid;}
        }

        internal static MeasurementPerpendicularStatus Validate(MeasurePoint first,MeasurePoint foot,
            MeasurePoint normalOrTangent,bool face,bool inside,MeasurementDirection direction,out double magnitude)
        {
            magnitude=0;
            if(!first.Finite||!foot.Finite||!normalOrTangent.Finite||direction==MeasurementDirection.Spatial)
                return MeasurementPerpendicularStatus.Invalid;
            if(!inside)return MeasurementPerpendicularStatus.OutsideTarget;
            try
            {
                var geometryDirection=Unit(normalOrTangent);
                if(Length(geometryDirection)<.9)return MeasurementPerpendicularStatus.Invalid;
                var delta=Difference(foot,first);var distance=Length(delta);
                if(distance<=ContactFeet)
                {
                    if(direction!=MeasurementDirection.Auto&&(!face||!DirectionMatches(geometryDirection,0,direction)))
                        return MeasurementPerpendicularStatus.WrongDirection;
                    magnitude=distance;return MeasurementPerpendicularStatus.Confirmed;
                }
                var unit=Unit(delta);
                double residual=face?Length(Cross(unit,geometryDirection)):Math.Abs(Dot(unit,geometryDirection));
                if(residual>AngularTolerance||residual*distance>LinearTolerance)
                    return MeasurementPerpendicularStatus.NotPerpendicular;
                if(!DirectionMatches(unit,distance,direction))
                    return MeasurementPerpendicularStatus.WrongDirection;
                magnitude=distance;return MeasurementPerpendicularStatus.Confirmed;
            }
            catch(ArgumentException){return MeasurementPerpendicularStatus.Invalid;}
        }
    }
}
