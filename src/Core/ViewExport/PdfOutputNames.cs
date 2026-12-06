using System;
using System.IO;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    internal static class PdfOutputNames
    {
        internal static bool TryCombinedName(string input,out string name)
        {
            name=(input??"").Trim();
            if(name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))
                name=name.Substring(0,name.Length-4);
            if(name.Length==0||name.Length>120||name.EndsWith(".")||name.EndsWith(" ")
                ||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.IndexOfAny(new[]{'/', '\\', ':', '*', '?', '"', '<', '>', '|'})>=0
                ||Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase))
            {name=null;return false;}
            return true;
        }

        // Preserve the view mask while keeping each final name within the safe length.
        internal static string Generated(string first,int count)
        {
            string suffix=count>1?" (+"+(count-1)+")":"";
            first=string.IsNullOrWhiteSpace(first)?"Вид":first;
            if(first.Length+suffix.Length>120)first=first.Substring(0,120-suffix.Length).TrimEnd(' ','.');
            return first+suffix;
        }
    }
}