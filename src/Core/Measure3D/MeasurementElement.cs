using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    internal sealed class MeasurementReadout
    {
        internal string Title,Detail;
        internal readonly List<MeasurementGraphicLine> Lines=new List<MeasurementGraphicLine>();
    }
    internal static class MeasurementElement
    {
        internal static XYZ ToXyz(MeasurePoint p)=>new XYZ(p.X,p.Y,p.Z);
        internal static MeasurePoint Point(XYZ p)=>p==null?throw new ArgumentException("Revit не вернул точную точку на поверхности."):new MeasurePoint(p.X,p.Y,p.Z);
        internal static string Mm(double value,bool signed=false)=>MeasurementMath.Mm(value,signed);
        internal static MeasurementReadout Between(XYZ a,XYZ b,bool components)
        {
            var m=MeasurementMath.Distance(Point(a),Point(b));
            var r=new MeasurementReadout{Title="Расстояние 3D: "+Mm(m.Spatial),Detail=$"По горизонтали: {Mm(m.Horizontal)}\nПерепад высоты ΔZ: {Mm(m.Dz,true)}\nΔX: {Mm(m.Dx,true)}     ΔY: {Mm(m.Dy,true)}\nКоординаты — внутренние оси основной модели; выбранные точки на поверхности."};
            r.Lines.Add(new MeasurementGraphicLine{A=a,B=b,Label=Mm(m.Spatial),Color=0});
            if(components&&m.Horizontal>U.Mm(0.1)&&Math.Abs(m.Dz)>U.Mm(0.1))
            {
                var corner=new XYZ(b.X,b.Y,a.Z);
                r.Lines.Add(new MeasurementGraphicLine{A=a,B=corner,Label=Mm(m.Horizontal),Color=1});
                r.Lines.Add(new MeasurementGraphicLine{A=corner,B=b,Label=Mm(m.Dz,true),Color=1});
            }
            return r;
        }
        internal static Element ResolveInsulationHost(Element element)
        {
            if(element is InsulationLiningBase insulation)
            {
                var host=element.Document.GetElement(insulation.HostElementId);
                if(host==null||!host.IsValidObject)throw new InvalidOperationException("Не найден основной элемент выбранной изоляции.");
                return host;
            }
            return element;
        }
        internal static string Description(Element e)=>$"{e.Category?.Name??"Элемент"}: {e.Name} · ID {e.Id.Value}";
        static double? PositiveParameter(Element e,BuiltInParameter key)
        {
            try{var p=e.get_Parameter(key);if(p==null||p.StorageType!=StorageType.Double)return null;double v=p.AsDouble();return MeasurementMath.Finite(v)&&v>0?v:(double?)null;}catch{return null;}
        }
        static bool InsulationApplicable(Element element)
        {
            if(element is MEPCurve)return true;
            var id=element.Category?.Id.Value??0;
            return id==(long)BuiltInCategory.OST_PipeFitting||id==(long)BuiltInCategory.OST_PipeAccessory||id==(long)BuiltInCategory.OST_DuctFitting||id==(long)BuiltInCategory.OST_DuctAccessory;
        }
        internal static MeasurementReadout Dimensions(Element selected,Transform toHost,bool includeInsulation)
        {
            var element=ResolveInsulationHost(selected);
            var r=new MeasurementReadout{Title="Размеры элемента"};var lines=new List<string>{Description(element)};
            if(element.Location is LocationCurve loc&&loc.Curve!=null)
            {
                try{double length=loc.Curve.Length;if(MeasurementMath.Finite(length)&&length>0)lines.Add("Длина осевой линии: "+Mm(length));}catch{lines.Add("Длина осевой линии недоступна.");}
            }
            double? outer=PositiveParameter(element,BuiltInParameter.RBS_PIPE_OUTER_DIAMETER),diameter=PositiveParameter(element,BuiltInParameter.RBS_CURVE_DIAMETER_PARAM),width=PositiveParameter(element,BuiltInParameter.RBS_CURVE_WIDTH_PARAM),height=PositiveParameter(element,BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
            if(diameter.HasValue)lines.Add("Диаметр по параметру: "+Mm(diameter.Value));
            if(outer.HasValue)lines.Add("Наружный диаметр: "+Mm(outer.Value));
            if(width.HasValue&&height.HasValue)lines.Add("Сечение по параметрам: "+Mm(width.Value)+" × "+Mm(height.Value));
            var sources=new List<Element>{element};bool insulationComplete=true;
            if(includeInsulation&&InsulationApplicable(element))
            {
                try
                {
                    var ids=InsulationLiningBase.GetInsulationIds(element.Document,element.Id);
                    if(ids.Count>64)throw new InvalidOperationException("Слишком много объектов изоляции.");
                    var insulation=ids.Select(element.Document.GetElement).OfType<InsulationLiningBase>().ToArray();
                    if(insulation.Length!=ids.Count||insulation.Any(i=>!i.IsValidObject||i.HostElementId!=element.Id))throw new InvalidOperationException("Не подтверждена принадлежность изоляции.");
                    sources.AddRange(insulation);lines.Add(insulation.Length==0?"Изоляция отсутствует.":"Изоляция учтена по геометрии, элементов: "+insulation.Length);
                }
                catch{insulationComplete=false;lines.Add("Изоляция не подтверждена; габарит с изоляцией не рассчитывается.");}
            }
            else lines.Add(includeInsulation?"Для категории изоляция не применяется.":"Габарит без отдельной изоляции.");
            // Mesh vertices of actual faces, not a BoundingBoxXYZ as proof.
            // Triangulation approximates curved faces; explicitly report this
            // and reject incomplete extraction instead of displaying partial bounds.
            if(insulationComplete)
            {
                try
                {
                    var geometry=new MeshBoundsScan();foreach(var source in sources)geometry.Add(source,toHost);
                    var box=geometry.Bounds;
                    if(box.Count==0)throw new InvalidOperationException("Нет доступных поверхностей.");
                    var extent=box.Extents;var a=ToXyz(box.Min);var x=new XYZ(box.Max.X,box.Min.Y,box.Min.Z);var y=new XYZ(box.Min.X,box.Max.Y,box.Min.Z);var z=new XYZ(box.Min.X,box.Min.Y,box.Max.Z);
                    lines.Add("Габарит по осям модели X × Y × Z (по сетке поверхностей, оценка):\n"+Mm(extent.Dx)+" × "+Mm(extent.Dy)+" × "+Mm(extent.Dz));
                    lines.Add("Нижняя отметка по сетке (внутренний ноль): "+Mm(box.Min.Z,true)+". Это оценка, не точная высота над полом.");
                    if(extent.Dx>U.Mm(.1))r.Lines.Add(new MeasurementGraphicLine{A=a,B=x,Label=Mm(extent.Dx),Color=1});
                    if(extent.Dy>U.Mm(.1))r.Lines.Add(new MeasurementGraphicLine{A=a,B=y,Label=Mm(extent.Dy),Color=1});
                    if(extent.Dz>U.Mm(.1))r.Lines.Add(new MeasurementGraphicLine{A=a,B=z,Label=Mm(extent.Dz),Color=1});
                    r.Title="Габарит элемента (оценка)";
                }
                catch(Exception ex){lines.Add("Габарит не получен: "+ex.Message);}
            }
            r.Detail=string.Join("\n",lines);return r;
        }
        sealed class MeshBoundsScan
        {
            const int MaxVertices=100000,MaxFaces=4000,MaxObjects=12000;
            readonly Stopwatch clock=Stopwatch.StartNew();int faces,objects;
            internal readonly MeasureBounds Bounds=new MeasureBounds();
            void Budget()
            {
                if(clock.ElapsedMilliseconds>3000||Bounds.Count>MaxVertices||faces>MaxFaces||objects>MaxObjects)
                    throw new InvalidOperationException("Превышен предел обработки геометрии; частичный габарит не показан.");
            }
            internal void Add(Element element,Transform toHost)
            {
                Budget();int before=Bounds.Count;
                using(var options=new Options{DetailLevel=ViewDetailLevel.Fine,IncludeNonVisibleObjects=false,ComputeReferences=false})
                    Walk(element.get_Geometry(options),toHost,0);
                if(Bounds.Count==before)throw new InvalidOperationException("Неполная геометрия элемента ID "+element.Id.Value+".");
            }
            void Mesh(Mesh mesh,Transform t)
            {
                if(mesh==null||mesh.NumTriangles==0)return;
                foreach(var p in mesh.Vertices){Bounds.Add(Point(t.OfPoint(p)));Budget();}
            }
            void Walk(GeometryElement geometry,Transform t,int depth)
            {
                if(geometry==null)return;if(depth>12)throw new InvalidOperationException("Слишком глубокая вложенность геометрии.");
                foreach(var g in geometry)
                {
                    objects++;Budget();
                    if(g is GeometryInstance instance)Walk(instance.GetSymbolGeometry(),t.Multiply(instance.Transform),depth+1);
                    else if(g is Solid solid)
                    {
                        foreach(Face face in solid.Faces){faces++;Budget();if(!face.IsTwoSided)Mesh(face.Triangulate(1.0),t);Budget();}
                    }
                    else if(g is Mesh mesh)Mesh(mesh,t);
                }
            }
        }
    }
}
