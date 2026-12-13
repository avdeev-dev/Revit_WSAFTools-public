using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    // Pure command preference codec. Persist stable button names, not localized captions.
    internal static class QuickCommandPreferences
    {
        internal static HashSet<string> HiddenButtons(string stored,bool searchEnabled)
        {
            var hidden=new HashSet<string>((stored??"").Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);
            if(!searchEnabled)hidden.Add("quick-commands");
            return hidden;
        }

        static bool Valid(string id) => !string.IsNullOrEmpty(id) && id.Length<=128 &&
            id.StartsWith("VKiPT_",StringComparison.Ordinal) &&
            id.All(c=>char.IsLetterOrDigit(c)||c=='_');

        internal static List<string> Parse(string text,int limit) =>
            (text??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(x=>x.Trim()).Where(Valid).Distinct(StringComparer.Ordinal)
                .Take(Math.Max(0,limit)).ToList();

        internal static string Store(IEnumerable<string> ids) =>
            string.Join("\n",ids.Where(Valid).Distinct(StringComparer.Ordinal));

        internal static List<string> Toggle(IEnumerable<string> ids,string id,int limit)
        {
            var result=Parse(Store(ids),limit);
            if(!Valid(id))return result;
            if(result.Remove(id))return result;
            if(result.Count<limit)result.Add(id);
            return result;
        }

        internal static List<string> Remember(IEnumerable<string> ids,string id,int limit)
        {
            var result=Parse(Store(ids),limit);
            if(!Valid(id)||limit<=0)return result;
            result.Remove(id);result.Insert(0,id);
            return result.Take(limit).ToList();
        }

        internal static bool Matches(string query,params string[] fields)
        {
            var tokens=(query??"").Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            return tokens.All(token=>fields.Any(field=>(field??"").IndexOf(token,StringComparison.CurrentCultureIgnoreCase)>=0));
        }
    }
}
