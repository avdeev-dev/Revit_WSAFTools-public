using System;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Имена фильтров вида, которые создаёт плагин: рабочие — «1_ВКиПТ_суть», проверочные — «3_ВКиПТ_суть».
    /// Префикс ставится автоматически; прежние префиксы в маске (VF_, ВКиПТ_, VKiPT_) убираются, чтобы не было «1_ВКиПТ_VF_…».
    /// Фильтры со старыми именами при следующем обращении переименовываются (тот же элемент — виды и шаблоны его не теряют).
    /// </summary>
    public static class FilterNames
    {
        public const string WorkPrefix = "1_ВКиПТ_", CheckPrefix = "3_ВКиПТ_";
        static readonly string[] Old = { "1_ВКиПТ_", "3_ВКиПТ_", "3_ ВКиПТ_", "1_ ВКиПТ_", "ВКиПТ_", "VKiPT_", "VF_" };

        public static string Work(string essence) => WorkPrefix + Essence(essence);
        public static string Check(string essence) => CheckPrefix + Essence(essence);

        /// <summary>Суть фильтра без префиксов плагина.</summary>
        public static string Essence(string s)
        {
            string e = (s ?? "").Trim();
            bool again = true;
            while (again)
            {
                again = false;
                foreach (var p in Old)
                    if (e.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { e = e.Substring(p.Length).TrimStart(' ', '_', '-'); again = true; }
            }
            e = e.Trim(' ', '_', '-');
            return e.Length > 0 ? e : "Фильтр";
        }

        /// <summary>
        /// Найти фильтр по имени; если его нет — по прежним именам и переименовать в новое (вызывать внутри транзакции).
        /// </summary>
        public static ParameterFilterElement Find(Document doc, string name, params string[] oldNames)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().ToList();
            var f = all.FirstOrDefault(x => x.Name == name);
            if (f != null) return f;
            foreach (var old in oldNames.Where(n => !string.IsNullOrWhiteSpace(n) && n != name))
            {
                var o = all.FirstOrDefault(x => x.Name == old);
                if (o == null) continue;
                try { o.Name = name; } catch { }
                return o;
            }
            return null;
        }
    }
}
