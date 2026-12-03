using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    /// <summary>Раздел (АР, КР, ОВ…) и ключевые слова для имени файла связи.</summary>
    public class LinkGroup
    {
        public string Name = "";
        public string Keywords = "";
        public IEnumerable<string> KeywordList() =>
            (Keywords ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(k => k.Trim()).Where(k => k.Length > 0);
    }

    public class LinkSettings
    {
        public const string NoGroup = "<без раздела>";

        public List<LinkGroup> Groups = DefaultGroups();
        public Dictionary<string, string> Overrides = new Dictionary<string, string>();  // имя типа связи -> раздел
        public HashSet<string> CheckedGroups = new HashSet<string>();
        public HashSet<string> CheckedCategories = new HashSet<string>();
        public string LinkedViewPattern = "Связь";
        public bool SetByHost = true;

        public static List<LinkGroup> DefaultGroups() => new List<LinkGroup>
        {
            new LinkGroup { Name = "АР",  Keywords = "АР, AR, АИ, АС" },
            new LinkGroup { Name = "КР",  Keywords = "КР, КЖ, КМ, КЖО, KR, КЖ0" },
            new LinkGroup { Name = "ОВ",  Keywords = "ОВ, ОВиК, ОВК, ОВ1, ВЕНТ, HVAC" },
            new LinkGroup { Name = "ВК",  Keywords = "ВК, НВК, ВиК" },
            new LinkGroup { Name = "ЭОМ", Keywords = "ЭОМ, ЭО, ЭМ, ЭС, ЭН, ЭЛ" },
            new LinkGroup { Name = "СС",  Keywords = "СС, СКС, СБ, ЛВС, СОУЭ, АПС, СКУД" },
            new LinkGroup { Name = "АК",  Keywords = "АК, АУК, АСУ, АВК, АОВ" },
            new LinkGroup { Name = "ТМ",  Keywords = "ТМ, ТС, ИТП" },
            new LinkGroup { Name = "ПТ",  Keywords = "ПТ, АУПТ, АПТ, ВПВ" },
        };

        static readonly Regex Tokens = new Regex(@"[^\p{L}]+");

        public string AutoGroup(string title)
        {
            var set = new HashSet<string>(Tokens.Split(title ?? "").Where(t => t.Length > 0), StringComparer.OrdinalIgnoreCase);
            foreach (var g in Groups)
                if (g.KeywordList().Any(set.Contains)) return g.Name;
            return NoGroup;
        }

        public string GroupOf(string typeName, string title) =>
            Overrides.TryGetValue(typeName, out var g) && (g == NoGroup || Groups.Any(x => x.Name == g)) ? g : AutoGroup(title);

        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "links.ini");

        public static LinkSettings Load()
        {
            var s = new LinkSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var groups = new List<LinkGroup>();
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "Group": groups.Add(new LinkGroup { Name = p[1], Keywords = p.Length > 2 ? p[2] : "" }); break;
                        case "Override": if (p.Length > 2) s.Overrides[p[1]] = p[2]; break;
                        case "CheckedGroup": s.CheckedGroups.Add(p[1]); break;
                        case "CheckedCategory": s.CheckedCategories.Add(p[1]); break;
                        case "LinkedViewPattern": s.LinkedViewPattern = p[1]; break;
                        case "SetByHost": s.SetByHost = p[1] == "1"; break;
                    }
                }
                if (groups.Count > 0) s.Groups = groups;
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ');
                var sb = new StringBuilder();
                foreach (var g in Groups) sb.AppendLine($"Group\t{T(g.Name)}\t{T(g.Keywords)}");
                foreach (var kv in Overrides) sb.AppendLine($"Override\t{T(kv.Key)}\t{T(kv.Value)}");
                foreach (var g in CheckedGroups) sb.AppendLine($"CheckedGroup\t{T(g)}");
                foreach (var c in CheckedCategories) sb.AppendLine($"CheckedCategory\t{T(c)}");
                sb.AppendLine("LinkedViewPattern\t" + T(LinkedViewPattern));
                sb.AppendLine("SetByHost\t" + (SetByHost ? 1 : 0));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
