using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    /// <summary>Отчёт: «Сводка», «Типы помещений», «Зоны», «Точки».</summary>
    public static class ExcelReport
    {
        public static void Write(string path, AnalysisResult res, List<Zone> zones, CheckSettings s,
                                 string docTitle, string viewName, Dictionary<int, string> callouts = null)
        {
            var sheets = new List<XSheet>
            {
                Summary(res, zones, s, docTitle, viewName)
            };
            if (res.UsedRooms) sheets.Add(RoomTypes(res, zones, s));
            sheets.Add(Elements(res));
            sheets.Add(Zones(zones, callouts ?? new Dictionary<int, string>()));
            sheets.Add(Points(res, zones));
            XlsxWriter.Save(path, sheets);
        }

        static int Mm(double ft) => (int)Math.Round(U.ToMm(ft));

        static XSheet Summary(AnalysisResult res, List<Zone> zones, CheckSettings s, string docTitle, string viewName)
        {
            var sh = new XSheet { Name = "Сводка", HeaderRow = false, Widths = new[] { 42.0, 60.0 } };
            void Row(string k, object v) => sh.Add(new XCell(k, XlsxWriter.Bold), v);

            Row("Проверка высоты в чистоте", "");
            Row("Модель", docTitle);
            Row("Вид", viewName);
            Row("Дата", DateTime.Now.ToString("dd.MM.yyyy HH:mm"));
            Row("Общая минимальная высота, мм", (int)s.MinClearHeightMm);
            Row("Учёт помещений", res.UsedRooms ? $"да (параметр: {s.RoomParam})" : "нет");
            if (res.UsedRooms)
            {
                Row("Помещений в зоне вида", res.Rooms.Count);
                Row("Зоны вне помещений", s.CheckOutsideRooms ? "проверяются по общей высоте" : "не проверяются");
                Row("Точек пропущено (тип не проверяется)", res.SkippedByRoomType);
            }
            Row("Инженерных элементов", res.MepCount);
            Row("Перекрытий", res.FloorCount);
            Row("Точек замера", res.Samples.Count);
            Row("Точек без пола под ними", res.NoFloorCount);
            Row("Минимальная высота в чистоте (факт), мм",
                res.Samples.Count > 0 ? (object)Mm(res.Samples.Min(p => p.Clear)) : "—");
            Row("Точек с нарушением", res.Violations.Count);
            Row("Зон с нарушением", zones.Count);
            return sh;
        }

        static XSheet RoomTypes(AnalysisResult res, List<Zone> zones, CheckSettings s)
        {
            var sh = new XSheet { Name = "Типы помещений", Widths = new[] { 36.0, 12, 14, 14, 12, 14, 14, 10 } };
            sh.Add("Тип помещения", "Помещений", "Проверяется", "Требуемая, мм", "Точек замера",
                   "Мин. факт, мм", "Нарушений (точек)", "Зон");

            var samplesByType = res.Samples.GroupBy(p => p.RoomType).ToDictionary(g => g.Key, g => g.ToList());
            var zonesByType = zones.GroupBy(z => z.Worst.RoomType).ToDictionary(g => g.Key, g => g.Count());
            var types = res.Rooms.GroupBy(r => r.TypeKey).ToDictionary(g => g.Key, g => g.Count());
            if (samplesByType.ContainsKey(RoomReader.Outside)) types[RoomReader.Outside] = 0;

            foreach (var kv in types.OrderBy(k => k.Key))
            {
                bool check; double req;
                if (kv.Key == RoomReader.Outside) { check = s.CheckOutsideRooms; req = s.MinClearHeightMm; }
                else if (s.RoomRules.TryGetValue(kv.Key, out var rule)) { check = rule.Check; req = rule.MinMm; }
                else { check = true; req = s.MinClearHeightMm; }

                samplesByType.TryGetValue(kv.Key, out var pts);
                pts = pts ?? new List<SamplePoint>();
                int viol = pts.Count(p => p.IsViolation);
                zonesByType.TryGetValue(kv.Key, out int zc);

                sh.Add(kv.Key, kv.Key == RoomReader.Outside ? null : (object)kv.Value,
                       check ? "да" : "нет", check ? (object)(int)req : "—",
                       pts.Count, pts.Count > 0 ? (object)Mm(pts.Min(p => p.Clear)) : "—",
                       viol > 0 ? new XCell(viol, XlsxWriter.IntRed) : (object)0, zc);
            }
            return sh;
        }

        static XSheet Elements(AnalysisResult res)
        {
            var sh = new XSheet { Name = "Элементы", Widths = new[] { 9.0, 30, 22, 11, 13, 13, 13, 16, 10, 24 } };
            sh.Add("Раздел", "Модель", "Категория", "ID", "Требуемая, мм", "Мин. факт, мм", "Дефицит, мм",
                   "Длина нарушения, мм", "№ пом.", "Имя помещения");
            foreach (var e in res.Elements
                         .OrderBy(e => e.Discipline.Name)
                         .ThenByDescending(e => e.Worst.Deficit))
            {
                sh.Add(e.Discipline.Name, e.Source, e.Category, e.ElementId,
                       Mm(e.Worst.RequiredFt), Mm(e.Worst.Clear), new XCell(Mm(e.Worst.Deficit), XlsxWriter.IntRed),
                       e.Curve != null ? (object)Mm(e.ViolLengthFt) : "—",
                       e.Worst.RoomNumber, e.Worst.RoomName);
            }
            return sh;
        }

        static XSheet Zones(List<Zone> zones, Dictionary<int, string> callouts)
        {
            var sh = new XSheet { Name = "Зоны", Widths = new[] { 7.0, 12, 26, 26, 13, 13, 13, 9, 14, 60, 13, 13, 40 } };
            sh.Add("№ зоны", "№ пом.", "Имя помещения", "Тип помещения", "Требуемая, мм", "Мин. факт, мм",
                   "Дефицит, мм", "Точек", "Разделы", "Элементы (категория: ID)", "X центра, мм", "Y центра, мм", "Выносной вид");

            foreach (var z in zones)
            {
                SamplePoint w = z.Worst;
                string elements = string.Join("; ", z.Points
                    .GroupBy(p => (p.Category, p.ElementId)).Select(g => $"{g.Key.Category}: {g.Key.ElementId}")
                    .Take(30));
                sh.Add(z.Number, w.RoomNumber, w.RoomName, w.RoomType, Mm(w.RequiredFt), Mm(w.Clear),
                       new XCell(Mm(w.Deficit), XlsxWriter.IntRed), z.Points.Count,
                       string.Join(", ", z.Points.Select(p => p.Discipline).Distinct()),
                       new XCell(elements, XlsxWriter.Text),
                       Mm((z.MinX + z.MaxX) / 2), Mm((z.MinY + z.MaxY) / 2),
                       callouts.TryGetValue(z.Number, out string cv) ? cv : "");
            }
            return sh;
        }

        static XSheet Points(AnalysisResult res, List<Zone> zones)
        {
            var zoneOf = new Dictionary<SamplePoint, int>();
            foreach (var z in zones) foreach (var p in z.Points) zoneOf[p] = z.Number;

            var sh = new XSheet { Name = "Точки", Widths = new[] { 7.0, 10, 24, 24, 12, 12, 12, 9, 30, 22, 11, 12, 12, 14, 14 } };
            sh.Add("№ зоны", "№ пом.", "Имя помещения", "Тип помещения", "Требуемая, мм", "Факт, мм", "Дефицит, мм",
                   "Раздел", "Модель", "Категория", "ID", "X, мм", "Y, мм", "Низ от уровня, мм", "Пол от уровня, мм");

            foreach (var p in res.Violations.OrderBy(p => zoneOf.TryGetValue(p, out int n) ? n : int.MaxValue)
                                             .ThenByDescending(p => p.Deficit))
            {
                zoneOf.TryGetValue(p, out int zn);
                sh.Add(zn, p.RoomNumber, p.RoomName, p.RoomType, Mm(p.RequiredFt), Mm(p.Clear),
                       new XCell(Mm(p.Deficit), XlsxWriter.IntRed), p.Discipline, p.Source, p.Category, p.ElementId,
                       Mm(p.X), Mm(p.Y), Mm(p.BottomZ - res.LevelZ), Mm(p.FloorZ - res.LevelZ));
            }
            return sh;
        }
    }
}
