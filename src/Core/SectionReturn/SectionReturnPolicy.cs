using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VKiPT.Utilities
{
    // Settings identities and candidate selection deliberately contain no Revit API objects.
    internal static class SectionReturnPolicy
    {
        internal const int Count = 4;
        internal static string DefaultLabel(int index) => "Вернуть разрез " + (index + 1);

        internal static string ProjectKey(string kind, string path, string projectUid)
        {
            if(string.IsNullOrWhiteSpace(kind)||string.IsNullOrWhiteSpace(path)||string.IsNullOrWhiteSpace(projectUid))return "";
            // Revit file/central paths on Windows are case insensitive. Do not mix local,
            // central and cloud namespaces or use the non-unique document title.
            string value=kind.Trim().ToUpperInvariant()+"\n"+path.Trim().Replace('\\','/').ToUpperInvariant()+"\n"+projectUid.Trim();
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");
        }

        internal sealed class Binding
        {
            internal string Caption="", Name="", UniqueId="";
        }

        internal static Binding[] Empty()
            =>Enumerable.Range(0,Count).Select(i=>new Binding{Caption=DefaultLabel(i)}).ToArray();

        internal static Binding[] ReadLegacy(IEnumerable<string> lines)
        {
            var result=Empty();
            foreach(var line in lines??Enumerable.Empty<string>())
            {
                var p=line.Split('\t');
                if(p.Length<3||!int.TryParse(p[0],NumberStyles.None,CultureInfo.InvariantCulture,out int i)||i<0||i>=Count)continue;
                if(!string.IsNullOrWhiteSpace(p[1]))result[i].Caption=p[1].Trim();
                result[i].Name=p[2];
                // A legacy name is a migration hint only, not a document/view identity.
            }
            return result;
        }

        internal static string Encode(string value)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(value??""));
        internal static string Decode(string value)=>new UTF8Encoding(false,true).GetString(Convert.FromBase64String(value));

        // The entire new-format file is scoped to a model. Parse strictly: a damaged
        // or wrong-model file is not grounds to resolve a target by name.
        internal static string[] WriteScoped(string key, IEnumerable<Binding> entries)
        {
            var a=entries.ToArray();
            if(string.IsNullOrEmpty(key)||a.Length!=Count)throw new InvalidOperationException("Не определена модель или список разрезов.");
            return new[]{"WFAS-SECTION-RETURN-2\t"+key}.Concat(a.Select((b,i)=>i.ToString(CultureInfo.InvariantCulture)+"\t"+
                Encode(string.IsNullOrWhiteSpace(b.Caption)?DefaultLabel(i):b.Caption)+"\t"+Encode(b.Name)+"\t"+Encode(b.UniqueId))).ToArray();
        }

        internal static Binding[] ReadScoped(string key, IEnumerable<string> lines)
        {
            var a=lines.ToArray();
            if(string.IsNullOrEmpty(key)||a.Length!=Count+1||a[0]!="WFAS-SECTION-RETURN-2\t"+key)
                throw new FormatException("Файл настроек разрезов не относится к текущей модели или повреждён.");
            var result=Empty();var seen=new HashSet<int>();
            foreach(var line in a.Skip(1))
            {
                var p=line.Split('\t');
                if(p.Length!=4||!int.TryParse(p[0],NumberStyles.None,CultureInfo.InvariantCulture,out int i)||i<0||i>=Count||!seen.Add(i))
                    throw new FormatException("Неоднозначная запись в настройках разрезов.");
                string caption=Decode(p[1]);
                result[i]=new Binding{Caption=string.IsNullOrWhiteSpace(caption)?DefaultLabel(i):caption,Name=Decode(p[2]),UniqueId=Decode(p[3])};
            }
            if(seen.Count!=Count)throw new FormatException("Неполный список разрезов.");
            return result;
        }

        // A visible mark or matching display name alone does not establish that
        // moving the element moves this section. Require one positive dependency
        // relation and no unreadable same-name candidate.
        internal sealed class MarkerEvidence
        {
            internal long Id;
            internal bool Examined, DependsOnSection;
        }
        internal static long? ResolveMarker(IEnumerable<MarkerEvidence> candidates)
        {
            var a=candidates.ToArray();
            if(a.Any(c=>!c.Examined))return null;
            var proven=a.Where(c=>c.DependsOnSection).Select(c=>c.Id).Distinct().ToArray();
            return proven.Length==1?proven[0]:(long?)null;
        }
    }
}
