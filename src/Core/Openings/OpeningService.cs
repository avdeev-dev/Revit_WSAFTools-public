using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;

namespace VKiPT.Utilities
{
    public class FixedSize
    {
        public string Family = "";
        public double S1 = 200, S2 = 200;      // мм: стена — вдоль стены × высота; плита — вдоль кромки × поперёк
    }

    public class OpeningOptions
    {
        // что пересекаем (основная модель)
        public bool Pipes = true, Ducts = true, Trays = true, Conduits;
        public bool Insulation = true, ViewOnly;
        public int Scope;                                      // 0 — вся модель, 1 — активный вид, 2 — выбранный вид, 3 — выделенные элементы
        public HashSet<long> SelectedIds = new HashSet<long>(); // для «выделенные элементы» (из команды)
        public bool Colorize = true;                           // подкрасить боксы фильтрами вида
        public bool AvoidWalls = true;                         // смещать боксы в перекрытиях от примыкающих стен АР
        public bool AvoidKrWalls = true;                       // …и от стен КР
        public bool AvoidSlabs = true;                         // смещать боксы в стенах от перекрытий (по высоте)
        public double SlabGapMm = 100;                         // перекрытие за гранью стены в пределах (плита, примыкающая к стене)
        public bool ForceShift;                                // сдвигать от стен/перекрытий, даже если трубы выйдут из бокса
        public double WallGapMm = 300;                         // стена считается примыкающей, если её верх/низ не дальше этого от плиты (проекция на стену)
        public List<FixedSize> Fixed = new List<FixedSize>(); // фиксированный габарит для семейств
        // с чем (связи)
        public bool KrWalls = true, KrFloors = true, KrFound = true;
        public bool ArWalls = true, ArFloors, ArCeilings, ArRoofs;
        public bool ArFound;                                   // фундаменты и в связях АР / без раздела (для проверки боксов)
        public HashSet<long> LinkIds = new HashSet<long>();   // выбранные экземпляры связей
        // бокс
        public string Symbol = "";                             // «Семейство : Тип»
        public string PW = "Ширина", PH = "Высота", PD = "Глубина";
        public bool BottomInsert;
        // зазоры
        public double ClearMm = 50;
        public bool Extra = true, ExtraPerSide = true;
        public double T1 = 300, T2 = 600, E1 = 50, E2 = 100, E3 = 150;
        public double ProtrudeMm, RoundMm = 10;
        // объединение
        public bool Merge = true;
        public double MergeElemMm = 150, MergeBoxMm = 200;
        // шахты
        public bool Shafts = true;
        public string ShaftWorkset = "2_Шахты";
        public bool DeleteOld; // explicit opt-in for this execution only

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "openings.ini");
        static readonly string[] BoolKeys = { "Pipes", "Ducts", "Trays", "Conduits", "Insulation", "ViewOnly", "KrWalls", "KrFloors", "KrFound", "ArWalls", "ArFloors",
                                              "ArCeilings", "ArRoofs", "BottomInsert", "Extra", "ExtraPerSide", "Merge", "Shafts",
                                              "Colorize", "AvoidWalls", "AvoidKrWalls", "AvoidSlabs", "ForceShift" };
        static readonly string[] NumKeys = { "ClearMm", "T1", "T2", "E1", "E2", "E3", "ProtrudeMm", "RoundMm", "MergeElemMm", "MergeBoxMm", "WallGapMm", "SlabGapMm" };
        static readonly string[] StrKeys = { "Symbol", "PW", "PH", "PD", "ShaftWorkset" };

