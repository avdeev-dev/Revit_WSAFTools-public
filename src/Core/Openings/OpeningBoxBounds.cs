using System;

namespace VKiPT.Utilities
{
    // Host-coordinate conservative box bounds; collision is a guard, not a
    // claim that two rotated solids physically intersect.
    internal readonly struct OpeningBoxBounds
    {
        internal readonly double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        internal OpeningBoxBounds(double x0,double y0,double z0,double x1,double y1,double z1)
        { MinX=x0;MinY=y0;MinZ=z0;MaxX=x1;MaxY=y1;MaxZ=z1; }
        internal bool Valid=>Finite(MinX)&&Finite(MinY)&&Finite(MinZ)&&Finite(MaxX)&&Finite(MaxY)&&Finite(MaxZ)&&
            MaxX>MinX&&MaxY>MinY&&MaxZ>MinZ;
        internal static OpeningBoxBounds Oriented(double x,double y,double z,double w,double d,double h,double angle)
        {
            if(!Finite(w)||!Finite(d)||!Finite(h)||!Finite(angle)||w<=0||d<=0||h<=0)throw new ArgumentException("Недопустимый габарит бокса.");
            double a=Math.Abs(Math.Cos(angle)), b=Math.Abs(Math.Sin(angle));
            double dx=(w*a+d*b)/2, dy=(w*b+d*a)/2, dz=h/2;
            return new OpeningBoxBounds(x-dx,y-dy,z-dz,x+dx,y+dy,z+dz);
        }
        internal bool Overlaps(OpeningBoxBounds other,double tolerance)
        {
            if(!Valid||!other.Valid||!Finite(tolerance)||tolerance<0)throw new ArgumentException("Не подтверждены габариты бокса.");
            return Math.Min(MaxX,other.MaxX)-Math.Max(MinX,other.MinX)>tolerance&&
                   Math.Min(MaxY,other.MaxY)-Math.Max(MinY,other.MinY)>tolerance&&
                   Math.Min(MaxZ,other.MaxZ)-Math.Max(MinZ,other.MinZ)>tolerance;
        }
        // A broad-phase overlap alone is insufficient to identify the same
        // box. Only a single matching center can be considered for replacement.
        internal bool SameCenter(OpeningBoxBounds other,double tolerance)
        {
            if(!Valid||!other.Valid||!Finite(tolerance)||tolerance<0)throw new ArgumentException("Не подтверждены габариты бокса.");
            return Math.Abs((MinX+MaxX)/2-(other.MinX+other.MaxX)/2)<=tolerance&&
                Math.Abs((MinY+MaxY)/2-(other.MinY+other.MaxY)/2)<=tolerance&&
                Math.Abs((MinZ+MaxZ)/2-(other.MinZ+other.MaxZ)/2)<=tolerance;
        }
        static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
    }
}
