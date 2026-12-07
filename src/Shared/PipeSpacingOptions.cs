using System;
using System.Globalization;

namespace VKiPT.Utilities.Shared
{
    internal readonly struct PipeSpacingOptions
    {
        internal readonly double GapMillimeters;
        internal readonly bool MoveConnected,MoveGroups,MoveWholeRun,ChooseFixedPipe;

        internal PipeSpacingOptions(double gapMillimeters,bool moveConnected,bool moveGroups,bool moveWholeRun,bool chooseFixedPipe)
        {
            GapMillimeters=gapMillimeters;
            MoveConnected=moveConnected;
            MoveGroups=moveGroups;
            MoveWholeRun=moveWholeRun&&moveConnected;
            ChooseFixedPipe=chooseFixedPipe;
        }
    }

    internal static class PipeSpacingOptionsCodec
    {
        internal static PipeSpacingOptions Defaults=>new PipeSpacingOptions(200,true,true,false,true);

        internal static string Encode(PipeSpacingOptions value)
        {
            if(double.IsNaN(value.GapMillimeters)||double.IsInfinity(value.GapMillimeters)||
               value.GapMillimeters<1||value.GapMillimeters>100000)
                throw new ArgumentOutOfRangeException(nameof(value),"Межосевое расстояние должно быть от 1 до 100000 мм.");
            return "v1|"+value.GapMillimeters.ToString("R",CultureInfo.InvariantCulture)+"|"+
                (value.MoveConnected?"1":"0")+"|"+(value.MoveGroups?"1":"0")+"|"+
                (value.MoveWholeRun&&value.MoveConnected?"1":"0")+"|"+(value.ChooseFixedPipe?"1":"0");
        }

        internal static PipeSpacingOptions Decode(string text)
        {
            if(string.IsNullOrWhiteSpace(text))return Defaults;
            var parts=text.Trim().Split('|');
            if(parts.Length!=6||parts[0]!="v1"||
               !double.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var gap)||
               double.IsNaN(gap)||double.IsInfinity(gap)||gap<1||gap>100000||
               !Flag(parts[2],out var connected)||!Flag(parts[3],out var groups)||
               !Flag(parts[4],out var whole)||!Flag(parts[5],out var fixedPipe))
                return Defaults;
            return new PipeSpacingOptions(gap,connected,groups,whole,fixedPipe);
        }

        static bool Flag(string value,out bool result)
        {
            result=value=="1";
            return result||value=="0";
        }
    }
}
