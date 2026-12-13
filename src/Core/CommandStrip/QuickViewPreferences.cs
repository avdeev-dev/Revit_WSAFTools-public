using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    // Only stable project/view identifiers, never captions or numeric ElementIds.
    internal static class QuickViewPreferences
    {
        const int Limit=512;
        static bool Valid(string x)=>!string.IsNullOrEmpty(x)&&x.Length<=128&&x.All(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_');
        static string Key(string scope,string view)=>Valid(scope)&&Valid(view)?scope+"|"+view:null;
        static bool ValidKey(string key)
        {
            var parts=key.Split('|');
            return parts.Length==2&&Valid(parts[0])&&Valid(parts[1]);
        }
        internal static HashSet<string> Parse(string text)
        {
            var result=new HashSet<string>(StringComparer.Ordinal);
            if(string.IsNullOrEmpty(text)||text.Length>200000)return result;
            var rows=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(rows.Length==0||rows[0]!="v1")return result;
            foreach(var row in rows.Skip(1).Where(ValidKey).Take(Limit))result.Add(row);
            return result;
        }
        internal static string Store(HashSet<string> values)=>"v1\n"+string.Join("\n",values.Where(ValidKey).OrderBy(x=>x,StringComparer.Ordinal).Take(Limit));
        internal static bool Contains(HashSet<string> values,string scope,string view)
        {var key=Key(scope,view);return key!=null&&values.Contains(key);}
        internal static bool Toggle(HashSet<string> values,string scope,string view)
        {
            var key=Key(scope,view);
            if(key==null)return false;
            if(values.Remove(key))return true;
            return values.Count<Limit&&values.Add(key);
        }
    }
}
