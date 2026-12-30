using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    // These are detached doubles, not Revit geometry wrappers. They can safely
    // travel from an API callback to the DirectContext3D rendering callback.
    internal readonly struct MeasurePoint3
    {
        internal readonly double X, Y, Z;
        internal MeasurePoint3(double x,double y,double z){X=x;Y=y;Z=z;}
        public static MeasurePoint3 operator +(MeasurePoint3 a,MeasurePoint3 b)=>new MeasurePoint3(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static MeasurePoint3 operator -(MeasurePoint3 a,MeasurePoint3 b)=>new MeasurePoint3(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static MeasurePoint3 operator *(MeasurePoint3 a,double b)=>new MeasurePoint3(a.X*b,a.Y*b,a.Z*b);
        internal double Dot(MeasurePoint3 b)=>X*b.X+Y*b.Y+Z*b.Z;
        internal MeasurePoint3 Cross(MeasurePoint3 b)=>new MeasurePoint3(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
        internal double Norm=>Math.Sqrt(Dot(this));
        internal bool IsFinite=>Finite(X)&&Finite(Y)&&Finite(Z)&&Math.Abs(X)<=1e9&&Math.Abs(Y)<=1e9&&Math.Abs(Z)<=1e9;
        internal static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        internal MeasurePoint3 Unit(){double n=Norm;return Finite(n)&&n>1e-12?this*(1/n):default(MeasurePoint3);}
    }

    internal readonly struct MeasurementStroke
    {
        internal readonly MeasurePoint3 A,B;
        internal readonly int Color;
        internal MeasurementStroke(MeasurePoint3 a,MeasurePoint3 b,int color){A=a;B=b;Color=color;}
    }
    internal readonly struct MeasurementTriangle
    {
        internal readonly MeasurePoint3 A,B,C;
        internal readonly int Color;
        internal MeasurementTriangle(MeasurePoint3 a,MeasurePoint3 b,MeasurePoint3 c,int color){A=a;B=b;C=c;Color=color;}
    }
    internal sealed class MeasurementGraphicFrame
    {
        internal readonly List<MeasurementStroke> Strokes=new List<MeasurementStroke>();
        internal readonly List<MeasurementTriangle> Triangles=new List<MeasurementTriangle>();
    }
    internal sealed class MeasurementDetachedLine
    {
        internal readonly MeasurePoint3 A,B;
        internal readonly int Color;
        internal readonly string Label;
        internal MeasurementDetachedLine(MeasurePoint3 a,MeasurePoint3 b,int color,string label){A=a;B=b;Color=color;Label=label;}
    }

    /// <summary>Bounded camera-facing dimension graphics.
    /// The exact model segment is always retained; all added ink is view-sized
    /// drawing geometry, never measurement data and never model annotation.
    /// </summary>
    internal static class MeasurementGraphicPrimitives
    {
        internal const int MaximumLines=64;
        internal const int MaximumLabelLength=24;
        internal const int MaximumStrokes=MaximumLines;
        internal const int MaximumTriangles=26000;
        internal const int DarkInk=3, LightInk=4, WitnessInk=5;
        internal const double LabelPixels=22, LinePixels=2.6, OutlinePixels=5.0;
        // Seven-segment digits, joined with bold white polygonal strokes.
        // The extra glyphs are limited to the number/unit/delta alphabet.
        static readonly string[] Digits={"012345","12","01643","01236","5126","05236","054326","012","0123456","012356"};
        static readonly double[,] Segments={ {0,1,.65,1},{.65,1,.65,.5},{.65,.5,.65,0},{.65,0,0,0},{0,0,0,.5},{0,.5,0,1},{0,.5,.65,.5} };
        internal static bool Supported(string label)
        {
            if(string.IsNullOrEmpty(label))return true;
            if(label.Length>MaximumLabelLength)return false;
            foreach(char c in label)
                if(!((c>='0'&&c<='9')||"., \u00a0\u202f−-+мМmMxyzXYZ=:Δ/".IndexOf(c)>=0))return false;
            return true;
        }
        internal static bool Valid(MeasurementDetachedLine line)=>line!=null&&line.A.IsFinite&&line.B.IsFinite&&line.Color>=0&&line.Color<=2&&
            (line.B-line.A).Norm<=1e7;
        static void AddStroke(List<MeasurementStroke> all,MeasurePoint3 a,MeasurePoint3 b,int color)
        {
            if(all.Count>=MaximumStrokes||!a.IsFinite||!b.IsFinite||(b-a).Norm<=1e-10)return;
            all.Add(new MeasurementStroke(a,b,color));
        }
        // Quads are wound toward the eye. Both constituent triangles must be
        // valid and fit the budget, otherwise emit neither.
        static void Quad(List<MeasurementTriangle> all,MeasurePoint3 a,MeasurePoint3 b,MeasurePoint3 c,MeasurePoint3 d,int color)
        {
            if(all.Count>MaximumTriangles-2||!a.IsFinite||!b.IsFinite||!c.IsFinite||!d.IsFinite)return;
            if((b-a).Cross(c-a).Norm<=1e-18||(c-a).Cross(d-a).Norm<=1e-18)return;
            all.Add(new MeasurementTriangle(a,b,c,color));all.Add(new MeasurementTriangle(a,c,d,color));
        }
        internal static MeasurementGraphicFrame Build(IEnumerable<MeasurementDetachedLine> lines,MeasurePoint3 cameraRight,MeasurePoint3 cameraUp,
            MeasurePoint3 cameraDirection,MeasurePoint3 cameraEye,double perPixelAtTarget,double targetDistance,bool perspective)
        {
            var frame=new MeasurementGraphicFrame();
            var occupied=new List<(double x1,double y1,double x2,double y2)>();
            var right=cameraRight.Unit();var up=cameraUp.Unit();var forward=cameraDirection.Unit();
            bool cameraOk=right.Norm>.9&&up.Norm>.9&&Math.Abs(right.Dot(up))<1e-6&&forward.Norm>.9&&
                Math.Abs(forward.Dot(right))<1e-6&&Math.Abs(forward.Dot(up))<1e-6&&
                MeasurePoint3.Finite(perPixelAtTarget)&&perPixelAtTarget>0&&(!perspective||(cameraEye.IsFinite&&MeasurePoint3.Finite(targetDistance)&&targetDistance>0));
            foreach(var line in (lines??Enumerable.Empty<MeasurementDetachedLine>()).Take(MaximumLines))
            {
                if(!Valid(line))continue;
                bool witness=line.Color==1&&string.IsNullOrEmpty(line.Label);
                int ink=witness?WitnessInk:line.Color;
                AddStroke(frame.Strokes,line.A,line.B,ink);
                if(!cameraOk)continue;

                double PixelAt(MeasurePoint3 p)
                {
                    double factor=perspective?(p-cameraEye).Dot(forward)/targetDistance:1.0;
                    if(!MeasurePoint3.Finite(factor)||factor<=0)return 0;
                    // Bound world extent, not the measured length. A short gap
                    // or zero-contact badge must be readable at normal zoom too.
                    return Math.Min(.1,Math.Max(1e-6,perPixelAtTarget*factor));
                }
                (double x,double y) Project(MeasurePoint3 p)
                {
                    var q=perspective?p-cameraEye:p;
                    double factor=perspective?q.Dot(forward)/targetDistance:1.0;
                    return (q.Dot(right)/factor,q.Dot(up)/factor);
                }
                void PlaneRect(MeasurePoint3 center,double x1,double y1,double x2,double y2,int color)
                    =>Quad(frame.Triangles,center+right*x1+up*y1,center+right*x2+up*y1,
                        center+right*x2+up*y2,center+right*x1+up*y2,color);
                void Strip(MeasurePoint3 a,MeasurePoint3 b,MeasurePoint3 side,double halfA,double halfB,int color)
                    =>Quad(frame.Triangles,a-side*halfA,b-side*halfB,b+side*halfB,a+side*halfA,color);
                var center=(line.A+line.B)*.5;
                double pa=PixelAt(line.A),pb=PixelAt(line.B),pc=PixelAt(center),len=(line.B-line.A).Norm;
                double dx=0,dy=0;
                if(pa>0&&pb>0&&len>1e-10)
                {
                    var projectedA=Project(line.A);var projectedB=Project(line.B);
                    dx=projectedB.x-projectedA.x;dy=projectedB.y-projectedA.y;
                    double n=Math.Sqrt(dx*dx+dy*dy);
                    if(MeasurePoint3.Finite(n)&&n>1e-10)
                    {
                        var side=right*(-dy/n)+up*(dx/n);
                        // Dark stroke outside the colored line. A small visual
                        // depth offset reduces z-fighting on measured faces.
                        double outlinePx=witness?3:OutlinePixels,linePx=witness?1.4:LinePixels;
                        Strip(line.A-forward*(pa*.35),line.B-forward*(pb*.35),side,pa*outlinePx*.5,pb*outlinePx*.5,DarkInk);
                        Strip(line.A-forward*(pa*.75),line.B-forward*(pb*.75),side,pa*linePx*.5,pb*linePx*.5,ink);
                    }
                }
                void Endpoint(MeasurePoint3 p,double px)
                {
                    if(px<=0)return;
                    // A filled diamond reads more distinctly than a tiny
                    // unbacked cross. Its center is at the projected endpoint.
                    void Diamond(double r,double offset,int color)
                    {
                        var q=p-forward*(offset*px);
                        Quad(frame.Triangles,q-up*r*px,q+right*r*px,q+up*r*px,q-right*r*px,color);
                    }
                    Diamond(witness?3.5:5.5,1.0,DarkInk);
                    Diamond(witness?2:3.9,1.4,ink);
                    if(!witness)Diamond(1.5,1.8,LightInk);
                }
                Endpoint(line.A,pa);if(len>1e-10)Endpoint(line.B,pb);
                if(string.IsNullOrWhiteSpace(line.Label)||!Supported(line.Label)||pc<=0)continue;
                // Keep the entire value next to, rather than over, its line.
                // Nearly vertical lines get the badge on their right. Others
                // get it above their center. For component dimensions, try
                // the other nearby sides before allowing labels to overlap.
                double height=LabelPixels*pc;
                if(line.Label.Length>14)height=20*pc;
                double advance=.82*height,pad=6*pc;
                double textWidth=(line.Label.Length-1)*advance+.65*height;
                double badgeWidth=textWidth+2*pad+4*pc,badgeHeight=height+2*pad+2*pc;
                var badgeOrigin=center-forward*(3*pc);
                var dxBadge=right*(badgeWidth*.5+9*pc);
                var dyBadge=up*(badgeHeight*.5+9*pc);
                bool vertical=Math.Abs(dy)>Math.Abs(dx);
                var primary=vertical?dxBadge:dyBadge;
                var alternate=vertical?dyBadge:dxBadge;
                var badge=badgeOrigin+primary;
                var positions=new[]{primary,primary*(-1),alternate,alternate*(-1),
                    primary+alternate,primary-alternate,alternate-primary,(primary+alternate)*(-1)};
                // Compare projected camera-plane bounds (not world XY). The
                // candidate glyph planes are parallel to the camera, so their
                // corners project monotonically in both camera axes.
                (double x1,double y1,double x2,double y2) Bounds(MeasurePoint3 p)
                {
                    var q=p-forward*(.6*pc);
                    var lo=Project(q-right*(badgeWidth*.5+3*pc)-up*(badgeHeight*.5+3*pc));
                    var hi=Project(q+right*(badgeWidth*.5+3*pc)+up*(badgeHeight*.5+3*pc));
                    return (lo.x,lo.y,hi.x,hi.y);
                }
                bool Overlaps((double x1,double y1,double x2,double y2) a,(double x1,double y1,double x2,double y2) b)
                    =>a.x1<b.x2&&a.x2>b.x1&&a.y1<b.y2&&a.y2>b.y1;
                // Don't lay out a badge on the wrong side of the eye plane.
                if(perspective&&(badgeOrigin-cameraEye).Dot(forward)<=2*pc)continue;
                foreach(var offset in positions)
                {
                    var candidate=badgeOrigin+offset;
                    var bounds=Bounds(candidate);
                    if(!occupied.Any(x=>Overlaps(bounds,x))){badge=candidate;break;}
                }
                occupied.Add(Bounds(badge));

                // An opaque navy card and thin white keyline remain readable
                // against both pale model faces and the dark Revit theme.
                // Each successive layer is slightly nearer the view to avoid
                // coplanar surfaces being depth-fought by the graphics driver.
                PlaneRect(badge,-badgeWidth*.5-2*pc,-badgeHeight*.5-2*pc,badgeWidth*.5+2*pc,badgeHeight*.5+2*pc,DarkInk);
                PlaneRect(badge-forward*(.30*pc),-badgeWidth*.5-pc,-badgeHeight*.5-pc,badgeWidth*.5+pc,badgeHeight*.5+pc,LightInk);
                var face=badge-forward*(.60*pc);
                PlaneRect(face,-badgeWidth*.5,-badgeHeight*.5,badgeWidth*.5,badgeHeight*.5,DarkInk);
                PlaneRect(face-forward*(.30*pc),-badgeWidth*.5+1.5*pc,-badgeHeight*.5+2*pc,-badgeWidth*.5+4.0*pc,badgeHeight*.5-2*pc,line.Color);
                var anchor=face-forward*(.65*pc)+right*(-textWidth*.5+2*pc)-up*(height*.5);
                for(int i=0;i<line.Label.Length;i++)
                {
                    var at=anchor+right*(i*advance);
                    // Build bold glyph strokes as small filled strips, with
                    // square caps overlapping at joins instead of broken
                    // segments. White ink has contrast against the card.
                    void G(double x1,double y1,double x2,double y2)
                    {
                        var a=at+right*(x1*height)+up*(y1*height);
                        var b=at+right*(x2*height)+up*(y2*height);
                        var direction=(b-a).Unit();if(direction.Norm<=.9)return;
                        var side=direction.Cross(forward).Unit();
                        double half=1.15*pc;
                        Strip(a-direction*half,b+direction*half,side,half,half,LightInk);
                    }
                    char c=line.Label[i];
                    if(c>='0'&&c<='9')
                    {
                        foreach(char seg in Digits[c-'0']){int j=seg-'0';G(Segments[j,0],Segments[j,1],Segments[j,2],Segments[j,3]);}
                    }
                    else switch(c)
                    {
                        case '.': G(.3,0,.36,0);G(.33,0,.33,.06); break;
                        case ',': G(.35,.11,.26,-.04);break;
                        case '-':case '−': G(.06,.5,.59,.5);break;
                        case '+': G(.06,.5,.59,.5);G(.325,.23,.325,.77);break;
                        case '=':G(.06,.38,.59,.38);G(.06,.62,.59,.62);break;
                        case ':':G(.30,.25,.36,.25);G(.30,.75,.36,.75);break;
                        case 'м':case 'М':case 'm':case 'M': G(0,0,0,1);G(0,1,.325,.42);G(.325,.42,.65,1);G(.65,1,.65,0);break;
                        case 'X':case 'x': G(0,0,.65,1);G(0,1,.65,0);break;
                        case 'Y':case 'y':G(0,1,.325,.55);G(.65,1,.325,.55);G(.325,.55,.325,0);break;
                        case 'Z':case 'z':G(0,1,.65,1);G(.65,1,0,0);G(0,0,.65,0);break;
                        case 'Δ':G(0,0,.325,1);G(.325,1,.65,0);G(.65,0,0,0);break;
                        case '/':G(0,0,.65,1);break;
                    }
                }
            }
            return frame;
        }
    }
}
