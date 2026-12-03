using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Закрашивает на плане элементы (или их участки), нарушающие высоту в чистоте.
    /// Элементы связей нельзя перекрасить через API, поэтому поверх них рисуется
    /// цветовая область (FilledRegion) по контуру элемента в плане.
    /// </summary>
    public static class ElementPainter
    {
        public const string Prefix = "CH_Hч_";

        public static int Paint(Document doc, ViewPlan view, List<ViolatingElement> elements,
                                CheckSettings s, IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            if (elements.Count == 0) return 0;

            double z = view.GenLevel?.ProjectElevation ?? 0;
            double minEdge = doc.Application.ShortCurveTolerance * 1.5;
            ElementId solidFill = GetSolidFill(doc);
            ElementId invisible = GetInvisibleLineStyle(doc);
            var typeCache = new Dictionary<string, ElementId>();
            int created = 0;

            pr.Phase("Закраска элементов…", elements.Count);
            int n = 0;
            foreach (var el in elements)
            {
                pr.Report(++n);
                string key = el.Discipline.Name;
                if (!typeCache.TryGetValue(key, out ElementId typeId))
                    typeCache[key] = typeId = GetOrCreateRegionType(doc, el.Discipline, solidFill);

                List<IList<CurveLoop>> regions = el.Curve != null
                    ? StripLoops(el, s, z, minEdge)
                    : FootprintLoops(el, z);

                bool ok = false;
                foreach (var loops in regions)
                    ok |= TryCreate(doc, view, typeId, loops, invisible, ref created);

                if (!ok) // запасной вариант — прямоугольник по габариту
                    TryCreate(doc, view, typeId, new List<CurveLoop> { Rect(el.Item.B.MinX, el.Item.B.MinY, el.Item.B.MaxX, el.Item.B.MaxY, z) },
                              invisible, ref created);
            }
            return created;
        }

        /// <summary>Легенда цветов по разделам, которые реально встретились.</summary>
        public static void DrawLegend(Document doc, ViewPlan view, List<ViolatingElement> elements, CheckSettings s)
        {
            var groups = elements.GroupBy(e => e.Discipline.Name)
                                 .Select(g => (Disc: g.First().Discipline, Count: g.Count()))
                                 .OrderBy(g => s.Disciplines.FindIndex(d => d.Name == g.Disc.Name) is int i && i >= 0 ? i : 999)
                                 .ToList();
            if (groups.Count == 0) return;

            double z = view.GenLevel?.ProjectElevation ?? 0;
            double line = U.Mm(2.5) * view.Scale * 1.9;
            double x, yTop;
            if (view.CropBoxActive)
            {
                Box cb = Box.FromBoundingBox(view.CropBox, Transform.Identity);
                x = cb.MinX + line;
                yTop = cb.MaxY - line;
            }
            else
            {
                x = elements.Min(e => e.Item.B.MinX);
                yTop = elements.Max(e => e.Item.B.MaxY) + line * (groups.Count + 2);
            }

            TextNoteType header = GetOrCreateTextType(doc, Prefix + "Легенда", 0, 0, 0);
            TextNote.Create(doc, view.Id, new XYZ(x, yTop, z),
                $"Высота в чистоте меньше требуемой (общая ≥ {s.MinClearHeightMm:0} мм):", header.Id);

            int row = 1;
            foreach (var g in groups)
            {
                TextNoteType tt = GetOrCreateTextType(doc, Prefix + g.Disc.Name, g.Disc.R, g.Disc.G, g.Disc.B);
                TextNote.Create(doc, view.Id, new XYZ(x, yTop - line * row++, z),
                    $"██  {g.Disc.Name} — {g.Count} эл.", tt.Id);
            }
        }

        public static int DeleteOld(Document doc, View view)
        {
            var ids = new List<ElementId>();
            foreach (Element el in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FilledRegion)))
                if (doc.GetElement(el.GetTypeId()) is ElementType t && t.Name.StartsWith(Prefix))
                    ids.Add(el.Id);
            foreach (Element el in new FilteredElementCollector(doc, view.Id).OfClass(typeof(TextNote)))
                if (doc.GetElement(el.GetTypeId()) is ElementType t && t.Name.StartsWith(Prefix))
                    ids.Add(el.Id);
            if (ids.Count > 0) doc.Delete(ids);
            return ids.Count;
        }

        // ------------------------------------------------------------ контуры

        /// <summary>Полосы вдоль оси шириной элемента: нарушающие участки или весь элемент.</summary>
        static List<IList<CurveLoop>> StripLoops(ViolatingElement el, CheckSettings s, double z, double minEdge)
        {
            var result = new List<IList<CurveLoop>>();
            double width = MeasureWidth(el) ?? U.Mm(100);
            double half = width / 2;

            var ranges = new List<(double t0, double t1)>();
            if (s.FillWholeElement || el.N <= 0)
            {
                ranges.Add((0, 1));
            }
            else
            {
                double d = 0.5 / el.N;
                int start = -1, prev = -2;
                foreach (var h in el.Hits.Where(h => h.Viol))
                {
                    if (h.Index != prev + 1)
                    {
                        if (start >= 0) ranges.Add((el.Hits[start].T - d, el.Hits[prev].T + d));
                        start = h.Index;
                    }
                    prev = h.Index;
                }
                if (start >= 0) ranges.Add((el.Hits[start].T - d, el.Hits[prev].T + d));
            }

            double stepT = el.N > 0 ? 1.0 / el.N : 1;
            foreach (var (t0, t1) in ranges)
            {
                var loop = OffsetPolygon(el.Curve, Math.Max(0, t0), Math.Min(1, t1), half, z, stepT, minEdge);
                if (loop != null) result.Add(new List<CurveLoop> { loop });
            }
            return result;
        }

        /// <summary>Ширина элемента в плане: горизонтальный луч поперёк оси на середине высоты.</summary>
        static double? MeasureWidth(ViolatingElement el)
        {
            SampleHit h = el.Hits.FirstOrDefault(x => x.Viol) ?? el.Hits.FirstOrDefault(x => x.Hi > x.Lo);
            if (h == null) return null;

            XYZ tan = el.Curve.ComputeDerivatives(h.T, true).BasisX;
            XYZ dir = new XYZ(tan.X, tan.Y, 0);
            if (dir.GetLength() < 1e-9) return null;
            dir = dir.Normalize();
            XYZ nrm = new XYZ(-dir.Y, dir.X, 0);

            Box b = el.Item.B;
            double len = Math.Sqrt((b.MaxX - b.MinX) * (b.MaxX - b.MinX) + (b.MaxY - b.MinY) * (b.MaxY - b.MinY)) + 1;
            double zMid = (h.Lo + h.Hi) / 2;
            XYZ c = new XYZ(h.X, h.Y, zMid);

            double min = double.MaxValue, max = double.MinValue;
            foreach (var (a, e) in SolidRay.Segments(el.Item, c - nrm * len, c + nrm * len))
                foreach (XYZ p in new[] { a, e })
                {
                    double v = (p - c).DotProduct(nrm);
                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
            return max - min > 1e-3 ? max - min : (double?)null;
        }

        static CurveLoop OffsetPolygon(Curve c, double t0, double t1, double half, double z, double stepT, double minEdge)
        {
            if (t1 - t0 < 1e-9) return null;
            int m = c is Line ? 1 : Math.Max(2, (int)Math.Ceiling((t1 - t0) / stepT));
            var left = new List<XYZ>();
            var right = new List<XYZ>();
            for (int i = 0; i <= m; i++)
            {
                double t = t0 + (t1 - t0) * i / m;
                Transform d = c.ComputeDerivatives(t, true);
                XYZ dir = new XYZ(d.BasisX.X, d.BasisX.Y, 0);
                if (dir.GetLength() < 1e-9) continue;
                dir = dir.Normalize();
                XYZ nrm = new XYZ(-dir.Y, dir.X, 0);
                XYZ p = d.Origin;
                left.Add(new XYZ(p.X + nrm.X * half, p.Y + nrm.Y * half, z));
                right.Add(new XYZ(p.X - nrm.X * half, p.Y - nrm.Y * half, z));
            }
            right.Reverse();
            return Loop(left.Concat(right).ToList(), minEdge);
        }

        /// <summary>Контур семейства в плане (проекция тел). Пусто — если не удалось.</summary>
        static List<IList<CurveLoop>> FootprintLoops(ViolatingElement el, double z)
        {
            var result = new List<IList<CurveLoop>>();
            SolidItem it = el.Item;
            double localZ = it.ToLocal.OfPoint(new XYZ(0, 0, it.B.MinZ)).Z - 1;
            double hostPlaneZ = it.ToHost.OfPoint(new XYZ(0, 0, localZ)).Z;
            Transform t = Transform.CreateTranslation(new XYZ(0, 0, z - hostPlaneZ)).Multiply(it.ToHost);

            foreach (Solid solid in it.Solids)
            {
                try
                {
                    Plane pl = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, localZ));
                    ExtrusionAnalyzer ea = ExtrusionAnalyzer.Create(solid, pl, XYZ.BasisZ);
                    Face f = ea.GetExtrusionBase();
                    var loops = f.GetEdgesAsCurveLoops().Select(l => CurveLoop.CreateViaTransform(l, t)).ToList();
                    if (loops.Count > 0) result.Add(loops);
                }
                catch { /* сложное тело — будет запасной прямоугольник */ }
            }
            return result;
        }

        static CurveLoop Rect(double x0, double y0, double x1, double y1, double z) =>
            Loop(new List<XYZ> { new XYZ(x0, y0, z), new XYZ(x1, y0, z), new XYZ(x1, y1, z), new XYZ(x0, y1, z) }, 0);

        static CurveLoop Loop(List<XYZ> pts, double minEdge)
        {
            var clean = new List<XYZ>();
            foreach (var p in pts)
                if (clean.Count == 0 || clean[clean.Count - 1].DistanceTo(p) > Math.Max(minEdge, 1e-4)) clean.Add(p);
            while (clean.Count > 1 && clean[0].DistanceTo(clean[clean.Count - 1]) <= Math.Max(minEdge, 1e-4))
                clean.RemoveAt(clean.Count - 1);
            if (clean.Count < 3) return null;

            var loop = new CurveLoop();
            for (int i = 0; i < clean.Count; i++)
                loop.Append(Line.CreateBound(clean[i], clean[(i + 1) % clean.Count]));
            return loop;
        }

        static bool TryCreate(Document doc, View view, ElementId typeId, IList<CurveLoop> loops,
                              ElementId lineStyle, ref int created)
        {
            if (loops == null || loops.Count == 0 || loops.Any(l => l == null)) return false;
            try
            {
                FilledRegion fr = FilledRegion.Create(doc, typeId, view.Id, loops);
                if (lineStyle != null && lineStyle != ElementId.InvalidElementId)
                {
                    try { fr.SetLineStyleId(lineStyle); } catch { }
                }
                created++;
                return true;
            }
            catch
            {
                return false;
            }
        }

        // ------------------------------------------------------------ типы

        static ElementId GetSolidFill(Document doc)
        {
            var fp = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(f => f.GetFillPattern().IsSolidFill);
            if (fp == null) throw new InvalidOperationException("В проекте не найден образец «Сплошная заливка».");
            return fp.Id;
        }

        static ElementId GetInvisibleLineStyle(Document doc)
        {
            var invCat = new ElementId(BuiltInCategory.OST_InvisibleLines);
            foreach (ElementId id in FilledRegion.GetValidLineStyleIdsForFilledRegion(doc))
                if (doc.GetElement(id) is GraphicsStyle gs && gs.GraphicsStyleCategory?.Id == invCat)
                    return id;
            return ElementId.InvalidElementId;
        }

        static ElementId GetOrCreateRegionType(Document doc, DisciplineColor d, ElementId solidFill)
        {
            string name = Prefix + d.Name;
            var types = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
            FilledRegionType frt = types.FirstOrDefault(t => t.Name == name);
            if (frt == null)
            {
                var baseType = types.FirstOrDefault()
                               ?? throw new InvalidOperationException("В проекте нет ни одного типа цветовой области.");
                frt = (FilledRegionType)baseType.Duplicate(name);
            }
            // цвет обновляем при каждом запуске — чтобы изменения в настройках применялись
            frt.ForegroundPatternId = solidFill;
            frt.ForegroundPatternColor = new Color(d.R, d.G, d.B);
            frt.BackgroundPatternId = ElementId.InvalidElementId;
            frt.IsMasking = false;
            return frt.Id;
        }

        static TextNoteType GetOrCreateTextType(Document doc, string name, byte r, byte g, byte b)
        {
            var types = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            TextNoteType tt = types.FirstOrDefault(t => t.Name == name);
            if (tt == null)
            {
                var baseType = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType
                               ?? types.First();
                tt = (TextNoteType)baseType.Duplicate(name);
                tt.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(U.Mm(2.5));
            }
            tt.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(r + g * 256 + b * 65536);
            return tt;
        }
    }
}
