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
            string heading=projection.Direction==MeasurementDirection.Spatial?"Расстояние 3D":projection.Direction==MeasurementDirection.Vertical?"Вертикальное расстояние":"Горизонтальное расстояние";
            string selected=direction==MeasurementDirection.Auto?"Авто: выбрана большая составляющая. ":direction==MeasurementDirection.Spatial?"Свободное пространственное измерение. ":"Ортогональное измерение. ";
            var r=new MeasurementReadout{Title=heading+": "+Mm(projection.Magnitude),Detail=selected+$"По горизонтали: {Mm(m.Horizontal)}\nПерепад высоты ΔZ: {Mm(m.Dz,true)}\nΔX: {Mm(m.Dx,true)}     ΔY: {Mm(m.Dy,true)}\nКоординаты — внутренние оси основной модели; выбранные точки на поверхности."};
            var end=ToXyz(projection.ProjectedEnd);
            r.Lines.Add(new MeasurementGraphicLine{A=a,B=end,Label=Mm(projection.Magnitude),Color=projection.Direction==MeasurementDirection.Vertical?2:0});
            // Witness line reaches the second picked point, but is not the dimension.
            if(projection.Direction!=MeasurementDirection.Spatial&&end.DistanceTo(b)>U.Mm(.1))
                r.Lines.Add(new MeasurementGraphicLine{A=end,B=b,Label="",Color=1});
            return r;
        }
    }
}
