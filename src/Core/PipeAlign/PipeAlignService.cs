using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    public class AlignOptions
    {
        public double ZoneDiameterMm = 100;   // зона поиска поперёк оси (диаметр)
        public double MaxGapMm = 1500;        // макс. зазор/нахлёст вдоль оси между торцами
        public double TolMm = 1;              // допуск совпадения
        public bool FreeEndsOnly = true;      // только неподключённые торцы
        public bool CheckSystem = true;       // выравнивать только при совпадении системы
        public string SystemParam = InsulationData.ParamAbbrev;
    }

    /// <summary>Пара «торец трубы в модели — торец трубы в связи».</summary>
    public class AlignPair
    {
        public Pipe Host;
        public int End;                  // 0/1 — какой торец трубы основной модели
        public Pipe LinkPipe;
        public XYZ F;                    // торец трубы связи (в координатах основной модели)
        public bool Vertical;
        public double PlanMm, HeightMm, GapMm;   // смещение в плане, по высоте, зазор (+) / нахлёст (−)
        public string HostSys = "", LinkSys = "";
        public double HostDmm, LinkDmm;
        public bool SysOk => string.Equals(HostSys, LinkSys, StringComparison.OrdinalIgnoreCase);
        public bool DiamOk => Math.Abs(HostDmm - LinkDmm) < 0.5;
        public bool Aligned(double tol) => PlanMm <= tol && HeightMm <= tol && Math.Abs(GapMm) <= tol;
    }

    public static class PipeAlignService
    {
        // ------------------------------------------------------------ геометрия

        public static Line LineOf(Pipe p) => (p.Location as LocationCurve)?.Curve as Line;

        static Connector EndConnector(Pipe p, XYZ end)
        {
            Connector best = null; double bd = double.MaxValue;
            foreach (Connector c in p.ConnectorManager.Connectors)
            {
                if (c.ConnectorType != ConnectorType.End) continue;
                double d = c.Origin.DistanceTo(end);
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }

        static double DiameterMm(Pipe p)
        {
            var par = p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            return par != null ? U.ToMm(par.AsDouble()) : 0;
        }

        /// <summary>Разложить вектор от торца E до торца F: вдоль оси, в плане, по высоте.</summary>
        static (double along, XYZ plan, XYZ height) Split(XYZ E, XYZ o, XYZ F, bool vertical)
        {
            XYZ w = F - E;
            double along = w.DotProduct(o);
            XYZ lat = w - o * along;
            if (vertical) return (along, lat, XYZ.Zero);
            XYZ h = new XYZ(0, 0, lat.Z);
            return (along, lat - h, h);
        }

        // ------------------------------------------------------------ анализ

        public static List<AlignPair> Analyze(UIDocument uidoc, RevitLinkInstance link, bool selectedOnly, AlignOptions o, List<string> log)
        {
            Document doc = uidoc.Document;
            Document ld = link.GetLinkDocument();
            if (ld == null) { log.Add("Связь выгружена."); return new List<AlignPair>(); }
            Transform tr = link.GetTotalTransform();

            // трубы основной модели
            IEnumerable<Pipe> hostPipes;
            if (selectedOnly)
                hostPipes = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<Pipe>();
            else
                hostPipes = new FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(typeof(Pipe)).Cast<Pipe>();
            var hosts = hostPipes.Where(p => LineOf(p) != null).ToList();

            // торцы труб связи — в пространственный индекс
            double R = U.Mm(o.ZoneDiameterMm) / 2, gap = U.Mm(o.MaxGapMm);
            double cell = Math.Max(gap, R) + U.Mm(10);
            var index = new Dictionary<(long, long, long), List<(Pipe p, XYZ end, XYZ other, XYZ dir)>>();
            (long, long, long) Key(XYZ p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));
            int linkCount = 0;
            foreach (Pipe q in new FilteredElementCollector(ld).OfClass(typeof(Pipe)).Cast<Pipe>())
            {
                Line l = LineOf(q);
                if (l == null) continue;
                XYZ a = tr.OfPoint(l.GetEndPoint(0)), b = tr.OfPoint(l.GetEndPoint(1));
                XYZ d = (b - a).Normalize();
                foreach (var (e, other) in new[] { (a, b), (b, a) })
                {
                    var k = Key(e);
                    if (!index.TryGetValue(k, out var lst)) index[k] = lst = new List<(Pipe, XYZ, XYZ, XYZ)>();
                    lst.Add((q, e, other, d));
                }
                linkCount++;
            }
            log.Add($"Труб в основной модели (область анализа): {hosts.Count}, в связи: {linkCount}.");

            double cosPar = Math.Cos(3 * Math.PI / 180);
            var pairs = new List<AlignPair>();
            foreach (Pipe p in hosts)
            {
                Line l = LineOf(p);
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                XYZ dir = (p1 - p0).Normalize();
                bool vertical = Math.Abs(dir.Z) > cosPar;
                for (int end = 0; end < 2; end++)
                {
                    XYZ E = end == 0 ? p0 : p1, other = end == 0 ? p1 : p0;
                    if (o.FreeEndsOnly)
                    {
                        var c = EndConnector(p, E);
                        if (c != null && c.IsConnected) continue;
                    }
                    XYZ outward = (E - other).Normalize();

                    (Pipe q, XYZ F, double score)? best = null;
                    var k = Key(E);
                    for (long i = -1; i <= 1; i++)
                        for (long j = -1; j <= 1; j++)
                            for (long m = -1; m <= 1; m++)
                            {
                                if (!index.TryGetValue((k.Item1 + i, k.Item2 + j, k.Item3 + m), out var lst)) continue;
                                foreach (var (q, F, qOther, qd) in lst)
                                {
                                    if (Math.Abs(qd.DotProduct(dir)) < cosPar) continue;          // не параллельны
                                    var (along, plan, height) = Split(E, outward, F, vertical);
                                    double lat = (plan + height).GetLength();
                                    if (lat > R || along > gap || along < -gap) continue;
                                    if ((qOther - E).DotProduct(outward) <= along) continue;      // труба связи должна уходить «наружу»
                                    double score = lat * 10 + Math.Abs(along);
                                    if (best == null || score < best.Value.score) best = (q, F, score);
                                }
                            }
                    if (best == null) continue;

                    var (al, pl, he) = Split(E, outward, best.Value.F, vertical);
                    pairs.Add(new AlignPair
                    {
                        Host = p, End = end, LinkPipe = best.Value.q, F = best.Value.F, Vertical = vertical,
                        PlanMm = U.ToMm(pl.GetLength()), HeightMm = U.ToMm(he.GetLength()), GapMm = U.ToMm(al),
                        HostSys = RiserModel.SystemOf(p, o.SystemParam), LinkSys = RiserModel.SystemOf(best.Value.q, o.SystemParam),
                        HostDmm = DiameterMm(p), LinkDmm = DiameterMm(best.Value.q)
                    });
                }
            }
            return pairs;
        }

        // ------------------------------------------------------------ выравнивание

        /// <summary>Прямой участок: соосные трубы, соединённые напрямую или через муфты, тройники, арматуру.</summary>
        public static List<ElementId> StraightRun(Document doc, Pipe start, int limit = 300)
        {
            Line l0 = LineOf(start);
            XYZ a0 = l0.GetEndPoint(0), dir = (l0.GetEndPoint(1) - a0).Normalize();
            double tol = U.Mm(10), cosPar = Math.Cos(2 * Math.PI / 180);
            bool OnAxis(XYZ p) { XYZ w = p - a0; return (w - dir * w.DotProduct(dir)).GetLength() <= tol; }
            bool Collinear(Pipe q)
            {
                Line l = LineOf(q);
                if (l == null) return false;
                XYZ d = (l.GetEndPoint(1) - l.GetEndPoint(0)).Normalize();
                return Math.Abs(d.DotProduct(dir)) >= cosPar && OnAxis(l.GetEndPoint(0)) && OnAxis(l.GetEndPoint(1));
            }
            IEnumerable<Element> Neighbors(Element e)
            {
                ConnectorSet cs = null;
                try { cs = e is MEPCurve mc ? mc.ConnectorManager.Connectors : (e as FamilyInstance)?.MEPModel?.ConnectorManager?.Connectors; } catch { }
                if (cs == null) yield break;
                foreach (Connector c in cs)
                    if (c.IsConnected)
                        foreach (Connector r in c.AllRefs)
                            if (r.ConnectorType != ConnectorType.Logical && r.Owner != null && r.Owner.Id != e.Id)
                                yield return r.Owner;
            }

            var run = new HashSet<ElementId> { start.Id };
            var queue = new Queue<Element>();
            queue.Enqueue(start);
            while (queue.Count > 0 && run.Count < limit)
            {
                var cur = queue.Dequeue();
                foreach (var n in Neighbors(cur))
                {
                    if (run.Contains(n.Id)) continue;
                    if (n is Pipe q) { if (Collinear(q)) { run.Add(q.Id); queue.Enqueue(q); } }
                    else if (n is FamilyInstance fi && Neighbors(fi).OfType<Pipe>().Any(x => x.Id != cur.Id && !run.Contains(x.Id) && Collinear(x)))
                    {
                        run.Add(fi.Id); queue.Enqueue(fi);   // муфта/тройник/кран на оси — участок продолжается
                    }
                }
            }
            return run.ToList();
        }

        public static List<string> Align(Document doc, List<AlignPair> pairs, bool plan, bool height, bool closeGap,
                                         bool wholeRun, AlignOptions o)
        {
            var log = new List<string>();
            int moved = 0, stretched = 0, skipped = 0, failed = 0;
            var checkedNetworks = new List<ConnectorTopologySnapshot>();
            using (var group = new TransactionGroup(doc, "Выравнивание труб по связи"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Не удалось начать операцию выравнивания.");
                using (var t = new Transaction(doc, "Выравнивание труб по связи"))
                {
                    if (t.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Не удалось начать выравнивание.");
                    var guard = ModelEditSafety.Attach(t);

                    foreach (var pr in pairs)
                    {
                        string name = $"ID {pr.Host.Id.Value} ({pr.HostSys}, Ø{pr.HostDmm:0})";
                        if (o.CheckSystem && !pr.SysOk) { skipped++; log.Add($"{name}: система «{pr.HostSys}» ≠ «{pr.LinkSys}» в связи — пропущено."); continue; }
                        ConnectorTopologySnapshot topology = null;
                        try
                        {
                            var pairLog = new List<string>();
                            int pairMoved = 0, pairStretched = 0;
                            using (var pair = new SubTransaction(doc))
                            {
                                if (pair.Start() != TransactionStatus.Started)
                                    throw new InvalidOperationException("Не удалось начать выравнивание участка.");
                                // текущее положение (после предыдущих перемещений)
                                Line l = LineOf(pr.Host);
                                XYZ E = l.GetEndPoint(pr.End), other = l.GetEndPoint(1 - pr.End);
                                XYZ outward = (E - other).Normalize();
                                var (along, pv, hv) = Split(E, outward, pr.F, pr.Vertical);

                                XYZ move = XYZ.Zero;
                                if (plan) move += pv;
                                if (height && !pr.Vertical) move += hv;
                                if (move.GetLength() > U.Mm(o.TolMm) / 2)
                                {
                                    var ids = wholeRun ? StraightRun(doc, pr.Host) : new List<ElementId> { pr.Host.Id };
                                    topology = ConnectorTopologySnapshot.Capture(doc, ids);
                                    ElementTransformUtils.MoveElements(doc, ids, move);
                                    doc.Regenerate();
                                    pairMoved++;
                                    pairLog.Add($"{name}: сдвинуто на {U.ToMm(move.GetLength()):0.#} мм" + (wholeRun && ids.Count > 1 ? $" (участок из {ids.Count} эл.)" : "") + ".");
                                }

                                if (closeGap)
                                {
                                    l = LineOf(pr.Host);
                                    E = l.GetEndPoint(pr.End); other = l.GetEndPoint(1 - pr.End);
                                    outward = (E - other).Normalize();
                                    along = (pr.F - E).DotProduct(outward);
                                    if (Math.Abs(along) > U.Mm(o.TolMm) / 2)
                                    {
                                        var c = EndConnector(pr.Host, E);
                                        if (c != null && c.IsConnected) { pairLog.Add($"{name}: торец подключён — длину не меняю."); }
                                        else
                                        {
                                            XYZ newE = E + outward * along;
                                            if (newE.DistanceTo(other) < U.Mm(20)) { pairLog.Add($"{name}: труба стала бы короче 20 мм — пропущено."); }
                                            else
                                            {
                                                if (topology == null) topology = ConnectorTopologySnapshot.Capture(doc, new[] { pr.Host.Id });
                                                ((LocationCurve)pr.Host.Location).Curve = pr.End == 0 ? Line.CreateBound(newE, other) : Line.CreateBound(other, newE);
                                                pairStretched++;
                                                pairLog.Add($"{name}: {(along > 0 ? "удлинено" : "укорочено")} на {Math.Abs(U.ToMm(along)):0.#} мм.");
                                            }
                                        }
                                    }
                                }
                                if (topology != null)
                                {
                                    doc.Regenerate();
                                    topology.Verify(doc);
                                }
                                if (pair.Commit() != TransactionStatus.Committed)
                                    throw new InvalidOperationException("Revit не подтвердил выравнивание участка.");
                            }
                            if (topology != null) checkedNetworks.Add(topology);
                            moved += pairMoved;
                            stretched += pairStretched;
                            log.AddRange(pairLog);
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            // If the item failed, its subtransaction must have restored the network.
                            // Failure to confirm rollback aborts the whole operation.
                            if (topology != null)
                            {
                                topology.Verify(doc);
                                checkedNetworks.Add(topology);
                            }
                            failed++;
                            log.Add($"{name}: выравнивание участка отменено — {ex.Message}");
                        }
                    }
                    if (t.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit отменил выравнивание. " + guard.Reason);
                }
                foreach (var topology in checkedNetworks) topology.Verify(doc);
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit не подтвердил выравнивание.");
            }
            log.Add($"Готово: сдвинуто {moved}, изменена длина {stretched}, пропущено {skipped}, ошибок {failed}.");
            return log;
        }
    }
}
