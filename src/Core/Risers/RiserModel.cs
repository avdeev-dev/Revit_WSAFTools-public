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
        public string Existing;   // номер самого нижнего пронумерованного участка
        public double ExistingZ = double.PositiveInfinity;
        public bool ExistingConflict;
        public long ExistingAnchorId;
        public List<long> AmbiguousNumberIds=new List<long>();
        public List<string> AmbiguousValues=new List<string>();
        public List<string> ReadableNumberValues=new List<string>();
        internal bool PreserveAllReadNumbers;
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
        public List<string> Warnings = new List<string>();
        public HashSet<RiserColumn> AmbiguousParents = new HashSet<RiserColumn>();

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
                    if (c.ConnectorType == ConnectorType.Logical || c.Domain != Domain.DomainPiping || !c.IsConnected) continue;
                    XYZ pt;
                    try { pt=c.Origin; }
                    catch(Exception ex){throw new InvalidOperationException("Не удалось определить координаты подключённого коннектора элемента ID "+e.Id.Value+". Топология не подтверждена.",ex);}
                    bool confirmed=false;
                    foreach(Connector r in c.AllRefs)
                    {
                        if(r==null||r.ConnectorType==ConnectorType.Logical||r.Domain!=Domain.DomainPiping||!c.IsConnectedTo(r))continue;
                        Element o=r.Owner;
                        if(o==null)continue;
                        bool sameDocument=Equals(o.Document,_doc);
                        if(sameDocument&&o.Id==e.Id)continue;
                        confirmed=true; // fixture or foreign document is a boundary, not a local graph edge
                        if(!sameDocument||!_all.ContainsKey(o.Id))continue;
                        list.Add((o.Id,pt));
                    }
                    if(!confirmed)throw new InvalidOperationException("У подключённого коннектора элемента ID "+e.Id.Value+" не подтверждена физическая ссылка. Нумерация не начата.");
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

            // 3. Only physical, uniquely connected vertical continuations are
            // joined, from the lower end to the upper end, independent of levels.
            var uf = new UnionFind<ElementId>();
            foreach (var id in vert.Keys) uf.Add(id);
            var systemOf=els.ToDictionary(e=>e.Id,e=>SystemOf(e,_o.SystemParam));
            var upward=new List<Tuple<long,long>>();
            var byValue=vert.Keys.ToDictionary(id=>id.Value);
            double endTol=U.Mm(50);
            bool SameAxis(ElementId a, ElementId b) =>
                Math.Abs(vert[a].x - vert[b].x) <= xyTol && Math.Abs(vert[a].y - vert[b].y) <= xyTol;
            bool Compatible(ElementId a,ElementId b)=>string.Equals(systemOf[a],systemOf[b],StringComparison.Ordinal);
            bool Transit(ElementId a,ElementId b)=>string.IsNullOrEmpty(systemOf[b])||Compatible(a,b);

            pr.Phase("Нумерация стояков: поиск непрерывных колонн…", vert.Count);
            n = 0;
            foreach (var id in vert.Keys.OrderBy(x=>x.Value))
            {
                pr.Report(++n);
                var seen=new HashSet<ElementId>{id};
                var queue=new Queue<ElementId>();
                void Visit(ElementId previous,ElementId next)
                {
                    if(next==id)return;
                    if(vert.ContainsKey(next))
                    {
                        // Verify the exact arriving connection at the lower end.
                        // Never merge overlapping parallel pipes.
                        if(Compatible(id,next)&&SameAxis(id,next)&&
                            vert[next].z0>=vert[id].z1-endTol&&vert[next].z1>vert[id].z1+U.Mm(1)&&
                            Adj(next).Any(edge=>edge.nb==previous&&Math.Abs(edge.pt.Z-vert[next].z0)<=endTol))
                            upward.Add(Tuple.Create(id.Value,next.Value));
                        return;
                    }
                    if(_all[next] is MEPCurve||!Transit(id,next))return;
                    if(seen.Add(next))queue.Enqueue(next);
                }
                foreach(var (nb,pt) in Adj(id))
                    if(Math.Abs(pt.Z-vert[id].z1)<=endTol)Visit(id,nb);
                while(queue.Count>0)
                {
                    var cur=queue.Dequeue();
                    foreach(var (nb,_) in Adj(cur))Visit(cur,nb);
                }
            }
            foreach(var edge in RiserContinuityPolicy.UniqueContinuations(upward))
                uf.Union(byValue[edge.Item1],byValue[edge.Item2]);
            // Do not join disconnected pipes by XY proximity: independent
            // risers can share the same approximate axis on different storeys.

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

            // Shared fitting ownership is ambiguous; never write it twice.
            var sharedInline=new HashSet<ElementId>(Columns.SelectMany(col=>col.Inline.Select(e=>e.Id)).GroupBy(id=>id)
                .Where(g=>g.Count()>1).Select(g=>g.Key));
            if(sharedInline.Count>0)Warnings.Add("Не записываются фитинги с неоднозначной принадлежностью: "+sharedInline.Count);
            foreach(var col in Columns)
            {
                col.Inline.RemoveAll(e=>sharedInline.Contains(e.Id));
                col.Ids.ExceptWith(sharedInline);
            }
            foreach(var id in sharedInline)ColumnOf.Remove(id);

            // 5. Connected offsets and branches. Include short columns during
            // topology analysis so a short upper continuation is not lost.
            var risers = Columns.OrderBy(c=>c.ZMin).ThenBy(c=>c.Pipes.Min(p=>p.Id.Value)).ToList();
            var parentOf = new Dictionary<RiserColumn, (RiserColumn par, double z, double dist)>();
            var possibleParents = new Dictionary<RiserColumn, Dictionary<RiserColumn,RiserParentPolicy.Candidate<RiserColumn>>>();
            var terminalCandidates=new HashSet<Tuple<RiserColumn,RiserColumn>>();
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
                        if (pt.Z < A.ZMin + bottomTol && pt.Z < A.ZMax-endTol) continue; // нижний торец — не разветвление

                        var best = new Dictionary<ElementId, double> { [start] = 0 };
                        var queue = new Queue<ElementId>();
                        queue.Enqueue(start);
                        while (queue.Count > 0)
                        {
                            var cur = queue.Dequeue();
                            double d = best[cur];
                            if (vert.ContainsKey(cur) && ColumnOf.TryGetValue(cur, out var B) && B != A)
                            {
                                if (B.System == A.System && B.ZMin > A.ZMin+U.Mm(50) && B.ZMin >= pt.Z - zTol)
                                {
                                    if(pt.Z>=A.ZMax-endTol)terminalCandidates.Add(Tuple.Create(A,B));
                                    if(!possibleParents.TryGetValue(B,out var parents))
                                        possibleParents[B]=parents=new Dictionary<RiserColumn,RiserParentPolicy.Candidate<RiserColumn>>();
                                    if(!parents.TryGetValue(A,out var old)||RiserParentPolicy.Better(d,pt.Z,old.Distance,old.Z))
                                        parents[A]=new RiserParentPolicy.Candidate<RiserColumn>(A,pt.Z,d);
                                }
                                continue; // через другие стояки не проходим
                            }
                            if (A.Ids.Contains(cur)) continue;
                            if(!string.IsNullOrEmpty(systemOf[cur])&&systemOf[cur]!=A.System)continue;
                            double nd = d + Length(cur);
                            if (nd > maxOff) continue;
                            foreach (var (nb, _) in Adj(cur))
                                if (!best.TryGetValue(nb, out double bd) || nd < bd) { best[nb] = nd; queue.Enqueue(nb); }
                        }
                    }
            }

            // The old first-wins tie assigned B to whichever parent happened
            // to be enumerated earlier. Keep the existing ranking for a unique
            // parent, but exclude an unresolved merge from numbering rather
            // than renumbering it as a new independent riser.
            foreach(var pair in possibleParents)
            {
                var best=RiserParentPolicy.Best(pair.Value.Values);
                if(best.Count==1)
                    parentOf[pair.Key]=(best[0].Parent,best[0].Z,best[0].Distance);
                else
                {
                    AmbiguousParents.Add(pair.Key);
                    long child=pair.Key.Pipes.Min(p=>p.Id.Value);
                    string parents=string.Join(", ",best.Select(x=>x.Parent.Pipes.Min(p=>p.Id.Value)).OrderBy(x=>x).Take(12));
                    Warnings.Add("Неоднозначный родитель стояка: труба ID "+child+"; возможные родители ID "+parents+". Этот стояк и его ветви не перенумеровываются.");
                }
            }

            // Promote short terminal continuations across physical offsets.
            // A side branch below the top of a long riser remains a short.
            var uniqueTerminal=RiserContinuityPolicy.UniqueContinuations(terminalCandidates.Select(edge=>
                Tuple.Create((long)edge.Item1.Index,(long)edge.Item2.Index)));
            var terminalEdges=uniqueTerminal.Select(edge=>Tuple.Create(Columns[(int)edge.Item1],Columns[(int)edge.Item2]))
                .Where(edge=>parentOf.TryGetValue(edge.Item2,out var parent)&&parent.par==edge.Item1).ToList();
            bool promoted;
            do
            {
                promoted=false;
                foreach(var kv in terminalEdges)
                {
                    var lower=kv.Item1;var upper=kv.Item2;
                    if(lower.IsShort==upper.IsShort)continue;
                    lower.IsShort=false;upper.IsShort=false;promoted=true;
                }
            }while(promoted);
            risers=risers.Where(col=>!col.IsShort).ToList();
            foreach(var key in parentOf.Keys.ToList())
                if(key.IsShort||parentOf[key].par.IsShort)parentOf.Remove(key);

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
            if (nd.Children.Count >= 2)
                return nd.Children.FirstOrDefault(IsTrunk);   // физическое прямое продолжение всегда сохраняет номер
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

        internal static double BottomZ(Pipe pipe)
        {
            var curve=(pipe.Location as LocationCurve)?.Curve;
            return curve==null?double.PositiveInfinity:Math.Min(curve.GetEndPoint(0).Z,curve.GetEndPoint(1).Z);
        }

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
            catch(Exception ex){throw new InvalidOperationException("Не удалось прочитать коннекторы элемента ID "+e.Id.Value+". Нумерация не начата.",ex);}
            if(set==null)
            {
                if(e is MEPCurve)throw new InvalidOperationException("Нет диспетчера коннекторов трубы ID "+e.Id.Value+". Нумерация не начата.");
                yield break;
            }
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
