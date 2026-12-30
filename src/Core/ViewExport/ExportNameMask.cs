using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    // UI tokens are Russian, persisted tokens remain compatible with older
    // releases (including rollback). Unknown placeholders and literal text
    // are intentionally preserved. Replace tokens only in the template, never
    // inside the names of the actual view or project.
    internal static class ExportNameMask
    {
        internal const string Default="{view}";
        internal static readonly IReadOnlyList<KeyValuePair<string,string>> Tokens=Array.AsReadOnly(new[]{
            new KeyValuePair<string,string>("{view}","{имя вида}"),
            new KeyValuePair<string,string>("{project}","{модель}"),
            new KeyValuePair<string,string>("{scale}","{масштаб}"),
            new KeyValuePair<string,string>("{date}","{дата}"),
            new KeyValuePair<string,string>("{time}","{время}")
        });
        private static readonly Regex Placeholder=new Regex(@"\{[^{}]+\}");

        internal static string Display(string mask)=>ConvertTokens(string.IsNullOrWhiteSpace(mask)?Default:mask,true);
        internal static string Storage(string mask)=>ConvertTokens(mask??"",false);
        private static string ConvertTokens(string mask,bool toDisplay)=>Placeholder.Replace(mask,m=>{
            foreach(var pair in Tokens)
                if(m.Value==(toDisplay?pair.Key:pair.Value))return toDisplay?pair.Value:pair.Key;
            return m.Value;
        });

        internal static string Expand(string mask,string view,string project,int scale,DateTime now)
        {
            var canonical=Storage(string.IsNullOrWhiteSpace(mask)?Default:mask);
            return Placeholder.Replace(canonical,m=>{
                switch(m.Value)
                {
                    case "{view}":return view??"";
                    case "{project}":return project??"";
                    case "{scale}":return scale>0?"1-"+scale:"";
                    case "{date}":return now.ToString("yyyy-MM-dd");
                    case "{time}":return now.ToString("HH-mm");
                    default:return m.Value;
                }
            });
        }
    }
}
