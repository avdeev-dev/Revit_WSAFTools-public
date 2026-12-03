using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    public class FamilyParamSettings
    {
        public int Scope;
        public bool ByFamily, ByType, BySystem, IncludeSystemFamilies, Nested = true, OnlyEmpty;
        public string SystemParam = InsulationData.ParamAbbrev;
        public Dictionary<string, (string param, string value)> Rows = new Dictionary<string, (string, string)>();

        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "family_params.ini");

        public static FamilyParamSettings Load()
        {
            var s = new FamilyParamSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length < 2) continue;
                    bool B() => p[1] == "1";
                    switch (p[0])
                    {
                        case "Scope": int.TryParse(p[1], out s.Scope); break;
                        case "ByFamily": s.ByFamily = B(); break;
                        case "ByType": s.ByType = B(); break;
                        case "BySystem": s.BySystem = B(); break;
                        case "IncludeSystemFamilies": s.IncludeSystemFamilies = B(); break;
                        case "Nested": s.Nested = B(); break;
                        case "OnlyEmpty": s.OnlyEmpty = B(); break;
                        case "SystemParam": s.SystemParam = p[1]; break;
                        case "Row": if (p.Length >= 4) s.Rows[p[1]] = (p[2], p[3]); break;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
                string B(bool b) => b ? "1" : "0";
                var sb = new StringBuilder();
                sb.AppendLine("Scope\t" + Scope);
                sb.AppendLine("ByFamily\t" + B(ByFamily));
                sb.AppendLine("ByType\t" + B(ByType));
                sb.AppendLine("BySystem\t" + B(BySystem));
                sb.AppendLine("IncludeSystemFamilies\t" + B(IncludeSystemFamilies));
                sb.AppendLine("Nested\t" + B(Nested));
                sb.AppendLine("OnlyEmpty\t" + B(OnlyEmpty));
                sb.AppendLine("SystemParam\t" + T(SystemParam));
                foreach (var kv in Rows.Where(kv => !string.IsNullOrEmpty(kv.Value.param)).Take(2000))
                    sb.AppendLine($"Row\t{T(kv.Key)}\t{T(kv.Value.param)}\t{T(kv.Value.value)}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
