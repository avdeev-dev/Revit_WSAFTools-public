using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public sealed class BoxCheckOptions
    {
        public int Scope;                                   // 0 — вся модель, 1 — активный вид, 2 — выделенные боксы
        public HashSet<long> SelectedIds = new HashSet<long>();
        public bool SlabBoxes = true;                       // боксы в перекрытиях — стены АР снизу/сверху плиты
        public bool WallBoxes = true;                       // боксы в стенах — перекрытия по сторонам стены
        public bool AutoShift = true;                       // сдвигать, если трубы остаются внутри
        public bool ForceShift;                             // сдвигать, даже если трубы выйдут из бокса (или труб в боксе нет)
        public bool Colorize = true;
        public bool IncludeManual;                          // также боксы того же семейства, поставленные вручную
        public string Family = "";                          // семейство боксов для проверки (пусто — боксы, поставленные плагином)
        public bool KrWalls = true;                         // боксы в плитах: учитывать и стены КР (не только АР)
        public double WallGapMm = 300;                      // боксы в плитах: стена у плиты в пределах (проекция бокса на стену)
        public List<long> UnknownIds = new List<long>();    // результат: боксы, для которых конструкция не определена
        public double TolMm = 100;                          // насколько за грань стены искать перекрытия
    }

    /// <summary>
    /// Проверка уже расставленных боксов (без повторной расстановки):
    ///  • бокс в перекрытии попадает на стену АР, примыкающую к плите снизу или стоящую на ней сверху → сдвиг в плане;
    ///  • бокс в стене попадает в перекрытие, примыкающее к стене с любой стороны (например, на отметке ниже) → сдвиг по высоте.
    /// Трубы внутри бокса находятся по пересечению с телом бокса — сдвиг всегда оставляет их внутри; иначе бокс помечается «попадает».
    /// </summary>
    public static partial class OpeningService
    {
        static double Len(FamilyInstance fi, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;
            var p = fi.LookupParameter(name.Trim());
            return p != null && p.StorageType == StorageType.Double ? p.AsDouble() : 0;
        }

        /// <summary>Габарит труб/воздуховодов внутри бокса в осях (u, b): по пересечению осей сетей с телом бокса.</summary>
        static bool RawInside(List<Mep> meps, List<Solid> boxSolids, BoundingBoxXYZ bb, XYZ u, XYZ bAx,
                              out double ra0, out double ra1, out double rb0, out double rb1)
        {
            ra0 = rb0 = double.MaxValue; ra1 = rb1 = double.MinValue;
            bool found = false;
            foreach (var m in meps)
            {
                XYZ p0 = m.L.GetEndPoint(0), p1 = m.L.GetEndPoint(1), d = m.L.Direction;
                double pad = Math.Max(m.R, Math.Max(m.W, m.H));
                if (Math.Max(p0.X, p1.X) + pad < bb.Min.X || Math.Min(p0.X, p1.X) - pad > bb.Max.X ||
                    Math.Max(p0.Y, p1.Y) + pad < bb.Min.Y || Math.Min(p0.Y, p1.Y) - pad > bb.Max.Y ||
                    Math.Max(p0.Z, p1.Z) + pad < bb.Min.Z || Math.Min(p0.Z, p1.Z) - pad > bb.Max.Z) continue;
                foreach (var s in boxSolids)
                {
                    SolidCurveIntersection r;
                    try { r = s.IntersectWithCurve(m.L, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside }); }
                    catch { continue; }
                    for (int i = 0; i < r.SegmentCount; i++)
                    {
                        var seg = r.GetCurveSegment(i);
                        XYZ a = seg.GetEndPoint(0), b = seg.GetEndPoint(1);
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
                        ra0 = Math.Min(ra0, Math.Min(Dot(a, u), Dot(b, u)) - halfA); ra1 = Math.Max(ra1, Math.Max(Dot(a, u), Dot(b, u)) + halfA);
                        rb0 = Math.Min(rb0, Math.Min(Dot(a, bAx), Dot(b, bAx)) - halfB); rb1 = Math.Max(rb1, Math.Max(Dot(a, bAx), Dot(b, bAx)) + halfB);
                        found = true;
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// Конструкция, в которой стоит бокс (бокс может заходить и в соседнюю конструкцию — выбирается основная):
        /// 1) наибольший объём пересечения тела бокса с конструкцией;
        /// 2) больше всего точек бокса (центр и 8 точек внутри габарита) внутри конструкции;
        /// 3) наибольшее пересечение габаритов (если тела связи не поддаются логическим операциям Revit).
        /// </summary>
        static Target HostOf(List<Target> targets, List<Solid> boxSolids, BoundingBoxXYZ bb, XYZ center, out string how)
        {
            how = "";
            var near = bb == null ? targets.Where(t => Contains(t, center)).ToList()
                : targets.Where(t => !(t.X1 < bb.Min.X || t.X0 > bb.Max.X || t.Y1 < bb.Min.Y || t.Y0 > bb.Max.Y || t.Z1 < bb.Min.Z || t.Z0 > bb.Max.Z)).ToList();
            if (near.Count == 0) { how = "рядом нет ни одной конструкции связей"; return null; }

            Target best = null; double bestVol = 0; int boolErr = 0;
            foreach (var t in near)
            {
                double vol = 0;
                foreach (var bs in boxSolids)
                    foreach (var ts in t.Solids)
                        try
                        {
                            var inter = BooleanOperationsUtils.ExecuteBooleanOperation(bs, ts, BooleanOperationsType.Intersect);
                            if (inter != null) vol += inter.Volume;
                        }
                        catch { boolErr++; }
                if (vol > bestVol + 1e-9) { bestVol = vol; best = t; }
            }
            if (best != null) return best;

            // точки внутри габарита бокса
            if (bb != null)
            {
                var pts = new List<XYZ> { center };
                foreach (double fx in new[] { 0.25, 0.75 })
                    foreach (double fy in new[] { 0.25, 0.75 })
                        foreach (double fz in new[] { 0.25, 0.75 })
                            pts.Add(new XYZ(bb.Min.X + (bb.Max.X - bb.Min.X) * fx, bb.Min.Y + (bb.Max.Y - bb.Min.Y) * fy, bb.Min.Z + (bb.Max.Z - bb.Min.Z) * fz));
                int bestHits = 0;
                foreach (var t in near)
                {
                    int hits = pts.Count(q => Contains(t, q));
                    if (hits > bestHits) { bestHits = hits; best = t; }
                }
                if (best != null) return best;

                // габариты: наибольшее пересечение, не меньше трети объёма габарита бокса
                double bv = (bb.Max.X - bb.Min.X) * (bb.Max.Y - bb.Min.Y) * (bb.Max.Z - bb.Min.Z), bestOv = 0;
                foreach (var t in near)
                {
                    double ov = Math.Max(0, Math.Min(t.X1, bb.Max.X) - Math.Max(t.X0, bb.Min.X)) * Math.Max(0, Math.Min(t.Y1, bb.Max.Y) - Math.Max(t.Y0, bb.Min.Y)) *
                                Math.Max(0, Math.Min(t.Z1, bb.Max.Z) - Math.Max(t.Z0, bb.Min.Z));
                    if (ov > bestOv) { bestOv = ov; best = t; }
                }
                if (best != null && bestOv >= bv / 3) { how = "по габаритам"; return best; }
            }
            string names = string.Join("; ", near.Take(3).Select(t => t.Name));
            how = "рядом конструкций: " + near.Count + " (" + names + "), тела не пересекаются";
            if (boolErr > 0) how += ", ошибок логических операций Revit: " + boolErr;
            if (boxSolids.Count == 0) how += ", у бокса нет тела (только линии или пустоты)";
            return null;
        }

        static bool Contains(Target t, XYZ p)
        {
            if (p.X < t.X0 - 1e-3 || p.X > t.X1 + 1e-3 || p.Y < t.Y0 - 1e-3 || p.Y > t.Y1 + 1e-3 || p.Z < t.Z0 - 1e-3 || p.Z > t.Z1 + 1e-3) return false;
            var line = Line.CreateBound(p - XYZ.BasisZ * U.Mm(1), p + XYZ.BasisZ * U.Mm(1));
            foreach (var s in t.Solids)
                try
                {
                    var r = s.IntersectWithCurve(line, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside });
                    if (r.SegmentCount > 0) return true;
                }
                catch { }
            return false;
        }

        /// <summary>Вершины тел экземпляра (в координатах модели).</summary>
        internal static List<XYZ> Vertices(FamilyInstance fi)
        {
            var pts = new List<XYZ>();
            try
            {
                foreach (var s in Solids(fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine })))
                    foreach (Edge e in s.Edges) pts.AddRange(e.Tessellate());
            }
            catch { }
            if (pts.Count == 0)
            {
                var bb = fi.get_BoundingBox(null);
                if (bb != null) { pts.Add(bb.Min); pts.Add(bb.Max); }
            }
            return pts;
        }

        /// <summary>Размеры бокса по его геометрии в осях X (ширина), Y (глубина), Z (высота) и центр.</summary>
        internal static bool GeoDims(FamilyInstance fi, XYZ X, XYZ Y, out XYZ center, out double W, out double D, out double H)
        {
            center = null; W = D = H = 0;
            var pts = Vertices(fi);
            if (pts.Count < 2) return false;
            double u0 = pts.Min(p => Dot(p, X)), u1 = pts.Max(p => Dot(p, X)), v0 = pts.Min(p => Dot(p, Y)), v1 = pts.Max(p => Dot(p, Y));
            double z0 = pts.Min(p => p.Z), z1 = pts.Max(p => p.Z);
            W = u1 - u0; D = v1 - v0; H = z1 - z0;
            center = X * ((u0 + u1) / 2) + Y * ((v0 + v1) / 2) + XYZ.BasisZ * ((z0 + z1) / 2);
            return W > 1e-6 && D > 1e-6 && H > 1e-6;
        }

        static void SetTag(FamilyInstance fi, string tag)
        {
            try
            {
                var p = fi.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (p == null || p.IsReadOnly) return;
                string cur = p.AsString() ?? "";
                foreach (var t in new[] { TagNew, TagMerged, TagShifted, TagConflict }) cur = cur.Replace(t, "");
                p.Set(tag + " " + cur.Trim());
            }
            catch { }
        }

        public static List<string> CheckBoxes(Document doc, View view, BoxCheckOptions c)
        {
            var log = new List<string>();
            var o = OpeningOptions.Load();

            // боксы
            HashSet<ElementId> ids;
            if (c.Scope == 2)
            {
                ids = new HashSet<ElementId>(c.SelectedIds.Select(x => new ElementId(x))
                    .Where(id => doc.GetElement(id) is FamilyInstance gm && gm.Category != null && gm.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel));
            }
            else if (!string.IsNullOrWhiteSpace(c.Family))
            {
                // выбранное семейство — все его экземпляры (поставленные плагином и вручную)
                ids = new HashSet<ElementId>(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilyInstance))
                    .Cast<FamilyInstance>().Where(fi => fi.Symbol?.FamilyName == c.Family).Select(fi => fi.Id));
            }
            else
            {
                ids = new HashSet<ElementId>(PlacedBoxes(doc));
                if (c.IncludeManual)
                {
                    string fam = (o.Symbol ?? "").Split(new[] { " : " }, StringSplitOptions.None)[0];
                    foreach (var fi in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                        if (fi.Symbol?.FamilyName == fam) ids.Add(fi.Id);
                }
            }
            if (c.Scope == 1 && view != null)
            {
                var inView = new HashSet<ElementId>(new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_GenericModel).ToElementIds());
                ids.IntersectWith(inView);
            }

            var boxes = ids.Select(doc.GetElement).OfType<FamilyInstance>().ToList();
            if (boxes.Count == 0)
            {
                log.Add(string.IsNullOrWhiteSpace(c.Family)
                    ? "Боксов для проверки нет (проверяются боксы плагина; ручные — по галке, того же семейства, что в настройках расстановки)."
                    : $"Экземпляров семейства «{c.Family}» в выбранной области нет.");
                return log;
            }

            // конструкции всех загруженных связей: стены (определить, в чём стоит бокс), перекрытия и фундаменты
            var all = new OpeningOptions
            {
                KrWalls = true, KrFloors = true, KrFound = true, ArWalls = true, ArFloors = true, ArCeilings = false, ArRoofs = false, ArFound = true,
                Pipes = true, Ducts = true, Trays = true, Conduits = true, Insulation = o.Insulation, Scope = 0
            };
            foreach (var li in LinkService.ReadLinks(doc, LinkSettings.Load()).Where(l => l.Loaded))
                foreach (var inst in li.Instances) all.LinkIds.Add(inst.Id.Value);
            var tlog = new List<string>();
            var targets = CollectTargets(doc, all, tlog);
            var walls = c.SlabBoxes ? CollectArWalls(doc, all, c.KrWalls) : new List<AdjWall>();
            var meps = CollectMep(doc, null, all);
            double tol = U.Mm(c.TolMm);

            int slabChecked = 0, slabHit = 0, wallChecked = 0, wallHit = 0, shifted = 0, conflicts = 0, noSize = 0, unknown = 0, forcedCnt = 0;
            var diag = new List<string>();
            using (var tr = new Transaction(doc, "Проверка боксов"))
            {
                tr.Start();
                FailureCleaner.Attach(tr);
                foreach (var fi in boxes)
                {
                    try
                    {
                        var T = fi.GetTotalTransform();
                        XYZ X = new XYZ(T.BasisX.X, T.BasisX.Y, 0).Normalize(), Y = XYZ.BasisZ.CrossProduct(X), Z = XYZ.BasisZ;
                        // центр и размеры — по геометрии бокса (точка вставки семейства может быть не в центре);
                        // параметры размеров — если найдены, иначе размеры тоже по геометрии
                        double W = Len(fi, o.PW), H = Len(fi, o.PH), D = Len(fi, o.PD);
                        XYZ center;
                        if (GeoDims(fi, X, Y, out var gc, out var gw, out var gd, out var gh))
                        {
                            center = gc;
                            if (W <= 0 || H <= 0 || D <= 0) { W = gw; D = gd; H = gh; }
                        }
                        else if (W > 0 && H > 0 && D > 0) center = T.Origin + (o.BottomInsert ? Z * (H / 2) : XYZ.Zero);
                        else { noSize++; continue; }
                        var bb = fi.get_BoundingBox(null);
                        var boxSolids = Solids(fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine })).ToList();
                        var host = HostOf(targets, boxSolids, bb, center, out var how);
                        if (host == null)
                        {
                            unknown++; c.UnknownIds.Add(fi.Id.Value);
                            if (diag.Count < 3) diag.Add($"  • ID {fi.Id.Value}: {how}");
                            continue;
                        }
                        XYZ move = null; bool conflict = false;

                        if (!host.IsWall && c.SlabBoxes)
                        {
                            // бокс в плите: оси плана — X (ширина) и Y (глубина); толщина — высота
                            slabChecked++;
                            double a0 = Dot(center, X) - W / 2, a1 = a0 + W, b0 = Dot(center, Y) - D / 2, b1 = b0 + D;
                            double ra0 = a0, ra1 = a1, rb0 = b0, rb1 = b1;                                 // нет труб внутри — сдвигать нельзя
                            if (bb != null && RawInside(meps, boxSolids, bb, X, Y, out var x0, out var x1, out var y0, out var y1))
                            { ra0 = x0; ra1 = x1; rb0 = y0; rb1 = y1; }
                            double na0 = a0, na1 = a1, nb0 = b0, nb1 = b1;
                            // низ и верх плиты — по самой плите в этой точке (бокс может выступать за её грани)
                            double sBot = center.Z - H / 2, sTop = center.Z + H / 2;
                            if (Through(host, center, XYZ.BasisZ, out var smid, out var sdep)) { sBot = smid.Z - sdep / 2; sTop = smid.Z + sdep / 2; }
                            int res = ShiftFromWalls(walls, center, sBot, sTop, X, Y, ref na0, ref na1, ref nb0, ref nb1, ra0, ra1, rb0, rb1, U.Mm(c.WallGapMm), false, c.ForceShift && c.AutoShift);
                            if (res == 2) forcedCnt++;
                            if (res != 0) slabHit++;
                            if (res > 0 && c.AutoShift) move = X * (na0 - a0) + Y * (nb0 - b0);
                            else if (res != 0) conflict = true;
                        }
                        else if (host.IsWall && c.WallBoxes)
                        {
                            // бокс в стене: объём бокса, продлённый за грани стены на tol, — пересечения с перекрытиями и фундаментами
                            wallChecked++;
                            double bz0 = center.Z - H / 2, bz1 = center.Z + H / 2;
                            XYZ o0 = new XYZ(center.X, center.Y, bz0);
                            double hw = W / 2, hd = D / 2 + tol;
                            var loop = new CurveLoop();
                            XYZ q1 = o0 - X * hw - Y * hd, q2 = o0 + X * hw - Y * hd, q3 = o0 + X * hw + Y * hd, q4 = o0 - X * hw + Y * hd;
                            loop.Append(Line.CreateBound(q1, q2)); loop.Append(Line.CreateBound(q2, q3));
                            loop.Append(Line.CreateBound(q3, q4)); loop.Append(Line.CreateBound(q4, q1));
                            var probe = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, Z, H);
                            double iz0 = double.MaxValue, iz1 = double.MinValue;
                            double px0 = Math.Min(Math.Min(q1.X, q2.X), Math.Min(q3.X, q4.X)), px1 = Math.Max(Math.Max(q1.X, q2.X), Math.Max(q3.X, q4.X));
                            double py0 = Math.Min(Math.Min(q1.Y, q2.Y), Math.Min(q3.Y, q4.Y)), py1 = Math.Max(Math.Max(q1.Y, q2.Y), Math.Max(q3.Y, q4.Y));
                            foreach (var t in targets)
                            {
                                if (t.IsWall || t.X1 < px0 || t.X0 > px1 || t.Y1 < py0 || t.Y0 > py1 || t.Z1 < bz0 || t.Z0 > bz1) continue;
                                foreach (var s in t.Solids)
                                {
                                    Solid inter;
                                    try { inter = BooleanOperationsUtils.ExecuteBooleanOperation(probe, s, BooleanOperationsType.Intersect); } catch { continue; }
                                    if (inter == null || inter.Volume < U.Mm(5) * U.Mm(5) * U.Mm(5)) continue;
                                    foreach (Edge ed in inter.Edges) foreach (var pt in ed.Tessellate()) { iz0 = Math.Min(iz0, pt.Z); iz1 = Math.Max(iz1, pt.Z); }
                                }
                            }
                            if (iz1 > iz0)
                            {
                                wallHit++;
                                // трубы внутри — по высоте (оси стены: X — вдоль, Z — высота)
                                double rz0 = bz0, rz1 = bz1;
                                if (bb != null && RawInside(meps, boxSolids, bb, X, Z, out _, out _, out var z0, out var z1)) { rz0 = z0; rz1 = z1; }
                                double eps = U.Mm(1), best = double.NaN;
                                foreach (var dz in new[] { iz1 - bz0, iz0 - bz1 })         // вверх — над плитой; вниз — под плитой
                                    if (bz0 + dz <= rz0 + eps && bz1 + dz >= rz1 - eps && (double.IsNaN(best) || Math.Abs(dz) < Math.Abs(best))) best = dz;
                                if (double.IsNaN(best) && c.ForceShift && c.AutoShift)
                                {
                                    // трубы выйдут из бокса — всё равно наименьший сдвиг (по настройке)
                                    best = Math.Abs(iz1 - bz0) <= Math.Abs(iz0 - bz1) ? iz1 - bz0 : iz0 - bz1;
                                    forcedCnt++;
                                }
                                if (!double.IsNaN(best) && c.AutoShift) move = Z * best;
                                else conflict = true;
                            }
                        }

                        if (move != null && move.GetLength() > 1e-6)
                        {
                            ElementTransformUtils.MoveElement(doc, fi.Id, move);
                            SetTag(fi, TagShifted);
                            shifted++;
                        }
                        else if (conflict)
                        {
                            SetTag(fi, TagConflict);
                            conflicts++;
                        }
                    }
                    catch { }
                }
                if (c.Colorize) Colorize(doc, view, log);
                tr.Commit();
            }
            log.Insert(0, (c.AutoShift ? "" : "Только проверка, без сдвига. ") + $"Проверено боксов: {boxes.Count}." +
                          (c.SlabBoxes ? $" В перекрытиях: {slabChecked}, попадают на стены АР: {slabHit}." : "") +
                          (c.WallBoxes ? $" В стенах: {wallChecked}, попадают в перекрытия: {wallHit}." : ""));
            log.Insert(1, c.AutoShift
                ? $"Сдвинуто (трубы остались внутри): {shifted}; сдвинуть нельзя — помечены «попадает» (красный): {conflicts}."
                : $"Помечено «попадает» (красный): {conflicts} — сдвиг выключен.");
            if (forcedCnt > 0) log.Add($"Сдвинуто, хотя трубы выходят из бокса (или труб в боксе нет): {forcedCnt}.");
            if (noSize > 0) log.Add($"Без размеров (не найдены параметры «{o.PW}», «{o.PH}», «{o.PD}» из настроек расстановки): {noSize}.");
            if (unknown > 0)
                log.Add($"Не определено, в какой конструкции стоит бокс (не пересекается со стенами, перекрытиями и фундаментами загруженных связей): {unknown} — " +
                        "они выделены.");
            if (unknown > 0)
            {
                log.AddRange(diag);
                log.Add("Найдено конструкций в связях: " + targets.Count + (tlog.Count > 0 ? "\n  " + string.Join("\n  ", tlog) : ""));
            }
            return log;
        }
    }
}
