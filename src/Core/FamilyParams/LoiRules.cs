using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    // Pure LOI rules. Lengths are millimetres at this boundary, elevations
    // use one consistent coordinate system, and no Revit API is referenced.
    internal static class LoiRules
    {
        internal static int LowerEndIndex(double first,double second)=>first<=second?0:1;
        private static readonly Regex FloorPattern=new Regex(@"(?<![\p{L}\p{N}])этаж\s*([пp]?\s*\d+)\s*(?:\(\s*(антресоль|техпространство)\s*\))?",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex RoofPattern=new Regex(@"(?<![\p{L}\p{N}])кровля(?![\p{L}\p{N}])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string FloorName(string raw)
        {
            raw=raw??"";
            var m=FloorPattern.Match(raw);
            if(m.Success)
            {
                string number=Regex.Replace(m.Groups[1].Value,@"\s+","").ToUpperInvariant().Replace('P','П');
                bool underground=number.StartsWith("П",StringComparison.Ordinal);
                if(!int.TryParse(underground?number.Substring(1):number,out int n))return null;
                string result="Этаж "+(underground?"П":"")+n;
                if(m.Groups[2].Success)
                    result+=m.Groups[2].Value.Equals("антресоль",StringComparison.OrdinalIgnoreCase)?" (Антресоль)":" (Техпространство)";
                return result;
            }
            return RoofPattern.IsMatch(raw)?"Кровля":null;
        }
        internal static string FloorAt(double z,IEnumerable<(double elevation,string label)> floors,double tolerance)
        {
            if(double.IsNaN(z)||double.IsInfinity(z))return null;
            var below=floors.Where(f=>!string.IsNullOrEmpty(f.label)&&f.elevation<=z+tolerance).OrderByDescending(f=>f.elevation).ToArray();
            if(below.Length==0)return null;
            double top=below[0].elevation;
            var labels=below.Where(f=>Math.Abs(f.elevation-top)<=tolerance).Select(f=>f.label).Distinct(StringComparer.Ordinal).ToArray();
            return labels.Length==1?labels[0]:null;
        }
        internal static string[] SystemChoices(string raw)=>
            (raw??"").Split(new[]{',',';','\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim())
                .Where(x=>x.Length>0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        internal static bool Remembered(string source,string oldSource,string choice,IEnumerable<string> options)=>
            string.Equals(source,oldSource,StringComparison.Ordinal)&&options.Contains(choice,StringComparer.Ordinal);
        internal static int Connections(IReadOnlyList<double?> d)
        {
            if(d==null||d.Count!=3)return 0;
            for(int i=2;i>=0;i--)if(Positive(d[i]))return i+1;
            return 0;
        }
        private static bool Positive(double? value)=>value.HasValue&&value.Value>0&&!double.IsNaN(value.Value)&&!double.IsInfinity(value.Value);
        internal static double? FittingDiameter(IReadOnlyList<double?> d)
        {
            int n=Connections(d);if(n==0)return null;
            return Enumerable.Range(0,n).Where(i=>Positive(d[i])).Max(i=>d[i].Value);
        }
        internal static string NumberText(double mm)=>mm.ToString("0.###",CultureInfo.GetCultureInfo("ru-RU"));
        internal static string FittingSize(string family,string nativeSize,IReadOnlyList<double?> d)
        {
            if((family??"").IndexOf("SMNX_PF_т",StringComparison.OrdinalIgnoreCase)>=0)return nativeSize;
            int n=Connections(d);if(n==0||Enumerable.Range(0,n).Any(i=>!Positive(d[i])))return null;
            return string.Join("-",Enumerable.Range(0,n).Select(i=>NumberText(d[i].Value)));
        }
        internal static bool TryNumber(string raw,out double mm)
        {
            raw=(raw??"").Trim();
            if(raw.EndsWith("мм",StringComparison.OrdinalIgnoreCase)||raw.EndsWith("mm",StringComparison.OrdinalIgnoreCase))raw=raw.Substring(0,raw.Length-2).Trim();
            return double.TryParse(raw.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out mm)&&Positive(mm);
        }
        internal static (string building,string section)? ChooseForm(IEnumerable<(string building,string section,double distance,bool inside)> candidates,double tolerance)
        {
            var a=candidates.Where(x=>!string.IsNullOrWhiteSpace(x.building)&&!string.IsNullOrWhiteSpace(x.section)&&
                !double.IsNaN(x.distance)&&!double.IsInfinity(x.distance)).ToArray();
            if(a.Length==0)return null;
            var inside=a.Where(x=>x.inside).ToArray();
            if(inside.Length>0)
            {
                var preferred=inside.Where(x=>x.building.Equals("ПЧ",StringComparison.OrdinalIgnoreCase)).ToArray();
                var pairs=(preferred.Length>0?preferred:inside).Select(x=>(x.building,x.section)).Distinct().ToArray();
                return pairs.Length==1?pairs[0]:((string,string)?)null;
            }
            double min=a.Min(x=>x.distance);
            var nearest=a.Where(x=>x.distance<=min+tolerance).Select(x=>(x.building,x.section)).Distinct().ToArray();
            return nearest.Length==1?nearest[0]:((string,string)?)null;
        }
    }
}
