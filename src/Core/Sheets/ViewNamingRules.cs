using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    // Pure naming data. The WPF editor can recompute suggestions without calling Revit.
    internal sealed class ViewNameFacts
    {
        public string Id, Name, Type, ModelLevel, Elevation, Sheet, Scale;
        public string AssignmentEvidence;
        public bool ContentLimited;
    }

    internal sealed class ViewNameProposal
    {
        public string Name, Note;
    }

    internal static class ViewNamingRules
    {
        internal static readonly string[] Defaults = {
            "1_[Владелец]_[Тип]_[Этаж]_[Уточнение]",
            "2_[Отправитель-Получатель]_[Задание]_[Тип]_[Этаж]_[Уточнение]",
            "", ""
        };
        static readonly Regex Floor = new Regex(@"(?<![\p{L}\p{N}])(?:Этаж\s*([ПP]?\s*-?\d+)\s*(\(\s*(?:Подвал|Техпространство|Антресоль)\s*\))?|Кровля)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Mark = new Regex(@"(?<![\p{L}\p{N}])[-+]?\d+[,.]\d{3}(?![\d])", RegexOptions.CultureInvariant);
        static readonly Regex Token = new Regex(@"\{[^{}]+\}|\[[^\[\]]+\]");
        // Russian display fields, with the original syntax accepted for compatibility.
        internal static readonly string[] TokenLabels = {"Владелец","Этаж","Тип","Уточнение","Отметка","Номер","Отправитель-Получатель","Задание","Старое имя","Уровень","Лист","Масштаб"};
        static readonly string[] TokenKeys = {"{owner}","{floor}","{type}","{detail}","{elevation}","{n}","{recipient}","{assignment}","{name}","{level}","{sheet}","{scale}"};
        static string Canonical(string token)
        {
            for(int i=0;i<TokenLabels.Length;i++)
                if(string.Equals(token,"["+TokenLabels[i]+"]",StringComparison.OrdinalIgnoreCase))return TokenKeys[i];
            return token;
        }
        internal static string InsertToken(string formula,int start,int length,string label,out int caret)
        {
            formula=formula??"";
            start=Math.Max(0,Math.Min(start,formula.Length));
            length=Math.Max(0,Math.Min(length,formula.Length-start));
            caret=start;
            if(!TokenLabels.Contains(label))return formula;
            string token="["+label+"]";
            caret=start+token.Length;
            return formula.Remove(start,length).Insert(start,token);
        }
        static readonly Regex Prefix = new Regex(@"^[1-4]_([^_]+)_");
        static readonly Regex Number = new Regex(@"(?:^|[_\s])(?:Разрез|Узел|Фасад|Схема)\s*(?:№\s*)?([\d]+(?:[.-][\d]+)?)(?![\d])",RegexOptions.IgnoreCase);
        static readonly string[] Assignments = {"Отверстия в перекрытиях","Отверстия в стенах","Точки подключения","Шахты","Ниши","Потолок","Штробы","Оборудование","ШПК","Фундаменты","Спринклеры","Сигналы"};
        static readonly Regex Recipient = new Regex(@"^(?:ВК|ПТ)\s*[-–—]\s*(?:АР/АИ|АК/СС|АР|КР|ЭОМ|ТМ|НИС|ОВ|ВИС|АИ|СС|АК)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        internal static string FloorName(string raw)
        {
            var match=Floor.Match(raw??"");
            if(!match.Success)return "";
            if(!match.Groups[1].Success)return "Кровля";
            string n=Regex.Replace(match.Groups[1].Value,@"\s","").ToUpperInvariant().Replace('P','П');
            string suffix=match.Groups[2].Value.Trim('(',')',' ').ToLowerInvariant();
            if(suffix.Length>0)suffix=" ("+char.ToUpperInvariant(suffix[0])+suffix.Substring(1)+")";
            return "Этаж "+n+suffix;
        }

        internal static string AssignmentFromName(string name)
        {
            // Accept only exact convention fields, not incidental substrings in owner names.
            return (name??"").Split('_').Select(x=>x.Trim())
                .Select(x=>Assignments.FirstOrDefault(a=>a.Equals(x,StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(x=>x!=null)??"";
        }

        internal static string[] Evidence(string family)
        {
            string s=(family??"").ToLowerInvariant();
            var hits=new List<string>();
            if(s.Contains("шахт"))hits.Add("Шахты");
            if(s.Contains("ниш"))hits.Add("Ниши");
            if(s.Contains("отверст")&&s.Contains("перекрыт"))hits.Add("Отверстия в перекрытиях");
            if(s.Contains("отверст")&&s.Contains("стен"))hits.Add("Отверстия в стенах");
            if(s.Contains("штроб"))hits.Add("Штробы");
            if(s.Contains("спринклер"))hits.Add("Спринклеры");
            if(Regex.IsMatch(s,@"(?<![\p{L}\p{N}])шпк(?![\p{L}\p{N}])")||s.Contains("пожарный шкаф"))hits.Add("ШПК");
            if(s.Contains("точк")&&s.Contains("подключ"))hits.Add("Точки подключения");
            if(s.Contains("фундамент"))hits.Add("Фундаменты");
            return hits.ToArray();
        }

        internal static ViewNameProposal Propose(ViewNameFacts v,int tab,string formula,string owner,string recipient,string assignment,int index)
        {
            string old=v.Name??"";
            if(string.IsNullOrWhiteSpace(formula))return new ViewNameProposal{Name=old,Note="Задайте собственную формулу или измените имя вручную."};
            var notes=new List<string>();
            var oldFloor=FloorName(old);
            var modelFloor=FloorName(v.ModelLevel);
            var floor=modelFloor.Length>0?modelFloor:oldFloor;
            // Keep an explicit qualifier for the same floor; never silently replace a different floor.
            if(oldFloor.StartsWith(modelFloor+" (",StringComparison.OrdinalIgnoreCase)&&modelFloor.Length>0)floor=oldFloor;
            if(modelFloor.Length>0&&oldFloor.Length>0&&!string.Equals(modelFloor.Split('(')[0].Trim(),oldFloor.Split('(')[0].Trim(),StringComparison.OrdinalIgnoreCase))
                notes.Add("Этаж в старом имени отличается от модели.");
            if(floor.Length==0&&!string.IsNullOrWhiteSpace(v.ModelLevel))floor=v.ModelLevel.Trim();
            if(floor.Length==0)
            {
                var n=Number.Match(old);
                if(n.Success)floor=n.Groups[1].Value;
            }
            var p=Prefix.Match(old);
            string prefix=p.Success?p.Groups[1].Value.Trim():"";
            var dest=Recipient.IsMatch(prefix)?prefix.Replace("–","-").Replace("—","-"):"";
            string resolvedOwner=string.IsNullOrWhiteSpace(owner)?(old.StartsWith("1_",StringComparison.Ordinal)||dest.Length==0?prefix:""):owner.Trim();
            string resolvedRecipient=string.IsNullOrWhiteSpace(recipient)?dest:recipient.Trim();
            string resolvedAssignment=string.IsNullOrWhiteSpace(assignment)?AssignmentFromName(old):assignment.Trim();
            if(resolvedAssignment.Length==0)
            {
                var candidates=(v.AssignmentEvidence??"").Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries);
                if(candidates.Length==1&&!v.ContentLimited){resolvedAssignment=candidates[0];notes.Add("Задание — предположение по семействам.");}
                else if(candidates.Length>0)notes.Add("Возможные задания: "+string.Join(", ",candidates)+".");
            }
            if(v.ContentLimited&&tab==1)notes.Add("Анализ содержимого ограничен; проверьте.");
            string oldMark=Mark.Matches(old).Cast<Match>().Select(m=>m.Value.Replace('.',',')).FirstOrDefault()??"";
            string mark=oldMark.Length>0?oldMark:(v.Elevation??"");
            if(oldMark.Length>0&&!string.IsNullOrWhiteSpace(v.Elevation)&&!SameMark(oldMark,v.Elevation))notes.Add("Сохранена отметка старого имени; отличается от уровня.");
            string suffix="";
            var fm=Floor.Match(old);
            if(fm.Success)suffix=old.Substring(fm.Index+fm.Length).Trim(' ','_');
            // Old floor match may contain its qualifier. Preserve all remaining explicit details.
            suffix=Mark.Replace(suffix,"").Trim(' ','_');
            string detail=string.Join(" ",new[]{mark,suffix}.Where(x=>!string.IsNullOrWhiteSpace(x)));
            var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
                ["{owner}"]=resolvedOwner,["{recipient}"]=resolvedRecipient,["{assignment}"]=resolvedAssignment,
                ["{type}"]=v.Type,["{floor}"]=floor,["{detail}"]=detail,["{elevation}"]=mark,
                ["{level}"]=v.ModelLevel,["{name}"]=old,["{n}"]=index.ToString(CultureInfo.InvariantCulture),
                ["{sheet}"]=v.Sheet,["{scale}"]=v.Scale
            };
            string raw=formula.Replace("***","{floor}").Replace("+++","{detail}");
            string result=Token.Replace(raw,m=>{
                string key=Canonical(m.Value);
                if(!values.TryGetValue(key,out var value))return m.Value;
                // Optional detail, elevation, sheet and scale may legitimately be absent.
                bool optional=key.Equals("{detail}",StringComparison.OrdinalIgnoreCase)||key.Equals("{elevation}",StringComparison.OrdinalIgnoreCase)||key.Equals("{sheet}",StringComparison.OrdinalIgnoreCase)||key.Equals("{scale}",StringComparison.OrdinalIgnoreCase);
                return !string.IsNullOrWhiteSpace(value)||optional?value??"":m.Value;
            });
            result=Regex.Replace(result,@"_{2,}","_").Trim(' ','_');
            if(Token.IsMatch(result))notes.Add("Заполните недостающие поля или отредактируйте имя.");
            return new ViewNameProposal{Name=result,Note=notes.Count==0?"По данным вида и имени":string.Join(" ",notes)};
        }

        static bool SameMark(string a,string b)
        {
            if(double.TryParse(a.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double x)&&
               double.TryParse(b.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double y))return Math.Abs(x-y)<0.00051;
            return false;
        }

        internal static string NameError(string value)
        {
            if(string.IsNullOrWhiteSpace(value))return "Пустое имя";
            if(value.Length>255)return "Имя длиннее 255 символов";
            if(value!=value.Trim())return "Пробел в начале или конце";
            if(value.Any(char.IsControl)||value.IndexOfAny("\\:{}[]|;<>?`~".ToCharArray())>=0)
                return "Недопустимый символ или незаполненный токен";
            return "";
        }

        internal static Dictionary<string,string> Validate(IEnumerable<(string id,string name)> chosen,IEnumerable<(string id,string name)> occupied)
        {
            var rows=chosen.ToArray();
            var selected=new HashSet<string>(rows.Select(r=>r.id),StringComparer.Ordinal);
            var reserved=new HashSet<string>(occupied.Where(r=>!selected.Contains(r.id)).Select(r=>r.name),StringComparer.OrdinalIgnoreCase);
            var duplicate=new HashSet<string>(rows.GroupBy(x=>x.name??"",StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key),StringComparer.OrdinalIgnoreCase);
            var errors=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var r in rows)
            {
                var error=NameError(r.name);
                if(error.Length==0&&duplicate.Contains(r.name))error="Повтор в выбранных видах";
                if(error.Length==0&&reserved.Contains(r.name))error="Имя занято другим видом";
                if(error.Length>0)errors[r.id]=error;
            }
            return errors;
        }
    }

    // One draft per unique view and category. Store the source name to reject stale edits.
    internal sealed class ViewNameDraft
    {
        internal string Source, Manual;
        internal bool Included=true;
        internal string Result(string automatic)=>Manual??automatic;
    }
}
