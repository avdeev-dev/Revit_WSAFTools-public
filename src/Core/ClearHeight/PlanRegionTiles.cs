using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace VKiPT.Utilities
{
    /// <summary>Шаблон фрагмента плана: квадрат с заранее заданным секущим диапазоном.</summary>
    public class RegionTemplate
    {
        public ElementId Id;
        public int HeightMm;          // секущая плоскость от уровня — из текста внутри шаблона
        public Box B;
        public double W => B.MaxX - B.MinX;
        public double H => B.MaxY - B.MinY;
    }

    internal static class PlanRegionUtil
    {
        public static bool IsPlanRegion(Element e) =>
            e?.Category != null && e.Category.Id == new ElementId(BuiltInCategory.OST_PlanRegion);

        public static Sketch FindSketch(Document doc, Element e)
        {
            try
            {
                foreach (ElementId id in e.GetDependentElements(new ElementClassFilter(typeof(Sketch))))
                    if (doc.GetElement(id) is Sketch s) return s;
            }
            catch { }
            return null;
        }

        public static Box? ProfileBox(Sketch s)
        {
            if (s == null) return null;
            var b = new Box { MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue };
            foreach (CurveArray arr in s.Profile)
                foreach (Curve c in arr)
                    foreach (XYZ p in c.Tessellate())
                    {
                        b.MinX = Math.Min(b.MinX, p.X); b.MaxX = Math.Max(b.MaxX, p.X);
                        b.MinY = Math.Min(b.MinY, p.Y); b.MaxY = Math.Max(b.MaxY, p.Y);
                    }
            return b.MinX <= b.MaxX ? b : (Box?)null;
        }

        public static List<Element> RegionsInView(Document doc, View v) =>
            new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_PlanRegion)
                .WhereElementIsNotElementType().ToList();
    }

    /// <summary>
    /// Локальные секущие диапазоны «плиткой»: Revit API не умеет создавать фрагменты плана
    /// и менять их контур, но умеет копировать готовые. Поэтому в клетки сетки, где есть нарушения,
    /// копируются шаблонные квадраты с нужным секущим диапазоном.
    /// </summary>
    public static class PlanRegionTiles
    {
        static readonly Guid SchemaGuid = new Guid("05638DD6-42DD-4F04-A6CC-7C451B4873F0");
        static readonly Regex Number = new Regex(@"\d{3,5}");

        // ------------------------------------------------------------ шаблоны

        public static List<RegionTemplate> ReadTemplates(Document doc, View lib, List<string> notes)
        {
            var result = new List<RegionTemplate>();
            var texts = new FilteredElementCollector(doc, lib.Id).OfClass(typeof(TextNote)).Cast<TextNote>().ToList();
            int noText = 0;

            foreach (Element r in PlanRegionUtil.RegionsInView(doc, lib))
            {
                if (IsTile(r)) continue; // наши плитки — не шаблоны
                Box? bb = PlanRegionUtil.ProfileBox(PlanRegionUtil.FindSketch(doc, r));
                if (bb == null) continue;
                Box b = bb.Value;
                double ex = (b.MaxX - b.MinX) * 0.25, ey = (b.MaxY - b.MinY) * 0.25;

                TextNote tn = texts.FirstOrDefault(t =>
                    t.Coord.X >= b.MinX - ex && t.Coord.X <= b.MaxX + ex &&
                    t.Coord.Y >= b.MinY - ey && t.Coord.Y <= b.MaxY + ey &&
                    Number.IsMatch(t.Text ?? ""));
                if (tn == null) { noText++; continue; }

                result.Add(new RegionTemplate
                {
                    Id = r.Id,
                    HeightMm = int.Parse(Number.Match(tn.Text).Value),
                    B = b
                });
            }

            if (noText > 0)
                notes?.Add($"Фрагментов без текста с высотой на виде шаблонов: {noText} (пропущены).");
            if (result.Count == 0) return result;

            // все шаблоны должны быть одного размера — это шаг сетки
            var first = result[0];
            double tol = U.Mm(5);
            var bad = result.Where(t => Math.Abs(t.W - first.W) > tol || Math.Abs(t.H - first.H) > tol).ToList();
            if (bad.Count > 0)
                notes?.Add($"Шаблонов другого размера: {bad.Count} (пропущены; все квадраты должны быть " +
                           $"{U.ToMm(first.W):0}×{U.ToMm(first.H):0} мм).");
            return result.Except(bad).GroupBy(t => t.HeightMm).Select(g => g.First())
                         .OrderBy(t => t.HeightMm).ToList();
        }

        public static string Describe(List<RegionTemplate> t) =>
            t.Count == 0
                ? "Шаблоны не найдены."
                : $"Найдено шаблонов: {t.Count}, размер {U.ToMm(t[0].W):0}×{U.ToMm(t[0].H):0} мм, " +
                  $"секущие плоскости: {string.Join(", ", t.Select(x => x.HeightMm))} мм от уровня.";

        // ------------------------------------------------------------ плитка

        public static int Create(Document doc, ViewPlan target, ViewPlan lib, AnalysisResult res,
                                 CheckSettings s, IProgressSink pr, List<string> notes)
        {
            pr = pr ?? NullProgress.Instance;
            var tpls = ReadTemplates(doc, lib, notes);
            if (tpls.Count == 0)
            {
                notes.Add($"Фрагменты плана: на виде «{lib.Name}» не найдено шаблонов (квадрат + текст с высотой внутри).");
                return 0;
            }
            if (res.Violations.Count == 0) return 0;

            if (lib.GenLevel?.Id != target.GenLevel?.Id)
                notes.Add("Внимание: вид шаблонов и проверяемый вид на разных уровнях — секущий диапазон " +
                          "копий отсчитывается так же, как у шаблонов.");

            double w = tpls[0].W, h = tpls[0].H;
            double lvlZ = target.GenLevel.ProjectElevation;

            // 1. Клетки с нарушениями: нужная секущая плоскость (мм от уровня) = max(пол + требуемая)
            var need = new Dictionary<(long, long), double>();
            foreach (var p in res.Violations)
            {
                var k = ((long)Math.Floor(p.X / w), (long)Math.Floor(p.Y / h));
                double mm = U.ToMm(p.FloorZ + p.RequiredFt - lvlZ);
                need[k] = need.TryGetValue(k, out double v) ? Math.Max(v, mm) : mm;
            }
            for (int d = 0; d < s.TileDilate; d++)
            {
                var grown = new Dictionary<(long, long), double>(need);
                foreach (var kv in need)
                    for (long di = -1; di <= 1; di++)
                        for (long dj = -1; dj <= 1; dj++)
                        {
                            var nk = (kv.Key.Item1 + di, kv.Key.Item2 + dj);
                            grown[nk] = grown.TryGetValue(nk, out double v) ? Math.Max(v, kv.Value) : kv.Value;
                        }
                need = grown;
            }

            // 2. Уже существующие фрагменты на виде — в их клетки не лезем (перекрытие запрещено)
            var occupied = PlanRegionUtil.RegionsInView(doc, target)
                .Select(r => PlanRegionUtil.ProfileBox(PlanRegionUtil.FindSketch(doc, r)))
                .Where(b => b != null).Select(b => b.Value).ToList();

            Schema schema = GetSchema();
            var src = new List<ElementId>(1);
            var opts = new CopyPasteOptions();
            double tol = U.Mm(1);
            int created = 0, skipped = 0, lower = 0;

            pr.Phase("Фрагменты плана…", need.Count);
            int n = 0;
            foreach (var kv in need)
            {
                pr.Report(++n);
                double x0 = kv.Key.Item1 * w, y0 = kv.Key.Item2 * h;
                double x1 = x0 + w, y1 = y0 + h;
                if (occupied.Any(b => x0 < b.MaxX - tol && x1 > b.MinX + tol && y0 < b.MaxY - tol && y1 > b.MinY + tol))
                {
                    skipped++;
                    continue;
                }

                // ближайший шаблон НЕ НИЖЕ нужной плоскости — чтобы не скрыть нарушителей
                RegionTemplate t = tpls.FirstOrDefault(x => x.HeightMm >= kv.Value - 5);
                if (t == null) { t = tpls[tpls.Count - 1]; lower++; }

                src.Clear();
                src.Add(t.Id);
                ICollection<ElementId> ids;
                try
                {
                    ids = ElementTransformUtils.CopyElements(lib, src, target,
                        Transform.CreateTranslation(new XYZ(x0 - t.B.MinX, y0 - t.B.MinY, 0)), opts);
                }
                catch { skipped++; continue; }

                foreach (ElementId id in ids)
                {
                    Element e = doc.GetElement(id);
                    if (!PlanRegionUtil.IsPlanRegion(e)) continue;
                    Mark(e, schema);
                    created++;
                }
            }

            if (skipped > 0) notes.Add($"Фрагменты плана: пропущено клеток (там уже есть фрагменты или ошибка копирования): {skipped}.");
            if (lower > 0) notes.Add($"Фрагменты плана: в {lower} клетках нужна секущая плоскость выше самого высокого шаблона " +
                                     $"({tpls[tpls.Count - 1].HeightMm} мм) — часть нарушителей там может быть не видна. Добавьте шаблон повыше.");
            return created;
        }

        // ------------------------------------------------------------ метка «наша плитка»

        static Schema GetSchema()
        {
            Schema s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("ClearHeightCheckerPlanRegionTile");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("Marker", typeof(string));
            return b.Finish();
        }

        static void Mark(Element e, Schema schema)
        {
            try
            {
                var ent = new Entity(schema);
                ent.Set("Marker", "tile");
                e.SetEntity(ent);
            }
            catch { /* без метки плитку придётся удалять вручную */ }
        }

        static bool IsTile(Element e)
        {
            try
            {
                Schema s = Schema.Lookup(SchemaGuid);
                return s != null && e.GetEntity(s).IsValid();
            }
            catch { return false; }
        }

        public static int DeleteOld(Document doc, View v)
        {
            if (Schema.Lookup(SchemaGuid) == null) return 0;
            var ids = PlanRegionUtil.RegionsInView(doc, v).Where(IsTile).Select(e => e.Id).ToList();
            if (ids.Count > 0) doc.Delete(ids);
            return ids.Count;
        }

        /// <summary>Не даёт диалогам Revit прервать работу: предупреждения убирает, при ошибке — откат.</summary>
        internal class FailureHandler : IFailuresPreprocessor
        {
            public bool HadError;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
            {
                foreach (FailureMessageAccessor f in a.GetFailureMessages())
                {
                    if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
                    else HadError = true;
                }
                return HadError ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
            }
        }
    }
}
