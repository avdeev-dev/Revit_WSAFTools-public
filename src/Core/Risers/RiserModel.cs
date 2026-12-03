using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace VKiPT.Utilities
{
    /// <summary>Колонна: вертикальные трубы одной оси, стоящие друг над другом.</summary>
    public class RiserColumn
    {
        public int Index;
        public List<Pipe> Pipes = new List<Pipe>();
        public List<Element> Inline = new List<Element>();   // фитинги и арматура на оси колонны
        public HashSet<ElementId> Ids = new HashSet<ElementId>();
        public double X, Y, ZMin, ZMax;
        public string System = "";
        public bool IsShort;                                 // подъём/опуск
        public double Height => ZMax - ZMin;
    }

    /// <summary>Участок колонны между точками разветвления.</summary>
    public class RiserNode
    {
        public RiserColumn Col;
        public double Z0, Z1;
        public RiserNode Parent;
        public List<RiserNode> Children = new List<RiserNode>();
        public List<Element> Elements = new List<Element>();
    }

    /// <summary>
    /// Стояк для нумерации: цепочка участков, где каждый следующий — единственное продолжение
    /// предыдущего (в т.ч. через смещение). Разветвление начинает новые стояки-ответвления.
    /// </summary>
    public class RiserUnit
    {
        public List<RiserNode> Nodes = new List<RiserNode>();
        public RiserUnit Parent;
        public List<RiserUnit> Children = new List<RiserUnit>();
        public string System = "";
        public bool IsShort;
        public XYZ Bottom;
        public string Existing;   // текущий номер (чаще всего встречающийся у труб стояка)
        public string NewValue;
        public IEnumerable<Element> Elements => Nodes.SelectMany(n => n.Elements);
        public IEnumerable<Pipe> Pipes => Elements.OfType<Pipe>();
        public RiserUnit Root { get { var u = this; while (u.Parent != null) u = u.Parent; return u; } }
        public IEnumerable<RiserUnit> Subtree() { yield return this; foreach (var c in Children) foreach (var d in c.Subtree()) yield return d; }
    }

    public class RiserModelOptions
    {
        public string SystemParam = InsulationData.ParamAbbrev;
        public double MinRiserHeightMm = 1500;
        public List<double> LevelZs = new List<double>(); // отмеченные уровни для подъёмов/опусков
        public int LevelRule;                // 0 — не пересекает ни один уровень; 1 — целиком ниже уровня
        public bool KeepTrunkNumber = true;  // основной стояк, идущий дальше вверх, сохраняет номер
        public double MaxOffsetMm = 3000;    // макс. путь по горизонтали до продолжения/ответвления
        public double VerticalTolDeg = 5;
    }

    /// <summary>Построение колонн, связей и дерева стояков по всему проекту.</summary>
    public class RiserModel
    {
        public List<RiserColumn> Columns = new List<RiserColumn>();
        public List<RiserUnit> Units = new List<RiserUnit>();        // все стояки (в т.ч. ответвления)
        public List<RiserUnit> ShortUnits = new List<RiserUnit>();   // подъёмы/опуски
        public Dictionary<ElementId, RiserColumn> ColumnOf = new Dictionary<ElementId, RiserColumn>();
        public List<RiserNode> Nodes = new List<RiserNode>();

        readonly Document _doc;
        readonly RiserModelOptions _o;
        readonly Dictionary<ElementId, Element> _all = new Dictionary<ElementId, Element>();
        readonly Dictionary<ElementId, List<(ElementId nb, XYZ pt)>> _adj = new Dictionary<ElementId, List<(ElementId, XYZ)>>();

        static readonly BuiltInCategory[] Cats =
        {
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_FlexPipeCurves,
            BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory
        };

        public RiserModel(Document doc, RiserModelOptions o) { _doc = doc; _o = o; }

        public static string SystemOf(Element e, string param)
        {
            if (param == InsulationData.ParamAbbrev)
                return InsulationData.ReadText(e, param, BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM) ?? "";
            if (param == "Имя системы")
                return InsulationData.ReadText(e, param, BuiltInParameter.RBS_SYSTEM_NAME_PARAM) ?? "";
            if (param == "Классификация системы")
                return InsulationData.ReadText(e, param, BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM) ?? "";

            // свой параметр (например SMNX_Имя системы): у экземпляра, затем у типа — без подмены другими параметрами
            Parameter p = e.LookupParameter(param);
            if (p == null || !p.HasValue)
            {
                Element t = e.Document.GetElement(e.GetTypeId());
                p = t?.LookupParameter(param);
            }
            if (p == null || !p.HasValue) return "";
            string v = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
            return v?.Trim() ?? "";
        }

        public static bool IsVertical(Pipe p, double tolDeg, out Line line)
        {
            line = (p.Location as LocationCurve)?.Curve as Line;
            if (line == null || line.Length < 1e-6) return false;
            return Math.Abs(line.Direction.Z) >= Math.Cos(tolDeg * Math.PI / 180);
        }

        // ------------------------------------------------------------------------------

        public void Build(IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            double xyTol = U.Mm(100), zTol = U.Mm(300), bottomTol = U.Mm(300), splitTol = U.Mm(300);

            // 1. Элементы и связи по коннекторам
            var els = new FilteredElementCollector(_doc).WherePasses(new ElementMulticategoryFilter(Cats))
                .WhereElementIsNotElementType().ToElements();
            foreach (var e in els) _all[e.Id] = e;

            pr.Phase("Нумерация стояков: чтение соединений…", els.Count);
            int n = 0;
            foreach (var e in els)
            {
                pr.Report(++n);
                var list = new List<(ElementId, XYZ)>();
                foreach (Connector c in Connectors(e))
                {
                    if (!c.IsConnected) continue;
                    XYZ pt;
                    try { pt = c.Origin; } catch { continue; }
                    foreach (Connector r in c.AllRefs)
                    {
                        if (r.ConnectorType == ConnectorType.Logical) continue;
                        Element o = r.Owner;
                        if (o == null || o.Id == e.Id || !_all.ContainsKey(o.Id)) continue;
                        list.Add((o.Id, pt));
                    }
                }
                _adj[e.Id] = list;
            }

            // 2. Вертикальные трубы
            var vert = new Dictionary<ElementId, (Pipe p, double x, double y, double z0, double z1)>();
            foreach (var e in els.OfType<Pipe>())
                if (IsVertical(e, _o.VerticalTolDeg, out Line ln))
                {
                    XYZ a = ln.GetEndPoint(0), b = ln.GetEndPoint(1);
                    vert[e.Id] = (e, (a.X + b.X) / 2, (a.Y + b.Y) / 2, Math.Min(a.Z, b.Z), Math.Max(a.Z, b.Z));
                }

            // 3. Объединение в колонны: через фитинги/арматуру (цепочки до 4 шт.) и напрямую
            var uf = new UnionFind<ElementId>();
            foreach (var id in vert.Keys) uf.Add(id);
            bool SameAxis(ElementId a, ElementId b) =>
                Math.Abs(vert[a].x - vert[b].x) <= xyTol && Math.Abs(vert[a].y - vert[b].y) <= xyTol;

            pr.Phase("Нумерация стояков: поиск колонн…", vert.Count);
            n = 0;
            foreach (var id in vert.Keys)
            {
                pr.Report(++n);
                var seen = new HashSet<ElementId> { id };
                var frontier = new List<ElementId> { id };
                for (int depth = 0; depth < 5 && frontier.Count > 0; depth++)
                {
                    var next = new List<ElementId>();
                    foreach (var cur in frontier)
                        foreach (var (nb, _) in Adj(cur))
                        {
                            if (!seen.Add(nb)) continue;
                            if (vert.ContainsKey(nb)) { if (SameAxis(id, nb)) uf.Union(id, nb); }
                            else if (!(_all[nb] is MEPCurve)) next.Add(nb);   // идём только через фитинги/арматуру
                        }
                    frontier = next;
                }
            }

            // запасной вариант: трубы одной оси и одной системы с разрывом по высоте до 1 м
            var bySys = vert.Values.GroupBy(v => SystemOf(v.p, _o.SystemParam));
            foreach (var g in bySys)
            {
                var list = g.OrderBy(v => v.x).ToList();
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count && list[j].x - list[i].x <= xyTol; j++)
                    {
                        var a = list[i]; var b = list[j];
                        if (Math.Abs(a.y - b.y) > xyTol) continue;
                        double gap = Math.Max(a.z0, b.z0) - Math.Min(a.z1, b.z1);
                        if (gap <= U.Mm(1000)) uf.Union(a.p.Id, b.p.Id);
                    }
            }

            // 4. Колонны
            foreach (var grp in vert.Keys.GroupBy(uf.Find))
            {
                var col = new RiserColumn { Index = Columns.Count };
                foreach (var id in grp) { col.Pipes.Add(vert[id].p); col.Ids.Add(id); }
                col.X = grp.Average(id => vert[id].x);
                col.Y = grp.Average(id => vert[id].y);
                col.ZMin = grp.Min(id => vert[id].z0);
                col.ZMax = grp.Max(id => vert[id].z1);
                col.System = col.Pipes.Select(p => SystemOf(p, _o.SystemParam))
                    .GroupBy(s => s).OrderByDescending(s => s.Key.Length > 0).ThenByDescending(s => s.Count())
                    .First().Key;

                // фитинги и арматура на оси колонны
                foreach (var id in grp)
                    foreach (var (nb, _) in Adj(id))
                    {
                        if (col.Ids.Contains(nb) || _all[nb] is MEPCurve) continue;
                        BoundingBoxXYZ bb = _all[nb].get_BoundingBox(null);
                        if (bb == null) continue;
                        XYZ c = (bb.Min + bb.Max) / 2;
                        if (Math.Abs(c.X - col.X) <= xyTol * 2 && Math.Abs(c.Y - col.Y) <= xyTol * 2)
                        { col.Inline.Add(_all[nb]); col.Ids.Add(nb); }
                    }

                col.IsShort = col.Height < U.Mm(_o.MinRiserHeightMm) || ShortByLevels(col);
                Columns.Add(col);
                foreach (var id in col.Ids) if (!ColumnOf.ContainsKey(id)) ColumnOf[id] = col;
            }

            // 5. Продолжения и ответвления: от стояка по горизонтали к стоякам той же системы, уходящим вверх
            var risers = Columns.Where(c => !c.IsShort).ToList();
            var parentOf = new Dictionary<RiserColumn, (RiserColumn par, double z, double dist)>();
            double maxOff = U.Mm(_o.MaxOffsetMm);

            pr.Phase("Нумерация стояков: разветвления и смещения…", risers.Count);
            n = 0;
            foreach (var A in risers)
            {
                pr.Report(++n);
                foreach (var id in A.Ids)
                    foreach (var (start, pt) in Adj(id))
                    {
                        if (A.Ids.Contains(start)) continue;
                        if (pt.Z < A.ZMin + bottomTol) continue; // нижний торец — не разветвление

                        var best = new Dictionary<ElementId, double> { [start] = 0 };
                        var queue = new Queue<ElementId>();
                        queue.Enqueue(start);
                        while (queue.Count > 0)
                        {
                            var cur = queue.Dequeue();
                            double d = best[cur];
                            if (ColumnOf.TryGetValue(cur, out var B) && B != A && !B.IsShort)
                            {
                                if (B.System == A.System && B.ZMin >= pt.Z - zTol &&
                                    (!parentOf.TryGetValue(B, out var old) || d < old.dist ||
                                     (Math.Abs(d - old.dist) < 1e-6 && pt.Z < old.z)))
                                    parentOf[B] = (A, pt.Z, d);
                                continue; // через другие стояки не проходим
                            }
                            if (A.Ids.Contains(cur)) continue;
                            double nd = d + Length(cur);
                            if (nd > maxOff) continue;
                            foreach (var (nb, _) in Adj(cur))
                                if (!best.TryGetValue(nb, out double bd) || nd < bd) { best[nb] = nd; queue.Enqueue(nb); }
                        }
                    }
            }

            // убираем возможные циклы
            foreach (var B in parentOf.Keys.ToList())
            {
                var seen = new HashSet<RiserColumn> { B };
                var cur = parentOf[B].par;
                while (cur != null)
                {
                    if (!seen.Add(cur)) { parentOf.Remove(B); break; }
                    cur = parentOf.TryGetValue(cur, out var pp) ? pp.par : null;
                }
            }

            // 6. Участки: колонна делится по точкам ответвлений внутри неё
            var firstNode = new Dictionary<RiserColumn, RiserNode>();
            var nodesOf = new Dictionary<RiserColumn, List<RiserNode>>();
            foreach (var A in risers)
            {
                var cuts = parentOf.Where(kv => kv.Value.par == A)
                    .Select(kv => kv.Value.z)
                    .Where(z => z > A.ZMin + bottomTol && z < A.ZMax - splitTol)
                    .OrderBy(z => z).ToList();
                var merged = new List<double>();
                foreach (var z in cuts) if (merged.Count == 0 || z - merged[merged.Count - 1] > U.Mm(100)) merged.Add(z);

                var bounds = new List<double> { A.ZMin };
                bounds.AddRange(merged);
                bounds.Add(A.ZMax);
                var nodes = new List<RiserNode>();
                for (int i = 0; i + 1 < bounds.Count; i++)
                {
                    var node = new RiserNode { Col = A, Z0 = bounds[i], Z1 = bounds[i + 1] };
                    if (i > 0) { node.Parent = nodes[i - 1]; nodes[i - 1].Children.Add(node); }
                    nodes.Add(node);
                }
                foreach (var e in A.Pipes.Cast<Element>().Concat(A.Inline))
                {
                    double zc = ZCenter(e);
                    var node = nodes.LastOrDefault(nd => zc >= nd.Z0 - U.Mm(1)) ?? nodes[0];
                    node.Elements.Add(e);
                }
                nodesOf[A] = nodes;
                firstNode[A] = nodes[0];
                Nodes.AddRange(nodes);
            }
            foreach (var kv in parentOf)
            {
                var B = kv.Key; var (A, z, _) = kv.Value;
                if (!nodesOf.ContainsKey(A) || !firstNode.ContainsKey(B)) continue;
                // участок родителя, заканчивающийся в точке ответвления (или верхний)
                var host = nodesOf[A].OrderBy(nd => Math.Abs(nd.Z1 - z)).First();
                var child = firstNode[B];
                child.Parent = host;
                host.Children.Add(child);
            }

            BuildUnits();

            // 7. Подъёмы и опуски
            foreach (var c in Columns.Where(c => c.IsShort))
            {
                var node = new RiserNode { Col = c, Z0 = c.ZMin, Z1 = c.ZMax };
                node.Elements.AddRange(c.Pipes);
                node.Elements.AddRange(c.Inline);
                var u = new RiserUnit { IsShort = true, System = c.System, Bottom = new XYZ(c.X, c.Y, c.ZMin) };
                u.Nodes.Add(node);
                ShortUnits.Add(u);
            }
        }

        /// <summary>Участок — прямое продолжение основного стояка (та же колонна выше точки ответвления).</summary>
        static bool IsTrunk(RiserNode nd) => nd.Parent != null && nd.Parent.Col == nd.Col;

        /// <summary>Следующий участок того же стояка (или null, если стояк здесь заканчивается/расходится).</summary>
        RiserNode Continuation(RiserNode nd)
        {
            if (nd.Children.Count == 1) return nd.Children[0];
            if (nd.Children.Count >= 2 && _o.KeepTrunkNumber)
                return nd.Children.FirstOrDefault(IsTrunk);   // основной стояк идёт дальше вверх
            return null;
        }

        /// <summary>Сборка стояков из участков. Вызывается повторно, если какой-то участок сделали началом.</summary>
        public void BuildUnits()
        {
            Units.Clear();
            var unitOfStart = new Dictionary<RiserNode, RiserUnit>();
            bool StartsUnit(RiserNode nd) => nd.Parent == null || Continuation(nd.Parent) != nd;

            foreach (var start in Nodes.Where(StartsUnit))
            {
                var u = new RiserUnit { System = start.Col.System, Bottom = new XYZ(start.Col.X, start.Col.Y, start.Z0) };
                for (var cur = start; cur != null; cur = Continuation(cur)) u.Nodes.Add(cur);
                unitOfStart[start] = u;
                Units.Add(u);
            }
            // ответвления могут отходить от любого участка стояка (не только от верхнего)
            foreach (var u in Units)
                foreach (var nd in u.Nodes)
                    foreach (var ch in nd.Children)
                        if (unitOfStart.TryGetValue(ch, out var cu) && cu != u) { cu.Parent = u; u.Children.Add(cu); }
        }

        /// <summary>Сделать участок с этой трубой началом отдельного стояка (режим «начало стояка»).</summary>
        public RiserUnit DetachAt(ElementId pipeId)
        {
            var node = Nodes.FirstOrDefault(nd => nd.Elements.Any(e => e.Id == pipeId));
            if (node == null) return null;
            if (node.Parent != null) { node.Parent.Children.Remove(node); node.Parent = null; }
            BuildUnits();
            return Units.FirstOrDefault(u => u.Nodes[0] == node);
        }

        /// <summary>Подъём/опуск по уровням.</summary>
        bool ShortByLevels(RiserColumn c)
        {
            if (_o.LevelZs == null || _o.LevelZs.Count == 0) return false;
            double tol = U.Mm(50);
            if (_o.LevelRule == 1) return c.ZMax < _o.LevelZs.Max() + U.Mm(10);           // целиком ниже уровня
            return !_o.LevelZs.Any(z => c.ZMin < z - tol && c.ZMax > z + tol);          // не проходит ни через один уровень
        }

        // ------------------------------------------------------------------------------

        IEnumerable<(ElementId nb, XYZ pt)> Adj(ElementId id) =>
            _adj.TryGetValue(id, out var l) ? l : Enumerable.Empty<(ElementId, XYZ)>();

        double Length(ElementId id) =>
            _all.TryGetValue(id, out var e) && e.Location is LocationCurve lc && lc.Curve != null ? lc.Curve.Length : 0;

        static double ZCenter(Element e)
        {
            if (e.Location is LocationCurve lc && lc.Curve != null)
                return (lc.Curve.GetEndPoint(0).Z + lc.Curve.GetEndPoint(1).Z) / 2;
            var bb = e.get_BoundingBox(null);
            return bb != null ? (bb.Min.Z + bb.Max.Z) / 2 : 0;
        }

        static IEnumerable<Connector> Connectors(Element e)
        {
            ConnectorSet set = null;
            try
            {
                if (e is MEPCurve mc) set = mc.ConnectorManager?.Connectors;
                else if (e is FamilyInstance fi) set = fi.MEPModel?.ConnectorManager?.Connectors;
            }
            catch { }
            if (set == null) yield break;
            foreach (Connector c in set) yield return c;
        }
    }

    internal class UnionFind<T>
    {
        readonly Dictionary<T, T> _p = new Dictionary<T, T>();
        public void Add(T x) { if (!_p.ContainsKey(x)) _p[x] = x; }
        public T Find(T x)
        {
            var r = x;
            while (!_p[r].Equals(r)) r = _p[r];
            while (!_p[x].Equals(r)) { var nx = _p[x]; _p[x] = r; x = nx; }
            return r;
        }
        public void Union(T a, T b) { var ra = Find(a); var rb = Find(b); if (!ra.Equals(rb)) _p[ra] = rb; }
    }
}
