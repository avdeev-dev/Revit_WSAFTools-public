using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    internal sealed class SheetNameFacts
    {
        internal string Id, Number, Name, Kit, Revision, KitError, RevisionError;
        internal bool Placeholder;
        internal bool Same(SheetNameFacts other)=>other!=null&&Id==other.Id&&Number==other.Number&&Name==other.Name&&Kit==other.Kit&&Revision==other.Revision&&KitError==other.KitError&&RevisionError==other.RevisionError&&Placeholder==other.Placeholder;
    }
    internal sealed class SheetNumberRequest
    {
        internal string Id, Original, Wanted;
    }
    internal sealed class SheetNumberProposal
    {
        internal string Exact, Error;
        internal int Suffix;
    }
    internal sealed class SheetRenameRequest
    {
        internal SheetNameFacts Source;
        internal string WantedNumber, Name, ExactNumber;
    }

    // Pure policy, shared by preview and the fresh pre-write validation.
    internal static class SheetNamingRules
    {
        internal const char Invisible='\u200B'; // zero-width space, appended only to colliding numbers
        internal const int MaxSuffix=200, MaxLength=255;
        internal const string DefaultMask="[Имя листа]";
        internal static readonly string[] Labels={"Комплект","Изм","Номер листа","Имя листа"};
        static readonly Regex Token=new Regex(@"\[[^\[\]]+\]");
        internal static string Visible(string number)=>(number??"").TrimEnd(Invisible);
        internal static int Suffix(string number)=>(number??"").Length-Visible(number).Length;
        internal static string Insert(string mask,int start,int length,string label,out int caret)
        {
            mask=mask??"";start=Math.Max(0,Math.Min(start,mask.Length));length=Math.Max(0,Math.Min(length,mask.Length-start));caret=start;
            if(!Labels.Contains(label))return mask;
            string token="["+label+"]";caret=start+token.Length;return mask.Remove(start,length).Insert(start,token);
        }
        internal static string Name(SheetNameFacts facts,string mask,string visibleNumber,out string error)
        {
            string issue="";
            if(string.IsNullOrWhiteSpace(mask)){error="";return facts.Name;}
            string proposed=Token.Replace(mask,m=>{
                switch(m.Value.ToUpperInvariant())
                {
                    case "[КОМПЛЕКТ]":if(!string.IsNullOrEmpty(facts.KitError)){issue=facts.KitError;return m.Value;}return facts.Kit??"";
                    case "[ИЗМ]":if(!string.IsNullOrEmpty(facts.RevisionError)){issue=facts.RevisionError;return m.Value;}return facts.Revision??"";
                    case "[НОМЕР ЛИСТА]":return Visible(visibleNumber);
                    case "[ИМЯ ЛИСТА]":return facts.Name??"";
                    default:issue="Неизвестное поле маски: "+m.Value;return m.Value;
                }
            });
            // Exactly preserve the default name including literal separators.
            if(mask==DefaultMask){error=issue;return facts.Name;}
            proposed=Regex.Replace(proposed,@"_{2,}","_").Trim(' ','_');
            error=issue.Length>0?issue:proposed==facts.Name?"":ViewNamingRules.NameError(proposed);
            return proposed;
        }
        internal static string NumberError(string number)
        {
            if(string.IsNullOrWhiteSpace(number))return "Пустой номер листа";
            if(number.Length>MaxLength)return "Номер длиннее 255 символов";
            if(number.Trim()!=number)return "Пробел в начале или конце номера";
            if(number.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==UnicodeCategory.Format)||number.IndexOfAny("{}[]|;<>?`~".ToCharArray())>=0)
                return "Недопустимый символ в номере";
            return "";
        }
        internal static Dictionary<string,SheetNumberProposal> PlanNumbers(IEnumerable<SheetNumberRequest> requested,IEnumerable<(string id,string number)> allNumbers)
        {
            var requests=requested.ToArray();var all=allNumbers.ToArray();
            if(requests.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=requests.Length||all.Select(x=>x.id).Distinct(StringComparer.Ordinal).Count()!=all.Length)
                throw new InvalidOperationException("Неоднозначный список листов.");
            var actual=all.ToDictionary(x=>x.id,x=>x.number,StringComparer.Ordinal);
            if(requests.Any(x=>!actual.TryGetValue(x.Id,out string n)||n!=x.Original))throw new InvalidOperationException("Номера листов изменились. Обновите список.");
            var result=new Dictionary<string,SheetNumberProposal>(StringComparer.Ordinal);
            // Retain every unchanged exact number, including any pre-existing invisible suffix.
            // Release only the numbers of sheets that really change; swaps are permitted.
            var moving=new HashSet<string>(requests.Where(r=>r.Wanted!=Visible(r.Original)&&NumberError(r.Wanted).Length==0).Select(r=>r.Id),StringComparer.Ordinal);
            var used=new HashSet<string>(all.Where(x=>!moving.Contains(x.id)).Select(x=>x.number),StringComparer.OrdinalIgnoreCase);
            foreach(var r in requests)
            {
                if(r.Wanted==Visible(r.Original))
                {result[r.Id]=new SheetNumberProposal{Exact=r.Original,Suffix=Suffix(r.Original),Error=""};continue;}
                string error=NumberError(r.Wanted);
                if(error.Length>0){result[r.Id]=new SheetNumberProposal{Exact=r.Wanted,Error=error};continue;}
                string exact=null;int suffix=0;
                for(int k=0;k<=MaxSuffix&&r.Wanted.Length+k<=MaxLength;k++)
                {
                    string candidate=r.Wanted+new string(Invisible,k);
                    if(used.Add(candidate)){exact=candidate;suffix=k;break;}
                }
                result[r.Id]=new SheetNumberProposal{Exact=exact??r.Wanted,Suffix=suffix,Error=exact==null?"Не найден свободный номер с невидимым символом.":""};
            }
            return result;
        }
        internal static string[] Sequence(string prefix,int start,int step,int digits,int count)
        {
            if(start<0||step<1||digits<1||digits>12||count<0||count>200)throw new ArgumentException("Начало ≥ 0, шаг ≥ 1, разрядность 1–12.");
            return Enumerable.Range(0,count).Select(i=>{
                long num=(long)start+(long)i*step;if(num>int.MaxValue)throw new ArgumentException("Номер слишком большой.");
                string formatted=(prefix??"")+num.ToString(CultureInfo.InvariantCulture).PadLeft(digits,'0');
                string error=NumberError(formatted);if(error.Length>0)throw new ArgumentException(error);return formatted;
            }).ToArray();
        }
        internal static bool SameScope(IEnumerable<SheetNameFacts> before,IEnumerable<SheetNameFacts> after)
        {
            var a=before.ToArray();var b=after.ToArray();
            if(a.Length!=b.Length||a.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=a.Length||b.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=b.Length)return false;
            var index=b.ToDictionary(x=>x.Id,StringComparer.Ordinal);return a.All(x=>index.TryGetValue(x.Id,out var other)&&x.Same(other));
        }
    }
}
