using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    // Picks and all Revit API operations run inside the session's ExternalEvent.
    // The only permitted persistent change is a genuine unlocked host dimension.
    // Never set the existing work plane or create substitute / reference geometry.
    internal static class MeasurementNativeDimension
    {
        sealed class Pick
        {
            internal XYZ Point,Direction;
            internal Reference Reference;
            internal DimensionReferenceKind Kind;
            internal string Stable;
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
        static Pick Resolve(Document host,Reference reference,bool allowLinks)
        {
            if(reference==null||reference.GlobalPoint==null||!V(reference.GlobalPoint).Finite)
                throw new InvalidOperationException("Revit не вернул точную точку на поверхности.");
            var selected=host.GetElement(reference.ElementId);
            if(selected==null||!selected.IsValidObject)throw new InvalidOperationException("Элемент недоступен.");
            var point=reference.GlobalPoint;
            Transform transform=Transform.Identity;
            Reference localRef=reference;
            if(selected is RevitLinkInstance link)
            {
                if(!allowLinks)throw new InvalidOperationException("Разрешите выбор элементов из связей.");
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
                try{localRef=reference.CreateReferenceInLink();}catch{return new Pick{Point=point};}
            }
            var result=new Pick{Point=point,Reference=reference};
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
        static bool TryCreate(Document doc,View3D view,Pick a,Pick b,MeasurementLocalDimensionPlacement p,out long id,out string why)
        {
            id=0;why="";
            using(var group=new TransactionGroup(doc,"Размер 3D рядом с элементами"))
            {
                if(group.Start()!=TransactionStatus.Started){why="Revit не разрешил группу транзакций.";return false;}
                try
                {
                    ElementId dimId;
                    using(var tx=new Transaction(doc,"Параллельный размер 3D"))
                    {
                        if(tx.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Revit не разрешил транзакцию.");
                        var fo=tx.GetFailureHandlingOptions();
                        fo.SetFailuresPreprocessor(new RejectFailures());fo.SetClearAfterRollback(true);fo.SetForcedModalHandling(true);
                        tx.SetFailureHandlingOptions(fo);
                        var refs=new ReferenceArray();refs.Append(a.Reference);refs.Append(b.Reference);
                        // No work-plane dependency in our coordinates: physical
                        // line is already in the requested plane next to picks.
                        var dim=doc.Create.NewDimension(view,Line.CreateBound(X(p.A),X(p.B)),refs);
                        doc.Regenerate();Verify(doc,view,dim,p,a.Stable,b.Stable);
                        dimId=dim.Id;
                        if(tx.Commit()!=TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit отменил создание размера.");
                    }
                    // Verify the actual committed state while group rollback is
                    // still possible (including Revit moving a size at commit).
                    Verify(doc,view,doc.GetElement(dimId) as Dimension,p,a.Stable,b.Stable);
                    if(group.Assimilate()!=TransactionStatus.Committed)
                        throw new InvalidOperationException("Группа транзакций не подтверждена.");
                    id=dimId.Value;return true;
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch(Exception ex)
                {
                    if(group.GetStatus()==TransactionStatus.Started&&group.RollBack()!=TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Не подтверждён откат размера Revit.",ex);
                    // Never promise a read-only fallback on an unconfirmed state.
                    if(group.GetStatus()!=TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Не удалось подтвердить состояние транзакции размера.",ex);
                    why=ex.Message;return false;
                }
            }
        }
        internal static MeasurementReadout Create(UIApplication ui,View3D view,bool vertical,bool allowLinks,out bool permanent)
        {
            permanent=false;
            ValidateView(ui,view);
            var active=ui.ActiveUIDocument;var doc=active.Document;var filter=new MeasurementSurfaceSelection(doc,allowLinks);
            var r1=active.Selection.PickObject(ObjectType.PointOnElement,filter,"Укажите первую опорную точку/грань/ребро (Esc — отмена)");
            ValidateView(ui,view);var a=Resolve(doc,r1,allowLinks);
            var r2=active.Selection.PickObject(ObjectType.PointOnElement,filter,"Укажите вторую опорную точку/грань/ребро (Esc — отмена)");
            ValidateView(ui,view);var b=Resolve(doc,r2,allowLinks);
            var pa=V(a.Point);var pb=V(b.Point);var right=V(view.RightDirection);
            var placement=MeasurementDimensionPolicy.Place(pa,pb,right,vertical);
            string reason=view.IsPerspective?"Перспективный вид не поддерживает постоянные размеры.":
                doc.IsReadOnly||doc.IsModifiable?"Документ недоступен для записи.":"Выбранные ссылки не образуют подтверждённые параллельные опоры в заданной плоскости.";
            if(!view.IsPerspective&&!doc.IsReadOnly&&!doc.IsModifiable&&
                a.Stable!=null&&b.Stable!=null&&!string.Equals(a.Stable,b.Stable,StringComparison.Ordinal)&&
                MeasurementDimensionPolicy.TryNativeAxis(a.Kind,b.Kind,pa,pb,V(a.Direction),V(b.Direction),vertical,out var axis))
            {
                var local=MeasurementDimensionPolicy.Place(pa,pb,right,vertical,axis);
                if(local.Value>doc.Application.ShortCurveTolerance)
                {
                    if(TryCreate(doc,view,a,b,local,out long id,out reason))
                    {
                        permanent=true;
                        return new MeasurementReadout{Title="Размер Revit: "+MeasurementElement.Mm(local.Value),
                            Detail="Обычный параллельный размер создан рядом с выбранными опорами в активном 3D-виде. ID "+id+". Рабочая плоскость и ориентация вида не изменены."};
                    }
                    // Retain the proven reference distance on the temporary
                    // overlay, rather than altering the native attempt silently.
                    placement=local;
                }
                else reason="Расстояние слишком мало для создания размерной линии Revit.";
            }
            var result=new MeasurementReadout{Title="Временный "+(vertical?"вертикальный":"горизонтальный")+" размер: "+MeasurementElement.Mm(placement.Value),
                Detail=reason+" Показан временный размер возле выбранных точек; постоянный размер Revit не создан. Модель не изменена."};
            var pA=X(placement.A);var pB=X(placement.B);
            result.Lines.Add(new MeasurementGraphicLine{A=pA,B=pB,Label=MeasurementElement.Mm(placement.Value),Color=vertical?2:0});
            if(a.Point.DistanceTo(pA)>U.Mm(.1))result.Lines.Add(new MeasurementGraphicLine{A=a.Point,B=pA,Label="",Color=1});
            if(b.Point.DistanceTo(pB)>U.Mm(.1))result.Lines.Add(new MeasurementGraphicLine{A=b.Point,B=pB,Label="",Color=1});
            return result;
        }
    }
}
