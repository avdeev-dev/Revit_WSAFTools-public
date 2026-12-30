using System;
using System.Collections.Generic;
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
        internal static MeasurementReadout Between(XYZ a,XYZ b,MeasurementDirection direction)
        {
            var pa=Point(a);var pb=Point(b);
            var m=MeasurementMath.Distance(pa,pb);
            var projection=MeasurementMath.Project(pa,pb,direction);
            string heading=projection.Direction==MeasurementDirection.Spatial?"Расстояние 3D":projection.Direction==MeasurementDirection.Vertical?"Вертикальное расстояние (Z)":projection.Direction==MeasurementDirection.X?"Расстояние по X":"Расстояние по Y";
            string selected=direction==MeasurementDirection.Auto?"Авто: выбрана наибольшая составляющая X/Y/Z. ":direction==MeasurementDirection.Spatial?"Свободное пространственное измерение. ":"Ортогональное измерение по оси модели. ";
            var r=new MeasurementReadout{Title=heading+": "+Mm(projection.Magnitude),Detail=selected+$"Результирующая в XY (справочно): {Mm(m.Horizontal)}\nПерепад высоты ΔZ: {Mm(m.Dz,true)}\nΔX: {Mm(m.Dx,true)}     ΔY: {Mm(m.Dy,true)}\nМодельные оси: X/Y/Z, при наклонной камере осевая линия может выглядеть наклонной на экране."};
            var end=ToXyz(projection.ProjectedEnd);
            string prefix=projection.Direction==MeasurementDirection.Spatial?"":projection.Direction==MeasurementDirection.Vertical?"Z: ":projection.Direction==MeasurementDirection.X?"X: ":"Y: ";
            r.Lines.Add(new MeasurementGraphicLine{A=a,B=end,Label=prefix+Mm(projection.Magnitude),Color=projection.Direction==MeasurementDirection.Vertical?2:0});
            if(projection.Direction!=MeasurementDirection.Spatial)
            {
                var witness=MeasurementMath.Witness(projection.ProjectedEnd,pb);
                for(int i=1;i<witness.Length;i++)
                {
                    var p=ToXyz(witness[i-1]);var q=ToXyz(witness[i]);
                    if(p.DistanceTo(q)>U.Mm(.1))r.Lines.Add(new MeasurementGraphicLine{A=p,B=q,Label="",Color=1});
                }
            }
            return r;
        }
    }
}
