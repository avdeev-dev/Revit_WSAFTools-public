using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public static class CategoryCatalog
    {
        public static readonly (BuiltInCategory Cat, string Name, bool Default)[] Mep =
        {
            (BuiltInCategory.OST_PipeCurves,          "Трубы",                        true),
            (BuiltInCategory.OST_DuctCurves,          "Воздуховоды",                  true),
            (BuiltInCategory.OST_CableTray,           "Кабельные лотки",              true),
            (BuiltInCategory.OST_Conduit,             "Короба",                       true),
            (BuiltInCategory.OST_PipeInsulations,     "Изоляция труб",                true),
            (BuiltInCategory.OST_DuctInsulations,     "Изоляция воздуховодов",        true),
            (BuiltInCategory.OST_FlexPipeCurves,      "Гибкие трубы",                 false),
            (BuiltInCategory.OST_FlexDuctCurves,      "Гибкие воздуховоды",           false),
            (BuiltInCategory.OST_PipeFitting,         "Соед. детали труб",            true),
            (BuiltInCategory.OST_DuctFitting,         "Соед. детали воздуховодов",    true),
            (BuiltInCategory.OST_CableTrayFitting,    "Соед. детали лотков",          true),
            (BuiltInCategory.OST_PipeAccessory,       "Арматура трубопроводов",       false),
            (BuiltInCategory.OST_DuctAccessory,       "Арматура воздуховодов",        false),
            (BuiltInCategory.OST_MechanicalEquipment, "Оборудование",                 false),
            (BuiltInCategory.OST_StructuralFraming,   "Каркас несущий (балки)",       false),
        };

        public static readonly (BuiltInCategory Cat, string Name, bool Default)[] Floor =
        {
            (BuiltInCategory.OST_Floors,               "Перекрытия / полы",           true),
            (BuiltInCategory.OST_StructuralFoundation, "Фундаментные плиты",          false),
        };
    }

    /// <summary>Раздел (дисциплина) и его цвет заливки.</summary>
    public class DisciplineColor
    {
        public string Name;
        public string Keywords;   // через запятую; ищутся как отдельные слова в имени файла связи
        public byte R, G, B;

        public DisciplineColor Clone() => new DisciplineColor { Name = Name, Keywords = Keywords, R = R, G = G, B = B };

        public IEnumerable<string> KeywordList() =>
            (Keywords ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(k => k.Trim()).Where(k => k.Length > 0);
    }

    /// <summary>Требование для типа помещения.</summary>
    public class RoomRule
    {
        public double MinMm;
        public bool Check = true;
    }

    public class CheckSettings
    {
        public double MinClearHeightMm = 2500;
        public double SampleStepMm = 300;
        public double ClusterSizeMm = 1000;
        public double MarkPaddingMm = 300;
        public double MaxSlopeDeg = 30;       // элементы круче (стояки) пропускаются
        public double MaxSearchDepthMm = 6000; // насколько глубоко вниз искать пол
        public bool DeleteOldMarks = true;
        public bool ExportExcel = true;

        // Помещения
        public bool UseRooms = false;
        public string RoomSourceKey = "";
        public string RoomParam = "ROOM_NAME";
        public bool CheckOutsideRooms = true;
        public Dictionary<string, RoomRule> RoomRules =
            new Dictionary<string, RoomRule>(StringComparer.OrdinalIgnoreCase);

        // Отображение
        public bool MarkFill = true;           // закрашивать нарушающие элементы
        public bool FillWholeElement = false;  // false — только нарушающий участок
        public bool MarkFrames = false;        // рамки и подписи зон
        public bool DrawLegend = true;

        // Секущие диапазоны
        public bool MakeCallouts = false;          // выносной вид с локальным диапазоном на каждую зону
        public double CalloutBottomOffsetMm = 50;  // низ диапазона выше пола
        public double CalloutPadMm = 500;          // запас вокруг зоны
        public bool TargetCopyView = true;         // результаты — на копии активного вида
        public bool CopyViewRange = false;         // копии вида — секущий диапазон по общей высоте
        public bool UsePlanRegionTiles = false;    // фрагменты плана плиткой из шаблонов
        public string TileLibraryView = "";        // вид с шаблонами фрагментов
        public int TileDilate = 0;                 // расширение покрытия на N клеток
        public List<DisciplineColor> Disciplines = DefaultDisciplines();
        public DisciplineColor OtherDiscipline = new DisciplineColor { Name = "Прочее", Keywords = "", R = 255, G = 128, B = 0 };
        public Dictionary<string, string> DisciplineOverrides = new Dictionary<string, string>(); // ключ модели -> раздел

        public static List<DisciplineColor> DefaultDisciplines() => new List<DisciplineColor>
        {
            new DisciplineColor { Name = "ВК",  Keywords = "ВК, НВК, ВиК, В1, К1, WS",                    R = 255, G = 0,   B = 0   },
            new DisciplineColor { Name = "ОВ",  Keywords = "ОВ, ОВиК, ОВК, ВЕНТ, ТМ, ИТП, HVAC",         R = 0,   G = 200, B = 0   },
            new DisciplineColor { Name = "ЭОМ", Keywords = "ЭОМ, ЭО, ЭМ, ЭС, ЭН, ЭЛ",                    R = 0,   G = 80,  B = 255 },
            new DisciplineColor { Name = "СС",  Keywords = "СС, СКС, СБ, ЛВС, АПС, СОУЭ, СКУД, ОС",      R = 255, G = 210, B = 0   },
            new DisciplineColor { Name = "ПТ",  Keywords = "ПТ, АУПТ, АПТ, АУП, ВПВ",                    R = 160, G = 0,   B = 220 },
        };

        static readonly Regex TokenSplit = new Regex(@"[^\p{L}]+");

        /// <summary>Раздел модели: ручное назначение или поиск ключевых слов в имени файла.</summary>
        public DisciplineColor ResolveDiscipline(ModelSource src) => ResolveDiscipline(src.Key, src.Doc?.Title ?? src.DisplayName);

        public DisciplineColor ResolveDiscipline(string key, string title)
        {
            if (DisciplineOverrides.TryGetValue(key, out string forced))
            {
                if (forced == OtherDiscipline.Name) return OtherDiscipline;
                var d = Disciplines.FirstOrDefault(x => string.Equals(x.Name, forced, StringComparison.OrdinalIgnoreCase));
                if (d != null) return d;
            }
            return AutoDiscipline(title);
        }

        public DisciplineColor AutoDiscipline(string title)
        {
            var tokens = new HashSet<string>(TokenSplit.Split(title ?? "").Where(t => t.Length > 0),
                                             StringComparer.OrdinalIgnoreCase);
            foreach (var d in Disciplines)
                if (d.KeywordList().Any(k => tokens.Contains(k))) return d;
            return OtherDiscipline;
        }

        public bool HasSavedSources;
        public List<string> FloorSourceKeys = new List<string>();
        public List<string> MepSourceKeys = new List<string>();
        public List<BuiltInCategory> FloorCategories =
            CategoryCatalog.Floor.Where(c => c.Default).Select(c => c.Cat).ToList();
        public List<BuiltInCategory> MepCategories =
            CategoryCatalog.Mep.Where(c => c.Default).Select(c => c.Cat).ToList();

        static string Folder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClearHeightChecker");
        static string FilePath => Path.Combine(Folder, "settings_v2.ini");
        static string LegacyPath => Path.Combine(Folder, "settings.ini"); // настройки v1

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static CheckSettings Load()
        {
            var s = new CheckSettings();
            try
            {
                string path = File.Exists(FilePath) ? FilePath : LegacyPath; // первый запуск v2 — берём настройки v1
                if (!File.Exists(path)) return s;
                var lines = File.ReadAllLines(path, Encoding.UTF8);
                foreach (var l in lines.Where(x => x.StartsWith("Rule\t")))
                {
                    var p = l.Split('\t');
                    if (p.Length >= 4 && double.TryParse(p[2], NumberStyles.Float, Inv, out double mm))
                        s.RoomRules[p[1]] = new RoomRule { MinMm = mm, Check = p[3] == "1" };
                }
                var discs = new List<DisciplineColor>();
                foreach (var l in lines.Where(x => x.StartsWith("Disc")))
                {
                    var p = l.Split('\t');
                    byte Bt(string v) => byte.TryParse(v, out byte r) ? r : (byte)0;
                    if (p[0] == "Disc" && p.Length >= 6)
                        discs.Add(new DisciplineColor { Name = p[1], Keywords = p[2], R = Bt(p[3]), G = Bt(p[4]), B = Bt(p[5]) });
                    else if (p[0] == "DiscOther" && p.Length >= 4)
                        s.OtherDiscipline = new DisciplineColor { Name = "Прочее", Keywords = "", R = Bt(p[1]), G = Bt(p[2]), B = Bt(p[3]) };
                    else if (p[0] == "DiscOverride" && p.Length >= 3)
                        s.DisciplineOverrides[p[1]] = p[2];
                }
                if (discs.Count > 0) s.Disciplines = discs;

                var d = lines
                    .Where(x => !x.StartsWith("Rule\t") && !x.StartsWith("Disc") && x.Contains("="))
                    .Select(x => x.Split(new[] { '=' }, 2))
                    .GroupBy(p => p[0].Trim())
                    .ToDictionary(g => g.Key, g => g.Last()[1].Trim());
                string Str(string k, string def) => d.TryGetValue(k, out var v) ? v : def;

                double Num(string k, double def) =>
                    d.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, Inv, out var r) ? r : def;
                bool Bool(string k, bool def) =>
                    d.TryGetValue(k, out var v) && bool.TryParse(v, out var r) ? r : def;
                List<string> ListOf(string k) =>
                    d.TryGetValue(k, out var v)
                        ? v.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList()
                        : new List<string>();
                List<BuiltInCategory> Cats(string k, List<BuiltInCategory> def)
                {
                    if (!d.ContainsKey(k)) return def;
                    var r = new List<BuiltInCategory>();
                    foreach (var n in ListOf(k))
                        if (Enum.TryParse(n, out BuiltInCategory c)) r.Add(c);
                    return r;
                }

                s.MinClearHeightMm = Num("MinClearHeightMm", s.MinClearHeightMm);
                s.SampleStepMm = Num("SampleStepMm", s.SampleStepMm);
                s.ClusterSizeMm = Num("ClusterSizeMm", s.ClusterSizeMm);
                s.MarkPaddingMm = Num("MarkPaddingMm", s.MarkPaddingMm);
                s.MaxSlopeDeg = Num("MaxSlopeDeg", s.MaxSlopeDeg);
                s.MaxSearchDepthMm = Num("MaxSearchDepthMm", s.MaxSearchDepthMm);
                s.DeleteOldMarks = Bool("DeleteOldMarks", s.DeleteOldMarks);
                s.ExportExcel = Bool("ExportExcel", s.ExportExcel);
                s.UseRooms = Bool("UseRooms", s.UseRooms);
                s.RoomSourceKey = Str("RoomSourceKey", s.RoomSourceKey);
                s.RoomParam = Str("RoomParam", s.RoomParam);
                s.CheckOutsideRooms = Bool("CheckOutsideRooms", s.CheckOutsideRooms);
                s.MarkFill = Bool("MarkFill", s.MarkFill);
                s.FillWholeElement = Bool("FillWholeElement", s.FillWholeElement);
                s.MarkFrames = Bool("MarkFrames", s.MarkFrames);
                s.DrawLegend = Bool("DrawLegend", s.DrawLegend);
                s.MakeCallouts = Bool("MakeCallouts", s.MakeCallouts);
                s.CalloutBottomOffsetMm = Num("CalloutBottomOffsetMm", s.CalloutBottomOffsetMm);
                s.CalloutPadMm = Num("CalloutPadMm", s.CalloutPadMm);
                s.TargetCopyView = Bool("TargetCopyView", s.TargetCopyView);
                s.CopyViewRange = Bool("CopyViewRange", s.CopyViewRange);
                s.UsePlanRegionTiles = Bool("UsePlanRegionTiles", s.UsePlanRegionTiles);
                s.TileLibraryView = Str("TileLibraryView", s.TileLibraryView);
                s.TileDilate = (int)Num("TileDilate", s.TileDilate);
                s.HasSavedSources = d.ContainsKey("FloorSources");
                s.FloorSourceKeys = ListOf("FloorSources");
                s.MepSourceKeys = ListOf("MepSources");
                s.FloorCategories = Cats("FloorCategories", s.FloorCategories);
                s.MepCategories = Cats("MepCategories", s.MepCategories);
            }
            catch { /* повреждённый файл — берём значения по умолчанию */ }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                sb.AppendLine("MinClearHeightMm=" + MinClearHeightMm.ToString(Inv));
                sb.AppendLine("SampleStepMm=" + SampleStepMm.ToString(Inv));
                sb.AppendLine("ClusterSizeMm=" + ClusterSizeMm.ToString(Inv));
                sb.AppendLine("MarkPaddingMm=" + MarkPaddingMm.ToString(Inv));
                sb.AppendLine("MaxSlopeDeg=" + MaxSlopeDeg.ToString(Inv));
                sb.AppendLine("MaxSearchDepthMm=" + MaxSearchDepthMm.ToString(Inv));
                sb.AppendLine("DeleteOldMarks=" + DeleteOldMarks);
                sb.AppendLine("ExportExcel=" + ExportExcel);
                sb.AppendLine("UseRooms=" + UseRooms);
                sb.AppendLine("RoomSourceKey=" + RoomSourceKey);
                sb.AppendLine("RoomParam=" + RoomParam);
                sb.AppendLine("CheckOutsideRooms=" + CheckOutsideRooms);
                sb.AppendLine("MarkFill=" + MarkFill);
                sb.AppendLine("FillWholeElement=" + FillWholeElement);
                sb.AppendLine("MarkFrames=" + MarkFrames);
                sb.AppendLine("DrawLegend=" + DrawLegend);
                sb.AppendLine("MakeCallouts=" + MakeCallouts);
                sb.AppendLine("CalloutBottomOffsetMm=" + CalloutBottomOffsetMm.ToString(Inv));
                sb.AppendLine("CalloutPadMm=" + CalloutPadMm.ToString(Inv));
                sb.AppendLine("TargetCopyView=" + TargetCopyView);
                sb.AppendLine("CopyViewRange=" + CopyViewRange);
                sb.AppendLine("UsePlanRegionTiles=" + UsePlanRegionTiles);
                sb.AppendLine("TileLibraryView=" + TileLibraryView);
                sb.AppendLine("TileDilate=" + TileDilate);
                string T(string v) => (v ?? "").Replace('\t', ' ');
                foreach (var dc in Disciplines)
                    sb.AppendLine($"Disc\t{T(dc.Name)}\t{T(dc.Keywords)}\t{dc.R}\t{dc.G}\t{dc.B}");
                sb.AppendLine($"DiscOther\t{OtherDiscipline.R}\t{OtherDiscipline.G}\t{OtherDiscipline.B}");
                foreach (var kv in DisciplineOverrides)
                    sb.AppendLine($"DiscOverride\t{T(kv.Key)}\t{T(kv.Value)}");
                sb.AppendLine("FloorSources=" + string.Join("|", FloorSourceKeys));
                sb.AppendLine("MepSources=" + string.Join("|", MepSourceKeys));
                sb.AppendLine("FloorCategories=" + string.Join("|", FloorCategories));
                sb.AppendLine("MepCategories=" + string.Join("|", MepCategories));
                foreach (var kv in RoomRules)
                    sb.AppendLine($"Rule\t{kv.Key.Replace('\t', ' ')}\t{kv.Value.MinMm.ToString(Inv)}\t{(kv.Value.Check ? 1 : 0)}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { /* не критично */ }
        }
    }
}
