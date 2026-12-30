// Detached contract doubles. Real production resolver is compiled unchanged.
// Native API runtime and geometry-kernel acceptance are separate.
using System.Collections;
using System.Collections.Generic;
namespace Autodesk.Revit.Exceptions
{
    public class RegenerationFailedException : Exception {}
    public class OperationCanceledException : Exception {}
}
namespace Autodesk.Revit.DB
{
    public class XYZ
    {
        public double X,Y,Z;
        public XYZ(double x,double y,double z){X=x;Y=y;Z=z;}
        public static XYZ BasisX=>new(1,0,0);public static XYZ BasisY=>new(0,1,0);public static XYZ BasisZ=>new(0,0,1);
        public static XYZ operator +(XYZ a,XYZ b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static XYZ operator -(XYZ a,XYZ b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public XYZ Multiply(double t)=>new(X*t,Y*t,Z*t);
        public double DotProduct(XYZ b)=>X*b.X+Y*b.Y+Z*b.Z;
        public double GetLength()=>Math.Sqrt(DotProduct(this));
        public XYZ Unit()=>Multiply(1/GetLength());public XYZ Normalize()=>Unit();
        public double DistanceTo(XYZ b)=>(this-b).GetLength();
        public static bool IsWithinLengthLimits(XYZ a)=>a.GetLength()<1e9;
    }
    public class UV {public double U,V;public UV(double u,double v){U=u;V=v;}}
    public class Transform : IDisposable
    {
        readonly double angle;readonly XYZ translation;
        public Transform(double angle=0,XYZ translation=null){this.angle=angle;this.translation=translation??new XYZ(0,0,0);}
        public static Transform Identity=>new();
        public bool IsConformal=>true;public double Scale=>1;public XYZ BasisX=>OfVector(XYZ.BasisX);
        public XYZ OfVector(XYZ p)=>new(Math.Cos(angle)*p.X-Math.Sin(angle)*p.Y,Math.Sin(angle)*p.X+Math.Cos(angle)*p.Y,p.Z);
        public XYZ OfPoint(XYZ p)=>OfVector(p)+translation;
        public Transform Inverse=>new(-angle,new Transform(-angle).OfVector(translation).Multiply(-1));
        public Transform Multiply(Transform other)=>new(angle+other.angle,OfPoint(other.translation));
        public static Transform WithTangent(XYZ p)=>new(Math.Atan2(p.Y,p.X));
        public void Dispose(){}
    }
    public class ElementId
    {
        public long Value;public ElementId(long v){Value=v;}
        public static ElementId InvalidElementId=>new(-1);
        public static bool operator ==(ElementId a,ElementId b)=>ReferenceEquals(a,b)||(a is not null&&b is not null&&a.Value==b.Value);
        public static bool operator !=(ElementId a,ElementId b)=>!(a==b);
        public override bool Equals(object o)=>o is ElementId e&&this==e;
        public override int GetHashCode()=>Value.GetHashCode();
    }
    public enum ElementReferenceType { REFERENCE_TYPE_NONE,REFERENCE_TYPE_SURFACE,REFERENCE_TYPE_FOREIGN,REFERENCE_TYPE_LINEAR }
    public class Reference
    {
        public XYZ GlobalPoint;public ElementId ElementId,LinkedElementId=ElementId.InvalidElementId;public ElementReferenceType ElementReferenceType;
        public Reference LinkReference;public GeometryObject Geometry;public bool ThrowLink,ThrowStable;
        public Reference CreateReferenceInLink()=>ThrowLink?throw new InvalidOperationException("foreign no local ref"):LinkReference;
        public string ConvertToStableRepresentation(Document d)=>ThrowStable?throw new InvalidOperationException("no stable ref"):Geometry==null?"element-only":"geometry:"+Geometry.GetHashCode();
    }
    public class Category {public ElementId Id=new(1);}
    public class App {public double ShortCurveTolerance=.001;}
    public class Document
    {
        readonly Dictionary<long,Element> members=new();
        public App Application=new();
        public void Add(Element e){members[e.Id.Value]=e;e.Document=this;}
        public Element GetElement(ElementId id)=>members.TryGetValue(id.Value,out var e)?e:null;
    }
    public class BoundingBoxXYZ {public XYZ Min,Max;public Transform Transform=Transform.Identity;}
    public class Options : IDisposable {public bool ComputeReferences,IncludeNonVisibleObjects;public void Dispose(){}}
    public class Element
    {
        public ElementId Id;public Document Document;public bool IsValidObject=true;public Category Category=new();public object Location;
        public GeometryElement Body;public BoundingBoxXYZ Bounds;
        public GeometryObject GetGeometryObjectFromReference(Reference r)=>r.Geometry;
        public GeometryElement get_Geometry(Options options)=>Body;
        public BoundingBoxXYZ get_BoundingBox(object view)=>Bounds;
    }
    public class MEPCurve : Element {}
    public class LocationCurve {public Curve Curve;}
    public class RevitLinkInstance : Element
    {public Document Linked;public Transform LinkTransform;public Document GetLinkDocument()=>Linked;public Transform GetTotalTransform()=>LinkTransform;}
    public class GeometryObject {public Reference Reference;}
    public class GeometryElement : IEnumerable<GeometryObject>
    {
        readonly List<GeometryObject> items;
        public GeometryElement(params GeometryObject[] xs){items=new(xs);}
        public IEnumerator<GeometryObject> GetEnumerator()=>items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
    }
    public class GeometryInstance : GeometryObject
    {
        public GeometryElement Symbol;public Transform Transform=Transform.Identity;
        public GeometryElement GetSymbolGeometry()=>Symbol;
    }
    public class Solid : GeometryObject {public List<Face> Faces=new();public List<Edge> Edges=new();}
    public class Edge : GeometryObject {public Curve Curve;public Curve AsCurve()=>Curve;}
    public enum SetComparisonResult{Overlap,Subset,Disjoint}
    public class IntersectionResult {public XYZ XYZPoint;public UV UVPoint;public double Parameter;}
    public class IntersectionResultArray : List<IntersectionResult>{public int Size=>Count;}
    public abstract class Curve : GeometryObject,IDisposable
    {
        public bool IsBound=true;
        public abstract XYZ GetEndPoint(int index);
        public abstract IntersectionResult Project(XYZ p);
        public abstract bool IsInside(double t);
        public abstract XYZ Evaluate(double t,bool normalized);
        public abstract Transform ComputeDerivatives(double t,bool normalized);
        public virtual SetComparisonResult Intersect(Curve other,out IntersectionResultArray hits){hits=null;return SetComparisonResult.Disjoint;}
        public void Dispose(){}
    }
    public class Line : Curve
    {
        readonly XYZ a,b;public XYZ Axis=>(b-a).Unit();public double Length=>a.DistanceTo(b);
        Line(XYZ a,XYZ b){this.a=a;this.b=b;}
        public static Line CreateBound(XYZ a,XYZ b)=>new(a,b);
        public override XYZ GetEndPoint(int i)=>i==0?a:b;
        public override IntersectionResult Project(XYZ p){var t=(p-a).DotProduct(Axis);return new(){XYZPoint=Evaluate(t,false),Parameter=t};}
        public override bool IsInside(double t)=>t>=-1e-8&&t<=Length+1e-8;
        public override XYZ Evaluate(double t,bool normalized)=>a+Axis.Multiply(normalized?t*Length:t);
        public override Transform ComputeDerivatives(double t,bool normalized)=>Transform.WithTangent(Axis);
    }
    public abstract class Face : GeometryObject
    {
        public abstract IntersectionResult Project(XYZ p);
        public abstract bool IsInside(UV uv);
        public abstract XYZ Evaluate(UV uv);
        public abstract XYZ ComputeNormal(UV uv);
        public abstract SetComparisonResult Intersect(Curve ray,out IntersectionResultArray hits);
    }
    public class PlanarFace : Face
    {
        public XYZ Origin,FaceNormal;readonly XYZ u,v;
        readonly double u0,u1,v0,v1;readonly Func<UV,bool> hole;
        public bool ProjectDisabled;
        public PlanarFace(XYZ origin,XYZ normal,XYZ u,XYZ v,double u0,double u1,double v0,double v1,Func<UV,bool> hole=null)
        {Origin=origin;FaceNormal=normal;this.u=u;this.v=v;this.u0=u0;this.u1=u1;this.v0=v0;this.v1=v1;this.hole=hole;}
        UV Coordinates(XYZ p)=>new((p-Origin).DotProduct(u),(p-Origin).DotProduct(v));
        public override XYZ Evaluate(UV uv)=>Origin+u.Multiply(uv.U)+v.Multiply(uv.V);
        public override bool IsInside(UV uv)=>uv.U>=u0-1e-9&&uv.U<=u1+1e-9&&uv.V>=v0-1e-9&&uv.V<=v1+1e-9&&!(hole?.Invoke(uv)??false);
        public override XYZ ComputeNormal(UV uv)=>FaceNormal;
        public override IntersectionResult Project(XYZ p)
        {var uv=Coordinates(p);return !ProjectDisabled&&IsInside(uv)?new(){UVPoint=uv,XYZPoint=Evaluate(uv)}:null;}
        public override SetComparisonResult Intersect(Curve ray,out IntersectionResultArray hits)
        {
            hits=new();var l=(Line)ray;var d=FaceNormal.DotProduct(l.Axis);
            if(Math.Abs(d)<1e-10)return SetComparisonResult.Disjoint;
            double t=FaceNormal.DotProduct(Origin-l.GetEndPoint(0))/d;var p=l.Evaluate(t,false);var uv=Coordinates(p);
            if(!l.IsInside(t)||!IsInside(uv))return SetComparisonResult.Disjoint;
            hits.Add(new(){Parameter=t,UVPoint=uv,XYZPoint=p});return SetComparisonResult.Overlap;
        }
    }
    public class CylindricalFace : Face
    {
        public XYZ Origin,Axis=XYZ.BasisX;readonly double r,length;
        public CylindricalFace(XYZ origin,double r,double length){Origin=origin;this.r=r;this.length=length;}
        UV Coordinates(XYZ p)=>new(Math.Atan2(p.Z-Origin.Z,p.Y-Origin.Y),p.X-Origin.X);
        public override bool IsInside(UV uv)=>uv.V>=-1e-9&&uv.V<=length+1e-9;
        public override XYZ Evaluate(UV uv)=>Origin+new XYZ(uv.V,r*Math.Cos(uv.U),r*Math.Sin(uv.U));
        public override XYZ ComputeNormal(UV uv)=>new(0,Math.Cos(uv.U),Math.Sin(uv.U));
        public override IntersectionResult Project(XYZ p){var uv=Coordinates(p);return IsInside(uv)?new(){UVPoint=uv,XYZPoint=Evaluate(uv)}:null;}
        public override SetComparisonResult Intersect(Curve ray,out IntersectionResultArray hits)
        {
            hits=new();var l=(Line)ray;var p=l.GetEndPoint(0)-Origin;var d=l.Axis;
            double a=d.Y*d.Y+d.Z*d.Z,b=2*(p.Y*d.Y+p.Z*d.Z),c=p.Y*p.Y+p.Z*p.Z-r*r;
            var discriminant=b*b-4*a*c;if(a<1e-12||discriminant<0)return SetComparisonResult.Disjoint;
            foreach(double t in new[]{(-b-Math.Sqrt(discriminant))/(2*a),(-b+Math.Sqrt(discriminant))/(2*a)})
            {var pt=l.Evaluate(t,false);var uv=Coordinates(pt);if(l.IsInside(t)&&IsInside(uv))hits.Add(new(){Parameter=t,UVPoint=uv,XYZPoint=pt});}
            return hits.Count>0?SetComparisonResult.Overlap:SetComparisonResult.Disjoint;
        }
    }
}
namespace VKiPT.Utilities
{
    using Autodesk.Revit.DB;
    internal static class U {internal static double Mm(double x)=>x/304.8;}
    internal sealed class MeasurementReadout {internal string Title,Detail;internal List<MeasurementGraphicLine> Lines=new();}
    internal sealed class MeasurementGraphicLine {internal XYZ A,B;internal string Label;internal int Color;}
    internal static class MeasurementElement {internal static string Mm(double x)=>MeasurementMath.Mm(x);}
}
