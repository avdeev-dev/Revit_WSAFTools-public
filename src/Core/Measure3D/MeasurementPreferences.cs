using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    internal sealed class MeasurementOptions
    {
        internal int Mode; // 0 = two points, 1 = dimensions, 2 = height
        internal MeasurementDirection Direction;
        internal bool IncludeInsulation, Whole, PickLinked, Structural, DimensionVertical, DimensionKeepLocalPlane, DimensionAxes, PerpendicularFromFirst;
        internal string LinkId, FloorWorkset;
        internal double SearchMm;
    }

    // Detached settings format. Default selection includes both host and links.
    // The persisted floor input is never silently broadened when not available.
    internal sealed class MeasurementPreferences
    {
        internal const string Header="WFAS-MEASURE3D-1";
        internal MeasurementDirection PointDirection=MeasurementDirection.Auto;
        internal bool PerpendicularFromFirst=true;
        internal bool PointsLinks=true,DimensionLinks=true,FloorLinks=true;
        internal bool DimensionVertical,DimensionKeepLocalPlane,DimensionAxes,Structural,Whole,Insulation=true;
        internal double SearchMm=4500;
        internal string LinkId="",FloorWorkset="";
        internal MeasurementOptions ForMode(int mode)
        {
            if(mode<0||mode>2)throw new ArgumentOutOfRangeException(nameof(mode));
            return new MeasurementOptions{Mode=mode,Direction=PointDirection,PerpendicularFromFirst=PerpendicularFromFirst,
                PickLinked=mode==0?PointsLinks:mode==1?DimensionLinks:FloorLinks,DimensionVertical=DimensionVertical,
                DimensionKeepLocalPlane=DimensionKeepLocalPlane,DimensionAxes=DimensionAxes,Structural=Structural,
                Whole=Whole,IncludeInsulation=Insulation,SearchMm=SearchMm,
                LinkId=string.IsNullOrEmpty(LinkId)?null:LinkId,FloorWorkset=FloorWorkset??""};
        }
        internal static bool ValidDepth(double n)=>MeasurementMath.Finite(n)&&n>=100&&n<=30000;
        static string Flag(bool v)=>v?"1":"0";
        static string Encode(string value)
        {
            value=value??"";if(value.Length>1024)throw new FormatException("Слишком длинное значение настройки.");
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }
        static string Decode(string value)
        {
            if(value.Length>6000)throw new FormatException("Слишком длинное значение настройки.");
            var s=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(value));
            if(s.Length>1024)throw new FormatException("Слишком длинное значение настройки.");
            return s;
        }
        internal string[] Serialize()
        {
            if(!Enum.IsDefined(typeof(MeasurementDirection),PointDirection)||!ValidDepth(SearchMm))throw new FormatException("Недопустимое направление или глубина.");
            return new[]{Header,"Direction\t"+PointDirection,"PerpendicularFromFirst\t"+Flag(PerpendicularFromFirst),"PointsLinks\t"+Flag(PointsLinks),"DimensionLinks\t"+Flag(DimensionLinks),
                "FloorLinks\t"+Flag(FloorLinks),"DimensionVertical\t"+Flag(DimensionVertical),"DimensionKeepLocalPlane\t"+Flag(DimensionKeepLocalPlane),
                "DimensionAxes\t"+Flag(DimensionAxes),"Structural\t"+Flag(Structural),"Whole\t"+Flag(Whole),"Insulation\t"+Flag(Insulation),
                "SearchMm\t"+SearchMm.ToString("R",CultureInfo.InvariantCulture),"LinkId\t"+Encode(LinkId),"FloorWorkset\t"+Encode(FloorWorkset)};
        }
        internal static MeasurementPreferences Parse(string[] lines)
        {
            if(lines==null||lines.Length==0)return new MeasurementPreferences();
            if(lines[0]!=Header||lines.Length>32)throw new FormatException("Неизвестный формат настроек измерений.");
            var parts=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var line in lines.Skip(1))
            {
                if(string.IsNullOrEmpty(line))continue;
                int at=line.IndexOf('\t');
                if(at<1||line.Length>6500||parts.ContainsKey(line.Substring(0,at)))throw new FormatException("Некорректная или повторная настройка измерений.");
                parts.Add(line.Substring(0,at),line.Substring(at+1));
            }
            string Read(string name){if(!parts.TryGetValue(name,out var v))throw new FormatException("Отсутствует настройка "+name);return v;}
            bool Bool(string name){var v=Read(name);if(v=="1")return true;if(v=="0")return false;throw new FormatException("Некорректный переключатель "+name);}
            if((parts.Count!=13&&parts.Count!=14)||(parts.Count==14&&!parts.ContainsKey("PerpendicularFromFirst"))||!Enum.TryParse(Read("Direction"),out MeasurementDirection direction)||!Enum.IsDefined(typeof(MeasurementDirection),direction)
                ||!double.TryParse(Read("SearchMm"),NumberStyles.Float,CultureInfo.InvariantCulture,out double depth)||!ValidDepth(depth))
                throw new FormatException("Недопустимые параметры измерений.");
            return new MeasurementPreferences{PointDirection=direction,PerpendicularFromFirst=!parts.ContainsKey("PerpendicularFromFirst")||Bool("PerpendicularFromFirst"),PointsLinks=Bool("PointsLinks"),DimensionLinks=Bool("DimensionLinks"),FloorLinks=Bool("FloorLinks"),
                DimensionVertical=Bool("DimensionVertical"),DimensionKeepLocalPlane=Bool("DimensionKeepLocalPlane"),DimensionAxes=Bool("DimensionAxes"),
                Structural=Bool("Structural"),Whole=Bool("Whole"),Insulation=Bool("Insulation"),SearchMm=depth,LinkId=Decode(Read("LinkId")),FloorWorkset=Decode(Read("FloorWorkset"))};
        }
    }
}
