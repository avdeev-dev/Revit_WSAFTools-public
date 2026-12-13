using System;

namespace VKiPT.Utilities
{
    // Pure geometry in any consistent length unit; the Revit adapter uses feet.
    internal static class MultiBuildGeometry
    {
        internal struct Point
        {
            internal double X,Y,Z;
            internal Point(double x,double y,double z=0) { X=x;Y=y;Z=z; }
            public static Point operator +(Point a,Point b)=>new Point(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
            public static Point operator -(Point a,Point b)=>new Point(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
            public static Point operator *(Point a,double t)=>new Point(a.X*t,a.Y*t,a.Z*t);
            internal double PlanLength=>Math.Sqrt(X*X+Y*Y);
            internal double Length=>Math.Sqrt(X*X+Y*Y+Z*Z);
            internal Point Flat=>new Point(X,Y);
        }
        internal sealed class Plan
        {
            internal Point Corner,Start,End;
            internal double Offset,Turn;
        }
        static double Dot(Point a,Point b)=>a.X*b.X+a.Y*b.Y;
        static double Cross(Point a,Point b)=>a.X*b.Y-a.Y*b.X;
        static Point Left(Point a)=>new Point(-a.Y,a.X);
        static Point Unit(Point a)=>a.Flat*(1/a.PlanLength);
        internal static Plan Calculate(Point leadFar,Point leadEnd,Point newStart,Point newEnd,
            Point followerFar,Point followerEnd,bool keepDz,double minLength,double maxExtension,bool preserveIndividualSlope=false,bool connected=true)
        {
            var old=leadEnd-leadFar;var next=newEnd-newStart;var follower=followerEnd-followerFar;
            if(old.PlanLength<=minLength||next.PlanLength<=minLength||follower.PlanLength<=minLength)
                throw new InvalidOperationException("Слишком короткий или вертикальный участок.");
            var d0=Unit(old);var d1=Unit(next);var df=Unit(follower);
            if(Dot(d0,df)<0.999999)throw new InvalidOperationException("Исходные оси пучка не параллельны в плане.");
            double turn=Cross(d0,d1);
            if(Dot(d0,d1)<-0.999999)throw new InvalidOperationException("Разворот на 180° не поддерживается.");
            double offset=Dot(followerEnd-leadEnd,Left(d0));
            Point shifted=newStart.Flat+Left(d1)*offset;
            double station;
            // Do not approximate a small but real turn as a straight line.
            double determinant=Cross(df,d1);
            if(Math.Abs(determinant)>1e-8)
                station=Cross(shifted-followerEnd.Flat,d1)/determinant;
            else
            {
                if(Dot(df,d1)<0)throw new InvalidOperationException("Обратное направление ведомой трубы.");
                station=Dot(shifted-followerEnd.Flat,df);
            }
            if(station>maxExtension+3*Math.Abs(offset)||station< -follower.PlanLength+minLength)
                throw new InvalidOperationException("Для поворота недостаточно длины исходной трубы.");
            var xy=followerEnd.Flat+df*station;
            double t=Dot(xy-shifted,d1);
            if(next.PlanLength-t<minLength)
                throw new InvalidOperationException("Новый участок слишком короткий для внутренней трубы пучка.");
            double cornerZ=followerEnd.Z+station*follower.Z/follower.PlanLength;
            double leadAtCorner=leadEnd.Z+Dot(xy-leadEnd.Flat,d0)*old.Z/old.PlanLength;
            double dz=keepDz?cornerZ-leadAtCorner:0;
            // Interpolate/extrapolate along the new leader, not from its trimmed connector.
            double startZ=newStart.Z+t*next.Z/next.PlanLength+dz;
            var exact=shifted+d1*t;
            if((exact-xy).PlanLength>minLength/10)
                throw new InvalidOperationException("Не совпадают оси в точке поворота.");
            double endZ=newEnd.Z+dz;
            if(preserveIndividualSlope)
            {
                double slope=follower.Z/follower.PlanLength;
                if(connected)startZ=cornerZ;
                endZ=startZ+(next.PlanLength-t)*slope;
            }
            var endXY=newEnd.Flat+Left(d1)*offset;
            return new Plan{Corner=new Point(xy.X,xy.Y,cornerZ),
                Start=new Point(exact.X,exact.Y,startZ),
                End=new Point(endXY.X,endXY.Y,endZ),Offset=offset,Turn=turn};
        }
        // Native straight continuation can lengthen the existing pipe (or replace its ID).
        // Accept only a one-sided, collinear extension with the opposite end unchanged.
        internal static bool TryExtension(Point oldA,Point oldB,Point a,Point b,double tol,double minLength,
            out bool atB,out Point end)
        {
            atB=false;end=default(Point);
            var axis=oldB-oldA;double len=axis.Length;
            if(len<=minLength||axis.PlanLength<=minLength)return false;
            if((a-oldA).Length<=tol&&(b-oldB).Length>tol){atB=true;end=b;}
            else if((b-oldA).Length<=tol&&(a-oldB).Length>tol){atB=true;end=a;}
            else if((a-oldB).Length<=tol&&(b-oldA).Length>tol){end=b;}
            else if((b-oldB).Length<=tol&&(a-oldA).Length>tol){end=a;}
            else return false;
            var oldEnd=atB?oldB:oldA;var d=atB?axis:axis*(-1);
            var delta=end-oldEnd;
            return OnAxis(end,oldA,oldB,tol)&&
                (delta.X*d.X+delta.Y*d.Y+delta.Z*d.Z)/len>=minLength;
        }
        internal static bool OnAxis(Point p,Point a,Point b,double tolerance)
        {
            var d=b-a; double len=d.Length;
            if(len<=1e-10)return false;
            var v=p-a;
            var cross=new Point(v.Y*d.Z-v.Z*d.Y,v.Z*d.X-v.X*d.Z,v.X*d.Y-v.Y*d.X);
            return cross.Length/len<=tolerance;
        }
    }
}