        public static OpeningOptions Load()
        {
            var o = new OpeningOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                var t = typeof(OpeningOptions);
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = l.Split(new[] { '\t' }, 2);
                    if (p.Length < 2) continue;
                    if (p[0] == "Fixed")
                    {
                        var q = p[1].Split('|');
                        if (q.Length >= 3 && q[0].Trim().Length > 0)
                            o.Fixed.Add(new FixedSize
                            {
                                Family = q[0],
                                S1 = double.TryParse(q[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) ? a : 200,
                                S2 = double.TryParse(q[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double b) ? b : 200
                            });
                        continue;
                    }
                    if (p[0] == "Scope") { int.TryParse(p[1], out o.Scope); continue; }
                    if (p[0] == "DeleteOld") continue; // never silently reuse a destructive setting
                    var f = t.GetField(p[0]);
                    if (f == null) continue;
                    if (f.FieldType == typeof(bool)) f.SetValue(o, p[1] == "1");
                    else if (f.FieldType == typeof(double) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) f.SetValue(o, d);
                    else if (f.FieldType == typeof(string)) f.SetValue(o, p[1]);
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            try
            {
                var t = typeof(OpeningOptions); var lines = new List<string>();
                foreach (var k in BoolKeys) lines.Add(k + "\t" + ((bool)t.GetField(k).GetValue(this) ? "1" : "0"));
                foreach (var k in NumKeys) lines.Add(k + "\t" + ((double)t.GetField(k).GetValue(this)).ToString(CultureInfo.InvariantCulture));
                foreach (var k in StrKeys) lines.Add(k + "\t" + ((string)t.GetField(k).GetValue(this) ?? "").Replace('\t', ' '));
                lines.Add("Scope\t" + Scope);
                foreach (var fx in Fixed.Where(x => !string.IsNullOrWhiteSpace(x.Family)).Take(10))
                    lines.Add("Fixed\t" + fx.Family.Replace('|', ' ').Replace('\t', ' ') + "|" + fx.S1.ToString(CultureInfo.InvariantCulture) + "|" + fx.S2.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, lines, Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>
    /// Расстановка отверстий: пересечения сетей основной модели со стенами/перекрытиями/фундаментами связей КР и АР →
    /// боксы (семейство обобщённой модели) с зазорами, ориентированные по элементу связи, с объединением близких отверстий;
    /// шахты (рабочий набор «2_Шахты») — отверстие по пересечению шахты с конструкцией, без зазора.
    /// </summary>
    public static partial class OpeningService
    {
        static readonly Guid MarkGuid = new Guid("C7A1E5D2-8B34-4F96-A1C0-5E2D9B7F3A48");

        /// <summary>Конструкция связи: тела (в координатах основной модели), габарит, ориентация.</summary>
        sealed class Target
        {
            public List<Solid> Solids = new List<Solid>();
            public double X0, Y0, Z0, X1, Y1, Z1;
            public bool IsWall;
            public Curve WallCurve;          // ось стены (в координатах основной модели)
            public XYZ U;                    // для плит — направление самой длинной кромки
            public string Name;
            public int Index;
        }

        /// <summary>Отверстие до объединения (координаты в плоскости конструкции: a — вдоль u, b — вдоль второй оси).</summary>
        sealed class Hole
        {
            public Target T;
            public double A0, A1, B0, B1;         // без зазора (по элементу)
            public double FA0, FA1, FB0, FB1;     // с зазором
            public XYZ Mid, U, BAxis, N;
            public bool Shaft, Fixed;
            public long Src;                      // источник: id элемента сети (> 0) или −(номер шахты + 1)
            public double N0, N1;                 // толщина конструкции в месте отверстия — отрезок вдоль N
        }

        /// <summary>Отрезок конструкции вдоль нормали в месте отверстия (для объединения слоёв: отделка АР + стена КР и т. п.).</summary>
        static void SetThrough(Hole h)
        {
            if (Through(h.T, h.Mid, h.N, out var tc, out var td)) { double m = Dot(tc, h.N); h.N0 = m - td / 2; h.N1 = m + td / 2; }
            else h.N0 = h.N1 = Dot(h.Mid, h.N);
        }

        static double Dot(XYZ a, XYZ b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        static IEnumerable<Solid> Solids(GeometryElement ge)
        {
            if (ge == null) yield break;
            foreach (GeometryObject g in ge)
            {
                if (g is Solid s && s.Volume > 1e-9) yield return s;
                else if (g is GeometryInstance gi) foreach (var x in Solids(gi.GetInstanceGeometry())) yield return x;
            }
        }

        // ------------------------------------------------------------ конструкции связей

        static List<Target> CollectTargets(Document doc, OpeningOptions o, List<string> log)
        {
            var res = new List<Target>();
            var links = LinkService.ReadLinks(doc, LinkSettings.Load()).Where(l => l.Loaded).ToList();
            foreach (var li in links)
            {
                bool kr = string.Equals(li.Group, "КР", StringComparison.OrdinalIgnoreCase);
                var cats = new List<BuiltInCategory>();
                if (kr)
                {
                    if (o.KrWalls) cats.Add(BuiltInCategory.OST_Walls);
                    if (o.KrFloors) cats.Add(BuiltInCategory.OST_Floors);
                    if (o.KrFound) cats.Add(BuiltInCategory.OST_StructuralFoundation);
                }
                else
                {
                    if (o.ArWalls) cats.Add(BuiltInCategory.OST_Walls);
                    if (o.ArFloors) cats.Add(BuiltInCategory.OST_Floors);
                    if (o.ArCeilings) cats.Add(BuiltInCategory.OST_Ceilings);
                    if (o.ArRoofs) cats.Add(BuiltInCategory.OST_Roofs);
                    if (o.ArFound) cats.Add(BuiltInCategory.OST_StructuralFoundation);
                }
                if (cats.Count == 0) continue;
                foreach (var inst in li.Instances)
                {
                    if (!o.LinkIds.Contains(inst.Id.Value)) continue;
                    var ld = inst.GetLinkDocument();
                    if (ld == null) continue;
                    var tr = inst.GetTotalTransform();
                    int before = res.Count;
                    foreach (Element e in new FilteredElementCollector(ld).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
                    {
                        try
                        {
                            var t = new Target { Name = li.TypeName + ": " + (e.Category?.Name ?? "") };
                            foreach (var s in Solids(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine })))
                                t.Solids.Add(tr.IsIdentity ? s : SolidUtils.CreateTransformed(s, tr));
                            if (t.Solids.Count == 0) continue;
                            var bb = e.get_BoundingBox(null);
                            if (bb == null) continue;
                            bool first = true;
                            foreach (double cx in new[] { bb.Min.X, bb.Max.X })
                                foreach (double cy in new[] { bb.Min.Y, bb.Max.Y })
                                    foreach (double cz in new[] { bb.Min.Z, bb.Max.Z })
                                    {
                                        var p = tr.OfPoint(new XYZ(cx, cy, cz));
                                        if (first) { t.X0 = t.X1 = p.X; t.Y0 = t.Y1 = p.Y; t.Z0 = t.Z1 = p.Z; first = false; }
                                        t.X0 = Math.Min(t.X0, p.X); t.Y0 = Math.Min(t.Y0, p.Y); t.Z0 = Math.Min(t.Z0, p.Z);
                                        t.X1 = Math.Max(t.X1, p.X); t.Y1 = Math.Max(t.Y1, p.Y); t.Z1 = Math.Max(t.Z1, p.Z);
                                    }
                            if (e is Wall w && w.Location is LocationCurve lc)
                            {
                                t.IsWall = true;
                                t.WallCurve = lc.Curve.CreateTransformed(tr);
                            }
                            else t.U = DominantHorizontalDir(t.Solids) ?? XYZ.BasisX;
                            t.Index = res.Count;
                            res.Add(t);
                        }
                        catch { }
                    }
                    log.Add($"Связь «{li.TypeName}» ({(kr ? "КР" : string.IsNullOrEmpty(li.Group) ? "без раздела — как АР" : li.Group)}): конструкций {res.Count - before}.");
                }
            }
            return res;
        }

        /// <summary>
        /// Ориентация плиты: преобладающее направление горизонтальных кромок верхней/нижней грани (суммарная длина кромок по углу,
        /// углы приводятся к 0…90°) — направление сетки здания. Одна длинная скошенная кромка ориентацию больше не задаёт.
        /// Почти совпадающее с осью X/Y проекта (до 0,05°) — точно по оси.
        /// </summary>
        static XYZ DominantHorizontalDir(List<Solid> solids)
        {
            const int Bins = 360;                       // шаг 0,25° на 90°
            var w = new double[Bins];
            var edges = new List<(double ang, double len)>();
            foreach (var s in solids)
                foreach (Face f in s.Faces)
                {
                    if (!(f is PlanarFace pf) || Math.Abs(pf.FaceNormal.Z) < 0.9) continue;
                    foreach (EdgeArray loop in pf.EdgeLoops)
                        foreach (Edge ed in loop)
                        {
                            if (!(ed.AsCurve() is Line l) || Math.Abs(l.Direction.Z) > 0.01 || l.Length < 1e-3) continue;
                            double a = Math.Atan2(l.Direction.Y, l.Direction.X);
                            a %= Math.PI / 2; if (a < 0) a += Math.PI / 2;
                            edges.Add((a, l.Length));
                            w[Math.Min(Bins - 1, (int)(a / (Math.PI / 2) * Bins))] += l.Length;
                        }
                }
            if (edges.Count == 0) return null;
            int best = 0; double bw = -1;
            for (int i = 0; i < Bins; i++)
            {
                double v = w[i] + 0.5 * (w[(i + 1) % Bins] + w[(i + Bins - 1) % Bins]);
                if (v > bw) { bw = v; best = i; }
            }
            // уточнение: средневзвешенный угол кромок в пределах ±0,5° от лучшего (с учётом перехода через 0/90°)
            double c = (best + 0.5) / Bins * (Math.PI / 2), sum = 0, sw = 0, tol = Math.PI / 360;
            foreach (var e in edges)
            {
                double d = e.ang - c;
                if (d > Math.PI / 4) d -= Math.PI / 2; else if (d < -Math.PI / 4) d += Math.PI / 2;
                if (Math.Abs(d) <= tol) { sum += d * e.len; sw += e.len; }
            }
            double ang = c + (sw > 0 ? sum / sw : 0);
            ang %= Math.PI / 2; if (ang < 0) ang += Math.PI / 2;
            double snap = Math.PI / 3600;
            if (ang < snap || Math.PI / 2 - ang < snap) return XYZ.BasisX;
            return new XYZ(Math.Cos(ang), Math.Sin(ang), 0);
        }

        /// <summary>Направление самой длинной горизонтальной кромки верхней/нижней грани (прежний способ, оставлен для справки).</summary>
        static XYZ LongestHorizontalEdge(List<Solid> solids)
        {
            XYZ best = null; double len = 0;
            foreach (var s in solids)
                foreach (Face f in s.Faces)
                {
                    if (!(f is PlanarFace pf) || Math.Abs(pf.FaceNormal.Z) < 0.9) continue;
                    foreach (EdgeArray loop in pf.EdgeLoops)
                        foreach (Edge ed in loop)
                            if (ed.AsCurve() is Line l && Math.Abs(l.Direction.Z) < 0.01 && l.Length > len)
                            { len = l.Length; best = new XYZ(l.Direction.X, l.Direction.Y, 0).Normalize(); }
                }
            return best;
        }

        // ------------------------------------------------------------ сети основной модели

        sealed class Mep
        {
            public Element E;
            public Line L;
            public double R;            // круглое сечение (с изоляцией); 0 — прямоугольное
            public double W, H;         // прямоугольное
            public XYZ X, Y;            // оси прямоугольного сечения
        }

        static double P(Element e, BuiltInParameter b)
        {
            try { var p = e.get_Parameter(b); return p != null && p.HasValue ? p.AsDouble() : 0; } catch { return 0; }
        }

        /// <summary>Элементы основной модели в выбранной области: вся модель, вид (активный или выбранный) или выделенные элементы.</summary>
        static FilteredElementCollector Scoped(Document doc, View view, OpeningOptions o)
        {
            if (o.Scope == 3)
            {
                // пустое выделение отсекается в Run — сюда приходит непустой набор
                var ids = o.SelectedIds.Select(x => new ElementId(x)).Where(id => doc.GetElement(id) != null).ToList();
                return new FilteredElementCollector(doc, ids);
            }
            if ((o.Scope == 1 || o.Scope == 2 || o.ViewOnly) && view != null) return new FilteredElementCollector(doc, view.Id);
            return new FilteredElementCollector(doc);
        }

        static List<Mep> CollectMep(Document doc, View view, OpeningOptions o)
        {
            var cats = new List<BuiltInCategory>();
            if (o.Pipes) cats.Add(BuiltInCategory.OST_PipeCurves);
            if (o.Ducts) cats.Add(BuiltInCategory.OST_DuctCurves);
            if (o.Trays) cats.Add(BuiltInCategory.OST_CableTray);
            if (o.Conduits) cats.Add(BuiltInCategory.OST_Conduit);
            var res = new List<Mep>();
            if (cats.Count == 0) return res;
            foreach (Element e in Scoped(doc, view, o).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
            {
                if (!(e.Location is LocationCurve lc) || !(lc.Curve is Line line)) continue;
                var m = new Mep { E = e, L = line };
                double ins = o.Insulation ? P(e, BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS) : 0;
                if (e is Pipe)
                    m.R = Math.Max(P(e, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER), P(e, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)) / 2 + ins;
                else if (e is Conduit)
                    m.R = Math.Max(P(e, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM), P(e, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)) / 2;
                else
                {
                    Connector c = null;
                    try { foreach (Connector x in ((MEPCurve)e).ConnectorManager.Connectors) { c = x; break; } } catch { }
                    if (c != null && c.Shape == ConnectorProfileType.Round) m.R = c.Radius + ins;
                    else if (c != null)
                    {
                        m.W = c.Width + 2 * ins; m.H = c.Height + 2 * ins;
                        m.X = c.CoordinateSystem.BasisX; m.Y = c.CoordinateSystem.BasisY;
                    }
                    else m.R = Math.Max(P(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM), P(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)) / 2 + ins;
                }
                if (m.R <= 0 && m.W <= 0) continue;
                res.Add(m);
            }
            return res;
        }

        // ------------------------------------------------------------ шахты

        sealed class ShaftEl { public List<Solid> Solids = new List<Solid>(); public double X0, Y0, Z0, X1, Y1, Z1; }

        static List<ShaftEl> CollectShafts(Document doc, OpeningOptions o)
        {
            var res = new List<ShaftEl>();
            if (!o.Shafts || !doc.IsWorkshared || string.IsNullOrWhiteSpace(o.ShaftWorkset)) return res;
            var ws = new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset)
                .FirstOrDefault(w => string.Equals(w.Name.Trim(), o.ShaftWorkset.Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (ws == null) return res;
            var mepCats = new HashSet<long> { (long)BuiltInCategory.OST_PipeCurves, (long)BuiltInCategory.OST_DuctCurves, (long)BuiltInCategory.OST_CableTray,
                                              (long)BuiltInCategory.OST_Conduit, (long)BuiltInCategory.OST_PipeFitting, (long)BuiltInCategory.OST_DuctFitting,
                                              (long)BuiltInCategory.OST_PipeAccessory, (long)BuiltInCategory.OST_DuctAccessory, (long)BuiltInCategory.OST_PipeInsulations,
                                              (long)BuiltInCategory.OST_DuctInsulations };
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new ElementWorksetFilter(ws.Id)).WhereElementIsNotElementType())
            {
                if (e.Category == null || e.Category.CategoryType != CategoryType.Model || mepCats.Contains(e.Category.Id.Value)) continue;
                var sh = new ShaftEl();
                try { sh.Solids.AddRange(Solids(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }))); } catch { }
                var bb = e.get_BoundingBox(null);
                if (sh.Solids.Count == 0 || bb == null) continue;
                sh.X0 = bb.Min.X; sh.Y0 = bb.Min.Y; sh.Z0 = bb.Min.Z; sh.X1 = bb.Max.X; sh.Y1 = bb.Max.Y; sh.Z1 = bb.Max.Z;
                res.Add(sh);
            }
            return res;
        }

        static bool InShaft(List<ShaftEl> shafts, XYZ p) =>
            shafts.Any(s => p.X >= s.X0 && p.X <= s.X1 && p.Y >= s.Y0 && p.Y <= s.Y1 && p.Z >= s.Z0 && p.Z <= s.Z1);

        // ------------------------------------------------------------ плоскость конструкции в точке

        /// <summary>Оси в точке: U — вдоль стены (или кромки плиты), BAxis — вторая ось плоскости, N — сквозь конструкцию.</summary>
        static void Frame(Target t, XYZ p, out XYZ u, out XYZ bAxis, out XYZ n)
        {
            if (t.IsWall)
            {
                XYZ dir = XYZ.BasisX;
                try
                {
                    var pr = t.WallCurve.Project(p);
                    var d = t.WallCurve.ComputeDerivatives(pr.Parameter, false).BasisX;
                    dir = new XYZ(d.X, d.Y, 0);
                }
                catch { if (t.WallCurve is Line l) dir = l.Direction; }
                u = dir.GetLength() < 1e-9 ? XYZ.BasisX : new XYZ(dir.X, dir.Y, 0).Normalize();
                if (u.X < -1e-9 || (Math.Abs(u.X) <= 1e-9 && u.Y < 0)) u = u.Negate();
                bAxis = XYZ.BasisZ;
                n = XYZ.BasisZ.CrossProduct(u).Normalize();
            }
            else
            {
                u = t.U; n = XYZ.BasisZ; bAxis = n.CrossProduct(u).Normalize();
            }
        }

        /// <summary>Отрезок сквозь конструкцию по нормали через точку: середина и толщина (если найден).</summary>
        static bool Through(Target t, XYZ p, XYZ n, out XYZ mid, out double depth)
        {
            mid = p; depth = 0;
            var line = Line.CreateBound(p - n * 30, p + n * 30);
            double best = double.MaxValue;
            foreach (var s in t.Solids)
            {
                SolidCurveIntersection r;
                try { r = s.IntersectWithCurve(line, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside }); }
                catch { continue; }
                for (int i = 0; i < r.SegmentCount; i++)
                {
                    var c = r.GetCurveSegment(i);
                    XYZ a = c.GetEndPoint(0), b = c.GetEndPoint(1), m = (a + b) / 2;
                    double dist = Math.Abs(Dot(m - p, n));
                    if (dist < best) { best = dist; mid = m; depth = a.DistanceTo(b); }
                }
            }
            return depth > 0;
        }

        // ------------------------------------------------------------ семейства с фиксированным габаритом

        sealed class FixedEl { public Element E; public List<Solid> Solids = new List<Solid>(); public double X0, Y0, Z0, X1, Y1, Z1; public FixedSize Size; }

        static List<FixedEl> CollectFixed(Document doc, View view, OpeningOptions o)
        {
            var res = new List<FixedEl>();
            var map = o.Fixed.Where(f => !string.IsNullOrWhiteSpace(f.Family) && f.S1 > 0 && f.S2 > 0)
                             .GroupBy(f => f.Family.Trim(), StringComparer.CurrentCultureIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.CurrentCultureIgnoreCase);
            if (map.Count == 0) return res;
            foreach (Element e in Scoped(doc, view, o).OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType())
            {
                var fi = (FamilyInstance)e;
                string fam = fi.Symbol?.FamilyName ?? "";
                if (!map.TryGetValue(fam, out var size)) continue;
                var fe = new FixedEl { E = e, Size = size };
                try { fe.Solids.AddRange(Solids(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }))); } catch { }
                var bb = e.get_BoundingBox(null);
                if (fe.Solids.Count == 0 || bb == null) continue;
                fe.X0 = bb.Min.X; fe.Y0 = bb.Min.Y; fe.Z0 = bb.Min.Z; fe.X1 = bb.Max.X; fe.Y1 = bb.Max.Y; fe.Z1 = bb.Max.Z;
                res.Add(fe);
            }
            return res;
        }

        // ------------------------------------------------------------ стены АР (для смещения боксов в перекрытиях)

        sealed class AdjWall { public XYZ P0, P1, N; public double W, Z0, Z1; }

        static List<AdjWall> CollectArWalls(Document doc, OpeningOptions o, bool includeKr = false)
        {
            var res = new List<AdjWall>();
            foreach (var li in LinkService.ReadLinks(doc, LinkSettings.Load()).Where(l => l.Loaded))
            {
                if (!includeKr && string.Equals(li.Group, "КР", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var inst in li.Instances)
                {
                    if (!o.LinkIds.Contains(inst.Id.Value)) continue;
                    var ld = inst.GetLinkDocument();
                    if (ld == null) continue;
                    var tr = inst.GetTotalTransform();
                    foreach (Wall w in new FilteredElementCollector(ld).OfClass(typeof(Wall)))
                    {
                        try
                        {
                            if (!(w.Location is LocationCurve lc) || lc.Curve == null) continue;
                            var bb = w.get_BoundingBox(null);
                            if (bb == null) continue;
                            double z0 = tr.OfPoint(bb.Min).Z, z1 = tr.OfPoint(bb.Max).Z;
                            // прямая стена — один участок; криволинейная — участками по разбиению оси
                            var cps = lc.Curve is Line ? new List<XYZ> { lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1) } : lc.Curve.Tessellate().ToList();
                            // линия привязки стены может быть не по оси (чистовая грань, грань несущего слоя) — для прямых стен
                            // фактические грани берутся по геометрии: смещение оси и толщина по вершинам тела стены
                            double off = 0, width = w.Width;
                            if (lc.Curve is Line && cps.Count == 2)
                            {
                                var dl = new XYZ(cps[1].X - cps[0].X, cps[1].Y - cps[0].Y, 0);
                                if (dl.GetLength() > 1e-6)
                                {
                                    var nl = XYZ.BasisZ.CrossProduct(dl.Normalize());
                                    double mn = double.MaxValue, mx = double.MinValue;
                                    foreach (var so in Solids(w.get_Geometry(new Options())))
                                        foreach (Edge ed in so.Edges)
                                            foreach (var v in ed.Tessellate())
                                            {
                                                double t2 = Dot(v - cps[0], nl);
                                                if (t2 < mn) mn = t2;
                                                if (t2 > mx) mx = t2;
                                            }
                                    if (mx > mn + 1e-4 && mx - mn < w.Width * 3 + U.Mm(100)) { off = (mn + mx) / 2; width = mx - mn; cps = cps.Select(cp => cp + nl * off).ToList(); }
                                }
                            }
                            for (int q = 0; q + 1 < cps.Count; q++)
                            {
                                XYZ p0 = tr.OfPoint(cps[q]), p1 = tr.OfPoint(cps[q + 1]);
                                var dir = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                                if (dir.GetLength() < 1e-6) continue;
                                dir = dir.Normalize();
                                res.Add(new AdjWall { P0 = p0, P1 = p1, N = XYZ.BasisZ.CrossProduct(dir), W = width, Z0 = Math.Min(z0, z1), Z1 = Math.Max(z0, z1) });
                            }
                        }
                        catch { }
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// Сместить бокс в плите от примыкающих стен АР (снизу — верх стены у низа плиты; сверху — низ стены у верха плиты):
        /// минимальный сдвиг, при котором бокс не попадает на стену и по-прежнему охватывает сами элементы (уменьшается только зазор).
        /// Возвращает 1 — сдвинут, 0 — не мешало, −1 — мешает, но сдвинуть нельзя.
        /// </summary>
        /// <summary>
        /// Проверка по ПРОЕКЦИИ бокса на стену: стена под плитой (или над ней) учитывается, если её верх (низ) не дальше gap от плиты —
        /// бокс может не касаться стены физически (толщина бокса = толщине плиты), но в плане попадать на неё.
        /// </summary>
        static int ShiftFromWalls(List<AdjWall> walls, XYZ center, double slabBottom, double slabTop, XYZ u, XYZ bAx,
                                  ref double a0, ref double a1, ref double b0, ref double b1, double ra0, double ra1, double rb0, double rb1, double gap = 0, bool allowTrim = false, bool force = false)
        {
            double tol = gap > 0 ? gap : U.Mm(300), eps = U.Mm(1);
            var rects = new List<(double A0, double A1, double B0, double B1)>();
            double reach = Math.Max(a1 - a0, b1 - b0) + U.Mm(2000);
            foreach (var w in walls)
            {
                // под плитой: верх стены у низа плиты (с зазором до tol) или стена проходит сквозь низ плиты; над плитой — аналогично
                bool below = (w.Z1 <= slabBottom + eps && slabBottom - w.Z1 <= tol) || (w.Z1 > slabBottom && w.Z0 < slabBottom);
                bool above = (w.Z0 >= slabTop - eps && w.Z0 - slabTop <= tol) || (w.Z0 < slabTop && w.Z1 > slabTop);
                if (!below && !above) continue;
                var mid = (w.P0 + w.P1) / 2;
                if (Math.Abs(mid.X - center.X) > reach + w.P0.DistanceTo(w.P1) || Math.Abs(mid.Y - center.Y) > reach + w.P0.DistanceTo(w.P1)) continue;
                var pts = new[] { w.P0 + w.N * (w.W / 2), w.P0 - w.N * (w.W / 2), w.P1 + w.N * (w.W / 2), w.P1 - w.N * (w.W / 2) };
                rects.Add((pts.Min(q => Dot(q, u)), pts.Max(q => Dot(q, u)), pts.Min(q => Dot(q, bAx)), pts.Max(q => Dot(q, bAx))));
            }
            bool shifted = false, forced = false;
            for (int pass = 0; pass < 4; pass++)
            {
                bool any = false;
                foreach (var r in rects)
                {
                    if (!(a1 > r.A0 + eps && a0 < r.A1 - eps && b1 > r.B0 + eps && b0 < r.B1 - eps)) continue;    // не пересекаются
                    any = true;
                    // варианты сдвига: бокс уходит от стены по одной из осей; должен по-прежнему охватывать элементы
                    var cand = new List<(double da, double db)>
                    {
                        (r.A1 - a0, 0), (r.A0 - a1, 0), (0, r.B1 - b0), (0, r.B0 - b1)
                    };
                    // выбрать наименьший сдвиг, при котором элементы остаются внутри (без лямбд: a0…b1 — ref-параметры)
                    double bestDa = 0, bestDb = 0, bestLen = double.MaxValue;
                    foreach (var c in cand)
                    {
                        bool inside = a0 + c.da <= ra0 + eps && a1 + c.da >= ra1 - eps && b0 + c.db <= rb0 + eps && b1 + c.db >= rb1 - eps;
                        double len = Math.Abs(c.da) + Math.Abs(c.db);
                        if (inside && len < bestLen) { bestLen = len; bestDa = c.da; bestDb = c.db; }
                    }
                    if (bestLen == double.MaxValue && force)
                    {
                        // «сдвигать, даже если трубы выйдут из бокса» — наименьший сдвиг от стены
                        foreach (var c in cand)
                        {
                            double len = Math.Abs(c.da) + Math.Abs(c.db);
                            if (len < bestLen) { bestLen = len; bestDa = c.da; bestDb = c.db; }
                        }
                        a0 += bestDa; a1 += bestDa; b0 += bestDb; b1 += bestDb;
                        shifted = forced = true;
                        continue;
                    }
                    if (bestLen == double.MaxValue)
                    {
                        if (!allowTrim) return -1;
                        // сдвинуть нельзя — подрезать бокс по грани стены (уменьшается зазор с этой стороны, элементы остаются внутри)
                        double loss = double.MaxValue; int side = -1;
                        if (ra1 <= r.A0 + eps && a1 - r.A0 < loss) { loss = a1 - r.A0; side = 0; }
                        if (ra0 >= r.A1 - eps && r.A1 - a0 < loss) { loss = r.A1 - a0; side = 1; }
                        if (rb1 <= r.B0 + eps && b1 - r.B0 < loss) { loss = b1 - r.B0; side = 2; }
                        if (rb0 >= r.B1 - eps && r.B1 - b0 < loss) { loss = r.B1 - b0; side = 3; }
                        if (side < 0) return -1;
                        if (side == 0) a1 = r.A0; else if (side == 1) a0 = r.A1; else if (side == 2) b1 = r.B0; else b0 = r.B1;
                        shifted = true;
                        continue;
                    }
                    a0 += bestDa; a1 += bestDa; b0 += bestDb; b1 += bestDb;
                    shifted = true;
                }
                if (!any) break;
            }
            return forced ? 2 : shifted ? 1 : 0;
        }

        /// <summary>
        /// Перекрытия (не стены) в объёме бокса в стене, продлённом за грани стены на hd: отрезки по высоте, занятые плитами.
        /// </summary>
        static List<(double z0, double z1)> SlabSpans(Func<double, double, double, double, double, double, IEnumerable<Target>> near,
                                                      XYZ center, XYZ u, XYZ n, double a0, double a1, double hd, double z0, double z1)
        {
            var res = new List<(double z0, double z1)>();
            double ca = Dot(center, u), hw0 = a0 - ca, hw1 = a1 - ca;
            XYZ o0 = new XYZ(center.X, center.Y, z0);
            XYZ q1 = o0 + u * hw0 - n * hd, q2 = o0 + u * hw1 - n * hd, q3 = o0 + u * hw1 + n * hd, q4 = o0 + u * hw0 + n * hd;
            Solid probe;
            try
            {
                var loop = new CurveLoop();
                loop.Append(Line.CreateBound(q1, q2)); loop.Append(Line.CreateBound(q2, q3));
                loop.Append(Line.CreateBound(q3, q4)); loop.Append(Line.CreateBound(q4, q1));
                probe = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, z1 - z0);
            }
            catch { return res; }
            double px0 = new[] { q1.X, q2.X, q3.X, q4.X }.Min(), px1 = new[] { q1.X, q2.X, q3.X, q4.X }.Max();
            double py0 = new[] { q1.Y, q2.Y, q3.Y, q4.Y }.Min(), py1 = new[] { q1.Y, q2.Y, q3.Y, q4.Y }.Max();
            double minVol = U.Mm(5) * U.Mm(5) * U.Mm(5);
            foreach (var t in near(px0, py0, z0, px1, py1, z1))
            {
                if (t.IsWall) continue;
                double iz0 = double.MaxValue, iz1 = double.MinValue;
                foreach (var s in t.Solids)
                {
                    Solid inter;
                    try { inter = BooleanOperationsUtils.ExecuteBooleanOperation(probe, s, BooleanOperationsType.Intersect); } catch { continue; }
                    if (inter == null || inter.Volume < minVol) continue;
                    foreach (Edge ed in inter.Edges) foreach (var pt in ed.Tessellate()) { iz0 = Math.Min(iz0, pt.Z); iz1 = Math.Max(iz1, pt.Z); }
                }
                if (iz1 > iz0) res.Add((iz0, iz1));
            }
            return res;
        }

        /// <summary>Сдвиг бокса по высоте от плит (наименьший, трубы внутри); нельзя — подрезка по плите. 1 — изменён, 0 — не мешало, −1 — не решить.</summary>
        internal static int ShiftFromSlabs(List<(double z0, double z1)> slabs, ref double b0, ref double b1, double rb0, double rb1, bool force = false)
        {
            double eps = U.Mm(1);
            bool changed = false, forced = false;
            for (int pass = 0; pass < 4; pass++)
            {
                bool any = false;
                foreach (var sl in slabs)
                {
                    if (!(b1 > sl.z0 + eps && b0 < sl.z1 - eps)) continue;
                    any = true;
                    double up = sl.z1 - b0, down = sl.z0 - b1, best = double.NaN;
                    if (b0 + up <= rb0 + eps && b1 + up >= rb1 - eps) best = up;
                    if (b0 + down <= rb0 + eps && b1 + down >= rb1 - eps && (double.IsNaN(best) || Math.Abs(down) < Math.Abs(best))) best = down;
                    // сдвиг не должен загнать бокс в другую плиту
                    if (!double.IsNaN(best))
                    {
                        double nb0 = b0 + best, nb1 = b1 + best;
                        if (slabs.Any(o2 => !o2.Equals(sl) && nb1 > o2.z0 + eps && nb0 < o2.z1 - eps)) best = double.NaN;
                    }
                    if (!double.IsNaN(best)) { b0 += best; b1 += best; changed = true; continue; }
                    if (force)
                    {
                        // «сдвигать, даже если трубы выйдут из бокса» — наименьший сдвиг, не загоняющий бокс в другую плиту
                        double pick = double.NaN;
                        foreach (var dz in new[] { up, down }.OrderBy(Math.Abs))
                        {
                            double nb0 = b0 + dz, nb1 = b1 + dz;
                            if (!slabs.Any(o2 => !o2.Equals(sl) && nb1 > o2.z0 + eps && nb0 < o2.z1 - eps)) { pick = dz; break; }
                        }
                        if (double.IsNaN(pick)) pick = Math.Abs(up) <= Math.Abs(down) ? up : down;
                        b0 += pick; b1 += pick; changed = forced = true;
                        continue;
                    }
                    // подрезка: трубы целиком над плитой — низ бокса по верху плиты; целиком под плитой — верх по низу
                    if (rb0 >= sl.z1 - eps) { b0 = sl.z1; changed = true; }
                    else if (rb1 <= sl.z0 + eps) { b1 = sl.z0; changed = true; }
                    else return -1;
                }
                if (!any) break;
            }
            return forced ? 2 : changed ? 1 : 0;
        }

        // ------------------------------------------------------------ подкраска боксов фильтрами вида

        public const string TagNew = "[отв:новый]", TagMerged = "[отв:объединён]", TagShifted = "[отв:смещён]", TagConflict = "[отв:попадает]";

        static void Colorize(Document doc, View view, List<string> log)
        {
            if (view == null) return;
            if (!view.AreGraphicsOverridesAllowed()) { log.Add("Подкраска: на этом виде переопределения графики недоступны."); return; }
            using var sub = new SubTransaction(doc);
            try
            {
                if(sub.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать подкраску.");
                var filters=new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().ToList();
                var solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f => f.GetFillPattern().IsSolidFill);
                var cats = new List<ElementId> { new ElementId(BuiltInCategory.OST_GenericModel) };
                foreach (var (essence, tag, col) in new[]
                {
                    ("Отверстие_новый", TagNew, new Color(0, 176, 80)),
                    ("Отверстие_объединённый", TagMerged, new Color(0, 112, 192)),
                    ("Отверстие_смещённый", TagShifted, new Color(128, 0, 160)),
                    ("Отверстие_попадает", TagConflict, new Color(220, 30, 30))
                })
                {
                    string name = FilterNames.Check(essence);                       // «3_ВКиПТ_Отверстие_…» — проверочные
                    var pf = filters.FirstOrDefault(f=>f.Name==name)??filters.FirstOrDefault(f=>f.Name=="VKiPT_"+essence); // do not rename a shared filter
                    if (pf == null)
                    {
                        var rule = ParameterFilterRuleFactory.CreateContainsRule(new ElementId(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS), tag);
                        pf = ParameterFilterElement.Create(doc, name, cats, new ElementParameterFilter(rule));
                    }
                    if (!view.GetFilters().Contains(pf.Id)) view.AddFilter(pf.Id);
                    var ogs = new OverrideGraphicSettings();
                    if (solid != null)
                    {
                        ogs.SetSurfaceForegroundPatternId(solid.Id); ogs.SetSurfaceForegroundPatternColor(col);
                        ogs.SetCutForegroundPatternId(solid.Id); ogs.SetCutForegroundPatternColor(col);
                    }
                    ogs.SetProjectionLineColor(col); ogs.SetCutLineColor(col);
                    view.SetFilterOverrides(pf.Id, ogs);
                    view.SetFilterVisibility(pf.Id, true);
                }
                if(sub.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил подкраску.");
                log.Add($"Подкраска на виде «{view.Name}»: новый — зелёный, объединённый — синий, смещённый — фиолетовый, попадает в конструкцию — красный (фильтры 3_ВКиПТ_Отверстие_…).");
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Exception ex)
            {
                if(sub.HasStarted()&&!sub.HasEnded()&&sub.RollBack()!=TransactionStatus.RolledBack)
                    throw new InvalidOperationException("Не подтверждён откат подкраски.",ex);
                log.Add(view.ViewTemplateId != ElementId.InvalidElementId
                    ? "Подкраска: фильтрами вида управляет шаблон — добавьте фильтры 3_ВКиПТ_Отверстие_… в шаблон."
                    : "Подкраска не удалась: " + ex.Message);
            }
        }

        // Preserve existing plugin and manual boxes (all types of the selected family).
        // Their real bounding boxes are read before any writes. A conservative overlap
        // only signals that automatic placement would risk a duplicate.
        static List<(ElementId id,bool marked,OpeningBoxBounds bounds)> ExistingBoxes(Document doc,FamilySymbol symbol)
        {
            var marked=new HashSet<ElementId>(PlacedBoxes(doc));
            var found=new List<(ElementId,bool,OpeningBoxBounds)>();
            foreach(var fi in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))
                .OfCategory(BuiltInCategory.OST_GenericModel).WhereElementIsNotElementType().Cast<FamilyInstance>())
            {
                bool owned=marked.Contains(fi.Id);
                if(!owned&&fi.Symbol?.Family?.Id!=symbol.Family.Id)continue;
                var box=fi.get_BoundingBox(null);
                if(box==null)throw new InvalidOperationException("Не подтверждены габариты существующего бокса ID "+fi.Id.Value+". Расстановка отменена.");
                double x0=double.PositiveInfinity,y0=double.PositiveInfinity,z0=double.PositiveInfinity;
                double x1=double.NegativeInfinity,y1=double.NegativeInfinity,z1=double.NegativeInfinity;
                foreach(double x in new[]{box.Min.X,box.Max.X})foreach(double y in new[]{box.Min.Y,box.Max.Y})foreach(double z in new[]{box.Min.Z,box.Max.Z})
                {
                    var point=box.Transform.OfPoint(new XYZ(x,y,z));
                    x0=Math.Min(x0,point.X);y0=Math.Min(y0,point.Y);z0=Math.Min(z0,point.Z);
                    x1=Math.Max(x1,point.X);y1=Math.Max(y1,point.Y);z1=Math.Max(z1,point.Z);
                }
                var bounds=new OpeningBoxBounds(x0,y0,z0,x1,y1,z1);
                if(!bounds.Valid)throw new InvalidOperationException("Некорректные габариты существующего бокса ID "+fi.Id.Value+". Расстановка отменена.");
                found.Add((fi.Id,owned,bounds));
            }
            return found.OrderBy(box=>box.Item3.MinX).ToList();
        }

        // ------------------------------------------------------------ основной сценарий

        public static List<string> Run(Document doc, View view, OpeningOptions o)
        {
            var log = new List<string>();
            var symbol = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .FirstOrDefault(s => s.FamilyName + " : " + s.Name == o.Symbol);
            if (symbol == null) { log.Add("Не выбрано семейство бокса (обобщённая модель)."); return log; }
            if (o.Scope == 3 && !o.SelectedIds.Any(x => doc.GetElement(new ElementId(x)) != null))
            { log.Add("Выделите элементы основной модели (трубы, воздуховоды, лотки, семейства) и запустите снова."); return log; }

            var targets = CollectTargets(doc, o, log);
            if (targets.Count == 0) { log.Add("Нет конструкций для проверки: отметьте связи и категории (разделы АР/КР задаются в блоке «Связанные файлы»)."); return log; }
            var meps = CollectMep(doc, view, o);
            var shafts = CollectShafts(doc, o);
            var fixedEls = CollectFixed(doc, view, o);
            var walls = o.AvoidWalls ? CollectArWalls(doc, o, o.AvoidKrWalls) : new List<AdjWall>();

            // сетка по габаритам конструкций
            double cell = U.Mm(3000);
            var grid = new Dictionary<(long, long), List<Target>>();
            (long, long) K(double x, double y) => ((long)Math.Floor(x / cell), (long)Math.Floor(y / cell));
            foreach (var t in targets)
            {
                var ka = K(t.X0, t.Y0); var kb = K(t.X1, t.Y1);
                if ((kb.Item1 - ka.Item1 + 1) * (kb.Item2 - ka.Item2 + 1) > 20000) continue;
                for (long x = ka.Item1; x <= kb.Item1; x++)
                    for (long y = ka.Item2; y <= kb.Item2; y++)
                    {
                        if (!grid.TryGetValue((x, y), out var l)) grid[(x, y)] = l = new List<Target>();
                        l.Add(t);
                    }
            }
            IEnumerable<Target> Near(double x0, double y0, double z0, double x1, double y1, double z1)
            {
                var seen = new HashSet<int>();
                var ka = K(x0, y0); var kb = K(x1, y1);
                for (long x = ka.Item1; x <= kb.Item1; x++)
                    for (long y = ka.Item2; y <= kb.Item2; y++)
                        if (grid.TryGetValue((x, y), out var l))
                            foreach (var t in l)
                                if (seen.Add(t.Index) && t.X1 >= x0 && t.X0 <= x1 && t.Y1 >= y0 && t.Y0 <= y1 && t.Z1 >= z0 && t.Z0 <= z1) yield return t;
            }

            double clear = U.Mm(o.ClearMm);
            var holes = new List<Hole>();
            int crossings = 0, inShaft = 0, shaftHoles = 0, fixedHoles = 0;

            // 1. сети × конструкции
            foreach (var m in meps)
            {
                XYZ p0 = m.L.GetEndPoint(0), p1 = m.L.GetEndPoint(1), d = m.L.Direction;
                double pad = Math.Max(m.R, Math.Max(m.W, m.H)) + U.Mm(10);
                foreach (var t in Near(Math.Min(p0.X, p1.X) - pad, Math.Min(p0.Y, p1.Y) - pad, Math.Min(p0.Z, p1.Z) - pad,
                                       Math.Max(p0.X, p1.X) + pad, Math.Max(p0.Y, p1.Y) + pad, Math.Max(p0.Z, p1.Z) + pad))
                    foreach (var sol in t.Solids)
                    {
                        SolidCurveIntersection r;
                        try { r = sol.IntersectWithCurve(m.L, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside }); }
                        catch { continue; }
                        for (int i = 0; i < r.SegmentCount; i++)
                        {
                            var seg = r.GetCurveSegment(i);
                            XYZ ea = seg.GetEndPoint(0), eb = seg.GetEndPoint(1), mid = (ea + eb) / 2;
                            crossings++;
                            if (InShaft(shafts, mid)) { inShaft++; continue; }
                            Frame(t, mid, out var u, out var bAx, out var n);
                            double halfA, halfB;
                            if (m.R > 0)
                            {
                                double du = Dot(d, u), db = Dot(d, bAx);
                                halfA = m.R / Math.Sqrt(Math.Max(0.04, 1 - du * du));
                                halfB = m.R / Math.Sqrt(Math.Max(0.04, 1 - db * db));
                            }
                            else
                            {
                                halfA = (Math.Abs(Dot(m.X, u)) * m.W + Math.Abs(Dot(m.Y, u)) * m.H) / 2;
                                halfB = (Math.Abs(Dot(m.X, bAx)) * m.W + Math.Abs(Dot(m.Y, bAx)) * m.H) / 2;
                            }
                            double ua = Dot(ea, u), ub = Dot(eb, u), va = Dot(ea, bAx), vb = Dot(eb, bAx);
                            var h = new Hole
                            {
                                T = t, Mid = mid, U = u, BAxis = bAx, N = n,
                                A0 = Math.Min(ua, ub) - halfA, A1 = Math.Max(ua, ub) + halfA, B0 = Math.Min(va, vb) - halfB, B1 = Math.Max(va, vb) + halfB
                            };
                            h.FA0 = h.A0 - clear; h.FA1 = h.A1 + clear; h.FB0 = h.B0 - clear; h.FB1 = h.B1 + clear;
                            h.Src = m.E.Id.Value;
                            SetThrough(h);
                            holes.Add(h);
                        }
                    }
            }

            // 2. шахты × конструкции — без зазора
            for (int si = 0; si < shafts.Count; si++)
                foreach (var t in Near(shafts[si].X0, shafts[si].Y0, shafts[si].Z0, shafts[si].X1, shafts[si].Y1, shafts[si].Z1))
                    foreach (var ss in shafts[si].Solids)
                        foreach (var ts in t.Solids)
                        {
                            var h = BoolHole(t, ss, ts);
                            if (h == null) continue;
                            h.Shaft = true;
                            h.Src = -(si + 1);
                            SetThrough(h);
                            holes.Add(h);
                            shaftHoles++;
                        }

            // 3. семейства с фиксированным габаритом — бокс заданного размера по центру пересечения
            foreach (var fe in fixedEls)
                foreach (var t in Near(fe.X0, fe.Y0, fe.Z0, fe.X1, fe.Y1, fe.Z1))
                {
                    Hole best = null;
                    foreach (var fs in fe.Solids)
                        foreach (var ts in t.Solids)
                        {
                            var h = BoolHole(t, fs, ts);
                            if (h != null) { best = h; break; }
                        }
                    if (best == null) continue;
                    double ca = Dot(best.Mid, best.U), cb = Dot(best.Mid, best.BAxis), sA = U.Mm(fe.Size.S1) / 2, sB = U.Mm(fe.Size.S2) / 2;
                    best.A0 = best.FA0 = ca - sA; best.A1 = best.FA1 = ca + sA; best.B0 = best.FB0 = cb - sB; best.B1 = best.FB1 = cb + sB;
                    best.Fixed = true;
                    holes.Add(best);
                    fixedHoles++;
                }
            // сети внутри бокса с фиксированным габаритом отдельных отверстий не получают
            foreach (var fh in holes.Where(x => x.Fixed).ToList())
                holes.RemoveAll(x => !x.Fixed && !x.Shaft && x.T == fh.T &&
                                     (x.A0 + x.A1) / 2 >= fh.A0 && (x.A0 + x.A1) / 2 <= fh.A1 && (x.B0 + x.B1) / 2 >= fh.B0 && (x.B0 + x.B1) / 2 <= fh.B1);

            // 4. объединение в одной конструкции (боксы с фиксированным габаритом не объединяются)
            var groups = new List<List<Hole>>();
            var stack = Enumerable.Range(0, targets.Count).ToArray();
            int Root(int i) { while (stack[i] != i) i = stack[i] = stack[stack[i]]; return i; }
            {
                double layerGap = U.Mm(100);
                foreach (var bySrc in holes.Where(h => !h.Fixed && h.Src != 0).GroupBy(h => h.Src))
                {
                    var l = bySrc.ToList();
                    for (int i = 0; i < l.Count; i++)
                        for (int j = i + 1; j < l.Count; j++)
                        {
                            Hole x = l[i], y = l[j];
                            if (x.T == y.T || x.T.IsWall != y.T.IsWall) continue;
                            if (Math.Abs(x.U.X * y.U.Y - x.U.Y * y.U.X) > 0.03 || Dot(x.U, y.U) < 0) continue;     // не параллельны
                            double gapN = Math.Max(y.N0 - x.N1, x.N0 - y.N1);
                            if (gapN > layerGap) continue;                                                        // не вплотную
                            int rx = Root(x.T.Index), ry = Root(y.T.Index);
                            if (rx != ry) stack[rx] = ry;
                        }
                }
            }
            foreach (var byT in holes.GroupBy(h => Root(h.T.Index)))
            {
                var list = byT.Where(h => !h.Fixed).ToList();
                groups.AddRange(byT.Where(h => h.Fixed).Select(h => new List<Hole> { h }));
                int cnt = list.Count;
                var parent = Enumerable.Range(0, cnt).ToArray();
                int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
                // одна и та же труба в соседних слоях — всегда один бокс (независимо от настройки объединения)
                for (int i = 0; i < cnt; i++)
                    for (int j = i + 1; j < cnt; j++)
                        if (list[i].Src != 0 && list[i].Src == list[j].Src && list[i].T != list[j].T) parent[Find(i)] = Find(j);
                if (o.Merge)
                {
                    double ge = U.Mm(o.MergeElemMm), gb = U.Mm(o.MergeBoxMm);
                    for (int i = 0; i < cnt; i++)
                        for (int j = i + 1; j < cnt; j++)
                        {
                            Hole x = list[i], y = list[j];
                            double rawGap = Math.Max(Math.Max(y.A0 - x.A1, x.A0 - y.A1), Math.Max(y.B0 - x.B1, x.B0 - y.B1));
                            double boxGap = Math.Max(Math.Max(y.FA0 - x.FA1, x.FA0 - y.FA1), Math.Max(y.FB0 - x.FB1, x.FB0 - y.FB1));
                            if (rawGap < ge || boxGap < gb) parent[Find(i)] = Find(j);
                        }
                }
                groups.AddRange(Enumerable.Range(0, cnt).GroupBy(Find).Select(g => g.Select(i => list[i]).ToList()));
            }

            // 5. расстановка. Старые боксы не удаляются до полной проверки нового результата.
            if(groups.Count==0){log.Add("Новых проверенных пересечений нет. Существующие боксы сохранены.");return log;}
            var existingBoxes=ExistingBoxes(doc,symbol);
            bool replaceMatched=o.Scope==0&&o.DeleteOld;
            var replaceIds=new HashSet<ElementId>();var createdIds=new List<ElementId>();
            int placed = 0, merged = 0, shifted = 0, cantShift = 0, forcedCnt = 0, preserved = 0;
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
            using (var group = new TransactionGroup(doc,"Расстановка отверстий"))
            {
                if(group.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать расстановку отверстий.");
                using (var tr = new Transaction(doc, "Расстановка отверстий"))
                {
                if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать транзакцию расстановки.");
                var safety=ModelEditSafety.Attach(tr);
                if (!symbol.IsActive) { symbol.Activate(); doc.Regenerate(); }
                // какие параметры семейства задают размер по осям X (вдоль конструкции), Y (поперёк / сквозь стену), Z (по высоте)
                var axes = CalibrateBox(doc, symbol, o, levels.FirstOrDefault(), log);

                foreach (var g in groups)
                {
                    try
                    {
                        var h0 = g[0];
                        bool isFixed = h0.Fixed;
                        double a0 = g.Min(h => h.FA0), a1 = g.Max(h => h.FA1), b0 = g.Min(h => h.FB0), b1 = g.Max(h => h.FB1);
                        double ra0 = g.Min(h => h.A0), ra1 = g.Max(h => h.A1), rb0 = g.Min(h => h.B0), rb1 = g.Max(h => h.B1);
                        double A = a1 - a0, B = b1 - b0;
                        double srcA = A, srcB = B, rawA = ra1 - ra0, rawB = rb1 - rb0, addA = 0, addB = 0;   // для комментария
                        if (!isFixed && o.Extra && g.Any(h => !h.Shaft))
                        {
                            double ex(double L)
                            {
                                double mm = U.ToMm(L), add = mm < o.T1 ? o.E1 : mm < o.T2 ? o.E2 : o.E3;
                                return U.Mm(o.ExtraPerSide ? 2 * add : add);
                            }
                            double eA = ex(A), eB = ex(B);
                            a0 -= eA / 2; a1 += eA / 2; b0 -= eB / 2; b1 += eB / 2;
                            A += eA; B += eB; addA = eA; addB = eB;
                        }
                        double rnd = !isFixed && o.RoundMm > 0 ? U.Mm(o.RoundMm) : 0;
                        if (rnd > 0)
                        {
                            double nA = Math.Ceiling(A / rnd - 1e-9) * rnd, nB = Math.Ceiling(B / rnd - 1e-9) * rnd;
                            a0 -= (nA - A) / 2; b0 -= (nB - B) / 2; A = nA; B = nB; a1 = a0 + A; b1 = b0 + B;
                        }
                        XYZ u = h0.U, bAx = h0.BAxis, n = h0.N;
                        double ac = a0 + A / 2, bc = b0 + B / 2;
                        XYZ p = h0.Mid + u * (ac - Dot(h0.Mid, u)) + bAx * (bc - Dot(h0.Mid, bAx));
                        if (!Through(h0.T, p, n, out var c, out var depth) && !Through(h0.T, h0.Mid, n, out c, out depth))
                            throw new InvalidOperationException("Не подтверждена толщина конструкции для одного из боксов; расстановка отменена.");
                        var layers = g.Select(h => h.T).Distinct().ToList();
                        if (layers.Count > 1)
                        {
                            // несколько слоёв (отделка АР на стене КР, пол АР на плите КР) — один бокс насквозь
                            double n0 = Dot(c, n) - depth / 2, n1 = Dot(c, n) + depth / 2;
                            foreach (var lt in layers)
                            {
                                if (lt == h0.T) continue;
                                var hp = g.First(h => h.T == lt).Mid;
                                if (Through(lt, p, n, out var lc2, out var ld2) || Through(lt, hp, n, out lc2, out ld2))
                                { n0 = Math.Min(n0, Dot(lc2, n) - ld2 / 2); n1 = Math.Max(n1, Dot(lc2, n) + ld2 / 2); }
                            }
                            c = c + n * ((n0 + n1) / 2 - Dot(c, n));
                            depth = n1 - n0;
                        }

                        // смещение от примыкающих стен АР (только боксы в плитах, кроме фиксированных)
                        bool wasShifted = false, outside = false;
                        if (!h0.T.IsWall && !isFixed && walls.Count > 0)
                        {
                            int sres = ShiftFromWalls(walls, c, c.Z - depth / 2, c.Z + depth / 2, u, bAx, ref a0, ref a1, ref b0, ref b1, ra0, ra1, rb0, rb1, U.Mm(o.WallGapMm), true, o.ForceShift);
                            if (sres == 2) { forcedCnt++; outside = true; }
                            if (sres > 0) { wasShifted = true; shifted++; A = a1 - a0; B = b1 - b0; ac = a0 + A / 2; bc = b0 + B / 2; }
                            else if (sres < 0) cantShift++;
                        }
                        // смещение бокса в стене от перекрытий: по высоте (bAx = Z), трубы остаются внутри, иначе подрезка по плите
                        if (h0.T.IsWall && !isFixed && o.AvoidSlabs)
                        {
                            XYZ cc = c + u * (ac - Dot(c, u));
                            var slabs = SlabSpans(Near, cc, u, n, a0, a1, depth / 2 + U.Mm(o.SlabGapMm), b0, b1);
                            int zres = ShiftFromSlabs(slabs, ref b0, ref b1, rb0, rb1, o.ForceShift);
                            if (zres == 2) { if (!outside) forcedCnt++; outside = true; }
                            if (zres > 0) { if (!wasShifted) shifted++; wasShifted = true; B = b1 - b0; bc = b0 + B / 2; }
                            else if (zres < 0) cantShift++;
                        }
                        c = c + u * (ac - Dot(c, u)) + bAx * (bc - Dot(c, bAx));
                        depth += 2 * U.Mm(o.ProtrudeMm);

                        double w = A, hgt, dep;
                        if (h0.T.IsWall) { hgt = B; dep = depth; } else { dep = B; hgt = depth; }
                        double ang = Math.Atan2(u.Y, u.X);
                        var candidate=OpeningBoxBounds.Oriented(c.X,c.Y,c.Z,w,dep,hgt,ang);
                        if(!candidate.Valid)throw new InvalidOperationException("Не подтверждены габариты нового бокса.");
                        var conflicts=existingBoxes.TakeWhile(box=>box.bounds.MinX<candidate.MaxX).Where(box=>box.bounds.MaxX>candidate.MinX&&candidate.Overlaps(box.bounds,U.Mm(0.5))).ToList();
                        // Manual or unapproved prior boxes are not touched. On repeated runs
                        // report the conflict rather than placing a duplicate over them.
                        bool canReplace=replaceMatched&&conflicts.Count==1&&conflicts[0].marked&&candidate.SameCenter(conflicts[0].bounds,U.Mm(5))&&!replaceIds.Contains(conflicts[0].id);
                        if(conflicts.Count>0&&!canReplace)
                        {
                            preserved++;
                            if(preserved<=20)log.Add("Бокс не создан: возможное пересечение с существующим боксом ID "+
                                string.Join(", ",conflicts.Take(5).Select(box=>box.id.Value))+". Прежние элементы сохранены.");
                            continue;
                        }
                        XYZ ins = o.BottomInsert ? c - XYZ.BasisZ * (hgt / 2) : c;
                        var lvl = levels.LastOrDefault(l => l.ProjectElevation <= ins.Z + 1e-6) ?? levels.FirstOrDefault();
                        var fi = lvl != null ? doc.Create.NewFamilyInstance(ins, symbol, lvl, StructuralType.NonStructural)
                                             : doc.Create.NewFamilyInstance(ins, symbol, StructuralType.NonStructural);
                        bool okp = axes.Set(fi, 0, w) & axes.Set(fi, 2, hgt) & axes.Set(fi, 1, dep);
                        if (!okp) throw new InvalidOperationException("Не удалось установить все размеры бокса (проверьте параметры экземпляра ширины, высоты и глубины). Расстановка отменена.");
                        doc.Regenerate();
                        // центр габарита бокса — в центр отверстия (точка вставки семейства может быть где угодно), затем поворот вокруг центра
                        var gbb = fi.get_BoundingBox(null);
                        XYZ pivot = c;
                        if (gbb != null)
                        {
                            var delta = c - (gbb.Min + gbb.Max) / 2;
                            if (delta.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, fi.Id, delta);
                        }
                        else if (fi.Location is LocationPoint lp)
                        {
                            var delta = ins - lp.Point;
                            if (delta.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, fi.Id, delta);
                            pivot = ins;
                        }
                        if (Math.Abs(ang) > 1e-9) ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(pivot, pivot + XYZ.BasisZ), ang);

                        string tag = wasShifted ? TagShifted : g.Count > 1 ? TagMerged : TagNew;
                        string Mm(double v) => Math.Round(U.ToMm(v)).ToString(CultureInfo.InvariantCulture);
                        // размеры в плоскости конструкции: стена — вдоль × высота; плита — вдоль × поперёк
                        string sizes = isFixed ? "" :
                            $" | по элементам {Mm(rawA)}×{Mm(rawB)}, исходный (с зазором) {Mm(srcA)}×{Mm(srcB)}" +
                            (addA > 0 || addB > 0 ? $", запас ЗнП +{Mm(addA)}/+{Mm(addB)}" : ", без запаса ЗнП") +
                            $", итог {Mm(w)}×{Mm(h0.T.IsWall ? hgt : dep)}";
                        if (g.Count > 1) merged++;
                        string note = tag + " VKiPT: " + string.Join(" + ", layers.Select(x => x.Name).Distinct()) + (g.Count > 1 ? $" (объединено {g.Count})" : "") +
                                      (g.Any(x => x.Shaft) ? " — шахта" : "") + (isFixed ? " — фикс. габарит" : "") + (wasShifted ? (h0.T.IsWall ? " — смещён/подрезан от перекрытия" : " — смещён/подрезан от стены") : "") +
                                      (outside ? " — ТРУБА ВЫХОДИТ ИЗ БОКСА" : "") + sizes;
                        try { fi.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(note); } catch { }
                        Mark(fi);
                        createdIds.Add(fi.Id);
                        foreach(var previous in conflicts)replaceIds.Add(previous.id);
                        placed++;
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex) { throw new InvalidOperationException("Новый комплект боксов не подтверждён; прежние боксы не будут заменены. "+ex.Message,ex); }
                }
                // Only overlapping, explicitly authorized plugin-owned boxes are replaced.
                // Unexpected deletion of a dependent object cancels the entire operation.
                if(replaceIds.Count>0)
                {
                    var removed=doc.Delete(replaceIds.ToList());
                    if(!replaceIds.SetEquals(removed))throw new InvalidOperationException("Замена затрагивает другие элементы, например марки. Операция отменена.");
                }
                if (o.Colorize&&createdIds.Count>0) Colorize(doc, view, log);
                if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit отменил расстановку отверстий. "+safety.Reason);
                }
                if(createdIds.Any(id=>{var e=doc.GetElement(id);return e==null||!e.GetEntity(MarkSchema()).IsValid()||e.GetEntity(MarkSchema()).Get<string>("By")!="VKiPT";})||replaceIds.Any(id=>doc.GetElement(id)!=null)||
                    existingBoxes.Where(box=>!replaceIds.Contains(box.id)).Any(box=>doc.GetElement(box.id)==null))
                    throw new InvalidOperationException("Не подтверждён итоговый состав боксов. Операция отменена.");
                if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил расстановку.");
            }
            log.Insert(0, $"Пересечений: {crossings}" + (inShaft > 0 ? $" (в шахтах: {inShaft})" : "") +
                          $"; по шахтам: {shaftHoles}; с фиксированным габаритом: {fixedHoles}; расставлено боксов: {placed} " +
                          $"(объединённых {merged}, смещённых от стен АР {shifted}).");
            if (forcedCnt > 0) log.Add($"Сдвинуто, хотя трубы выходят из бокса (настройка «даже если трубы выйдут»): {forcedCnt} — в комментарии «ТРУБА ВЫХОДИТ ИЗ БОКСА».");
            if (cantShift > 0) log.Add($"Боксов, которые попадают на стену или перекрытие, но сдвинуть нельзя (трубы вышли бы из бокса): {cantShift} — проверьте вручную " +
                                         "или включите «Сдвигать, даже если трубы выйдут из бокса».");
            if(preserved>0)log.Add($"Сохранено существующих областей (возможные дубликаты): {preserved}. Проверьте конфликты вручную.");
            if(replaceMatched)log.Add($"Заменено однозначно совпадающих боксов плагина: {replaceIds.Count}. Остальные прежние боксы, в том числе вне текущей области проверки, сохранены.");
            if (o.DeleteOld && o.Scope != 0) log.Add("Прежние боксы не заменялись: замена разрешена только при «Вся модель».");
            return log;
        }

        /// <summary>Отверстие по пересечению тела элемента с конструкцией (шахта, семейство) — габарит пересечения в плоскости конструкции.</summary>
        static Hole BoolHole(Target t, Solid a, Solid b)
        {
            Solid inter;
            try { inter = BooleanOperationsUtils.ExecuteBooleanOperation(a, b, BooleanOperationsType.Intersect); } catch { return null; }
            if (inter == null || inter.Volume < 1e-6) return null;
            var pts = new List<XYZ>();
            foreach (Edge ed in inter.Edges) pts.AddRange(ed.Tessellate());
            if (pts.Count == 0) return null;
            var mid = new XYZ(pts.Average(q => q.X), pts.Average(q => q.Y), pts.Average(q => q.Z));
            Frame(t, mid, out var u, out var bAx, out var n);
            var h = new Hole
            {
                T = t, Mid = mid, U = u, BAxis = bAx, N = n,
                A0 = pts.Min(q => Dot(q, u)), A1 = pts.Max(q => Dot(q, u)), B0 = pts.Min(q => Dot(q, bAx)), B1 = pts.Max(q => Dot(q, bAx))
            };
            h.FA0 = h.A0; h.FA1 = h.A1; h.FB0 = h.B0; h.FB1 = h.B1;
            return h;
        }

        static bool SetLen(FamilyInstance fi, string name, double v)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var p = fi.LookupParameter(name.Trim());
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) return false;
            try { return Math.Abs(p.AsDouble()-v)<=U.Mm(0.01)|| (p.Set(v)&&Math.Abs(p.AsDouble()-v)<=U.Mm(0.01)); } catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; } catch { return false; }
        }

        // ------------------------------------------------------------ отметка боксов плагина

        static Schema MarkSchema()
        {
            var s = Schema.Lookup(MarkGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(MarkGuid);
            b.SetSchemaName("VKiPT_OpeningBox");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("By", typeof(string));
            return b.Finish();
        }

        static void Mark(Element e)
        {
            var en = new Entity(MarkSchema());
            en.Set("By", "VKiPT");
            e.SetEntity(en);
        }

        public static List<ElementId> PlacedBoxes(Document doc)
        {
            var s = Schema.Lookup(MarkGuid);
            if (s == null) return new List<ElementId>();
            return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).WhereElementIsNotElementType()
                .Where(e => { try { var entity=e.GetEntity(s);return entity.IsValid()&&entity.Get<string>("By")=="VKiPT"; } catch { return false; } }).Select(e => e.Id).ToList();
        }
    }
}
