using System;

namespace VKiPT.Utilities
{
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
