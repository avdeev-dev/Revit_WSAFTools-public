using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    public enum HlMode { Filter = 0, Category = 1, Elements = 2 }
    public enum HlCond { All = 0, Family = 1, Type = 2, Param = 3 }
    public enum HlOp { Equals = 0, NotEquals = 1, Contains = 2, NotContains = 3, BeginsWith = 4, Greater = 5, Less = 6 }
    public enum HlScope { Selected = 0, InView = 1, Model = 2 }

    /// <summary>Одно действие подсветки: что, как и каким способом. Хранится в истории.</summary>
    public class HlAction
    {
        public static readonly string[] OpNames = { "равно", "не равно", "содержит", "не содержит", "начинается с", "больше", "меньше" };
        public static readonly string[] OpSigns = { "=", "≠", "содержит", "не содержит", "начинается с", ">", "<" };
        public static readonly string[] CondNames = { "Все элементы категории", "Имя семейства", "Имя типа", "Параметр" };
        public static readonly string[] ModeNames = { "Фильтр", "Категория", "Элементы" };
        public static readonly string[] ScopeNames = { "выбранные на виде", "все на виде", "все в модели" };

        public DateTime Time = DateTime.Now;
        public HlMode Mode = HlMode.Filter;
        public long CategoryId;
        public string CategoryName = "";
        public HlCond Cond = HlCond.All;
        public long ParamId;
        public string ParamName = "";
        public HlOp Op = HlOp.Equals;
        public string Value = "";
        public HlScope Scope = HlScope.InView;
        public byte R = 255, G = 0, B = 0;
        public string Pattern = "";
        public int Transparency;
        public bool Surface = true, Cut = true, Lines;
        public string Mask = "{cat}_{value}";        // суть фильтра; префикс «3_ВКиПТ_» добавляется автоматически
        public string Views = "";          // где применялось (для истории)

        public HlAction Clone() => (HlAction)MemberwiseClone();

        public string CondText()
        {
            switch (Cond)
            {
                case HlCond.Family: return $"семейство {OpSigns[(int)Op]} «{Value}»";
                case HlCond.Type: return $"тип {OpSigns[(int)Op]} «{Value}»";
                case HlCond.Param: return $"{ParamName} {OpSigns[(int)Op]} «{Value}»";
                default: return "все элементы";
            }
        }

        public string Describe()
        {
            string what = Mode == HlMode.Category ? CategoryName : $"{CategoryName}: {CondText()}";
            string scope = Mode == HlMode.Elements ? $" ({ScopeNames[(int)Scope]})" : "";
            string parts = string.Join("+", new[] { Surface ? "поверхность" : null, Cut ? "разрез" : null, Lines ? "линии" : null }
                .Where(x => x != null));
            return $"[{ModeNames[(int)Mode]}{scope}] {what} → RGB {R},{G},{B}, " +
                   $"{(string.IsNullOrEmpty(Pattern) ? "сплошная" : Pattern)}, прозр. {Transparency}%" +
                   (parts.Length > 0 ? $", {parts}" : "");
        }

        /// <summary>Имя фильтра: «3_ВКиПТ_» + суть по маске (подсветка — проверочный фильтр).</summary>
        public string FilterName() => FilterNames.Check(RawFilterName());

        /// <summary>Суть по маске: {cat} {cond} {op} {value} {color} {date} (так назывались фильтры до введения префикса).</summary>
        public string RawFilterName()
        {
            string cond = Cond == HlCond.Family ? "Семейство" : Cond == HlCond.Type ? "Тип" : Cond == HlCond.Param ? ParamName : "Все";
            string value = Cond == HlCond.All ? "" : Value;
            string n = (Mask ?? "")
                .Replace("{cat}", CategoryName).Replace("{cond}", cond).Replace("{op}", OpSigns[(int)Op])
                .Replace("{value}", value).Replace("{color}", $"{R}-{G}-{B}")
                .Replace("{date}", DateTime.Now.ToString("yyyyMMdd"));
            foreach (char c in "\\:{}[]|;<>?`~") n = n.Replace(c, '_');
            while (n.Contains("__")) n = n.Replace("__", "_");
            n = n.Trim(' ', '_', '-');
            return n.Length > 0 ? n : "ВКиПТ_Подсветка";
        }

        // ------------------------------------------------------------ сериализация

        static string E(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "");
        static string D(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char c = s[++i];
                    sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        public string Serialize()
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Join("\t", new[]
            {
                "H1", Time.ToString("o", inv), ((int)Mode).ToString(), CategoryId.ToString(inv), E(CategoryName),
                ((int)Cond).ToString(), ParamId.ToString(inv), E(ParamName), ((int)Op).ToString(), E(Value),
                ((int)Scope).ToString(), R.ToString(), G.ToString(), B.ToString(), E(Pattern), Transparency.ToString(),
                Surface ? "1" : "0", Cut ? "1" : "0", Lines ? "1" : "0", E(Mask), E(Views)
            });
        }

        public static HlAction Parse(string line)
        {
            var p = line.Split('\t');
            if (p.Length < 21 || p[0] != "H1") return null;
            var inv = CultureInfo.InvariantCulture;
            try
            {
                return new HlAction
                {
                    Time = DateTime.Parse(p[1], inv, DateTimeStyles.RoundtripKind),
                    Mode = (HlMode)int.Parse(p[2]), CategoryId = long.Parse(p[3], inv), CategoryName = D(p[4]),
                    Cond = (HlCond)int.Parse(p[5]), ParamId = long.Parse(p[6], inv), ParamName = D(p[7]),
                    Op = (HlOp)int.Parse(p[8]), Value = D(p[9]), Scope = (HlScope)int.Parse(p[10]),
                    R = byte.Parse(p[11]), G = byte.Parse(p[12]), B = byte.Parse(p[13]), Pattern = D(p[14]),
                    Transparency = int.Parse(p[15]), Surface = p[16] == "1", Cut = p[17] == "1", Lines = p[18] == "1",
                    Mask = D(p[19]), Views = D(p[20])
                };
            }
            catch { return null; }
        }
    }

    /// <summary>История применённых действий (новые — первыми).</summary>
    public static class HlHistory
    {
        public const int Max = 50;
        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "highlight_history.txt");

        public static List<HlAction> Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<HlAction>();
                return File.ReadAllLines(FilePath, Encoding.UTF8).Select(HlAction.Parse).Where(a => a != null).Take(Max).ToList();
            }
            catch { return new List<HlAction>(); }
        }

        public static void Save(List<HlAction> list)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, list.Take(Max).Select(a => a.Serialize()), Encoding.UTF8);
            }
            catch { }
        }

        public static void Add(HlAction a)
        {
            var list = Load();
            // одинаковое действие поднимаем наверх, а не дублируем
            list.RemoveAll(x => x.Serialize().Split('\t').Skip(2).Take(18).SequenceEqual(a.Serialize().Split('\t').Skip(2).Take(18)));
            list.Insert(0, a);
            Save(list);
        }
    }
}
