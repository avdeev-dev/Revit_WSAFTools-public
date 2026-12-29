using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    internal static class LoiParameterAccess
    {
        internal static Parameter Exact(Element e,string name)
        {
            if(e==null||string.IsNullOrEmpty(name))return null;
            var found=e.GetParameters(name);
            return found.Count==1?found[0]:null;
        }
        internal static Parameter Source(Element e,string name)
        {
            if(e==null)return null;
            var list=e.GetParameters(name);
            if(list.Count>1)return null;
            if(list.Count==1&&list[0].HasValue)return list[0];
            var type=e.Document.GetElement(e.GetTypeId());
            return Exact(type,name)??(list.Count==1?list[0]:null);
        }
        internal static Parameter SystemDestination(Element e)
        {
            var a=e.GetParameters(LoiFillService.System);
            var b=e.GetParameters("SMNX_Имя Системы");
            var all=a.Concat(b).GroupBy(p=>p.Id).Select(x=>x.First()).ToArray();
            return all.Length==1?all[0]:null;
        }
        internal static string Text(Parameter p)
        {
            if(p==null||!p.HasValue)return null;
            return (p.StorageType==StorageType.String?p.AsString():p.AsValueString())?.Trim();
        }
        private static bool IsLength(ForgeTypeId spec)=>spec==SpecTypeId.Length||
            (UnitUtils.IsMeasurableSpec(spec)&&UnitUtils.GetValidUnits(spec).Contains(UnitTypeId.Millimeters));
        internal static double? DiameterMm(Parameter p)
        {
            if(p==null||!p.HasValue)return null;
            double n;
            if(p.StorageType==StorageType.Double)
            {
                var spec=p.Definition.GetDataType();
                if(IsLength(spec))n=UnitUtils.ConvertFromInternalUnits(p.AsDouble(),UnitTypeId.Millimeters);
                else if(spec==SpecTypeId.Number)n=p.AsDouble();
                else return null;
            }
            else if(p.StorageType==StorageType.Integer)n=p.AsInteger();
            else if(p.StorageType==StorageType.String&&LoiRules.TryNumber(p.AsString(),out n)){}
            else return null;
            return n>0&&!double.IsNaN(n)&&!double.IsInfinity(n)?n:(double?)null;
        }
        internal static bool SetText(Parameter p,string value,out bool same,out string error)
        {
            same=false;error=null;
            if(p==null){error="Нет однозначного параметра экземпляра.";return false;}
            if(p.IsReadOnly){error="Параметр доступен только для чтения.";return false;}
            if(p.StorageType!=StorageType.String){error="Ожидался текстовый параметр экземпляра.";return false;}
            if(string.Equals(p.AsString()??"",value??"",StringComparison.Ordinal)){same=true;return true;}
            if(p.Set(value??""))return true;
            error="Revit не принял значение.";return false;
        }
        internal static bool SetDiameter(Parameter p,double? mm,out bool same,out string error)
        {
            same=false;error=null;
            if(p==null){error="Нет однозначного параметра экземпляра.";return false;}
            if(p.IsReadOnly){error="Параметр доступен только для чтения.";return false;}
            if(!mm.HasValue)
            {
                // ModPlus WriteEmpty: never substitute a zero diameter in an
                // invalid numeric field. Revit can clear only supported values.
                if(p.StorageType==StorageType.String)return SetText(p,"",out same,out error);
                if(!p.HasValue){same=true;return true;}
                try{if(p.ClearValue())return true;}catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}catch{}
                error="Нет корректных исходных диаметров; числовой параметр не допускает очистку.";return false;
            }
            double n=mm.Value;
            if(p.StorageType==StorageType.String)return SetText(p,LoiRules.NumberText(n),out same,out error);
            if(p.StorageType==StorageType.Integer)
            {
                if(n>int.MaxValue||Math.Abs(n-Math.Round(n))>1e-8){error="Размер не представим целым числом.";return false;}
                int i=(int)Math.Round(n);if(p.HasValue&&p.AsInteger()==i){same=true;return true;}
                if(p.Set(i))return true;
            }
            else if(p.StorageType==StorageType.Double)
            {
                var spec=p.Definition.GetDataType();
                if(IsLength(spec))n=UnitUtils.ConvertToInternalUnits(n,UnitTypeId.Millimeters);
                else if(spec!=SpecTypeId.Number){error="Неподдерживаемая размерность параметра.";return false;}
                if(p.HasValue&&Math.Abs(p.AsDouble()-n)<1e-9){same=true;return true;}
                if(p.Set(n))return true;
            }
            else{error="Ожидался числовой или текстовый параметр.";return false;}
            error="Revit не принял значение диаметра.";return false;
        }
        internal static bool Copy(Parameter source,Parameter target,out bool same,out string error)
        {
            same=false;error=null;
            if(source==null||!source.HasValue){error="В родительском семействе нет исходного значения.";return false;}
            if(target==null){error="Нет соответствующего параметра экземпляра во вложенном семействе.";return false;}
            if(target.IsReadOnly){error="Вложенный параметр доступен только для чтения (возможно, связан с родительским).";return false;}
            if(source.StorageType!=target.StorageType||source.Definition.GetDataType()!=target.Definition.GetDataType())
            {error="Тип данных параметров не совпадает.";return false;}
            if(source.IsShared&&(!target.IsShared||source.GUID!=target.GUID)){error="GUID общих параметров не совпадают.";return false;}
            switch(source.StorageType)
            {
                case StorageType.String:return SetText(target,source.AsString(),out same,out error);
                case StorageType.Integer:
                    int i=source.AsInteger();if(target.HasValue&&target.AsInteger()==i){same=true;return true;}if(target.Set(i))return true;break;
                case StorageType.Double:
                    double d=source.AsDouble();if(target.HasValue&&Math.Abs(target.AsDouble()-d)<1e-9){same=true;return true;}if(target.Set(d))return true;break;
                default:error="Параметры-ссылки на элементы не копируются.";return false;
            }
            error="Revit не принял значение.";return false;
        }
    }
}
