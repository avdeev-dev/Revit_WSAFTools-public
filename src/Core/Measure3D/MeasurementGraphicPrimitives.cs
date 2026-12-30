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
    internal sealed class MeasurementDetachedLine
    {
        internal readonly MeasurePoint3 A,B;
        internal readonly int Color;
        internal readonly string Label;
        internal MeasurementDetachedLine(MeasurePoint3 a,MeasurePoint3 b,int color,string label){A=a;B=b;Color=color;Label=label;}
    }

    /// <summary>Bounded camera-facing vector numerals and endpoint crosses.
    /// No text/image files or in-canvas controls are stored in the document.
    /// </summary>
    internal static class MeasurementGraphicPrimitives
    {
        internal const int MaximumLines=64;
        internal const int MaximumLabelLength=24;
        internal const int MaximumStrokes=20000;
        // Seven-segment digits, explicitly defined below; additional glyphs are
        // only those needed to display measured numbers/units and delta labels.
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
        static void Add(List<MeasurementStroke> all,MeasurePoint3 a,MeasurePoint3 b,int color)
        {
            if(all.Count>=MaximumStrokes||!a.IsFinite||!b.IsFinite||(b-a).Norm<=1e-10)return;
            all.Add(new MeasurementStroke(a,b,color));
        }
        internal static List<MeasurementStroke> Build(IEnumerable<MeasurementDetachedLine> lines,MeasurePoint3 cameraRight,MeasurePoint3 cameraUp,
            MeasurePoint3 cameraDirection,MeasurePoint3 cameraEye,double perPixelAtTarget,double targetDistance,bool perspective)
        {
            var result=new List<MeasurementStroke>();
            var right=cameraRight.Unit();var up=cameraUp.Unit();var forward=cameraDirection.Unit();
            bool cameraOk=right.Norm>.9&&up.Norm>.9&&Math.Abs(right.Dot(up))<1e-6&&forward.Norm>.9&&
                MeasurePoint3.Finite(perPixelAtTarget)&&perPixelAtTarget>0&&(!perspective||(cameraEye.IsFinite&&MeasurePoint3.Finite(targetDistance)&&targetDistance>0));
            foreach(var line in (lines??Enumerable.Empty<MeasurementDetachedLine>()).Take(MaximumLines))
            {
                if(!Valid(line))continue;
                Add(result,line.A,line.B,line.Color);
                if(!cameraOk)continue;
                double len=(line.B-line.A).Norm;
                double maxHeight=Math.Max(.025,Math.Min(1.0,len*.25));
                double HeightAt(MeasurePoint3 p)
                {
                    double factor=perspective?(p-cameraEye).Dot(forward)/targetDistance:1.0;
                    if(!MeasurePoint3.Finite(factor)||factor<=0)return 0;
                    return Math.Min(maxHeight,Math.Max(.0005,14*perPixelAtTarget*factor));
                }
                void Cross(MeasurePoint3 p)
                {
                    double h=HeightAt(p)*.25;if(h<=0)return;
                    // A small camera-facing cross directly over the exact endpoint.
                    Add(result,p-right*h,p+right*h,line.Color);
                    Add(result,p-up*h,p+up*h,line.Color);
                }
                Cross(line.A);if(len>1e-10)Cross(line.B);
                if(string.IsNullOrWhiteSpace(line.Label)||!Supported(line.Label))continue;
                var center=(line.A+line.B)*.5;
                double height=HeightAt(center);if(height<=0)continue;
                // The center of a measured face can sit on that face. A tiny
                // view-facing offset helps prevent depth fighting, without
                // changing either measurement endpoint or numeric value.
                var anchor=center+up*(height*.20)-right*(line.Label.Length*.40*height)-forward*(height*.015);
                for(int i=0;i<line.Label.Length;i++)
                {
                    var at=anchor+right*(i*.80*height);
                    void G(double x1,double y1,double x2,double y2)=>Add(result,at+right*(x1*height)+up*(y1*height),at+right*(x2*height)+up*(y2*height),line.Color);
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
            return result;
        }
    }
}
