using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    // All geometry remains in a single Revit API callback. Linked points are
    // transformed into link coordinates; no linked element is modified.
    internal sealed class LoiSpatialForms
    {
        private sealed class Shape
        {
            internal string Building,Section;
            internal XYZ Min,Max;
            internal List<Solid> Solids;
            internal double LowerBound(XYZ p)
            {
                double d(double v,double lo,double hi)=>Math.Max(0,Math.Max(lo-v,v-hi));
                double x=d(p.X,Min.X,Max.X),y=d(p.Y,Min.Y,Max.Y),z=d(p.Z,Min.Z,Max.Z);
                return Math.Sqrt(x*x+y*y+z*z);
            }
            internal bool Contains(XYZ p)
            {
                const double half=0.05,eps=0.001;
                if(LowerBound(p)>eps)return false;
                using(var line=Line.CreateBound(p-XYZ.BasisZ*half,p+XYZ.BasisZ*half))
                using(var opts=new SolidCurveIntersectionOptions{ResultType=SolidCurveIntersectionMode.CurveSegmentsInside})
                    foreach(var solid in Solids)
                        using(var intersection=solid.IntersectWithCurve(line,opts))
                            for(int i=0;i<intersection.SegmentCount;i++)
                                using(var seg=intersection.GetCurveSegment(i))
                                    if(seg.Distance(p)<=eps)return true;
                return false;
            }
            internal double Distance(XYZ p)
            {
                double best=double.PositiveInfinity;
                foreach(var solid in Solids)
                {
                    foreach(Face face in solid.Faces)
                    {
                        var projection=face.Project(p);
                        if(projection!=null)best=Math.Min(best,p.DistanceTo(projection.XYZPoint));
                    }
                    foreach(Edge edge in solid.Edges)
                        using(var curve=edge.AsCurve())
                        {
                            var q=curve.Project(p);
                            if(q!=null)best=Math.Min(best,p.DistanceTo(q.XYZPoint));
                            if(curve.IsBound)
                                best=Math.Min(best,Math.Min(p.DistanceTo(curve.GetEndPoint(0)),p.DistanceTo(curve.GetEndPoint(1))));
                        }
                }
                return best;
            }
        }
        private readonly Transform inverse;
        private readonly List<Shape> shapes=new List<Shape>();
        internal int Count=>shapes.Count;
        internal int MissingCodes{get;private set;}
        internal int InvalidGeometry{get;private set;}
        internal LoiSpatialForms(RevitLinkInstance link)
        {
            if(link==null||link.GetLinkDocument()==null)throw new InvalidOperationException("Выберите загруженную связь КФП.");
            var doc=link.GetLinkDocument();
            inverse=link.GetTotalTransform().Inverse;
            var opts=new Options{DetailLevel=ViewDetailLevel.Fine,IncludeNonVisibleObjects=false,ComputeReferences=false};
            foreach(var e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Mass).WhereElementIsNotElementType())
            {
                var workset=doc.GetWorksetTable().GetWorkset(e.WorksetId);
                if(workset==null||!workset.Name.Equals("1_Формы АР",StringComparison.OrdinalIgnoreCase))continue;
                string building=LoiParameterAccess.Text(LoiParameterAccess.Source(e,LoiFillService.Building));
                string section=LoiParameterAccess.Text(LoiParameterAccess.Source(e,LoiFillService.Section));
                if(string.IsNullOrWhiteSpace(building)||string.IsNullOrWhiteSpace(section)){MissingCodes++;continue;}
                try
                {
                    var bb=e.get_BoundingBox(null);
                    var solids=Extract(e.get_Geometry(opts),0).ToList();
                    if(bb==null||solids.Count==0){InvalidGeometry++;continue;}
                    var corners=new List<XYZ>();
                    foreach(double x in new[]{bb.Min.X,bb.Max.X})
                        foreach(double y in new[]{bb.Min.Y,bb.Max.Y})
                            foreach(double z in new[]{bb.Min.Z,bb.Max.Z})corners.Add(bb.Transform.OfPoint(new XYZ(x,y,z)));
                    shapes.Add(new Shape{Building=building.Trim(),Section=section.Trim(),Solids=solids,
                        Min=new XYZ(corners.Min(p=>p.X),corners.Min(p=>p.Y),corners.Min(p=>p.Z)),
                        Max=new XYZ(corners.Max(p=>p.X),corners.Max(p=>p.Y),corners.Max(p=>p.Z))});
                }
                catch{InvalidGeometry++;}
            }
        }
        private static IEnumerable<Solid> Extract(GeometryElement geometry,int depth)
        {
            if(geometry==null||depth>12)yield break;
            foreach(var g in geometry)
            {
                if(g is Solid s&&s.Faces.Size>0&&s.Volume>1e-10)yield return s;
                else if(g is GeometryInstance instance)
                    foreach(var solid in Extract(instance.GetInstanceGeometry(),depth+1))yield return solid;
            }
        }
        internal (string building,string section)? Locate(XYZ hostPoint)
        {
            if(hostPoint==null||shapes.Count==0||InvalidGeometry>0)return null;
            XYZ p=inverse.OfPoint(hostPoint);
            var inside=new List<(string building,string section,double distance,bool inside)>();
            foreach(var s in shapes)
                if(s.Contains(p))inside.Add((s.Building,s.Section,0,true));
            if(inside.Count>0)return LoiRules.ChooseForm(inside,0.001);
            // Bounding boxes are lower bounds only. Evaluate actual face/edge
            // distances for nearest candidate(s), retaining equal-distance ties.
            double best=double.PositiveInfinity;
            var found=new List<(string,string,double,bool)>();
            foreach(var item in shapes.Select(s=>(shape:s,lower:s.LowerBound(p))).OrderBy(x=>x.lower))
            {
                if(item.lower>best+0.001)break;
                double d=item.shape.Distance(p);
                if(double.IsInfinity(d)||double.IsNaN(d))return null;
                if(d<best)best=d;
                found.Add((item.shape.Building,item.shape.Section,d,false));
            }
            return LoiRules.ChooseForm(found,0.001);
        }
        // Floor of a linear element is assigned from its lower physical end,
        // independent of the Revit curve's direction. Keep midpoint for spatial forms.
        internal static XYZ FloorPosition(Element e)
        {
            if(e.Location is LocationCurve lc&&lc.Curve!=null&&lc.Curve.IsBound)
            {
                XYZ a=lc.Curve.GetEndPoint(0),b=lc.Curve.GetEndPoint(1);
                return LoiRules.LowerEndIndex(a.Z,b.Z)==0?a:b;
            }
            return Position(e);
        }
        internal static XYZ Position(Element e)
        {
            if(e.Location is LocationPoint lp)return lp.Point;
            if(e.Location is LocationCurve lc&&lc.Curve!=null&&lc.Curve.IsBound)return lc.Curve.Evaluate(0.5,true);
            var bb=e.get_BoundingBox(null);
            return bb==null?null:bb.Transform.OfPoint((bb.Min+bb.Max)*0.5);
        }
    }
}
