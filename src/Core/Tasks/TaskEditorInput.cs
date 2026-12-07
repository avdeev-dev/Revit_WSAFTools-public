using System;
using System.Globalization;

namespace VKiPT.Utilities
{
    internal static class TaskEditorInput
    {
        internal static DateTime? ParseDate(string text)
            =>DateTime.TryParseExact((text??"").Trim(),new[]{"dd.MM.yyyy","d.M.yyyy","dd.MM.yy","d.M.yy"},CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:(DateTime?)null;
        internal static string ParseTime(string text)
        {
            string s=(text??"").Trim().Replace('.',':').Replace('-',':');
            if(s.Length==0)return "";
            if(int.TryParse(s,out int h)&&h>=0&&h<24)return $"{h:00}:00";
            return TimeSpan.TryParse(s,CultureInfo.InvariantCulture,out var t)&&t>=TimeSpan.Zero&&t<TimeSpan.FromDays(1)?$"{t.Hours:00}:{t.Minutes:00}":null;
        }
    }
}
