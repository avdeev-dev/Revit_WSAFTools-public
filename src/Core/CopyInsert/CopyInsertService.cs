using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace VKiPT.Utilities
{
    public class CiOptions
    {
        public bool SetSystemType = true;
        public List<string> CopyParams = new List<string> { "SMNX_Имя системы" };
    }

    /// <summary>Уровень для копирования по стояку: из этой модели или из связи (отметка — в координатах этой модели).</summary>
    public class CiLevel
    {
        public string Name;
        public double Z;
    }

    /// <summary>Копируемый узел: элементы, пара свободных соосных коннекторов и внутренние соединения.</summary>
    public class CiGroup
    {
        public List<ElementId> Ids = new List<ElementId>();
        public XYZ P1, P2;                                   // свободные соосные коннекторы (врезка)
        public List<XYZ> InternalJoints = new List<XYZ>();   // точки соединений внутри узла
        public XYZ Axis => (P2 - P1).Normalize();
        public XYZ Mid => (P1 + P2) / 2;
        public double Length => P1.DistanceTo(P2);
    }

    public static class CopyInsertService
    {
        static readonly double Tol = UnitUtils.ConvertToInternalUnits(2, UnitTypeId.Millimeters);

        public static IEnumerable<Connector> Conns(Element e)
        {
            ConnectorSet set = null;
            try
            {
                if (e is MEPCurve mc) set = mc.ConnectorManager?.Connectors;
                else if (e is FamilyInstance fi) set = fi.MEPModel?.ConnectorManager?.Connectors;
            }
            catch { }
            if (set == null) yield break;
            foreach (Connector c in set)
                if (c.ConnectorType == ConnectorType.End) yield return c;
        }

        static IEnumerable<Connector> Physical(Connector c)
        {
            if (!c.IsConnected) yield break;
            foreach (Connector r in c.AllRefs)
                if (r.ConnectorType != ConnectorType.Logical && r.Owner != null && r.Owner.Id != c.Owner.Id) yield return r;
        }

        // ------------------------------------------------------------ анализ узла

        public static CiGroup Analyze(Document doc, ICollection<ElementId> ids, out string error)
        {
            error = null;
            var set = new HashSet<ElementId>(ids);
            var g = new CiGroup { Ids = ids.ToList() };
            var free = new List<Connector>();
            foreach (var id in ids)
                foreach (var c in Conns(doc.GetElement(id)))
                {
                    var inside = Physical(c).Where(r => set.Contains(r.Owner.Id)).ToList();
                    if (inside.Count == 0) free.Add(c);
                    else if (!g.InternalJoints.Any(p => p.DistanceTo(c.Origin) < Tol)) g.InternalJoints.Add(c.Origin);
                }

            // пара свободных коннекторов: противоположные направления, на одной оси; самая длинная пара
            Connector b1 = null, b2 = null; double best = 0;
            for (int i = 0; i < free.Count; i++)
                for (int j = i + 1; j < free.Count; j++)
                {
                    XYZ d1, d2;
                    try { d1 = free[i].CoordinateSystem.BasisZ; d2 = free[j].CoordinateSystem.BasisZ; } catch { continue; }
                    if (d1.DotProduct(d2) > -0.99) continue;
                    XYZ v = free[j].Origin - free[i].Origin;
                    double len = v.GetLength();
                    if (len < Tol) continue;
                    if (v.Normalize().CrossProduct(d1).GetLength() > 0.02) continue;     // не на одной оси
                    if (len > best) { best = len; b1 = free[i]; b2 = free[j]; }
                }
            if (b1 == null)
            {
                error = free.Count == 0
                    ? "У выбранных элементов нет свободных коннекторов."
                    : "Не найдена пара свободных соосных коннекторов (вход и выход на одной оси) — узел нечем врезать в трубу.";
                return null;
            }
            g.P1 = b1.Origin;
            g.P2 = b2.Origin;
            return g;
        }

        // ------------------------------------------------------------ врезка

        static Connector FreeAt(Document doc, IEnumerable<ElementId> ids, XYZ p) =>
            ids.Select(doc.GetElement).Where(e => e != null).SelectMany(Conns)
               .Where(c => !c.IsConnected && c.Origin.DistanceTo(p) < Tol).FirstOrDefault();

        static Connector EndAt(Pipe p, XYZ pt) =>
            Conns(p).OrderBy(c => c.Origin.DistanceTo(pt)).FirstOrDefault(c => c.Origin.DistanceTo(pt) < Tol * 5);

        static Line LineOf(Pipe p) => (p.Location as LocationCurve)?.Curve as Line;

        static bool OnSegment(Pipe p, XYZ pt)
        {
            var l = LineOf(p);
            if (l == null) return false;
            XYZ a = l.GetEndPoint(0), d = l.Direction;
            double t = (pt - a).DotProduct(d);
            return t > -Tol && t < l.Length + Tol && (pt - (a + d * t)).GetLength() < Tol * 5;
        }

        /// <summary>
        /// Копирует узел и врезает его в трубу в точке point (на оси трубы). Отдельная транзакция:
        /// при неудаче — откат и причина.
        /// </summary>
        public static string InsertAt(Document doc, CiGroup g, Pipe pipe, XYZ point, CiOptions o)
        {
            Line pl = LineOf(pipe);
            if (pl == null) return "у трубы нет прямой оси";
            XYZ A = pl.GetEndPoint(0), d = pl.Direction;
            point = A + d * (point - A).DotProduct(d);        // на ось трубы

            using (var t = new Transaction(doc, "Копировать с присоединением"))
            {
                t.Start();
                var fh = new PlanRegionTiles.FailureHandler();
                var fo = t.GetFailureHandlingOptions();
                fo.SetFailuresPreprocessor(fh);
                fo.SetClearAfterRollback(true);
                t.SetFailureHandlingOptions(fo);
                try
                {
                    // 1. Копия узла: перенос центра врезки в точку, поворот оси узла по оси трубы
                    XYZ move = point - g.Mid;
                    var newIds = ElementTransformUtils.CopyElements(doc, g.Ids, move).ToList();
                    Transform m = Transform.CreateTranslation(move);
                    XYZ a = g.Axis;
                    double dot = a.DotProduct(d);
                    if (Math.Abs(dot) < 0.9999)
                    {
                        XYZ n = a.CrossProduct(d).Normalize();
                        double ang = Math.Acos(Math.Max(-1, Math.Min(1, dot)));
                        ElementTransformUtils.RotateElements(doc, newIds, Line.CreateBound(point, point + n), ang);
                        m = Transform.CreateRotationAtPoint(n, ang, point).Multiply(m);
                    }
                    doc.Regenerate();

                    // 2. Внутренние соединения узла — восстановить, если копирование их потеряло
                    foreach (var j in g.InternalJoints)
                    {
                        XYZ q = m.OfPoint(j);
                        var cs = newIds.Select(doc.GetElement).Where(e => e != null).SelectMany(Conns)
                            .Where(c => !c.IsConnected && c.Origin.DistanceTo(q) < Tol).ToList();
                        if (cs.Count >= 2 && cs[0].Owner.Id != cs[1].Owner.Id) cs[0].ConnectTo(cs[1]);
                    }

                    // 3. Точки врезки по порядку вдоль трубы
                    XYZ q1 = m.OfPoint(g.P1), q2 = m.OfPoint(g.P2);
                    if ((q1 - A).DotProduct(d) > (q2 - A).DotProduct(d)) { var tmp = q1; q1 = q2; q2 = tmp; }
                    double t1 = (q1 - A).DotProduct(d), t2 = (q2 - A).DotProduct(d), minLen = UnitUtils.ConvertToInternalUnits(20, UnitTypeId.Millimeters);
                    if (t1 < minLen || t2 > pl.Length - minLen)
                    {
                        t.RollBack();
                        return "участок трубы короче узла (или точка у самого конца трубы)";
                    }

                    // 4. Тип системы и параметры — как у трубы
                    ApplySystem(doc, newIds, pipe, o);

                    // 5. Разрез трубы в начале узла, второй кусок — укоротить до конца узла
                    ElementId nid = PlumbingUtils.BreakCurve(doc, pipe.Id, q1);
                    doc.Regenerate();
                    var p2 = doc.GetElement(nid) as Pipe;
                    Pipe pB = OnSegment(pipe, (q1 + q2) / 2) || OnSegment(pipe, q2) ? pipe : p2;
                    Pipe pA = pB == pipe ? p2 : pipe;
                    if (pA == null || pB == null) { t.RollBack(); return "не удалось разрезать трубу"; }

                    var ca = EndAt(pA, q1); var cb = EndAt(pB, q1);
                    if (ca != null && cb != null && ca.IsConnected)
                        foreach (var r in Physical(ca).ToList()) if (r.Owner.Id == pB.Id) ca.DisconnectFrom(r);

                    var lc = (LocationCurve)pB.Location;
                    var lb = (Line)lc.Curve;
                    XYZ far = lb.GetEndPoint(0).DistanceTo(q1) < lb.GetEndPoint(1).DistanceTo(q1) ? lb.GetEndPoint(1) : lb.GetEndPoint(0);
                    lc.Curve = Line.CreateBound(q2, far);
                    doc.Regenerate();

                    // 6. Подключение концов трубы к узлу
                    Connector ga = FreeAt(doc, newIds, q1), gb = FreeAt(doc, newIds, q2);
                    ca = EndAt(pA, q1); cb = EndAt(pB, q2);
                    if (ga == null || gb == null || ca == null || cb == null) { t.RollBack(); return "не найдены коннекторы для соединения"; }
                    string sizeNote = "";
                    try
                    {
                        if (Math.Abs(ga.Radius - ca.Radius) > Tol / 4 || Math.Abs(gb.Radius - cb.Radius) > Tol / 4)
                            sizeNote = " (диаметр узла отличается от трубы)";
                    }
                    catch { }
                    ca.ConnectTo(ga);
                    cb.ConnectTo(gb);
                    doc.Regenerate();
                    ApplySystem(doc, newIds, pA, o);    // после подключения — ещё раз (система уже назначена)

                    if (t.Commit() != TransactionStatus.Committed || fh.HadError) return "Revit отклонил соединение" + sizeNote;
                    return "OK" + sizeNote;
                }
                catch (Exception ex)
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                    return ex.Message;
                }
            }
        }

        static void ApplySystem(Document doc, List<ElementId> ids, Pipe pipe, CiOptions o)
        {
            if (o.SetSystemType)
            {
                var st = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId();
                if (st != null && st != ElementId.InvalidElementId)
                    foreach (var id in ids)
                    {
                        var p = doc.GetElement(id)?.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                        try { if (p != null && !p.IsReadOnly && p.AsElementId() != st) p.Set(st); } catch { }
                    }
            }
            foreach (var name in o.CopyParams.Where(n => !string.IsNullOrWhiteSpace(n)))
            {
                var src = pipe.LookupParameter(name.Trim());
                if (src == null || !src.HasValue) continue;
                foreach (var id in ids)
                {
                    var dst = doc.GetElement(id)?.LookupParameter(name.Trim());
                    if (dst == null || dst.IsReadOnly || dst.StorageType != src.StorageType) continue;
                    try
                    {
                        switch (src.StorageType)
                        {
                            case StorageType.String: dst.Set(src.AsString() ?? ""); break;
                            case StorageType.Double: dst.Set(src.AsDouble()); break;
                            case StorageType.Integer: dst.Set(src.AsInteger()); break;
                            case StorageType.ElementId: dst.Set(src.AsElementId()); break;
                        }
                    }
                    catch { }
                }
            }
        }

        // ------------------------------------------------------------ по стояку на уровнях

        /// <summary>Уровни модели (li == null) или связи — с отметками в координатах этой модели.</summary>
        public static List<CiLevel> LevelsOf(Document doc, RevitLinkInstance li)
        {
            if (li == null)
                return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                    .Select(l => new CiLevel { Name = l.Name, Z = l.ProjectElevation }).ToList();
            var ld = li.GetLinkDocument();
            if (ld == null) return new List<CiLevel>();
            var tr = li.GetTotalTransform();
            return new FilteredElementCollector(ld).OfClass(typeof(Level)).Cast<Level>()
                .Select(l => new CiLevel { Name = l.Name, Z = tr.OfPoint(new XYZ(0, 0, l.ProjectElevation)).Z }).ToList();
        }

        public static List<string> CopyToLevels(Document doc, CiGroup g, List<CiLevel> levels, List<CiLevel> source, CiOptions o, IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            var log = new List<string>();
            var all = source.OrderBy(l => l.Z).ToList();
            double nodeZ = Math.Min(g.P1.Z, g.P2.Z);
            CiLevel refLevel = all.LastOrDefault(l => l.Z <= nodeZ + Tol) ?? all.FirstOrDefault();
            if (refLevel == null) { log.Add("Нет уровней."); return log; }
            log.Add($"Исходный уровень узла: «{refLevel.Name}», смещение от уровня {UnitUtils.ConvertFromInternalUnits(nodeZ - refLevel.Z, UnitTypeId.Millimeters):0} мм.");

            // по порядку отметок; трубы ищутся заново на каждом уровне — после врезки стояк разрезан, и нужный участок может быть новой трубой
            var order = levels.OrderBy(l => l.Z).ToList();
            pr.Phase("Копирование по стояку…", order.Count);
            int n = 0;
            foreach (var lvl in order)
            {
                pr.Report(++n);
                if (Math.Abs(lvl.Z - refLevel.Z) < Tol && lvl.Name == refLevel.Name) continue;
                double dz = lvl.Z - refLevel.Z;
                XYZ q1 = g.P1 + new XYZ(0, 0, dz), q2 = g.P2 + new XYZ(0, 0, dz);
                XYZ mid = (q1 + q2) / 2;
                var box = new Outline(new XYZ(Math.Min(q1.X, q2.X) - Tol * 5, Math.Min(q1.Y, q2.Y) - Tol * 5, Math.Min(q1.Z, q2.Z) - Tol * 5),
                                      new XYZ(Math.Max(q1.X, q2.X) + Tol * 5, Math.Max(q1.Y, q2.Y) + Tol * 5, Math.Max(q1.Z, q2.Z) + Tol * 5));
                var pipes = new FilteredElementCollector(doc).OfClass(typeof(Pipe)).WherePasses(new BoundingBoxIntersectsFilter(box))
                    .Cast<Pipe>().Where(p => LineOf(p) != null).ToList();
                // труба стояка, проходящая через обе точки врезки
                var pipe = pipes.FirstOrDefault(p => OnSegment(p, q1) && OnSegment(p, q2) && OnSegment(p, mid) &&
                                                     Math.Abs(LineOf(p).Direction.DotProduct(g.Axis)) > 0.999);
                if (pipe == null) { log.Add($"«{lvl.Name}»: на этой высоте нет трубы стояка, проходящей через всё место врезки."); continue; }
                string r = InsertAt(doc, g, pipe, mid, o);
                log.Add($"«{lvl.Name}»: {(r.StartsWith("OK") ? "врезано" + r.Substring(2) : r)}.");
            }
            return log;
        }
    }
}
