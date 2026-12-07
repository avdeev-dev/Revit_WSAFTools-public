using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    // Presentation only; never use an alias for an API operation or a workset ID.
    internal static class VisLinkNames
    {
        static readonly Regex Discipline=new Regex(@"(?:^|[-_])([\p{L}\p{Nd}]{1,8})_SMNX(?=[-_\.]|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Extension=new Regex(@"\.rvt(?=\s*(?:\(#\d+\))?$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string Automatic(string name)
        {
            name=name??"";
            var m=Discipline.Match(name);
            if(m.Success)return m.Groups[1].Value.ToUpperInvariant();
            return Extension.Replace(name,"").Trim();
        }
        internal static string Clean(string value)
        {
            var s=(value??"").Trim();
            if(s.Length>80||s.Any(char.IsControl))throw new ArgumentException("Имя должно содержать не более 80 символов, без переносов строк.");
            return s;
        }
        internal static string Display(string name,IDictionary<string,string> aliases,bool useShortNames=false)
            =>useShortNames&&aliases!=null&&aliases.TryGetValue(name,out var alias)&&!string.IsNullOrWhiteSpace(alias)?alias:name;
        internal static Dictionary<string,string> Labels(IEnumerable<string> names,IDictionary<string,string> aliases,bool useShortNames=false)
        {
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
            var used=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach(var name in names.Distinct(StringComparer.Ordinal).OrderBy(n=>n,StringComparer.Ordinal))
            {
                string label=Display(name,aliases,useShortNames),candidate=label;
                for(int n=2;!used.Add(candidate);n++)candidate=label+" · "+n;
                result.Add(name,candidate);
            }
            return result;
        }
        internal static string Encode(string name,string alias)=>"AL\t"+Convert.ToBase64String(Encoding.UTF8.GetBytes(name))+"\t"+Convert.ToBase64String(Encoding.UTF8.GetBytes(Clean(alias)));
        internal static bool Decode(string line,out string name,out string alias)
        {
            name=alias=null;
            try
            {
                var parts=line.Split('\t');
                if(parts.Length!=3||parts[0]!="AL")return false;
                name=Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
                alias=Clean(Encoding.UTF8.GetString(Convert.FromBase64String(parts[2])));
                return name.Length>0&&alias.Length>0&&!name.Any(char.IsControl);
            }
            catch(FormatException){return false;}
            catch(ArgumentException){return false;}
        }
    }
}
