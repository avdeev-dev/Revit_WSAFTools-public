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
        internal static MeasurementReadout FreeBetween(XYZ a,XYZ b)
        {
            var m=MeasurementMath.Distance(Point(a),Point(b));
            var r=new MeasurementReadout{Title="Расстояние 3D: "+Mm(m.Spatial),
                Detail=$"Свободное пространственное измерение.\nПо горизонтали: {Mm(m.Horizontal)}\nПерепад высоты ΔZ: {Mm(m.Dz,true)}\nΔX: {Mm(m.Dx,true)}     ΔY: {Mm(m.Dy,true)}"};
            r.Lines.Add(new MeasurementGraphicLine{A=a,B=b,Label=Mm(m.Spatial),Color=0});
            return r;
        }
    }
}
