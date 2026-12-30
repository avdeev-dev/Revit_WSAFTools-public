using System;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    // A read-only native geometry query. The second click identifies the
    // target face/curve, not the other endpoint of the measurement.
    internal static class MeasurementPerpendicular
    {
        sealed class Target
        {
            internal XYZ Foot,NormalOrTangent;
            internal bool Face,Inside;
            internal string Error;
        }
        static bool Finite(XYZ p)=>p!=null&&MeasurementMath.Finite(p.X)&&MeasurementMath.Finite(p.Y)&&MeasurementMath.Finite(p.Z);
        static bool Finite(UV p)=>p!=null&&MeasurementMath.Finite(p.U)&&MeasurementMath.Finite(p.V);
        static MeasurePoint P(XYZ p)=>new MeasurePoint(p.X,p.Y,p.Z);

        internal static MeasurementReadout Between(Document host,XYZ first,Reference second,MeasurementDirection direction,bool allowLinks)
        {
            if(host==null||!Finite(first)||second==null||!Finite(second.GlobalPoint))
                throw new InvalidOperationException("Revit не вернул точную точку на поверхности.");
            if(direction==MeasurementDirection.Spatial)throw new InvalidOperationException("Свободный замер не является перпендикуляром.");
            var element=host.GetElement(second.ElementId);
            if(element==null||!element.IsValidObject)throw new InvalidOperationException("Вторая опора недоступна.");
            var hit=second.GlobalPoint;var transform=Transform.Identity;var localRef=second;
            if(element is RevitLinkInstance link)
            {
                if(!allowLinks)throw new InvalidOperationException("Разрешите выбор элементов из связей.");
                var doc=link.GetLinkDocument();
                if(doc==null||second.LinkedElementId==ElementId.InvalidElementId)
                    throw new InvalidOperationException("Выберите конкретную поверхность в загруженной связи.");
                element=doc.GetElement(second.LinkedElementId);
                if(element==null||!element.IsValidObject||element is RevitLinkInstance)
                    throw new InvalidOperationException("Вложенная или недоступная связь не поддерживается.");
                transform=link.GetTotalTransform();localRef=second.CreateReferenceInLink();
            }
            // Projection in transformed coordinates is a true closest point
            // only for a conformal (rigid/reflected) coordinate transformation.
            if(!transform.IsConformal||Math.Abs(transform.Scale-1)>1e-8||localRef==null||localRef.ElementId!=element.Id)
                throw new InvalidOperationException("Не подтверждены координаты или геометрическая ссылка второй опоры.");

            GeometryObject geo=null;
            try{geo=element.GetGeometryObjectFromReference(localRef);}
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch{} // exact stable-symbol lookup remains available
            var target=TryTarget(geo,transform,first,hit);
            if(target==null)
            {
                // In a family, GetGeometryObjectFromReference may return a
                // symbol-space object. Use only the EXACT stable reference in
                // original symbol geometry and its real accumulated transform.
                // Never choose a different face by proximity or bounding box.
                string stable=localRef.ConvertToStableRepresentation(element.Document);
                if(!string.IsNullOrEmpty(stable))
                {
                    using(var options=new Options{ComputeReferences=true,IncludeNonVisibleObjects=false})
                    {
                        var geometry=element.get_Geometry(options);int visited=0;
                        target=FindExact(geometry,transform,element.Document,stable,first,hit,ref visited,0);
                    }
                }
            }
            if(target==null)throw new InvalidOperationException("Не подтверждена выбранная грань/кромка второй опоры. Выберите другую поверхность.");
            if(!string.IsNullOrEmpty(target.Error))throw new InvalidOperationException(target.Error);
            var status=MeasurementPerpendicularPolicy.Validate(P(first),P(target.Foot),P(target.NormalOrTangent),
                target.Face,target.Inside,direction,out var magnitude);
            switch(status)
            {
                case MeasurementPerpendicularStatus.OutsideTarget:
                    throw new InvalidOperationException("Основание перпендикуляра вне выбранной грани/кромки или в проёме. Выберите другую опору.");
                case MeasurementPerpendicularStatus.NotPerpendicular:
                    throw new InvalidOperationException("Ближайшая точка не образует истинный угол 90° с выбранной опорой. Выберите другую грань/кромку.");
                case MeasurementPerpendicularStatus.WrongDirection:
                    throw new InvalidOperationException("Перпендикуляр к выбранной опоре не совпадает с заданным направлением. Выберите «Авто» или другую опору.");
                case MeasurementPerpendicularStatus.Confirmed:break;
                default:throw new InvalidOperationException("Не удалось подтвердить действительный перпендикуляр.");
            }
            var detail=target.Face?"По нормали к фактической грани второй опоры.":"Под 90° к касательной фактической кромки второй опоры.";
            var result=new MeasurementReadout{Title="Перпендикуляр: "+MeasurementElement.Mm(magnitude),
                Detail=detail+" Вторая точка замера — основание перпендикуляра на конечной геометрии, а не место щелчка. ID опоры "+element.Id.Value+"."};
            result.Lines.Add(new MeasurementGraphicLine{A=first,B=target.Foot,Label=MeasurementElement.Mm(magnitude),Color=direction==MeasurementDirection.Vertical?2:0});
            return result;
        }

        // Null means the clicked location could not be validated against this
        // geometry/transform: try the SAME stable reference in instance geometry.
        // Once the click matches, projection failure is final for this target.
        static Target TryTarget(GeometryObject geometry,Transform toHost,XYZ first,XYZ hit)
        {
            if(geometry==null||!toHost.IsConformal||Math.Abs(toHost.Scale-1)>1e-8)return null;
            var inverse=toHost.Inverse;var localHit=inverse.OfPoint(hit);var localFirst=inverse.OfPoint(first);
            if(!Finite(localHit)||!Finite(localFirst))return null;
            bool matched=false;
            try
            {
                if(geometry is Face face)
                {
                    var clicked=face.Project(localHit);
                    if(!FacePoint(face,clicked,out var clickedPoint)||clickedPoint.DistanceTo(localHit)>U.Mm(1))return null;
                    matched=true;
                    var projected=face.Project(localFirst);
                    if(!FacePoint(face,projected,out var foot))return new Target{Error="Основание перпендикуляра вне выбранной грани, в проёме или не определено."};
                    var n=toHost.OfVector(face.ComputeNormal(projected.UVPoint));var p=toHost.OfPoint(foot);
                    if(!Finite(n)||!Finite(p))return new Target{Error="Не подтверждена нормаль выбранной грани."};
                    return new Target{Foot=p,NormalOrTangent=n,Inside=true,Face=true};
                }
                var curve=(geometry as Edge)?.AsCurve()??geometry as Curve;
                if(curve==null||!curve.IsBound)return null;
                var click=curve.Project(localHit);
                if(!CurvePoint(curve,click,out var cp)||cp.DistanceTo(localHit)>U.Mm(1))return null;
                matched=true;
                var pr=curve.Project(localFirst);
                if(!CurvePoint(curve,pr,out var q))return new Target{Error="Основание перпендикуляра вне конечной кромки или не определено."};
                using(var derivatives=curve.ComputeDerivatives(pr.Parameter,false))
                {
                    var tangent=toHost.OfVector(derivatives.BasisX);var ft=toHost.OfPoint(q);
                    if(!Finite(tangent)||!Finite(ft))return new Target{Error="Не подтверждена касательная выбранной кромки."};
                    return new Target{Foot=ft,NormalOrTangent=tangent,Inside=true,Face=false};
                }
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch{return matched?new Target{Error="Не удалось вычислить перпендикуляр на выбранной конечной геометрии."}:null;}
        }
        static bool FacePoint(Face face,IntersectionResult projection,out XYZ point)
        {
            point=null;
            if(projection==null||!Finite(projection.UVPoint)||!Finite(projection.XYZPoint)||!face.IsInside(projection.UVPoint))return false;
            var evaluated=face.Evaluate(projection.UVPoint);
            if(!Finite(evaluated)||evaluated.DistanceTo(projection.XYZPoint)>U.Mm(.1))return false;
            point=evaluated;return true;
        }
        static bool CurvePoint(Curve curve,IntersectionResult projection,out XYZ point)
        {
            point=null;
            if(projection==null||!MeasurementMath.Finite(projection.Parameter)||!Finite(projection.XYZPoint)||
                !curve.IsBound||!curve.IsInside(projection.Parameter))return false;
            var evaluated=curve.Evaluate(projection.Parameter,false);
            if(!Finite(evaluated)||evaluated.DistanceTo(projection.XYZPoint)>U.Mm(.1))return false;
            point=evaluated;return true;
        }
        static bool Exact(Reference candidate,Document doc,string stable)
        {
            try{return candidate!=null&&string.Equals(candidate.ConvertToStableRepresentation(doc),stable,StringComparison.Ordinal);}
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch{return false;}
        }
        static Target FindExact(GeometryElement geometry,Transform toHost,Document doc,string stable,XYZ first,XYZ hit,ref int visited,int depth)
        {
            if(geometry==null||depth>8)return null;
            foreach(var obj in geometry)
            {
                if(++visited>4096)return null;
                if(obj is GeometryInstance instance)
                {
                    var found=FindExact(instance.GetSymbolGeometry(),toHost.Multiply(instance.Transform),doc,stable,first,hit,ref visited,depth+1);
                    if(found!=null)return found;
                }
                else if(obj is Solid solid)
                {
                    foreach(Face face in solid.Faces)
                    {
                        if(++visited>4096)return null;
                        if(Exact(face.Reference,doc,stable))
                        {var found=TryTarget(face,toHost,first,hit);if(found!=null)return found;}
                    }
                    foreach(Edge edge in solid.Edges)
                    {
                        if(++visited>4096)return null;
                        if(Exact(edge.Reference,doc,stable))
                        {var found=TryTarget(edge,toHost,first,hit);if(found!=null)return found;}
                    }
                }
                else if(obj is Curve curve&&Exact(curve.Reference,doc,stable))
                {var found=TryTarget(curve,toHost,first,hit);if(found!=null)return found;}
            }
            return null;
        }
    }
}
