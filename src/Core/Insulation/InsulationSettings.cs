using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    /// <summary>Запомненные тип и толщина для строки (без галочки — чтобы случайно не запустить лишнее).</summary>
    public class InsRowMemory
    {
        public string TypeName;
        public string Thickness;
    }

    public class InsulationSettings
    {
        public bool BySize = true;
        public int Scope = 0;
        public Dictionary<string, InsRowMemory> Rows = new Dictionary<string, InsRowMemory>();

        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "insulation.ini");

        public static InsulationSettings Load()
        {
            var s = new InsulationSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p[0] == "BySize" && p.Length > 1) s.BySize = p[1] == "1";
                    else if (p[0] == "Scope" && p.Length > 1 && int.TryParse(p[1], out int sc)) s.Scope = sc;
                    else if (p[0] == "Row" && p.Length >= 4) s.Rows[p[1]] = new InsRowMemory { TypeName = p[2], Thickness = p[3] };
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
                string T(string v) => (v ?? "").Replace('\t', ' ');
                var sb = new StringBuilder();
                sb.AppendLine("BySize\t" + (BySize ? 1 : 0));
                sb.AppendLine("Scope\t" + Scope);
                foreach (var kv in Rows.Where(kv => !string.IsNullOrEmpty(kv.Value.TypeName)))
                    sb.AppendLine($"Row\t{T(kv.Key)}\t{T(kv.Value.TypeName)}\t{T(kv.Value.Thickness)}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
