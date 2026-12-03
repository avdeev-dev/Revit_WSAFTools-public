using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    public class RiserSettings
    {
        public string SystemParam = InsulationData.ParamAbbrev;
        public string NumberParam = "SMNX_Номер стояка";
        public string Format = "{n}";
        public string ShortFormat = "ПО{n}";
        public bool IncludeFittings = true;
        public int Mode = (int)RiserMode.KeepExisting;
        public int Scope = (int)RiserScope.Project;
        public int Order = 0;
        public double BandMm = 500;
        public double MinRiserHeightMm = 1500;
        public bool UseLevel = false;
        public List<string> LevelNames = new List<string>();
        public int LevelRule = 0;              // 0 — не пересекает ни один уровень; 1 — целиком ниже
        public bool KeepTrunkNumber = true;
        public bool NumberShort = false;
        public double MaxOffsetMm = 3000;
        public Dictionary<string, int> Start = new Dictionary<string, int>();
        public HashSet<string> Disabled = new HashSet<string>();   // системы, снятые с нумерации

        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "risers.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static RiserSettings Load()
        {
            var s = new RiserSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length < 2) continue;
                    string v = p[1];
                    double D(double def) => double.TryParse(v, NumberStyles.Float, Inv, out double r) ? r : def;
                    int I(int def) => int.TryParse(v, out int r) ? r : def;
                    switch (p[0])
                    {
                        case "SettingsV": s._v2 = v == "2"; break;
                        case "SystemParam": s.SystemParam = v; break;
                        case "NumberParam": s.NumberParam = v; break;
                        case "Format": s.Format = v; break;
                        case "ShortFormat": s.ShortFormat = v; break;
                        case "IncludeFittings": s.IncludeFittings = v == "1"; break;
                        case "Mode": s.Mode = I(s.Mode); break;
                        case "Scope": s.Scope = I(s.Scope); break;
                        case "Order": s.Order = I(s.Order); break;
                        case "BandMm": s.BandMm = D(s.BandMm); break;
                        case "MinRiserHeightMm": s.MinRiserHeightMm = D(s.MinRiserHeightMm); break;
                        case "UseLevel": s.UseLevel = v == "1"; break;
                        case "LevelName": if (v.Length > 0 && !s.LevelNames.Contains(v)) { s.LevelNames.Add(v); s.LevelRule = 1; } break; // старый формат
                        case "Level": if (!s.LevelNames.Contains(v)) s.LevelNames.Add(v); break;
                        case "LevelRule": s.LevelRule = I(s.LevelRule); break;
                        case "KeepTrunkNumber": s.KeepTrunkNumber = v == "1"; break;
                        case "NumberShort": s.NumberShort = v == "1"; break;
                        case "MaxOffsetMm": s.MaxOffsetMm = D(s.MaxOffsetMm); break;
                        case "Start": if (p.Length >= 3 && int.TryParse(p[2], out int st)) s.Start[v] = st; break;
                        case "Off": s.Disabled.Add(v); break;
                    }
                }
            }
            catch { }

            // v3.10: новые значения по умолчанию — заменяем только старые стандартные значения
            if (!s._v2)
            {
                if (s.NumberParam == "Комментарии") s.NumberParam = "SMNX_Номер стояка";
                if (s.Format == "{sys}-{n}") s.Format = "{n}";
                if (s.ShortFormat == "{sys}-ПО{n}") s.ShortFormat = "ПО{n}";
            }
            return s;
        }

        bool _v2;

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ');
                var sb = new StringBuilder();
                sb.AppendLine("SettingsV\t2");
                sb.AppendLine("SystemParam\t" + T(SystemParam));
                sb.AppendLine("NumberParam\t" + T(NumberParam));
                sb.AppendLine("Format\t" + T(Format));
                sb.AppendLine("ShortFormat\t" + T(ShortFormat));
                sb.AppendLine("IncludeFittings\t" + (IncludeFittings ? 1 : 0));
                sb.AppendLine("Mode\t" + Mode);
                sb.AppendLine("Scope\t" + Scope);
                sb.AppendLine("Order\t" + Order);
                sb.AppendLine("BandMm\t" + BandMm.ToString(Inv));
                sb.AppendLine("MinRiserHeightMm\t" + MinRiserHeightMm.ToString(Inv));
                sb.AppendLine("UseLevel\t" + (UseLevel ? 1 : 0));
                sb.AppendLine("LevelRule\t" + LevelRule);
                sb.AppendLine("KeepTrunkNumber\t" + (KeepTrunkNumber ? 1 : 0));
                foreach (var l in LevelNames) sb.AppendLine("Level\t" + T(l));
                sb.AppendLine("NumberShort\t" + (NumberShort ? 1 : 0));
                sb.AppendLine("MaxOffsetMm\t" + MaxOffsetMm.ToString(Inv));
                foreach (var kv in Start) sb.AppendLine($"Start\t{T(kv.Key)}\t{kv.Value}");
                foreach (var d in Disabled) sb.AppendLine($"Off\t{T(d)}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
