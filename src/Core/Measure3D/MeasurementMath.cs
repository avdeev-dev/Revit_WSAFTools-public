using System;
using System.Globalization;

namespace VKiPT.Utilities
{
    // Detached coordinates in Revit internal length units (feet). No geometry
    // API objects cross into these computations or the WPF result model.
    internal readonly struct MeasurePoint
    {
        internal readonly double X,Y,Z;
        internal MeasurePoint(double x,double y,double z){X=x;Y=y;Z=z;}
        internal bool Finite=>MeasurementMath.Finite(X)&&MeasurementMath.Finite(Y)&&MeasurementMath.Finite(Z);
    }
    internal readonly struct MeasureDistance
    {
        internal readonly double Dx,Dy,Dz,Horizontal,Spatial;
        internal MeasureDistance(double dx,double dy,double dz,double horizontal,double spatial){Dx=dx;Dy=dy;Dz=dz;Horizontal=horizontal;Spatial=spatial;}
    }
    internal enum MeasurementDirection { Auto, Horizontal, Vertical, Spatial, X, Y }
    internal readonly struct MeasureProjection
    {
        internal readonly MeasurementDirection Direction;
        internal readonly MeasurePoint ProjectedEnd;
        internal readonly double Magnitude;
        internal MeasureProjection(MeasurementDirection direction,MeasurePoint end,double magnitude)
        {Direction=direction;ProjectedEnd=end;Magnitude=magnitude;}
    }
    internal sealed class MeasureBounds
    {
        internal int Count{get;private set;}
        internal MeasurePoint Min{get;private set;}
        internal MeasurePoint Max{get;private set;}
        internal void Add(MeasurePoint p)
        {
            if(!p.Finite)throw new InvalidOperationException("Некорректная геометрическая точка.");
            if(Count==0){Min=Max=p;}
            else{Min=new MeasurePoint(Math.Min(Min.X,p.X),Math.Min(Min.Y,p.Y),Math.Min(Min.Z,p.Z));Max=new MeasurePoint(Math.Max(Max.X,p.X),Math.Max(Max.Y,p.Y),Math.Max(Max.Z,p.Z));}
            Count++;
        }
        internal MeasureDistance Extents=>Count==0?throw new InvalidOperationException("Пустая геометрия."):MeasurementMath.Distance(Min,Max);
    }
    internal static class MeasurementMath
    {
        internal const double FeetToMm=304.8;
        internal static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        static double Length(double x,double y,double z)
        {
            double largest=Math.Max(Math.Abs(x),Math.Max(Math.Abs(y),Math.Abs(z)));
            if(largest==0)return 0;
            return largest*Math.Sqrt(Math.Pow(x/largest,2)+Math.Pow(y/largest,2)+Math.Pow(z/largest,2));
        }
        internal static MeasureDistance Distance(MeasurePoint a,MeasurePoint b)
        {
            if(!a.Finite||!b.Finite)throw new ArgumentException("Точка измерения не имеет конечных координат.");
            double dx=b.X-a.X,dy=b.Y-a.Y,dz=b.Z-a.Z;
            double horizontal=Length(dx,dy,0),spatial=Length(dx,dy,dz);
            if(!Finite(dx)||!Finite(dy)||!Finite(dz)||!Finite(horizontal)||!Finite(spatial))throw new ArgumentException("Расстояние вне допустимого диапазона.");
            return new MeasureDistance(dx,dy,dz,horizontal,spatial);
        }
        // A horizontal resultant sqrt(dx²+dy²) is not an orthogonal
        // model-axis dimension. Auto now snaps to exactly one X/Y/Z axis.
        // Ties are deterministic X, then Y, then Z. Horizontal picks X or Y.
        internal static MeasureProjection Project(MeasurePoint a,MeasurePoint b,MeasurementDirection direction)
        {
            var d=Distance(a,b);
            var horizontal=Math.Abs(d.Dx)>=Math.Abs(d.Dy)?MeasurementDirection.X:MeasurementDirection.Y;
            if(direction==MeasurementDirection.Auto)
                direction=Math.Abs(d.Dz)>Math.Max(Math.Abs(d.Dx),Math.Abs(d.Dy))?MeasurementDirection.Vertical:horizontal;
            else if(direction==MeasurementDirection.Horizontal)direction=horizontal;
            switch(direction)
            {
                case MeasurementDirection.X:return new MeasureProjection(direction,new MeasurePoint(b.X,a.Y,a.Z),Math.Abs(d.Dx));
                case MeasurementDirection.Y:return new MeasureProjection(direction,new MeasurePoint(a.X,b.Y,a.Z),Math.Abs(d.Dy));
                case MeasurementDirection.Vertical:return new MeasureProjection(direction,new MeasurePoint(a.X,a.Y,b.Z),Math.Abs(d.Dz));
                case MeasurementDirection.Spatial:return new MeasureProjection(direction,b,d.Spatial);
                default:throw new ArgumentOutOfRangeException(nameof(direction));
            }
        }
        // Witness path also consists only of model-axis segments. There is
        // never a diagonal connector in an orthogonal measurement.
        internal static MeasurePoint[] Witness(MeasurePoint projected,MeasurePoint b)
        {
            Distance(projected,b); // finite/overflow guard, even for zero legs
            return new[]{projected,new MeasurePoint(b.X,projected.Y,projected.Z),
                new MeasurePoint(b.X,b.Y,projected.Z),b};
        }
        internal static string Mm(double feet,bool signed=false)
        {
            double mm=feet*FeetToMm;if(!Finite(mm))throw new ArgumentException("Некорректное расстояние.");
            // Fixed millimetres with Russian decimal formatting. Avoid a
            // visible negative zero after rounding.
            mm=Math.Round(mm,1,MidpointRounding.AwayFromZero);if(mm==0)mm=0;
            return mm.ToString(signed?"+0.#;-0.#;0":"0.#",CultureInfo.GetCultureInfo("ru-RU"))+" мм";
        }
    }
}
