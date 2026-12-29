using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace VKiPT.Utilities
{
    public class OffsetCopyOptions
    {
        public double OffsetMm = 150;
        public int Copies = 1;
        public bool SameSystem = true;
        public string SystemName = "";      // тип системы копий (если не «такая же»)
        public bool CopyInsulation = true;
        public bool AllowAccessoryBypass;      // only with explicit per-operation approval
    }

    /// <summary>
    /// Параллельная копия трассы труб со смещением: каждая труба сдвигается перпендикулярно своей оси (в плане), углы и тройники —
    /// пересечения сдвинутых осей (расстояние до исходной трассы одинаково на всех участках); новые трубы соединяются отводами,
    /// тройниками, крестовинами, переходами. Стыки определяются по соединениям труб (через фитинги и арматуру).
    /// </summary>
    public static class OffsetCopyService
    {
        sealed class Node
        {
            public string Key;
            public List<Edge> Edges = new List<Edge>();
            public int Cluster;             // стыки, связанные вертикальными трубами, — одна точка в плане
            public bool ViaAccessory;
        }

        sealed class Edge
        {
            public Pipe P;
            public Node A, B;
            public XYZ EA, EB;              // концы трубы у стыков A и B
            public bool Vertical;
            public XYZ Dir, N;              // направление «хода» (от A к B) в плане и левая нормаль
            public int Comp;
        }

        static XYZ Flat(XYZ p) => new XYZ(p.X, p.Y, 0);
        static double Cross(XYZ a, XYZ b) => a.X * b.Y - a.Y * b.X;
        static double Dot2(XYZ a, XYZ b) => a.X * b.X + a.Y * b.Y;

        /// <summary>Ключ стыка у конца трубы: фитинг/арматура, к которым она подключена; труба встык; иначе — свободный конец.</summary>
        static string NodeKey(Pipe p, Connector c, int end, out bool accessory)
        {
            accessory = false;
            if (c.IsConnected)
                foreach (Connector r in c.AllRefs)
                {
                    if (!ConnectorTopologySnapshot.Physical(r) || r.Owner == null || r.Owner.Id == p.Id || !c.IsConnectedTo(r)) continue;
                    if (r.Owner is FamilyInstance fi)
                    {
                        accessory = fi.Category == null || fi.Category.Id.Value != (long)BuiltInCategory.OST_PipeFitting;
                        return "F" + fi.Id.Value;
                    }
                    // Distinct coincident but unrelated direct joints must never be merged.
                    if (r.Owner is Pipe)
                        return p.Id.Value < r.Owner.Id.Value
                            ? $"X{p.Id.Value}:{c.Id}/{r.Owner.Id.Value}:{r.Id}"
                            : $"X{r.Owner.Id.Value}:{r.Id}/{p.Id.Value}:{c.Id}";
                }
            return "E" + p.Id.Value + "_" + end;
        }

        static Connector Nearest(Pipe p, XYZ pt)
        {
            Connector best = null; double d = double.MaxValue;
            foreach (Connector c in p.ConnectorManager.Connectors)
            {
                if (c.ConnectorType != ConnectorType.End) continue;
                double x = c.Origin.DistanceTo(pt);
                if (x < d) { d = x; best = c; }
            }
            return best;
        }

        static Connector FindPort(Document doc, (ElementId pipe, int port) address)
        {
            if (!(doc.GetElement(address.pipe) is Pipe pipe))
                throw new InvalidOperationException("Новая труба не найдена: " + address.pipe.Value);
            foreach (Connector connector in pipe.ConnectorManager.Connectors)
                if (connector.ConnectorType == ConnectorType.End && connector.Id == address.port) return connector;
            throw new InvalidOperationException("Соединитель новой трубы не найден: " + address.pipe.Value);
        }

        static List<Connector> PhysicalPeers(Connector connector)
        {
            var peers = new List<Connector>();
            if (!connector.IsConnected) return peers;
            foreach (Connector other in connector.AllRefs)
                if (ConnectorTopologySnapshot.Physical(other) && other.Owner != null &&
                    other.Owner.Id != connector.Owner.Id && !(other.Owner is MEPSystem) && connector.IsConnectedTo(other))
                    peers.Add(other);
            return peers;
        }

        static void VerifyCopies(Document doc, List<ElementId> pipes,
            List<List<(ElementId pipe, int port)>> joints, HashSet<(ElementId pipe, int port)> required)
        {
            foreach (var id in pipes)
            {
                if (!(doc.GetElement(id) is Pipe pipe))
                    throw new InvalidOperationException("Копирование отменено: отсутствует созданная труба.");
                foreach (Connector connector in pipe.ConnectorManager.Connectors)
                    if (connector.ConnectorType == ConnectorType.End &&
                        !required.Contains((id, connector.Id)) && PhysicalPeers(connector).Count > 0)
                        throw new InvalidOperationException("Копирование отменено: свободный конец новой трубы неожиданно подключён.");
            }
            foreach (var joint in joints)
            {
                var links = joint.Select(address => PhysicalPeers(FindPort(doc, address))).ToList();
                if (links.Any(link => link.Count != 1))
                    throw new InvalidOperationException("Копирование отменено: соединение нового стыка не подтверждено.");
                // A direct joint is valid only between the two specific expected ends.
                if (joint.Count == 2 && links[0][0].Owner.Id == joint[1].pipe && links[0][0].Id == joint[1].port &&
                    links[1][0].Owner.Id == joint[0].pipe && links[1][0].Id == joint[0].port) continue;
                // Otherwise all ends must be attached to a single pipe fitting, with no external branch.
                var fitting = links[0][0].Owner as FamilyInstance;
                if (fitting?.Category == null || fitting.Category.Id.Value != (long)BuiltInCategory.OST_PipeFitting ||
                    links.Any(link => link[0].Owner.Id != fitting.Id))
                    throw new InvalidOperationException("Копирование отменено: новый стык соединён неверно.");
                var actual = new HashSet<(ElementId pipe, int port)>();
                foreach (Connector connector in fitting.MEPModel.ConnectorManager.Connectors)
                    if (ConnectorTopologySnapshot.Physical(connector))
                        foreach (var other in PhysicalPeers(connector))
                            actual.Add((other.Owner.Id, other.Id));
                if (!actual.SetEquals(joint))
                    throw new InvalidOperationException("Копирование отменено: лишнее или отсутствующее соединение фитинга.");
            }
        }

        public static List<string> Run(Document doc, List<Pipe> pipes, XYZ click, OffsetCopyOptions o, out List<ElementId> createdIds)
        {
            var log = new List<string>();
            createdIds = new List<ElementId>();
            double dist = U.Mm(o.OffsetMm);

            // ---- 1. граф: стыки и трубы
            var nodes = new Dictionary<string, Node>();
            var edges = new List<Edge>();
            Node GetNode(string key, bool acc)
            {
                if (!nodes.TryGetValue(key, out var n)) nodes[key] = n = new Node { Key = key, Cluster = nodes.Count };
                if (acc) n.ViaAccessory = true;
                return n;
            }
            foreach (var p in pipes)
            {
                if (!((p.Location as LocationCurve)?.Curve is Line l)) continue;
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                var c0 = Nearest(p, p0); var c1 = Nearest(p, p1);
                if (c0 == null || c1 == null || c0.Id == c1.Id) continue;
                var e = new Edge { P = p, EA = p0, EB = p1, Vertical = Flat(p1 - p0).GetLength() < U.Mm(5) };
                e.A = GetNode(NodeKey(p, c0, 0, out bool a0), a0);
                e.B = GetNode(NodeKey(p, c1, 1, out bool a1), a1);
                e.A.Edges.Add(e); e.B.Edges.Add(e);
                edges.Add(e);
            }
            if (edges.Count == 0) { log.Add("Среди выделенного нет прямых труб."); return log; }
            if (edges.Count != pipes.Count)
            {
                log.Add("Не удалось определить прямые участки или соединители всех выбранных труб. Копирование отменено.");
                return log;
            }

            // стыки, связанные вертикальными трубами, — одна точка в плане
            bool merged = true;
            while (merged)
            {
                merged = false;
                foreach (var e in edges.Where(x => x.Vertical))
                    if (e.A.Cluster != e.B.Cluster)
                    {
                        int from = e.B.Cluster, to = e.A.Cluster;
                        foreach (var n in nodes.Values) if (n.Cluster == from) n.Cluster = to;
                        merged = true;
                    }
            }

            // ---- 2. направление «хода»: обход от свободного конца самого длинного прямого участка
            double StraightRun(Node start)
            {
                double len = 0; var e = start.Edges[0]; var n = start; var seen = new HashSet<Edge>();
                while (e != null && seen.Add(e))
                {
                    len += e.EA.DistanceTo(e.EB);
                    var next = e.A == n ? e.B : e.A;
                    XYZ d = Flat((e.A == n ? e.EB - e.EA : e.EA - e.EB));
                    Edge cont = null;
                    if (d.GetLength() > 1e-6)
                        foreach (var x in next.Edges)
                        {
                            if (x == e || x.Vertical) continue;
                            XYZ dx = Flat(x.A == next ? x.EB - x.EA : x.EA - x.EB);
                            if (dx.GetLength() > 1e-6 && Math.Abs(Cross(d.Normalize(), dx.Normalize())) < 0.02 && Dot2(d, dx) > 0) { cont = x; break; }
                        }
                    n = next; e = cont;
                }
                return len;
            }
            var visited = new HashSet<Node>();
            int comp = 0;
            foreach (var start in nodes.Values.OrderByDescending(n => n.Edges.Count == 1 ? StraightRun(n) : -1).ToList())
            {
                if (visited.Contains(start)) continue;
                var queue = new Queue<Node>();
                queue.Enqueue(start); visited.Add(start);
                var done = new HashSet<Edge>();
                while (queue.Count > 0)
                {
                    var n = queue.Dequeue();
                    foreach (var e in n.Edges)
                    {
                        if (!done.Add(e)) continue;
                        if (e.A != n) { var tn = e.A; e.A = e.B; e.B = tn; var tp = e.EA; e.EA = e.EB; e.EB = tp; }
                        e.Comp = comp;
                        if (!e.Vertical) { e.Dir = Flat(e.EB - e.EA).Normalize(); e.N = XYZ.BasisZ.CrossProduct(e.Dir); }
                        if (visited.Add(e.B)) queue.Enqueue(e.B);
                    }
                }
                comp++;
            }

            // ---- 3. сторона: каждая группа труб — в сторону щелчка
            var sign = new Dictionary<int, double>();
            XYZ ck = Flat(click);
            foreach (var g in edges.Where(e => !e.Vertical).GroupBy(e => e.Comp))
            {
                Edge best = null; double bd = double.MaxValue; XYZ bq = null;
                foreach (var e in g)
                {
                    XYZ a = Flat(e.EA), b = Flat(e.EB);
                    double t = Math.Max(0, Math.Min(1, Dot2(ck - a, b - a) / Math.Max(1e-9, Dot2(b - a, b - a))));
                    XYZ q = a + (b - a) * t;
                    double dd = q.DistanceTo(ck);
                    if (dd < bd) { bd = dd; best = e; bq = q; }
                }
                sign[g.Key] = Dot2(ck - bq, best.N) >= 0 ? 1 : -1;
            }
            int noSide = edges.Select(e => e.Comp).Distinct().Count(c => !sign.ContainsKey(c));
            if (noSide > 0)
            {
                log.Add($"Групп только из вертикальных труб: {noSide}. Сторона не определяется, копирование отменено.");
                return log;
            }

            // система и изоляция
            ElementId sysOverride = ElementId.InvalidElementId;
            if (!o.SameSystem)
            {
                var st = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>().FirstOrDefault(s => s.Name == o.SystemName);
                if (st == null) { log.Add("Не найден выбранный тип системы."); return log; }
                sysOverride = st.Id;
            }

            int pipesMade = 0, fittings = 0, failedFit = 0, collapsed = 0, accessories = nodes.Values.Count(n => n.ViaAccessory && n.Edges.Count >= 2);
            if (accessories > 0 && !o.AllowAccessoryBypass)
            {
                log.Add($"В трассе есть арматура ({accessories} мест), которую команда не умеет копировать. Копирование отменено; разрешите обход арматуры явно, если он необходим.");
                return log;
            }
            var sourceTopology = ConnectorTopologySnapshot.Capture(doc, pipes.Select(p => p.Id));
            var expectedJoints = new List<List<(ElementId pipe, int port)>>();
            var expectedPorts = new HashSet<(ElementId pipe, int port)>();
            var expectedPipes = new List<ElementId>();
            using (var group = new TransactionGroup(doc, "Копировать со смещением"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Не удалось начать копирование.");
                using (var tr = new Transaction(doc, "Копировать со смещением"))
                {
                    if (tr.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Не удалось начать транзакцию копирования.");
                    var guard = ModelEditSafety.Attach(tr);
                    for (int k = 1; k <= Math.Max(1, o.Copies); k++)
                    {
                        double d = dist * k;
                        // ---- 4. новые точки стыков (в плане): пересечение сдвинутых осей
                        var newXY = new Dictionary<int, XYZ>();
                        foreach (var cl in nodes.Values.GroupBy(n => n.Cluster))
                        {
                            var inc = cl.SelectMany(n => n.Edges.Where(e => !e.Vertical && sign.ContainsKey(e.Comp)).Select(e => (e, end: e.A == n ? e.EA : e.EB))).ToList();
                            if (inc.Count == 0) continue;
                            // пара самых непараллельных осей
                            double bestCross = 0; int bi = 0, bj = 0;
                            for (int i = 0; i < inc.Count; i++)
                                for (int j = i + 1; j < inc.Count; j++)
                                {
                                    double c = Math.Abs(Cross(inc[i].e.Dir, inc[j].e.Dir));
                                    if (c > bestCross) { bestCross = c; bi = i; bj = j; }
                                }
                            XYZ B(Edge e) => Flat(e.EA) + e.N * (d * sign[e.Comp]);
                            if (bestCross > 0.02)
                            {
                                Edge e1 = inc[bi].e, e2 = inc[bj].e;
                                XYZ w = B(e2) - B(e1);
                                double t = Cross(w, e2.Dir) / Cross(e1.Dir, e2.Dir);
                                newXY[cl.Key] = B(e1) + e1.Dir * t;
                            }
                            else
                            {
                                var e0 = inc[0].e;                                   // прямой участок или свободный конец — сдвиг по нормали
                                newXY[cl.Key] = Flat(inc[0].end) + e0.N * (d * sign[e0.Comp]);
                            }
                        }

                        // ---- 5. трубы
                        var made = new Dictionary<Edge, Pipe>();
                        foreach (var e in edges)
                        {
                            if (!sign.ContainsKey(e.Comp) || !newXY.TryGetValue(e.A.Cluster, out var xa) || !newXY.TryGetValue(e.B.Cluster, out var xb))
                            { collapsed++; continue; }
                            XYZ a = new XYZ(xa.X, xa.Y, e.EA.Z), b = new XYZ(xb.X, xb.Y, e.EB.Z);
                            if (a.DistanceTo(b) < U.Mm(20) || (!e.Vertical && Dot2(Flat(b - a), e.Dir) < U.Mm(20))) { collapsed++; continue; }
                            try
                            {
                                var sys = !o.SameSystem ? sysOverride : e.P.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
                                var lvl = e.P.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)?.AsElementId();
                                var np = Pipe.Create(doc, sys, e.P.GetTypeId(), lvl, a, b);
                                var diameter = np.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                                if (diameter == null || (Math.Abs(np.Diameter - e.P.Diameter) > U.Mm(0.01) &&
                                    (diameter.IsReadOnly || !diameter.Set(e.P.Diameter))))
                                    throw new InvalidOperationException("Не удалось перенести диаметр трубы.");
                                if (o.CopyInsulation)
                                {
                                    foreach (var ins in InsulationLiningBase.GetInsulationIds(doc, e.P.Id).Select(doc.GetElement).OfType<PipeInsulation>())
                                        if (PipeInsulation.Create(doc, np.Id, ins.GetTypeId(), ins.Thickness) == null)
                                            throw new InvalidOperationException("Не удалось перенести изоляцию трубы.");
                                }
                                made[e] = np; expectedPipes.Add(np.Id); pipesMade++;
                            }
                            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                            catch (Exception ex) { CrashLog.Write(ex, "копировать со смещением: труба"); collapsed++; }
                        }
                        if (made.Count != edges.Count)
                            throw new InvalidOperationException($"Копирование отменено: не удалось построить все трубы (не создано {edges.Count - made.Count}).");
                        doc.Regenerate();

                        // ---- 6. соединения в стыках
                        foreach (var n in nodes.Values)
                        {
                            var cs = new List<(Connector c, XYZ dir, bool vert, double dia)>();
                            foreach (var e in n.Edges)
                            {
                                if (!made.TryGetValue(e, out var np) || !newXY.TryGetValue(n.Cluster, out var xy)) continue;
                                XYZ pt = new XYZ(xy.X, xy.Y, e.A == n ? e.EA.Z : e.EB.Z);
                                var c = Nearest(np, pt);
                                if (c == null) continue;
                                XYZ full = (e.A == n ? e.EB - e.EA : e.EA - e.EB);
                                cs.Add((c, full.GetLength() > 1e-9 ? full.Normalize() : XYZ.BasisZ, e.Vertical, np.Diameter));
                            }
                            if (cs.Count != n.Edges.Count)
                                throw new InvalidOperationException("Копирование отменено: не найдены все соединители нового стыка.");
                            if (cs.Count < 2) continue;
                            var ports = cs.Select(x => (pipe: x.c.Owner.Id, port: x.c.Id)).ToList();
                            if (ports.Any(port => !expectedPorts.Add(port)))
                                throw new InvalidOperationException("Копирование отменено: один соединитель назначен нескольким стыкам.");
                            expectedJoints.Add(ports);
                            bool Collinear(int i, int j) => cs[i].dir.CrossProduct(cs[j].dir).GetLength() < 0.02;
                            try
                            {
                                if (cs.Count == 2)
                                {
                                    if (!Collinear(0, 1)) doc.Create.NewElbowFitting(cs[0].c, cs[1].c);
                                    else if (Math.Abs(cs[0].dia - cs[1].dia) > U.Mm(0.5)) doc.Create.NewTransitionFitting(cs[0].c, cs[1].c);
                                    else
                                    {
                                        // Failed fitting creation must not leave a partial fitting before direct connection.
                                        bool unionMade = false;
                                        using (var attempt = new SubTransaction(doc))
                                        {
                                            if (attempt.Start() != TransactionStatus.Started)
                                                throw new InvalidOperationException("Не удалось начать создание муфты.");
                                            try
                                            {
                                                doc.Create.NewUnionFitting(cs[0].c, cs[1].c);
                                                if (attempt.Commit() != TransactionStatus.Committed)
                                                    throw new InvalidOperationException("Revit не подтвердил создание муфты.");
                                                unionMade = true;
                                            }
                                            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                                            catch
                                            {
                                                if (attempt.GetStatus() == TransactionStatus.Started &&
                                                    attempt.RollBack() != TransactionStatus.RolledBack) throw;
                                                if (attempt.GetStatus() != TransactionStatus.RolledBack) throw;
                                            }
                                        }
                                        if (!unionMade) FindPort(doc, ports[0]).ConnectTo(FindPort(doc, ports[1]));
                                    }
                                    fittings++;
                                }
                                else if (cs.Count == 3)
                                {
                                    int i = -1, j = -1;
                                    for (int x = 0; x < 3 && i < 0; x++) for (int y = x + 1; y < 3; y++) if (Collinear(x, y)) { i = x; j = y; break; }
                                    if (i < 0) { failedFit++; continue; }
                                    int kx = 3 - i - j;
                                    doc.Create.NewTeeFitting(cs[i].c, cs[j].c, cs[kx].c);
                                    fittings++;
                                }
                                else if (cs.Count == 4)
                                {
                                    int j = Enumerable.Range(1, 3).FirstOrDefault(x => Collinear(0, x));
                                    if (j == 0) { failedFit++; continue; }
                                    var rest = Enumerable.Range(1, 3).Where(x => x != j).ToList();
                                    doc.Create.NewCrossFitting(cs[0].c, cs[j].c, cs[rest[0]].c, cs[rest[1]].c);
                                    fittings++;
                                }
                                else failedFit++;
                            }
                            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                            catch (Exception ex) { CrashLog.Write(ex, "копировать со смещением: соединение"); failedFit++; }
                        }
                    }
                    if (failedFit > 0 || collapsed > 0)
                        throw new InvalidOperationException($"Копирование отменено: не удалось соединить {failedFit} стыков, не создано {collapsed} участков.");
                    doc.Regenerate();
                    VerifyCopies(doc, expectedPipes, expectedJoints, expectedPorts);
                    sourceTopology.Verify(doc);
                    if (tr.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit отменил копирование. " + guard.Reason);
                }
                VerifyCopies(doc, expectedPipes, expectedJoints, expectedPorts);
                sourceTopology.Verify(doc);
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit не подтвердил копирование.");
            }
            createdIds.AddRange(expectedPipes);
            log.Insert(0, $"Создано труб: {pipesMade}, соединений: {fittings}.");
            if (accessories > 0) log.Add($"Арматура на трассе не копировалась ({accessories} мест) — трубы по обе стороны соединены напрямую.");
            return log;
        }
    }
}
