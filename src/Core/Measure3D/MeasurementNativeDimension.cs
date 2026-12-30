using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    // Picks and all Revit API operations run inside the session's ExternalEvent.
    // A true unlocked dimension is the default persistent change. A local
    // SketchPlane may be used for native placement; restore/delete it by default.
    // Only explicit user opt-in permits retaining that working plane on the view.
    // Never create substitute model lines / reference planes or fake references.
    internal static class MeasurementNativeDimension
    {
        sealed class Pick
        {
            internal XYZ Point,Direction;
            internal Reference Reference;
            internal DimensionReferenceKind Kind;
            internal string Stable;
            internal Pick Axis;
        }
        sealed class RejectFailures:IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
            {
                return a.GetFailureMessages().Count>0?FailureProcessingResult.ProceedWithRollBack:FailureProcessingResult.Continue;
            }
        }
        static DimensionVector V(XYZ p)=>p==null?default:new DimensionVector(p.X,p.Y,p.Z);
        static XYZ X(DimensionVector p)=>new XYZ(p.X,p.Y,p.Z);
        static void ValidateView(UIApplication ui,View3D view)
        {
            var active=ui?.ActiveUIDocument;
            if(active==null||view==null||!view.IsValidObject||view.IsTemplate||
                active.Document.IsFamilyDocument||!active.Document.Equals(view.Document)||active.ActiveView?.Id!=view.Id)
                throw new InvalidOperationException("Откройте исходный пространственный вид проекта.");
        }
        static Pick Resolve(Document host,Reference reference,bool allowLinks,bool requestAxis)
        {
            if(reference==null||reference.GlobalPoint==null||!V(reference.GlobalPoint).Finite)
                throw new InvalidOperationException("Revit не вернул точную точку на поверхности.");
            var selected=host.GetElement(reference.ElementId);
            if(selected==null||!selected.IsValidObject)throw new InvalidOperationException("Элемент недоступен.");
            var point=reference.GlobalPoint;
            Transform transform=Transform.Identity;
            Reference localRef=reference;
            RevitLinkInstance sourceLink=null;
            if(selected is RevitLinkInstance link)
            {
                if(!allowLinks)throw new InvalidOperationException("Разрешите выбор элементов из связей.");
                sourceLink=link;
                var doc=link.GetLinkDocument();
                if(doc==null||reference.LinkedElementId==ElementId.InvalidElementId)
                    throw new InvalidOperationException("Не определён элемент связи.");
                selected=doc.GetElement(reference.LinkedElementId);transform=link.GetTotalTransform();
                if(selected==null||!selected.IsValidObject||selected is RevitLinkInstance)
                    throw new InvalidOperationException("Вложенная или недоступная связь не поддерживается.");
                // Same coordinate validation as the height/point picks: never
                // assume a second transform for an implausible linked point.
                var bb=selected.get_BoundingBox(null);
                if(bb==null)throw new InvalidOperationException("Геометрия элемента связи не подтверждена.");
                var local=bb.Transform.Inverse.OfPoint(transform.Inverse.OfPoint(point));double pad=U.Mm(20);
                if(local.X<bb.Min.X-pad||local.X>bb.Max.X+pad||local.Y<bb.Min.Y-pad||local.Y>bb.Max.Y+pad||local.Z<bb.Min.Z-pad||local.Z>bb.Max.Z+pad)
                    throw new InvalidOperationException("Точка не совпадает с выбранным элементом связи.");
                // A reference to the actual linked face/edge, not the instance.
                try{localRef=reference.CreateReferenceInLink();}catch{localRef=null;}
            }
            var result=new Pick{Point=point,Reference=reference};
            if(requestAxis)result.Axis=ResolveAxis(host,selected,sourceLink,transform,point);
            if(localRef==null)return result;
            // Arbitrary picked surface points are enough for a temporary dimension,
            // but native dimensions require exact geometry references. In particular
            // a cylindrical face must not become a fictitious plane or centreline.
            try
            {
                var geo=selected.GetGeometryObjectFromReference(localRef);
                if(geo is Autodesk.Revit.DB.Point vertex)
                {
                    if(transform.OfPoint(vertex.Coord).DistanceTo(point)<=U.Mm(1))result.Kind=DimensionReferenceKind.Point;
                }
                else if(geo is PlanarFace face)
                {
                    var normal=transform.OfVector(face.FaceNormal).Normalize();
                    var origin=transform.OfPoint(face.Origin);
                    if(Math.Abs((point-origin).DotProduct(normal))<=U.Mm(1))
                    {result.Kind=DimensionReferenceKind.Plane;result.Direction=normal;}
                }
                else
                {
                    var line=(geo as Edge)?.AsCurve() as Line??geo as Line;
                    if(line!=null&&line.IsBound)
                    {
                        var a=transform.OfPoint(line.GetEndPoint(0));var b=transform.OfPoint(line.GetEndPoint(1));
                        var len=a.DistanceTo(b);
                        if(len>host.Application.ShortCurveTolerance)
                        {
                            var direction=(b-a).Normalize();
                            var t=(point-a).DotProduct(direction);
                            if(t>=-U.Mm(1)&&t<=len+U.Mm(1)&&(point-a).CrossProduct(direction).GetLength()<=U.Mm(1))
                            {result.Kind=DimensionReferenceKind.LinearEdge;result.Direction=direction;}
                        }
                    }
                }
                if(result.Kind!=DimensionReferenceKind.Unknown)result.Stable=reference.ConvertToStableRepresentation(host);
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch{result.Kind=DimensionReferenceKind.Unknown;result.Stable=null;}
            return result;
        }
        // A straight MEP location curve is actual axis geometry. It is not
        // itself a promise of a dimensionable reference: verify a genuine
        // linear reference from that element and require the referenced line
        // to coincide with the complete original axis, in document coordinates.
        static Pick ResolveAxis(Document host,Element element,RevitLinkInstance link,Transform toHost,XYZ hit)
        {
            try
            {
                if(!(element is MEPCurve)||!(element.Location is LocationCurve loc)||!(loc.Curve is Line axis)||!axis.IsBound)return null;
                var a=axis.GetEndPoint(0);var b=axis.GetEndPoint(1);
                var h0=toHost.OfPoint(a);var h1=toHost.OfPoint(b);
                var tol=U.Mm(.5);
                if(!MeasurementDimensionPolicy.TryAxisPoint(V(h0),V(h1),V(hit),U.Mm(1),out var projected,out var direction))return null;
                var result=new Pick{Point=X(projected),Direction=X(direction),Kind=DimensionReferenceKind.LinearEdge};

                bool TryReference(Reference r)
                {
                    if(r==null||r.ElementId!=element.Id||r.LinkedElementId!=ElementId.InvalidElementId||
                        r.ElementReferenceType!=ElementReferenceType.REFERENCE_TYPE_LINEAR)return false;
                    // A geometry line obtained from a stable reference is
                    // positive evidence. No new Reference(element), guessed
                    // stable strings or synthetic axis geometry.
                    var geo=element.GetGeometryObjectFromReference(r);
                    var line=(geo as Edge)?.AsCurve() as Line??geo as Line;
                    if(line==null||!line.IsBound||
                        !MeasurementDimensionPolicy.SameLineEndpoints(V(a),V(b),V(line.GetEndPoint(0)),V(line.GetEndPoint(1)),tol))return false;
                    var hostRef=link==null?r:r.CreateLinkReference(link);
                    if(hostRef==null||hostRef.ElementId!=(link==null?element.Id:link.Id)||
                        hostRef.LinkedElementId!=(link==null?ElementId.InvalidElementId:element.Id))return false;
                    var stable=hostRef.ConvertToStableRepresentation(host);
                    if(string.IsNullOrEmpty(stable))return false;
                    result.Reference=hostRef;result.Stable=stable;return true;
                }

                try{if(TryReference(axis.Reference))return result;}
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch{}
                // Some MEP curves expose a reference-bearing centre line in
                // non-visible geometry. Only top-level lines of the exact
                // selected element; bounded enumeration, no solid edge guessing.
                try
                {
                    using(var options=new Options{ComputeReferences=true,IncludeNonVisibleObjects=true})
                    {
                        var geometry=element.get_Geometry(options);
                        if(geometry==null)return result;
                        int inspected=0;
                        foreach(var obj in geometry)
                        {
                            if(++inspected>512)break;
                            if(obj is Line line&&line.IsBound&&
                                MeasurementDimensionPolicy.SameLineEndpoints(V(a),V(b),V(line.GetEndPoint(0)),V(line.GetEndPoint(1)),tol))
                            {
                                try{if(TryReference(line.Reference))break;}
                                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                                catch{}
                            }
                        }
                    }
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch{}
                // Exact axis coordinates remain usable for a clearly marked
                // temporary measure even if API offers no native reference.
                return result;
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch{return null;}
        }

        static void Verify(Document doc,View3D view,Dimension dim,MeasurementLocalDimensionPlacement placement,string stableA,string stableB)
        {
            if(dim==null||!dim.IsValidObject||dim.OwnerViewId!=view.Id||dim.IsLocked||dim.References.Size!=2||
                !(dim.Curve is Line curve)||!dim.Value.HasValue||
                !MeasurementDimensionPolicy.ConfirmPlacement(placement,V(dim.Origin),V(curve.Origin),V(curve.Direction),dim.Value.Value))
                throw new InvalidOperationException("Revit разместил размер вне выбранной геометрии или изменил его значение.");
            var actual=new HashSet<string>(StringComparer.Ordinal);
            foreach(Reference r in dim.References)actual.Add(r.ConvertToStableRepresentation(doc));
            if(!actual.SetEquals(new[]{stableA,stableB}))throw new InvalidOperationException("Ссылки созданного размера не совпадают с выбранными.");
        }
        static void ConfigureFailures(Transaction tx)
        {
            var fo=tx.GetFailureHandlingOptions();
            fo.SetFailuresPreprocessor(new RejectFailures());fo.SetClearAfterRollback(true);fo.SetForcedModalHandling(true);
            tx.SetFailureHandlingOptions(fo);
        }
        sealed class ViewSnapshot
        {
            readonly DimensionVector eye,up,forward;readonly bool locked;
            internal ViewSnapshot(View3D view)
            {
                using(var orientation=view.GetOrientation())
                {eye=V(orientation.EyePosition);up=V(orientation.UpDirection);forward=V(orientation.ForwardDirection);}
                locked=view.IsLocked;
            }
            internal bool Matches(View3D view)
            {
                using(var orientation=view.GetOrientation())
                    return locked==view.IsLocked&&eye.Finite&&up.Finite&&forward.Finite&&
                        (V(orientation.EyePosition)-eye).Length<=U.Mm(.1)&&
                        (V(orientation.UpDirection)-up).Length<=1e-8&&
                        (V(orientation.ForwardDirection)-forward).Length<=1e-8;
            }
        }
        static ElementId PlaneId(View3D view)=>view.SketchPlane?.Id??ElementId.InvalidElementId;
        static bool HasLocalPlane(View3D view,MeasurementLocalDimensionPlacement p,DimensionVector normal)
        {
            var sk=view.SketchPlane;if(sk==null)return false;
            using(var pl=sk.GetPlane())
                return MeasurementDimensionPolicy.PlaneMatches(p,normal,V(pl.Origin),V(pl.Normal));
        }

        static bool TryCreate(Document doc,View3D view,Pick a,Pick b,MeasurementLocalDimensionPlacement p,
            DimensionVector normal,bool createPlane,bool retainPlane,out long id,out long retainedId,
            out bool cleanupFailed,out string why)
        {
            id=0;retainedId=0;why="";cleanupFailed=false;
            var priorPlaneId=PlaneId(view);
            var orientation=new ViewSnapshot(view);
            var madePlaneId=ElementId.InvalidElementId;
            HashSet<ElementId> existingPlanes=null;
            if(createPlane)
                using(var collector=new FilteredElementCollector(doc).OfClass(typeof(SketchPlane)))
                    existingPlanes=new HashSet<ElementId>(collector.ToElementIds());
            using(var group=new TransactionGroup(doc,"Размер 3D рядом с элементами"))
            {
                if(group.Start()!=TransactionStatus.Started){why="Revit не разрешил группу транзакций.";return false;}
                bool placingComplete=false;
                try
                {
                    if(createPlane)
                    {
                        // Set the local work plane and commit before calling the
                        // annotation factory. Only this view's SketchPlane is set.
                        using(var tx=new Transaction(doc,"Подготовка локальной рабочей плоскости"))
                        {
                            if(tx.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Revit не разрешил подготовку рабочей плоскости.");
                            ConfigureFailures(tx);
                            using(var geometry=Plane.CreateByNormalAndOrigin(X(normal),X(p.A)))
                            {
                                var sketch=SketchPlane.Create(doc,geometry);
                                var candidateId=sketch.Id;
                                if(candidateId==ElementId.InvalidElementId||candidateId==priorPlaneId||existingPlanes.Contains(candidateId))
                                    throw new InvalidOperationException("Не подтверждён новый собственный идентификатор рабочей плоскости.");
                                madePlaneId=candidateId;
                                view.SketchPlane=sketch;
                            }
                            if(tx.Commit()!=TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit отменил подготовку рабочей плоскости.");
                        }
                        if(PlaneId(view)!=madePlaneId||!HasLocalPlane(view,p,normal))
                            throw new InvalidOperationException("Revit не подтвердил локальную рабочую плоскость.");
                    }
                    ElementId dimId;
                    using(var tx=new Transaction(doc,"Параллельный размер 3D"))
                    {
                        if(tx.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Revit не разрешил транзакцию.");
                        ConfigureFailures(tx);
                        var refs=new ReferenceArray();refs.Append(a.Reference);refs.Append(b.Reference);
                        var dim=doc.Create.NewDimension(view,Line.CreateBound(X(p.A),X(p.B)),refs);
                        doc.Regenerate();Verify(doc,view,dim,p,a.Stable,b.Stable);
                        dimId=dim.Id;
                        if(tx.Commit()!=TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit отменил создание размера.");
                    }
                    Verify(doc,view,doc.GetElement(dimId) as Dimension,p,a.Stable,b.Stable);
                    placingComplete=true;
                    if(createPlane&&!retainPlane)
                    {
                        // Restore the exact previous plane. The Revit 2024
                        // View.SketchPlane setter expressly rejects null; when
                        // there was no prior plane, try removing only our new
                        // plane and require the view's unassigned state to recur.
                        // Rollback the entire group on any dependent deletion.
                        using(var tx=new Transaction(doc,"Восстановление рабочей плоскости"))
                        {
                            if(tx.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Revit не разрешил восстановление рабочей плоскости.");
                            ConfigureFailures(tx);
                            if(priorPlaneId!=ElementId.InvalidElementId)
                            {
                                var previous=doc.GetElement(priorPlaneId) as SketchPlane;
                                if(previous==null)throw new InvalidOperationException("Прежняя рабочая плоскость недоступна.");
                                view.SketchPlane=previous;
                                doc.Regenerate();
                                if(PlaneId(view)!=priorPlaneId)
                                    throw new InvalidOperationException("Не восстановлена прежняя рабочая плоскость.");
                            }
                            if(doc.GetElement(madePlaneId)!=null)
                            {
                                var deleted=doc.Delete(madePlaneId);
                                if(deleted.Count!=1||!deleted.Contains(madePlaneId))
                                    throw new InvalidOperationException("Удаление рабочей плоскости затрагивает другие элементы.");
                            }
                            doc.Regenerate();
                            if(PlaneId(view)!=priorPlaneId)
                                throw new InvalidOperationException("Не восстановлено исходное состояние рабочей плоскости.");
                            Verify(doc,view,doc.GetElement(dimId) as Dimension,p,a.Stable,b.Stable);
                            if(tx.Commit()!=TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit отменил восстановление рабочей плоскости.");
                        }
                        if(PlaneId(view)!=priorPlaneId||doc.GetElement(madePlaneId)!=null)
                            throw new InvalidOperationException("Не подтверждено восстановление рабочей плоскости.");
                    }
                    else if(createPlane)
                    {
                        if(PlaneId(view)!=madePlaneId||!HasLocalPlane(view,p,normal))
                            throw new InvalidOperationException("Не подтверждено сохранение локальной рабочей плоскости.");
                    }
                    else if(PlaneId(view)!=priorPlaneId)
                        throw new InvalidOperationException("Revit неожиданно изменил рабочую плоскость.");
                    if(!orientation.Matches(view))throw new InvalidOperationException("Revit изменил ориентацию или блокировку 3D-вида.");
                    // Verify after every commit and cleanup, before the group
                    // is assimilated; failure rolls back the complete attempt.
                    Verify(doc,view,doc.GetElement(dimId) as Dimension,p,a.Stable,b.Stable);
                    if(group.Assimilate()!=TransactionStatus.Committed)
                        throw new InvalidOperationException("Группа транзакций не подтверждена.");
                    id=dimId.Value;retainedId=createPlane&&retainPlane?madePlaneId.Value:0;return true;
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch(Exception ex)
                {
                    if(group.GetStatus()==TransactionStatus.Started&&group.RollBack()!=TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Не подтверждён откат размера Revit.",ex);
                    if(group.GetStatus()!=TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Не удалось подтвердить состояние транзакции размера.",ex);
                    if(!orientation.Matches(view)||PlaneId(view)!=priorPlaneId||(madePlaneId!=ElementId.InvalidElementId&&doc.GetElement(madePlaneId)!=null))
                        throw new InvalidOperationException("Не подтверждено восстановление рабочей плоскости после отката.",ex);
                    cleanupFailed=placingComplete&&createPlane&&!retainPlane;
                    why=ex.Message;return false;
                }
            }
        }
        internal static MeasurementReadout Create(UIApplication ui,View3D view,bool vertical,bool allowLinks,out bool permanent)
            =>Create(ui,view,vertical,allowLinks,false,false,out permanent);
        internal static MeasurementReadout Create(UIApplication ui,View3D view,bool vertical,bool allowLinks,bool keepLocalPlane,out bool permanent)
            =>Create(ui,view,vertical,allowLinks,keepLocalPlane,false,out permanent);
        internal static MeasurementReadout Create(UIApplication ui,View3D view,bool vertical,bool allowLinks,bool keepLocalPlane,bool dimensionAxes,out bool permanent)
        {
            permanent=false;
            ValidateView(ui,view);
            var active=ui.ActiveUIDocument;var doc=active.Document;var filter=new MeasurementSurfaceSelection(doc,allowLinks);
            var r1=active.Selection.PickObject(ObjectType.PointOnElement,filter,"Укажите первую опорную точку/грань/ребро (Esc — отмена)");
            ValidateView(ui,view);var a=Resolve(doc,r1,allowLinks,dimensionAxes);
            var r2=active.Selection.PickObject(ObjectType.PointOnElement,filter,"Укажите вторую опорную точку/грань/ребро (Esc — отмена)");
            ValidateView(ui,view);var b=Resolve(doc,r2,allowLinks,dimensionAxes);
            bool axisMode=dimensionAxes&&a.Axis!=null&&b.Axis!=null;
            if(axisMode){a=a.Axis;b=b.Axis;}
            var pa=V(a.Point);var pb=V(b.Point);var right=V(view.RightDirection);
            var placement=MeasurementDimensionPolicy.Place(pa,pb,right,vertical);
            string reason=view.IsPerspective?"Перспективный вид не поддерживает постоянные размеры.":
                doc.IsReadOnly||doc.IsModifiable?"Документ недоступен для записи.":"Выбранные ссылки не образуют подтверждённые параллельные опоры в заданной плоскости.";
            bool exactAxis=MeasurementDimensionPolicy.TryNativeAxis(a.Kind,b.Kind,pa,pb,V(a.Direction),V(b.Direction),vertical,out var axis);
            if(axisMode&&exactAxis)placement=MeasurementDimensionPolicy.PlaceNative(pa,pb,right,vertical,axis,a.Kind,V(a.Direction));
            if(dimensionAxes&&!axisMode)reason="Не подтверждены прямые оси обоих элементов. Измерены две выбранные точки, не оси.";
            else if(axisMode&&(a.Stable==null||b.Stable==null))reason="Геометрия осей подтверждена, но Revit не предоставил подлинные линейные ссылки.";
            if(!view.IsPerspective&&!doc.IsReadOnly&&!doc.IsModifiable&&(!dimensionAxes||axisMode)&&
                a.Stable!=null&&b.Stable!=null&&!string.Equals(a.Stable,b.Stable,StringComparison.Ordinal)&&exactAxis)
            {
                var local=MeasurementDimensionPolicy.PlaceNative(pa,pb,right,vertical,axis,a.Kind,V(a.Direction));
                placement=local;
                if(local.Value<=doc.Application.ShortCurveTolerance)
                    reason="Расстояние слишком мало для создания размерной линии Revit.";
                else if(!MeasurementDimensionPolicy.TryWorkPlane(local,pa,V(view.ViewDirection),out var normal))
                    reason="Локальная рабочая плоскость видна с ребра. Поверните 3D-вид.";
                else
                {
                    long id=0,retainedId=0;
                    bool success=false,cleanupFailed=false;
                    // Reuse a suitable existing plane, or try a null work plane
                    // directly before creating any new element.
                    if(PlaneId(view)==ElementId.InvalidElementId||HasLocalPlane(view,local,normal))
                        success=TryCreate(doc,view,a,b,local,normal,false,false,out id,out retainedId,out _,out reason);
                    if(!success)
                        success=TryCreate(doc,view,a,b,local,normal,true,false,out id,out retainedId,out cleanupFailed,out reason);
                    // A second attempt that retains the local plane is permitted
                    // only if a genuine dimension was already verified and the
                    // cleanup failed, and the user explicitly opted in.
                    if(!success&&cleanupFailed&&keepLocalPlane)
                        success=TryCreate(doc,view,a,b,local,normal,true,true,out id,out retainedId,out _,out reason);
                    if(success)
                    {
                        permanent=true;
                        string planeInfo=retainedId==0?"Рабочая плоскость и ориентация вида не изменены.":
                            "По вашей настройке сохранена локальная рабочая плоскость этого вида (ID "+retainedId+"). Ориентация вида не изменена.";
                        return new MeasurementReadout{Title=(axisMode?"Размер Revit по осям: ":"Размер Revit: ")+MeasurementElement.Mm(local.Value),
                            Detail=(axisMode?"Размер привязан к действительным линейным ссылкам осей выбранных элементов. ":"Обычный параллельный размер создан рядом с выбранными опорами в активном 3D-виде. ")+"ID "+id+". "+planeInfo};
                    }
                    if(cleanupFailed&&!keepLocalPlane)
                        reason+=" Revit требует сохранить локальную рабочую плоскость: включите соответствующую настройку и повторите.";
                }
            }
            string axisInfo=axisMode?(exactAxis?" Расстояние перпендикулярно параллельным осям.":" Проекция между выбранными точками осей; это не перпендикулярное расстояние между осями."):"";
            var result=new MeasurementReadout{Title="Временный "+(vertical?"вертикальный":"горизонтальный")+(axisMode?" размер по осям: ":" размер: ")+MeasurementElement.Mm(placement.Value),
                Detail=reason+axisInfo+" Показан временный размер возле выбранных точек; постоянный размер Revit не создан. Модель не изменена."};
            var pA=X(placement.A);var pB=X(placement.B);
            result.Lines.Add(new MeasurementGraphicLine{A=pA,B=pB,Label=MeasurementElement.Mm(placement.Value),Color=vertical?2:0});
            if(a.Point.DistanceTo(pA)>U.Mm(.1))result.Lines.Add(new MeasurementGraphicLine{A=a.Point,B=pA,Label="",Color=1});
            if(b.Point.DistanceTo(pB)>U.Mm(.1))result.Lines.Add(new MeasurementGraphicLine{A=b.Point,B=pB,Label="",Color=1});
            return result;
        }
    }
}
