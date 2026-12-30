using System;

namespace VKiPT.Utilities
{
    // Geometry policy detached from Revit. Every coordinate is in the host model, in feet.
    // The local line never uses the origin or altitude of the current Revit work plane.
    internal readonly struct DimensionVector
    {
        internal readonly double X,Y,Z;
        internal DimensionVector(double x,double y,double z){X=x;Y=y;Z=z;}
        public static DimensionVector operator +(DimensionVector a,DimensionVector b)=>new DimensionVector(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static DimensionVector operator -(DimensionVector a,DimensionVector b)=>new DimensionVector(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static DimensionVector operator *(DimensionVector a,double k)=>new DimensionVector(a.X*k,a.Y*k,a.Z*k);
        internal double Dot(DimensionVector b)=>X*b.X+Y*b.Y+Z*b.Z;
        internal DimensionVector Cross(DimensionVector b)=>new DimensionVector(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
        internal double Length=>Math.Sqrt(Dot(this));
        internal bool Finite=>MeasurementDimensionPolicy.Finite(X)&&MeasurementDimensionPolicy.Finite(Y)&&MeasurementDimensionPolicy.Finite(Z);
        internal DimensionVector Unit()=>Finite&&Length>1e-10?this*(1/Length):default;
    }
    internal readonly struct MeasurementLocalDimensionPlacement
    {
        internal readonly DimensionVector A,B,Axis;
        internal readonly double Value,Offset;
        internal MeasurementLocalDimensionPlacement(DimensionVector a,DimensionVector b,DimensionVector axis,double value,double offset)
        {A=a;B=b;Axis=axis;Value=value;Offset=offset;}
    }
    internal enum DimensionReferenceKind { Unknown, Plane, LinearEdge, Point }
    internal static class MeasurementDimensionPolicy
    {
        internal const double DirectionTolerance=1e-6;
        internal const double FeetPerMm=1/304.8;
        internal static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
        static readonly DimensionVector Z=new DimensionVector(0,0,1);
        static DimensionVector XY(DimensionVector v)=>new DimensionVector(v.X,v.Y,0);
        internal static bool MatchesDirection(DimensionVector axis,bool vertical)
        {
            axis=axis.Unit();
            return axis.Length>.9&&(vertical?axis.Cross(Z).Length<DirectionTolerance:Math.Abs(axis.Z)<DirectionTolerance);
        }
        // Only actual parallel planar faces or actual parallel straight edges.
        // For edges, the perpendicular separation must match the requested axis.
        internal static bool TryNativeAxis(DimensionReferenceKind aKind,DimensionReferenceKind bKind,
            DimensionVector a,DimensionVector b,DimensionVector dirA,DimensionVector dirB,bool vertical,out DimensionVector axis)
        {
            axis=default;
            if(aKind==DimensionReferenceKind.Unknown||aKind!=bKind||!a.Finite||!b.Finite)return false;
            if(aKind==DimensionReferenceKind.Point)
            {
                var delta=b-a;
                if(delta.Length<.1*FeetPerMm||!MatchesDirection(delta,vertical))return false;
                axis=delta.Unit();
                return true;
            }
            dirA=dirA.Unit();dirB=dirB.Unit();
            if(dirA.Length<.9||dirB.Length<.9||dirA.Cross(dirB).Length>DirectionTolerance)return false;
            var diff=b-a;
            var candidate=aKind==DimensionReferenceKind.Plane?dirA:diff-dirA*diff.Dot(dirA);
            if(candidate.Length<.1*FeetPerMm||!MatchesDirection(candidate,vertical))return false;
            axis=vertical?Z:XY(candidate).Unit();
            if(Math.Abs(diff.Dot(axis))<.1*FeetPerMm)return false;
            if(aKind==DimensionReferenceKind.LinearEdge&&Math.Abs(dirA.Dot(axis))>DirectionTolerance)return false;
            if(diff.Dot(axis)<0)axis=axis*(-1);
            return true;
        }
        internal static MeasurementLocalDimensionPlacement Place(DimensionVector a,DimensionVector b,DimensionVector cameraRight,bool vertical,DimensionVector? exactAxis=null)
        {
            if(!a.Finite||!b.Finite)throw new ArgumentException("Некорректные точки размера.");
            var d=b-a;
            if(!d.Finite||!Finite(d.Length))throw new ArgumentException("Расстояние вне диапазона.");
            var direction=exactAxis??(vertical?Z:XY(d).Unit());
            if(direction.Length<.9)direction=vertical?Z:new DimensionVector(1,0,0);
            direction=direction.Unit();
            if(d.Dot(direction)<0)direction=direction*(-1);
            if(!MatchesDirection(direction,vertical))throw new ArgumentException("Неверное направление размера.");
            double value=Math.Abs(d.Dot(direction));
            // Keep the entire size next to the selected points. Use a bounded
            // model-space offset of 100–250 mm rather than an arbitrary level.
            double offset=Math.Min(250*FeetPerMm,Math.Max(100*FeetPerMm,value*.07));
            var side=vertical?XY(cameraRight).Unit():Z.Cross(direction).Unit();
            if(side.Length<.9)side=new DimensionVector(1,0,0);
            if(!vertical&&side.Dot(cameraRight)<0)side=side*(-1);
            // Anchor to the first actual pick (not a distant midpoint in the
            // unused component). The second witness reaches the second pick.
            // Difference calculated locally to avoid cancellation at shared coordinates.
            var start=a+side*offset;
            return new MeasurementLocalDimensionPlacement(start,start+direction*value,direction,value,offset);
        }
        internal static bool ConfirmPlacement(MeasurementLocalDimensionPlacement desired,DimensionVector actualOrigin,
            DimensionVector actualLineOrigin,DimensionVector actualDirection,double actualValue)
        {
            if(!actualOrigin.Finite||!actualLineOrigin.Finite||!actualDirection.Finite||!Finite(actualValue)||actualValue<0)return false;
            var unit=actualDirection.Unit();
            if(unit.Length<.9||unit.Cross(desired.Axis).Length>DirectionTolerance)return false;
            if(Math.Abs(actualValue-desired.Value)>Math.Max(1*FeetPerMm,desired.Value*1e-6))return false;
            // Dimension.Curve may be unbounded. Verify its infinite line AND
            // the actual dimension origin: a bad far-away working plane must roll back.
            var center=desired.A+(desired.B-desired.A)*.5;
            var fromLine=center-actualLineOrigin;
            if(fromLine.Cross(unit).Length>2*FeetPerMm)return false;
            return (center-actualOrigin).Length<=Math.Max(25*FeetPerMm,desired.Value*1e-5);
        }
    }
}
