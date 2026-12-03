using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Зона нарушения: связная группа точек в пределах одного помещения.</summary>
    public class Zone
    {
        public int Number;
        public List<SamplePoint> Points;
        public SamplePoint Worst;   // точка с наибольшим дефицитом высоты
        public double MinX, MinY, MaxX, MaxY;
    }

    public static class ZoneBuilder
    {
        public static List<Zone> Build(List<SamplePoint> violations, double cell)
        {
            var zones = new List<Zone>();
            foreach (var g in violations.GroupBy(p => p.RoomKey ?? ""))
                foreach (var cl in Cluster(g.ToList(), cell))
                    zones.Add(new Zone
                    {
                        Points = cl,
                        Worst = cl.OrderByDescending(p => p.Deficit).First(),
                        MinX = cl.Min(p => p.X), MaxX = cl.Max(p => p.X),
                        MinY = cl.Min(p => p.Y), MaxY = cl.Max(p => p.Y)
                    });

            // Нумерация: сначала самые критичные
            zones = zones.OrderByDescending(z => z.Worst.Deficit).ToList();
            for (int i = 0; i < zones.Count; i++) zones[i].Number = i + 1;
            return zones;
        }

        /// <summary>Связные группы ячеек сетки (8-соседство).</summary>
        static List<List<SamplePoint>> Cluster(List<SamplePoint> pts, double cell)
        {
            var cells = new Dictionary<(long, long), List<SamplePoint>>();
            foreach (var p in pts)
            {
                var k = ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell));
                if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<SamplePoint>();
                l.Add(p);
            }

            var result = new List<List<SamplePoint>>();
            var visited = new HashSet<(long, long)>();
            foreach (var start in cells.Keys)
            {
                if (!visited.Add(start)) continue;
                var group = new List<SamplePoint>();
                var queue = new Queue<(long, long)>();
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var (i, j) = queue.Dequeue();
                    group.AddRange(cells[(i, j)]);
                    for (long di = -1; di <= 1; di++)
                        for (long dj = -1; dj <= 1; dj++)
                        {
                            var nb = (i + di, j + dj);
                            if (cells.ContainsKey(nb) && visited.Add(nb)) queue.Enqueue(nb);
                        }
                }
                result.Add(group);
            }
            return result;
        }
    }

    /// <summary>Рисует красные рамки и подписи на виде.</summary>
    public static class ViolationMarker
    {
        public const string LineStyleName = "CH_Высота_в_чистоте";
        public const string TextTypeName = "CH_Высота_в_чистоте";

        public static void Draw(Document doc, ViewPlan view, List<Zone> zones, CheckSettings s, IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            GraphicsStyle gs = GetOrCreateLineStyle(doc);
            TextNoteType tt = GetOrCreateTextType(doc);

            double z = view.GenLevel?.ProjectElevation ?? 0; // плоскость эскиза плана
            double pad = U.Mm(s.MarkPaddingMm);
            double textGap = U.Mm(2.5) * view.Scale * 5;

            pr.Phase("Разметка зон на виде…", zones.Count);
            int n = 0;
            foreach (var zone in zones)
            {
                pr.Report(++n);
                double minX = zone.MinX - pad, maxX = zone.MaxX + pad;
                double minY = zone.MinY - pad, maxY = zone.MaxY + pad;

                XYZ a = new XYZ(minX, minY, z), b = new XYZ(maxX, minY, z),
                    c = new XYZ(maxX, maxY, z), d = new XYZ(minX, maxY, z);
                foreach (var (p, q) in new[] { (a, b), (b, c), (c, d), (d, a) })
                {
                    DetailCurve dc = doc.Create.NewDetailCurve(view, Line.CreateBound(p, q));
                    dc.LineStyle = gs;
                }

                SamplePoint w = zone.Worst;
                string room = w.RoomKey != null ? $"Пом. {w.RoomNumber} {w.RoomName}".Trim() : "Вне помещений";
                string text = $"№{zone.Number}  Hч = {U.ToMm(w.Clear):0} < {U.ToMm(w.RequiredFt):0} мм\n" +
                              $"{room}\n{w.Category}, ID {w.ElementId}";
                TextNote.Create(doc, view.Id, new XYZ(minX, maxY + textGap, z), text, tt.Id);
            }
        }

        public static int DeleteOld(Document doc, View view)
        {
            var ids = new List<ElementId>();
            foreach (Element el in new FilteredElementCollector(doc, view.Id).OfClass(typeof(CurveElement)))
                if (el is CurveElement ce && ce.LineStyle != null && ce.LineStyle.Name == LineStyleName)
                    ids.Add(ce.Id);
            foreach (Element el in new FilteredElementCollector(doc, view.Id).OfClass(typeof(TextNote)))
                if (doc.GetElement(el.GetTypeId()) is TextNoteType t && t.Name == TextTypeName)
                    ids.Add(el.Id);
            if (ids.Count > 0) doc.Delete(ids);
            return ids.Count;
        }

        static GraphicsStyle GetOrCreateLineStyle(Document doc)
        {
            Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            Category sub = null;
            foreach (Category c in lines.SubCategories)
                if (c.Name == LineStyleName) { sub = c; break; }

            if (sub == null)
            {
                sub = doc.Settings.Categories.NewSubcategory(lines, LineStyleName);
                sub.LineColor = new Color(255, 0, 0);
                sub.SetLineWeight(6, GraphicsStyleType.Projection);
            }
            return sub.GetGraphicsStyle(GraphicsStyleType.Projection);
        }

        static TextNoteType GetOrCreateTextType(Document doc)
        {
            var types = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            var existing = types.FirstOrDefault(t => t.Name == TextTypeName);
            if (existing != null) return existing;

            var baseType = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType
                           ?? types.First();
            var nt = (TextNoteType)baseType.Duplicate(TextTypeName);
            nt.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(255);          // красный (R + G*256 + B*65536)
            nt.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(U.Mm(2.5));
            return nt;
        }
    }
}
