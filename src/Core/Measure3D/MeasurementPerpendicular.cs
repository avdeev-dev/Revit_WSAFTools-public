using System;
using System.Collections.Generic;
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

        sealed class Resolved
        {
            internal Target Target;
            internal Element Element;
        }

        // A single resolver for both modes: retain exact geometry identity,
        // validate the clicked surface and, when needed, recover symbol-space
        // geometry using its real accumulated transformation.
        static Resolved Resolve(Document host,Reference pick,bool allowLinks,string label,
            Func<GeometryObject,Transform,XYZ,Element,Transform,Target> evaluate)
        {
            if(host==null||pick==null||!Finite(pick.GlobalPoint))
                throw new InvalidOperationException("Revit не вернул точную точку на поверхности.");
            var element=host.GetElement(pick.ElementId);
            if(element==null||!element.IsValidObject)throw new InvalidOperationException(label+" опора недоступна.");
            var hit=pick.GlobalPoint;var transform=Transform.Identity;var localRef=pick;
            if(element is RevitLinkInstance link)
            {
                if(!allowLinks)throw new InvalidOperationException("Разрешите выбор элементов из связей.");
                var doc=link.GetLinkDocument();
                if(doc==null||pick.LinkedElementId==ElementId.InvalidElementId)
                    throw new InvalidOperationException("Выберите конкретную поверхность в загруженной связи.");
                element=doc.GetElement(pick.LinkedElementId);
                if(element==null||!element.IsValidObject||element is RevitLinkInstance)
                    throw new InvalidOperationException("Вложенная или недоступная связь не поддерживается.");
                transform=link.GetTotalTransform();localRef=pick.CreateReferenceInLink();
            }
            // Projection/intersection distances are invariant only under a
            // confirmed rigid/reflected transformation, not arbitrary scaling.
            if(!transform.IsConformal||Math.Abs(transform.Scale-1)>1e-8||localRef==null||localRef.ElementId!=element.Id)
                throw new InvalidOperationException("Не подтверждены координаты или геометрическая ссылка опоры.");

            var selected=element;var elementToHost=transform;
            Func<GeometryObject,Transform,Target> probe=(g,t)=>evaluate(g,t,hit,selected,elementToHost);
            GeometryObject geo=null;
            try{geo=element.GetGeometryObjectFromReference(localRef);}
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch{} // exact stable-symbol lookup remains available
            var target=probe(geo,transform);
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
                        target=FindExact(geometry,transform,element.Document,stable,probe,ref visited,0);
                    }
                }
            }
            if(target==null)throw new InvalidOperationException("Не подтверждена выбранная грань/кромка "+(label=="Первая"?"первой":"второй")+" опоры. Выберите другую поверхность.");
            if(!string.IsNullOrEmpty(target.Error))throw new InvalidOperationException(target.Error);
            return new Resolved{Target=target,Element=element};
        }

        internal static MeasurementReadout Between(Document host,XYZ first,Reference second,MeasurementDirection direction,bool allowLinks)
        {
            if(!Finite(first))throw new InvalidOperationException("Revit не вернул точную точку на поверхности.");
            if(direction==MeasurementDirection.Spatial)throw new InvalidOperationException("Свободный замер не является перпендикуляром.");
            var resolved=Resolve(host,second,allowLinks,"Вторая",(g,t,hit,e,et)=>TryTarget(g,t,first,hit));
            var target=resolved.Target;var element=resolved.Element;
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

        // Navisworks-like start-surface lock: two clicks only. Revit provides
        // the actual first face normal, then an exact native intersection
        // with the selected second finite geometry decides the endpoint.
        internal static MeasurementReadout FromFirst(Document host,Reference first,Reference second,MeasurementDirection direction,bool allowLinks)
        {
            if(direction==MeasurementDirection.Spatial)throw new InvalidOperationException("Свободный замер не является перпендикуляром.");
            var start=Resolve(host,first,allowLinks,"Первая",(g,t,hit,e,et)=>TryFirstFace(g,t,hit)).Target;
            var firstPoint=start.Foot;var normal=start.NormalOrTangent;
            // Validate chosen direction before searching. A zero segment with
            // real normal uses directional compatibility in the pure policy.
            if(MeasurementPerpendicularPolicy.Validate(P(firstPoint),P(firstPoint),P(normal),true,true,direction,out _)
                !=MeasurementPerpendicularStatus.Confirmed)
                throw new InvalidOperationException("Нормаль первой грани не совпадает с заданным направлением. Выберите «Авто» или другую грань.");
            var resolved=Resolve(host,second,allowLinks,"Вторая",(g,t,hit,e,et)=>TryLockedTarget(g,t,hit,e,et,firstPoint,normal,direction));
            var target=resolved.Target;
            if(MeasurementPerpendicularPolicy.Validate(P(firstPoint),P(target.Foot),P(normal),true,true,direction,out var magnitude)
                !=MeasurementPerpendicularStatus.Confirmed)
                throw new InvalidOperationException("Не подтверждён перпендикуляр от первой грани до второй опоры.");
            var result=new MeasurementReadout{Title="По нормали первой грани: "+MeasurementElement.Mm(magnitude),
                Detail="Нормаль зафиксирована по первому щелчку; конец — фактическое пересечение с выбранной конечной геометрией второй опоры (ID "+resolved.Element.Id.Value+"). Второй щелчок задаёт опору и сторону, а не произвольную точку линии."};
            result.Lines.Add(new MeasurementGraphicLine{A=firstPoint,B=target.Foot,Label=MeasurementElement.Mm(magnitude),Color=direction==MeasurementDirection.Vertical?2:0});
            return result;
        }

        static Target TryFirstFace(GeometryObject geometry,Transform toHost,XYZ hit)
        {
            if(geometry==null||!toHost.IsConformal||Math.Abs(toHost.Scale-1)>1e-8)return null;
            var localHit=toHost.Inverse.OfPoint(hit);if(!Finite(localHit))return null;
            bool matched=false;
            try
            {
                if(geometry is Face face)
                {
                    var click=face.Project(localHit);
                    if(!FacePoint(face,click,out var p)||p.DistanceTo(localHit)>U.Mm(1))return null;
                    matched=true;
                    var n=toHost.OfVector(face.ComputeNormal(click.UVPoint));var start=toHost.OfPoint(p);
                    if(!Finite(n)||!Finite(start)||n.GetLength()<1e-8)
                        return new Target{Error="Не подтверждена нормаль первой грани."};
                    return new Target{Foot=start,NormalOrTangent=n,Inside=true,Face=true};
                }
                var curve=(geometry as Edge)?.AsCurve()??geometry as Curve;
                if(curve==null||!curve.IsBound)return null;
                if(CurvePoint(curve,curve.Project(localHit),out var q)&&q.DistanceTo(localHit)<=U.Mm(1))
                    return new Target{Error="Выберите грань первым щелчком: у кромки/кривой нет однозначной нормали поверхности."};
                return null;
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch{return matched?new Target{Error="Не удалось вычислить нормаль первой грани."}:null;}
        }

        // Bounding boxes are used ONLY to bound an intersection search
        // through a selected element. The actual measurement endpoints are
        // verified native intersections with Face/Curve, never box corners.
        static bool TrySearchLine(Element element,Transform elementToHost,Transform geometryToHost,XYZ first,XYZ normal,
            out Line line)
        {
            line=null;
            var box=element.get_BoundingBox(null);
            if(box==null||!Finite(box.Min)||!Finite(box.Max)||box.Min.X>box.Max.X||box.Min.Y>box.Max.Y||box.Min.Z>box.Max.Z)return false;
            var corners=new List<MeasurePoint>();
            for(int i=0;i<8;i++)
            {
                var q=new XYZ((i&1)==0?box.Min.X:box.Max.X,(i&2)==0?box.Min.Y:box.Max.Y,(i&4)==0?box.Min.Z:box.Max.Z);
                var p=elementToHost.OfPoint(box.Transform.OfPoint(q));
                if(!Finite(p))return false;
                corners.Add(P(p));
            }
            double margin=Math.Max(U.Mm(10),element.Document.Application.ShortCurveTolerance*2);
            if(!MeasurementPerpendicularPolicy.TryBoundedAxis(P(first),P(normal),corners,margin,out var a,out var b))return false;
            var inv=geometryToHost.Inverse;
            var start=inv.OfPoint(new XYZ(a.X,a.Y,a.Z));var end=inv.OfPoint(new XYZ(b.X,b.Y,b.Z));
            if(!Finite(start)||!Finite(end)||!XYZ.IsWithinLengthLimits(start)||!XYZ.IsWithinLengthLimits(end)||
                start.DistanceTo(end)<=element.Document.Application.ShortCurveTolerance)return false;
            line=Line.CreateBound(start,end);return true;
        }

        static Target TryLockedTarget(GeometryObject geometry,Transform toHost,XYZ hit,Element element,Transform elementToHost,
            XYZ first,XYZ normal,MeasurementDirection direction)
        {
            if(geometry==null||!toHost.IsConformal||Math.Abs(toHost.Scale-1)>1e-8)return null;
            var localHit=toHost.Inverse.OfPoint(hit);if(!Finite(localHit))return null;
            bool matched=false;
            try
            {
                var face=geometry as Face;
                var curve=face==null?((geometry as Edge)?.AsCurve()??geometry as Curve):null;
                if(face!=null)
                {
                    if(!FacePoint(face,face.Project(localHit),out var q)||q.DistanceTo(localHit)>U.Mm(1))return null;
                }
                else
                {
                    if(curve==null||!curve.IsBound||!CurvePoint(curve,curve.Project(localHit),out var q)||
                        q.DistanceTo(localHit)>U.Mm(1))return null;
                }
                matched=true;
                if(!TrySearchLine(element,elementToHost,toHost,first,normal,out var ray))
                    return new Target{Error="Не подтверждён конечный диапазон поиска на второй опоре."};
                var hits=new List<MeasurementLockedHit>();
                using(ray)
                {
                    if(face!=null)
                    {
                        var comparison=face.Intersect(ray,out IntersectionResultArray intersections);
                        if(comparison!=SetComparisonResult.Overlap||intersections==null)
                            return new Target{Error="Нормаль первой грани не имеет однозначного пересечения с выбранной второй гранью."};
                        if(intersections.Size>256)return new Target{Error="Слишком много пересечений второй грани; выберите другую опору."};
                        foreach(IntersectionResult r in intersections)
                        {
                            // Face.Intersect: Parameter is raw parameter of the
                            // bounded line; UVPoint belongs to the actual face.
                            if(!FacePoint(face,r,out var foot)||!MeasurementMath.Finite(r.Parameter)||!ray.IsInside(r.Parameter)||
                                ray.Evaluate(r.Parameter,false).DistanceTo(foot)>U.Mm(.1))continue;
                            var p=toHost.OfPoint(foot);
                            if(Finite(p))hits.Add(new MeasurementLockedHit(P(p),true));
                        }
                    }
                    else
                    {
                        var comparison=curve.Intersect(ray,out IntersectionResultArray intersections);
                        // For two bounded curves, Subset with a single
                        // intersection may mean endpoint contact; Equal or
                        // Superset/overlapping intervals aren't unique hits.
                        if((comparison!=SetComparisonResult.Overlap&&comparison!=SetComparisonResult.Subset)||intersections==null)
                            return new Target{Error="Нормаль первой грани не имеет однозначного пересечения с выбранной конечной кромкой."};
                        if(intersections.Size>256||(comparison==SetComparisonResult.Subset&&intersections.Size!=1))
                            return new Target{Error="Пересечение выбранной кромки неоднозначно."};
                        foreach(IntersectionResult r in intersections)
                        {
                            // Curve.Intersect(ray): UV.U is target curve raw
                            // parameter; UV.V is the bounded line raw parameter.
                            if(r==null||!Finite(r.UVPoint)||!Finite(r.XYZPoint)||
                                !curve.IsInside(r.UVPoint.U)||!ray.IsInside(r.UVPoint.V))continue;
                            var foot=curve.Evaluate(r.UVPoint.U,false);var linePoint=ray.Evaluate(r.UVPoint.V,false);
                            if(!Finite(foot)||!Finite(linePoint)||foot.DistanceTo(linePoint)>U.Mm(.1)||
                                foot.DistanceTo(r.XYZPoint)>U.Mm(.1))continue;
                            var p=toHost.OfPoint(foot);
                            if(Finite(p))hits.Add(new MeasurementLockedHit(P(p),true));
                        }
                    }
                }
                var status=MeasurementPerpendicularPolicy.ChooseLockedHit(P(first),P(normal),P(hit),hits,direction,out var picked,out _);
                if(status!=MeasurementPerpendicularStatus.Confirmed)
                    return new Target{Error=status==MeasurementPerpendicularStatus.WrongDirection?
                        "Нормаль первой грани не совпадает с заданным направлением. Выберите «Авто» или другую грань.":
                        "Нормаль первой грани не пересекает фактическую конечную геометрию второй опоры в указанную щелчком сторону. Выберите другую опору или режим перпендикуляра ко второй грани."};
                return new Target{Foot=new XYZ(picked.X,picked.Y,picked.Z),NormalOrTangent=normal,Inside=true,Face=true};
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch{return matched?new Target{Error="Не удалось вычислить фактическое пересечение нормали первой грани со второй опорой."}:null;}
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
        static Target FindExact(GeometryElement geometry,Transform toHost,Document doc,string stable,Func<GeometryObject,Transform,Target> probe,ref int visited,int depth)
        {
            if(geometry==null||depth>8)return null;
            foreach(var obj in geometry)
            {
                if(++visited>4096)return null;
                if(obj is GeometryInstance instance)
                {
                    var found=FindExact(instance.GetSymbolGeometry(),toHost.Multiply(instance.Transform),doc,stable,probe,ref visited,depth+1);
                    if(found!=null)return found;
                }
                else if(obj is Solid solid)
                {
                    foreach(Face face in solid.Faces)
                    {
                        if(++visited>4096)return null;
                        if(Exact(face.Reference,doc,stable))
                        {var found=probe(face,toHost);if(found!=null)return found;}
                    }
                    foreach(Edge edge in solid.Edges)
                    {
                        if(++visited>4096)return null;
                        if(Exact(edge.Reference,doc,stable))
                        {var found=probe(edge,toHost);if(found!=null)return found;}
                    }
                }
                else if(obj is Curve curve&&Exact(curve.Reference,doc,stable))
                {var found=probe(curve,toHost);if(found!=null)return found;}
            }
            return null;
        }
    }
}
