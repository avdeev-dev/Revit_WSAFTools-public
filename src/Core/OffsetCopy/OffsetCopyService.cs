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
            try
            {
                if (c.IsConnected)
                    foreach (Connector r in c.AllRefs)
                    {
                        if (r.Owner == null || r.Owner.Id == p.Id || r.ConnectorType == ConnectorType.Logical) continue;
                        if (r.Owner is FamilyInstance fi)
                        {
                            accessory = fi.Category != null && fi.Category.Id.Value != (long)BuiltInCategory.OST_PipeFitting;
                            return "F" + fi.Id.Value;
                        }
                        if (r.Owner is Pipe)
                            return "X" + Math.Round(c.Origin.X, 3) + "_" + Math.Round(c.Origin.Y, 3) + "_" + Math.Round(c.Origin.Z, 3);
                    }
            }
            catch { }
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
                if (c0 == null || c1 == null) continue;
                var e = new Edge { P = p, EA = p0, EB = p1, Vertical = Flat(p1 - p0).GetLength() < U.Mm(5) };
                e.A = GetNode(NodeKey(p, c0, 0, out bool a0), a0);
                e.B = GetNode(NodeKey(p, c1, 1, out bool a1), a1);
                e.A.Edges.Add(e); e.B.Edges.Add(e);
                edges.Add(e);
            }
            if (edges.Count == 0) { log.Add("Среди выделенного нет прямых труб."); return log; }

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
            if (noSide > 0) log.Add($"Групп только из вертикальных труб (сторона не определяется, пропущены): {noSide}.");

            // система и изоляция
            ElementId sysOverride = ElementId.InvalidElementId;
            if (!o.SameSystem)
            {
                var st = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>().FirstOrDefault(s => s.Name == o.SystemName);
                if (st == null) { log.Add("Не найден выбранный тип системы."); return log; }
                sysOverride = st.Id;
            }

            int pipesMade = 0, fittings = 0, failedFit = 0, collapsed = 0, accessories = nodes.Values.Count(n => n.ViaAccessory && n.Edges.Count >= 2);
            using (var tr = new Transaction(doc, "Копировать со смещением"))
            {
                tr.Start();
                FailureCleaner.Attach(tr);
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
                        if (!sign.ContainsKey(e.Comp) && !e.Vertical) continue;
                        if (!newXY.TryGetValue(e.A.Cluster, out var xa) || !newXY.TryGetValue(e.B.Cluster, out var xb)) continue;
                        XYZ a = new XYZ(xa.X, xa.Y, e.EA.Z), b = new XYZ(xb.X, xb.Y, e.EB.Z);
                        if (a.DistanceTo(b) < U.Mm(20) || (!e.Vertical && Dot2(Flat(b - a), e.Dir) < U.Mm(20))) { collapsed++; continue; }
                        try
                        {
                            var sys = !o.SameSystem ? sysOverride : e.P.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
                            var lvl = e.P.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)?.AsElementId();
                            var np = Pipe.Create(doc, sys, e.P.GetTypeId(), lvl, a, b);
                            try { np.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.Set(e.P.Diameter); } catch { }
                            if (o.CopyInsulation)
                                try
                                {
                                    var ins = InsulationLiningBase.GetInsulationIds(doc, e.P.Id).Select(doc.GetElement).OfType<PipeInsulation>().FirstOrDefault();
                                    if (ins != null) PipeInsulation.Create(doc, np.Id, ins.GetTypeId(), ins.Thickness);
                                }
                                catch { }
                            made[e] = np; createdIds.Add(np.Id); pipesMade++;
                        }
                        catch (Exception ex) { CrashLog.Write(ex, "копировать со смещением: труба"); collapsed++; }
                    }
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
                        if (cs.Count < 2) continue;
                        bool Collinear(int i, int j) => cs[i].dir.CrossProduct(cs[j].dir).GetLength() < 0.02;
                        try
                        {
                            if (cs.Count == 2)
                            {
                                if (!Collinear(0, 1)) doc.Create.NewElbowFitting(cs[0].c, cs[1].c);
                                else if (Math.Abs(cs[0].dia - cs[1].dia) > U.Mm(0.5)) doc.Create.NewTransitionFitting(cs[0].c, cs[1].c);
                                else try { doc.Create.NewUnionFitting(cs[0].c, cs[1].c); } catch { cs[0].c.ConnectTo(cs[1].c); }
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
                        catch (Exception ex) { CrashLog.Write(ex, "копировать со смещением: соединение"); failedFit++; }
                    }
                }
                tr.Commit();
            }
            log.Insert(0, $"Создано труб: {pipesMade}, соединений: {fittings}." +
                          (failedFit > 0 ? $" Не удалось соединить стыков: {failedFit} — соедините вручную." : "") +
                          (collapsed > 0 ? $" Участков, не поместившихся на внутренней стороне поворотов: {collapsed}." : ""));
            if (accessories > 0) log.Add($"Арматура на трассе не копировалась ({accessories} мест) — трубы по обе стороны соединены напрямую.");
            return log;
        }
    }
}
