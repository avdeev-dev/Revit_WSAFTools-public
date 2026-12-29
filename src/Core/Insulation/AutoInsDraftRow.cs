using System;
using System.Globalization;

namespace VKiPT.Utilities
{
    // Plain draft values; model storage remains in AutoInsRules.
    internal sealed class AutoInsDraftRow
    {
        internal const string AnyType="<любой>", NoIns="<без изоляции>";
        public string System {get;set;}="";
        public string PipeType {get;set;}=AnyType;
        public string Min {get;set;}="0";
        public string Max {get;set;}="";
        public string Insulation {get;set;}=NoIns;
        public string Thickness {get;set;}="";
        internal static string Format(double v)=>v.ToString("0.##",CultureInfo.InvariantCulture);
        private static double Num(string v,double def)
        {
            var s=(v??"").Trim().Replace(',','.');
            return s.Length==0?def:double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out double r)?r:double.NaN;
        }
        private static bool Finite(double v)=>!double.IsNaN(v)&&!double.IsInfinity(v);
        internal bool TryRead(out double min,out double max,out double thickness,out int errorColumn,out string error)
        {
            min=Num(Min,0);max=Num(Max,10000);thickness=Num(Thickness,0);
            errorColumn=!Finite(min)?2:!Finite(max)?3:!Finite(thickness)?5:-1;
            if(errorColumn>=0){error="числа введены неверно.";return false;}
            if((Insulation??NoIns)!=NoIns&&thickness<=0){errorColumn=5;error="укажите толщину изоляции.";return false;}
            if(min<0){errorColumn=2;error="минимальный диаметр не может быть отрицательным.";return false;}
            if(max<min){errorColumn=3;error="максимальный диаметр меньше минимального.";return false;}
            error=null;return true;
        }
    }
}
