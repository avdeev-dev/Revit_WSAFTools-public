using System;
using System.Collections.Generic;

namespace VKiPT.Utilities
{
    // Detached camera-space projection. No Revit/Win32/WPF types or state.
    internal readonly struct MeasureScreenPoint
    {
        internal readonly double X,Y;
        internal MeasureScreenPoint(double x,double y){X=x;Y=y;}
        internal bool Finite=>MeasurePoint3.Finite(X)&&MeasurePoint3.Finite(Y);
    }
    internal readonly struct MeasureScreenRect
    {
        internal readonly double X,Y,W,H;
        internal MeasureScreenRect(double x,double y,double w,double h){X=x;Y=y;W=w;H=h;}
        internal bool Overlaps(MeasureScreenRect other)=>X<other.X+other.W&&X+W>other.X&&Y<other.Y+other.H&&Y+H>other.Y;
    }
    internal sealed class MeasurementScreenProjection
    {
        readonly MeasurePoint3 origin,right,up;
        readonly double minX,maxY,width,height;
        MeasurementScreenProjection(MeasurePoint3 origin,MeasurePoint3 right,MeasurePoint3 up,double x,double y)
        {this.origin=origin;this.right=right;this.up=up;minX=Math.Min(0,x);maxY=Math.Max(0,y);width=Math.Abs(x);height=Math.Abs(y);}
        internal static bool TryCreate(MeasurePoint3 a,MeasurePoint3 b,MeasurePoint3 right,MeasurePoint3 up,double viewportWidth,double viewportHeight,out MeasurementScreenProjection result)
        {
            result=null;if(!a.IsFinite||!b.IsFinite||!right.IsFinite||!up.IsFinite||viewportWidth<=0||viewportHeight<=0||
                !MeasurePoint3.Finite(viewportWidth)||!MeasurePoint3.Finite(viewportHeight))return false;
            right=right.Unit();up=up.Unit();
            if(right.Norm<.99||up.Norm<.99||Math.Abs(right.Dot(up))>1e-6)return false;
            var delta=b-a;double x=delta.Dot(right),y=delta.Dot(up);
            if(!MeasurePoint3.Finite(x)||!MeasurePoint3.Finite(y)||Math.Abs(x)<1e-9||Math.Abs(y)<1e-9)return false;
            // A mismatched viewport/zoom rectangle can indicate a closing or
            // resized view. Refuse a plausible but inaccurate screen position.
            double aspect=Math.Abs(x/y)/(viewportWidth/viewportHeight);
            if(!MeasurePoint3.Finite(aspect)||aspect<.90||aspect>1.10)return false;
            result=new MeasurementScreenProjection(a,right,up,x,y);return true;
        }
        internal bool SameAs(MeasurementScreenProjection other)=>other!=null&&origin.X==other.origin.X&&origin.Y==other.origin.Y&&origin.Z==other.origin.Z&&
            right.X==other.right.X&&right.Y==other.right.Y&&right.Z==other.right.Z&&up.X==other.up.X&&up.Y==other.up.Y&&up.Z==other.up.Z&&
            minX==other.minX&&maxY==other.maxY&&width==other.width&&height==other.height;
        // Orthographic: depth is deliberately ignored, so occluders cannot
        // change the measured screen position. Normalized x/y are viewport-local.
        internal bool TryProject(MeasurePoint3 p,out MeasureScreenPoint screen)
        {
            screen=default;if(!p.IsFinite)return false;
            var d=p-origin;
            screen=new MeasureScreenPoint((d.Dot(right)-minX)/width,(maxY-d.Dot(up))/height);
            return screen.Finite&&Math.Abs(screen.X)<1e12&&Math.Abs(screen.Y)<1e12;
        }
        internal static bool InViewport(MeasureScreenPoint p)=>p.Finite&&p.X>=0&&p.X<=1&&p.Y>=0&&p.Y<=1;
        // Liang-Barsky clips the true projected segment; it never redraws
        // off-screen geometry along a viewport edge or fabricates endpoints.
        internal static bool Clip(MeasureScreenPoint a,MeasureScreenPoint b,out MeasureScreenPoint start,out MeasureScreenPoint end)
        {
            start=end=default;if(!a.Finite||!b.Finite)return false;
            double dx=b.X-a.X,dy=b.Y-a.Y,t0=0,t1=1;
            if(!MeasurePoint3.Finite(dx)||!MeasurePoint3.Finite(dy))return false;
            bool Bound(double p,double q)
            {
                if(Math.Abs(p)<=1e-15)return q>=0;
                double t=q/p;
                if(p<0){if(t>t1)return false;t0=Math.Max(t0,t);}
                else{if(t<t0)return false;t1=Math.Min(t1,t);}
                return true;
            }
            if(!Bound(-dx,a.X)||!Bound(dx,1-a.X)||!Bound(-dy,a.Y)||!Bound(dy,1-a.Y))return false;
            double Clamp(double x)=>Math.Max(0,Math.Min(1,x));
            start=new MeasureScreenPoint(Clamp(a.X+dx*t0),Clamp(a.Y+dy*t0));end=new MeasureScreenPoint(Clamp(a.X+dx*t1),Clamp(a.Y+dy*t1));
            return start.Finite&&end.Finite;
        }

        // Place a label adjacent to a segment, or at a deterministic viewport
        // corner for an unavailable/off-screen projection. Labels stay within
        // the viewport; no claim that a pinned card is a projected coordinate.
        internal static bool TryLabel(double w,double h,double viewportW,double viewportH,double x,double y,bool vertical,
            bool pinned,IReadOnlyList<MeasureScreenRect> occupied,out MeasureScreenRect rect)
        {
            rect=default;const double margin=6,gap=10;
            if(!MeasurePoint3.Finite(w)||!MeasurePoint3.Finite(h)||!MeasurePoint3.Finite(viewportW)||!MeasurePoint3.Finite(viewportH)||
                !MeasurePoint3.Finite(x)||!MeasurePoint3.Finite(y)||w<=0||h<=0||w>viewportW-2*margin||h>viewportH-2*margin)return false;
            double minX=margin,maxX=viewportW-margin-w,minY=margin,maxY=viewportH-margin-h;
            double Clamp(double n,double lo,double hi)=>Math.Max(lo,Math.Min(hi,n));
            var candidates=new List<MeasureScreenRect>();
            void Add(double l,double t)=>candidates.Add(new MeasureScreenRect(Clamp(l,minX,maxX),Clamp(t,minY,maxY),w,h));
            if(!pinned)
            {
                if(vertical){Add(x+gap,y-h/2);Add(x-w-gap,y-h/2);Add(x-w/2,y-h-gap);Add(x-w/2,y+gap);}
                else{Add(x-w/2,y-h-gap);Add(x-w/2,y+gap);Add(x+gap,y-h/2);Add(x-w-gap,y-h/2);}
            }
            // Bounded stacking at right, then left. If every safe position
            // is occupied the caller can keep the number in the results pane.
            for(int i=0;i<64;i++)
            {
                double top=minY+i*(h+4);if(top>maxY)break;
                Add(maxX,top);Add(minX,top);
            }
            foreach(var c in candidates)
            {
                bool collides=false;
                foreach(var other in occupied){if(c.Overlaps(other)){collides=true;break;}}
                if(!collides){rect=c;return true;}
            }
            return false;
        }
    }
}
