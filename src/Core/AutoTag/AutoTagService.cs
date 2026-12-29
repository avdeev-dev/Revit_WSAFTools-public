using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    public class AtPipeTags
    {
        public ElementId Riser = ElementId.InvalidElementId, Lift = ElementId.InvalidElementId, Horiz = ElementId.InvalidElementId;
    }

    public class AtOptions
    {
        public Dictionary<long, AtPipeTags> ByPipeType = new Dictionary<long, AtPipeTags>();   // id типа трубы → марки
        public ElementId AccessoryTag = ElementId.InvalidElementId;
        public bool Risers = true, Lifts = true, Horiz = true, Accessories = true;
        public int LiftMaxLevels = 1;                  // подъём/опуск — пересекает не более N уровней
        public double HorizMinLenMm = 1000;
        public int HorizEveryN = 1;
        public bool HorizOncePerRun;
        public bool Leader = true;
        public bool Bundles = true;
        public double BundleGapMm = 600;
        public bool SkipTagged = true, DeleteOld, SelectedOnly;
        public GraphicsStyle ShelfStyle;
        public bool AvoidModel = true;               // не накладывать марки на элементы основной модели
        public bool RiserStacks = true;              // группа стояков рядом — марки стопкой с полками и выносками
        public double RiserClusterMm = 500;
        // размеры
        public bool DimRisers, DimHoriz;
        public bool DimFromLinks = true, DimFromHost = true;
        public double DimMaxMm = 3000, DimOffsetMm = 8;
        public bool DimToWalls = true, DimToGrids = true;
        public double DimBundleGapMm = 600;          // размеры: горизонтальные трубы не дальше этого друг от друга — один пучок (цепочка)
        public double DimRiserGroupMm = 600;         // размеры: стояки не дальше этого друг от друга — одна группа (цепочка)
        public bool DimSkipJog = true;               // не ставить размер стояка/подъёма там, где его уже задаёт размер горизонтального участка
        public double DimJogMm = 1500;               // стояк считается «на линии трубы», если он не дальше от участка, чем это расстояние
        public bool DimOnly;                         // только размеры: без марок, стопок и выносок; прежние марки не трогаем
        public bool DimSkipExisting = true;          // не повторять размер, если у трубы уже есть размер в том же направлении
        public int DimPriority;                      // 0 — ближайшая опора, 1 — сначала оси, 2 — сначала стены
        public double DimGridMaxMm = 8000;
        public ElementId DimTypeId = ElementId.InvalidElementId;
    }

    /// <summary>
    /// Автомаркировка на активном плане: стояки, подъёмы/опуски, горизонтальные трубы (по длине / через N участков),
    /// арматура. Марки не налезают друг на друга (подбор свободного места), пучки параллельных труб подписываются
    /// «этажеркой»: общая выноска поперёк труб и марки стопкой с полками.
    /// </summary>
    public static class AutoTagService
    {
        const double CosPar = 0.9986;     // 3°

        struct Rect
        {
            public double X0, Y0, X1, Y1;
            public bool Hits(Rect o, double g) => X1 + g > o.X0 && o.X1 + g > X0 && Y1 + g > o.Y0 && o.Y1 + g > Y0;
            public Rect Move(double dx, double dy) => new Rect { X0 = X0 + dx, Y0 = Y0 + dy, X1 = X1 + dx, Y1 = Y1 + dy };
            public double W => X1 - X0;
            public double H => Y1 - Y0;
        }

        /// <summary>
        /// Препятствия для марок: прямоугольники (марки, тексты, семейства) и «полосы» вдоль осей труб/воздуховодов
        /// реальной ширины. Разложены по сетке — проверка быстрая и на больших планах.
        /// </summary>
        class Obstacles
        {
            struct Ob { public bool Cap; public Rect R; public double Ax, Ay, Bx, By, Rad; }
            readonly List<Ob> _obs = new List<Ob>();
            readonly Dictionary<(long, long), List<int>> _grid = new Dictionary<(long, long), List<int>>();
            readonly double _cell = U.Mm(1500);
            int[] _stamp = new int[0];
            int _query;
            readonly List<int> _large = new List<int>();
            public int GroupFallbacks, SingleRejected, SingleUnresolved, SingleNoBounds;
            public readonly List<List<ElementId>> CreatedGroups = new List<List<ElementId>>();

            (long, long) K(double x, double y) => ((long)Math.Floor(x / _cell), (long)Math.Floor(y / _cell));

            void Index(int i, double x0, double y0, double x1, double y1)
            {
                var a = K(x0, y0); var b = K(x1, y1);
                if ((double)(b.Item1 - a.Item1 + 1) * (b.Item2 - a.Item2 + 1) > 4000) { _large.Add(i); return; }
                for (long x = a.Item1; x <= b.Item1; x++)
                    for (long y = a.Item2; y <= b.Item2; y++)
                    {
                        if (!_grid.TryGetValue((x, y), out var l)) _grid[(x, y)] = l = new List<int>();
                        l.Add(i);
                    }
            }

            public void Add(Rect r) { _obs.Add(new Ob { R = r }); Index(_obs.Count - 1, r.X0, r.Y0, r.X1, r.Y1); }

            public void AddSegment(XYZ a, XYZ b, double radius)
            {
                _obs.Add(new Ob { Cap = true, Ax = a.X, Ay = a.Y, Bx = b.X, By = b.Y, Rad = radius });
                Index(_obs.Count - 1, Math.Min(a.X, b.X) - radius, Math.Min(a.Y, b.Y) - radius, Math.Max(a.X, b.X) + radius, Math.Max(a.Y, b.Y) + radius);
            }

            public bool Hits(Rect q, double gap)
            {
                var a = K(q.X0 - gap, q.Y0 - gap); var b = K(q.X1 + gap, q.Y1 + gap);
                if ((double)(b.Item1 - a.Item1 + 1) * (b.Item2 - a.Item2 + 1) > 4000)
                    return _obs.Any(o => Hit(o, q, gap));
                foreach (int i in _large) if (Hit(_obs[i], q, gap)) return true;
                if (_stamp.Length < _obs.Count) Array.Resize(ref _stamp, Math.Max(_obs.Count, _stamp.Length * 2 + 16));
                int stamp = ++_query;
                for (long x = a.Item1; x <= b.Item1; x++)
                    for (long y = a.Item2; y <= b.Item2; y++)
                    {
                        if (!_grid.TryGetValue((x, y), out var l)) continue;
                        foreach (int i in l)
                        {
                            if (_stamp[i] == stamp) continue;      // уже проверено в этом запросе (препятствие лежит в нескольких клетках)
                            _stamp[i] = stamp;
                            var o = _obs[i];
                            if (Hit(o, q, gap)) return true;
                        }
                    }
                return false;
            }

            static bool Hit(Ob o, Rect q, double gap) => o.Cap ? SegRectDist(o.Ax, o.Ay, o.Bx, o.By, q) < o.Rad + gap : o.R.Hits(q, gap);

            static double PtRect(double x, double y, Rect r)
            {
                double dx = Math.Max(Math.Max(r.X0 - x, 0), x - r.X1), dy = Math.Max(Math.Max(r.Y0 - y, 0), y - r.Y1);
                return Math.Sqrt(dx * dx + dy * dy);
            }

            static double PtSeg(double px, double py, double ax, double ay, double bx, double by)
            {
                double vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((px - ax) * vx + (py - ay) * vy) / l2));
                double cx = ax + t * vx - px, cy = ay + t * vy - py;
                return Math.Sqrt(cx * cx + cy * cy);
            }

            /// <summary>Расстояние от отрезка до прямоугольника (0 — пересекаются; отсечение Лианга — Барски).</summary>
            static double SegRectDist(double ax, double ay, double bx, double by, Rect r)
            {
                double t0 = 0, t1 = 1, dx = bx - ax, dy = by - ay;
                bool Clip(double p, double q)
                {
                    if (Math.Abs(p) < 1e-12) return q >= 0;
                    double t = q / p;
                    if (p < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
                    else { if (t < t0) return false; if (t < t1) t1 = t; }
                    return true;
                }
                if (Clip(-dx, ax - r.X0) && Clip(dx, r.X1 - ax) && Clip(-dy, ay - r.Y0) && Clip(dy, r.Y1 - ay)) return 0;
                double d = Math.Min(PtRect(ax, ay, r), PtRect(bx, by, r));
                d = Math.Min(d, PtSeg(r.X0, r.Y0, ax, ay, bx, by)); d = Math.Min(d, PtSeg(r.X1, r.Y0, ax, ay, bx, by));
                d = Math.Min(d, PtSeg(r.X0, r.Y1, ax, ay, bx, by)); d = Math.Min(d, PtSeg(r.X1, r.Y1, ax, ay, bx, by));
                return d;
            }
        }

        /// <summary>Элементы основной модели на виде — препятствия: линейные (трубы, воздуховоды, лотки) — полосы, семейства — габариты.</summary>
        static int AddModel(Document doc, View view, Obstacles obs)
        {
            int n = 0;
            double maxSize = U.Mm(6000);
            var skipCats = new HashSet<long> { (long)BuiltInCategory.OST_Rooms, (long)BuiltInCategory.OST_Areas, (long)BuiltInCategory.OST_MEPSpaces,
                                               (long)BuiltInCategory.OST_PipeInsulations, (long)BuiltInCategory.OST_DuctInsulations,
                                               (long)BuiltInCategory.OST_DuctLinings, (long)BuiltInCategory.OST_Lines };
            foreach (Element e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
            {
                var c = e.Category;
                if (c == null || c.CategoryType != CategoryType.Model || skipCats.Contains(c.Id.Value)) continue;
                if (e is MEPCurve mc && mc.Location is LocationCurve lc && lc.Curve is Line l)
                {
                    obs.AddSegment(l.GetEndPoint(0), l.GetEndPoint(1), HalfWidth(mc));
                    n++;
                    continue;
                }
                if (!(e is FamilyInstance)) continue;
                var b = Box(e, view);
                if (!b.HasValue || b.Value.W > maxSize || b.Value.H > maxSize) continue;
                obs.Add(b.Value);
                n++;
            }
            return n;
        }

        /// <summary>Половина ширины линейного элемента в плане: наружный диаметр (или ширина) + изоляция.</summary>
        static double HalfWidth(MEPCurve mc)
        {
            double D(BuiltInParameter bip) { try { return mc.get_Parameter(bip)?.AsDouble() ?? 0; } catch { return 0; } }
            double w = Math.Max(Math.Max(D(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER), D(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)),
                                Math.Max(D(BuiltInParameter.RBS_CURVE_WIDTH_PARAM), D(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)));
            if (w <= 0) w = U.Mm(50);
            return w / 2 + D(BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS);
        }

        static Rect? Box(Element e, View v)
        {
            var b = e.get_BoundingBox(v);
            if (b == null) return null;
            return new Rect { X0 = b.Min.X, Y0 = b.Min.Y, X1 = b.Max.X, Y1 = b.Max.Y };
        }

        static Line LineOf(Pipe p) => (p.Location as LocationCurve)?.Curve as Line;

        // ------------------------------------------------------------ основной сценарий

        internal static UIDocument RequireContext(UIApplication app, Document original, ElementId viewId,
            string viewUniqueId, HashSet<ElementId> selection = null)
        {
            var current = app?.ActiveUIDocument;
            if (current == null || original == null || !original.IsValidObject ||
                !Equals(current.Document, original) || !(current.ActiveView is ViewPlan plan) ||
                plan.Id != viewId || plan.UniqueId != viewUniqueId || plan.IsTemplate)
                throw new InvalidOperationException("Исходный документ или план изменились; оформление отменено.");
            if (selection != null && !selection.SetEquals(current.Selection.GetElementIds()))
                throw new InvalidOperationException("Выделение изменилось после открытия окна; оформление отменено.");
            return current;
        }

        // Compatibility for code calling the previous public service signature.
        public static List<string> Run(UIDocument uidoc, ViewPlan view, AtOptions o) =>
            Run(uidoc, view, o, out _);

        public static List<string> Run(UIDocument uidoc, ViewPlan view, AtOptions o, out bool committed)
        {
            committed = false;
            var doc = uidoc.Document;
            if (!view.IsValidObject) throw new InvalidOperationException("Исходный план больше не активен.");
            var viewId = view.Id;
            var viewUid = view.UniqueId;
            var selection = o.SelectedOnly ? new HashSet<ElementId>(uidoc.Selection.GetElementIds()) : null;
            var app = uidoc.Application;
            RequireContext(app, doc, viewId, viewUid, selection);
            var log = new List<string>();
            double sc = Math.Max(1, view.Scale);
            double P(double mm) => U.Mm(mm) * sc;       // мм на листе → модель

            // элементы на виде
            var visPipes = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Pipe)).Cast<Pipe>().Where(p => LineOf(p) != null).ToList();
            var visAcc = new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_PipeAccessory).WhereElementIsNotElementType()
                .OfType<FamilyInstance>().ToList();
            if (o.SelectedOnly)
            {
                visPipes = visPipes.Where(p => selection.Contains(p.Id)).ToList();
                visAcc = visAcc.Where(a => selection.Contains(a.Id)).ToList();
            }

            if (o.DimOnly ? visPipes.Count == 0 : visPipes.Count == 0 && visAcc.Count == 0)
            { log.Add("В области нет подходящих элементов; прежнее оформление сохранено."); return log; }
            if (o.SelectedOnly) log.Add("Режим выделения: прежнее оформление всего вида сохранено.");
            // Validate ownership and exact scope BEFORE showing approval or starting a write.
            var ownership = AutoTagOwnership.Read(doc, view);
            var prior = AutoTagOwnership.ViewIdentities(doc, view);
            bool tagsOn = !o.DimOnly;
            if (tagsOn && (o.DimRisers || o.DimHoriz))
                throw new InvalidOperationException("Марки и размеры необходимо оформлять отдельными командами.");
            var replaceGroups = o.DeleteOld && !o.SelectedOnly
                ? ownership.Owned.Where(g => g.Dimension == o.DimOnly).ToList()
                : new List<AutoTagOwnershipPolicy.Group>();
            var deleteIds = new HashSet<ElementId>(replaceGroups.SelectMany(g => g.Entries.Select(e =>
                doc.GetElement(e.UniqueId)?.Id ?? throw new InvalidOperationException("Прежнее оформление изменилось."))));
            if (deleteIds.Any(id => !prior.ContainsKey(id)))
                throw new InvalidOperationException("Часть прежнего оформления не относится к исходному виду.");
            bool replacing = deleteIds.Count > 0;
            if (o.DeleteOld && !o.SelectedOnly && !replacing)
            {
                log.Add("Нет прежнего оформления с подтверждённым владением для замены. Ручные, старые и изменённые элементы сохранены. Для добавления запустите команду без замены.");
                return log;
            }
            if (replacing)
            {
                var confirm = new TaskDialog(o.DimOnly ? "Замена размеров" : "Замена марок")
                {
                    MainInstruction = "Заменить только подтверждённое оформление этого вида?",
                    MainContent = $"Вид: {view.Name}. Групп: {replaceGroups.Count}, элементов (включая линии полок): {deleteIds.Count}. " +
                        "Ручные, старые, изменённые элементы и остальные виды сохраняются. Если прежние назначения не будут полностью восстановлены, операция откатится.",
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                    DefaultButton = TaskDialogResult.No
                };
                if (confirm.Show() != TaskDialogResult.Yes) { log.Add("Замена отменена. Прежнее оформление сохранено."); return log; }
                RequireContext(app, doc, viewId, viewUid, selection);
                if (!AutoTagOwnershipPolicy.ExactIdentities(prior, AutoTagOwnership.ViewIdentities(doc, view)) ||
                    replaceGroups.Any(g => !AutoTagOwnership.Verify(doc, view, g)))
                    throw new InvalidOperationException("Состав прежнего оформления изменился после подтверждения.");
                // Protected/manual annotations are never duplicated by a replacement.
                o.SkipTagged = true; o.DimSkipExisting = true;
            }
            var keep = ownership.Owned.Except(replaceGroups).ToList();
            var deletedCoverage = replaceGroups.SelectMany(g => g.Entries.Select(e => e.Coverage)).Where(x => x.Length > 0).ToList();
            var protectedIds = prior.Where(p => !deleteIds.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
            if (ownership.ProtectedGroups > 0) log.Add($"Сохранено групп без подтверждённого владения: {ownership.ProtectedGroups}.");
            _pending = null;
            try
            {
            using (var group = new TransactionGroup(doc, "Оформление вида"))
            {
            if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Не удалось начать оформление.");
            using (var t = new Transaction(doc, o.DimOnly ? "Размеры на виде" : "Автомаркировка"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать оформление.");
                var guard = ModelEditSafety.Attach(t);
                RequireContext(app, doc, viewId, viewUid, selection);
                if (!AutoTagOwnershipPolicy.ExactIdentities(prior, AutoTagOwnership.ViewIdentities(doc, view)))
                    throw new InvalidOperationException("Состав исходных аннотаций изменился; оформление отменено.");
                if (replacing)
                {
                    if (replaceGroups.Any(g => !AutoTagOwnership.Verify(doc, view, g)))
                        throw new InvalidOperationException("Прежнее оформление изменилось; замена отменена.");
                    var deleted = doc.Delete(deleteIds);
                    if (!AutoTagOwnershipPolicy.ExactDelete(deleteIds, deleted))
                        throw new InvalidOperationException("Замена затрагивает дополнительные элементы; весь результат отменён.");
                }
                doc.Regenerate();

                // уже замаркированные элементы и препятствия (марки, тексты на виде)
                var tagged = new HashSet<ElementId>();
                var obstacles = new Obstacles();
                foreach (var tag in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                {
                    foreach (var id in tag.GetTaggedLocalElementIds()) tagged.Add(id);
                    var b = Box(tag, view); if (b.HasValue) obstacles.Add(b.Value);
                }
                foreach (var dm in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)))
                { var b = Box(dm, view); if (b.HasValue) obstacles.Add(b.Value); }
                foreach (var tn in new FilteredElementCollector(doc, view.Id).OfClass(typeof(TextNote)))
                { var b = Box(tn, view); if (b.HasValue) obstacles.Add(b.Value); }
                int modelObs = o.AvoidModel ? AddModel(doc, view, obstacles) : 0;

                _stBundles = _stBundlePipes = _stNoAxisRef = _stRejected = _stJogSkipped = _stChains = _stNoSupport = _stOccupied = _stAttemptRejected = 0;
                var created = new List<ElementId>();
                int nRiser = 0, nLift = 0, nHoriz = 0, nAcc = 0, nBundle = 0, skipped = 0, nStack = 0, nDim = 0;
                var hGroupsForDims = new List<List<Pipe>>();
                AtPipeTags TagsOf(Pipe p) => o.ByPipeType.TryGetValue(p.GetTypeId().Value, out var x) ? x : null;

                // ---------------- вертикальные: стояки и подъёмы
                var vertical = visPipes.Where(p => Math.Abs(LineOf(p).Direction.Z) > 0.99).ToList();
                var horizontal = visPipes.Where(p => Math.Abs(LineOf(p).Direction.Z) <= 0.99).ToList();
                var riserTags = new List<(Pipe pipe, ElementId sym, bool lift)>();
                var riserReps = new List<Pipe>();
                double cutZ = (view.GenLevel?.ProjectElevation ?? 0) + view.GetViewRange().GetOffset(PlanViewPlane.CutPlane);
                if ((tagsOn && (o.Risers || o.Lifts)) || o.DimRisers)
                {
                    var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Select(l => l.ProjectElevation).OrderBy(z => z).ToList();
                    // колонны — по всей модели (высота колонны и пересекаемые уровни)
                    double cell = U.Mm(30);
                    (long, long) K(XYZ q) => ((long)Math.Round(q.X / cell), (long)Math.Round(q.Y / cell));
                    var cols = new Dictionary<(long, long), (double z0, double z1)>();
                    foreach (Pipe p in new FilteredElementCollector(doc).OfClass(typeof(Pipe)))
                    {
                        var l = LineOf(p);
                        if (l == null || Math.Abs(l.Direction.Z) <= 0.99) continue;
                        var k = K(l.GetEndPoint(0));
                        double a = Math.Min(l.GetEndPoint(0).Z, l.GetEndPoint(1).Z), b = Math.Max(l.GetEndPoint(0).Z, l.GetEndPoint(1).Z);
                        cols[k] = cols.TryGetValue(k, out var c) ? (Math.Min(c.z0, a), Math.Max(c.z1, b)) : (a, b);
                    }
                    foreach (var g in vertical.GroupBy(p => K(LineOf(p).GetEndPoint(0))))
                    {
                        // участок, пересекающий секущую плоскость, — иначе первый
                        var pipe = g.FirstOrDefault(p => { var l = LineOf(p); return Math.Min(l.GetEndPoint(0).Z, l.GetEndPoint(1).Z) <= cutZ && Math.Max(l.GetEndPoint(0).Z, l.GetEndPoint(1).Z) >= cutZ; }) ?? g.First();
                        riserReps.Add(pipe);
                        if (!tagsOn || !(o.Risers || o.Lifts)) continue;
                        if (o.SkipTagged && g.Any(p => tagged.Contains(p.Id))) { skipped++; continue; }
                        var col = cols.TryGetValue(g.Key, out var cz) ? cz : (0.0, 0.0);
                        double tol = U.Mm(50);
                        int crossed = levels.Count(z => z > col.Item1 + tol && z < col.Item2 - tol);
                        bool lift = crossed <= o.LiftMaxLevels;
                        if (lift ? !o.Lifts : !o.Risers) continue;
                        var tt = TagsOf(pipe);
                        var sym = tt == null ? ElementId.InvalidElementId : lift ? tt.Lift : tt.Riser;
                        if (sym == ElementId.InvalidElementId) continue;
                        riserTags.Add((pipe, sym, lift));
                    }
                }
                // группы стояков рядом — стопкой (как «Ст К1-11 / Ст К1.1-8» на чертежах), остальные — по одной
                foreach (var cl in ClusterRisers(riserTags, o.RiserStacks ? U.Mm(o.RiserClusterMm) : 0))
                {
                    if (cl.Count >= 2 && PlaceRiserStack(doc, view, cl, o, obstacles, created, P))
                    { nRiser += cl.Count(x => !x.lift); nLift += cl.Count(x => x.lift); nStack++; continue; }
                    foreach (var (pipe, sym, lift) in cl)
                    {
                        var at = LineOf(pipe).GetEndPoint(0);
                        if (PlaceSingle(doc, view, pipe, sym, new XYZ(at.X, at.Y, 0), o.Leader, false, obstacles, created, P)) { if (lift) nLift++; else nRiser++; }
                    }
                }

                // ---------------- горизонтальные: линии, отбор участков, пучки
                if (o.Horiz || o.DimHoriz)
                {
                    var visSet = new HashSet<ElementId>(horizontal.Select(p => p.Id));
                    var done = new HashSet<ElementId>();
                    var chosen = new List<Pipe>();
                    foreach (var p in tagsOn && o.Horiz ? horizontal : new List<Pipe>())
                    {
                        if (done.Contains(p.Id)) continue;
                        var run = PipeAlignService.StraightRun(doc, p).Where(visSet.Contains).Select(id => (Pipe)doc.GetElement(id)).ToList();
                        if (run.Count == 0) run.Add(p);
                        foreach (var r in run) done.Add(r.Id);
                        var u = LineOf(p).Direction;
                        var ordered = run.OrderBy(r => Mid(LineOf(r)).DotProduct(u)).ToList();
                        if (o.HorizOncePerRun)
                        {
                            var longest = ordered.OrderByDescending(r => LineOf(r).Length).First();
                            if (U.ToMm(LineOf(longest).Length) >= o.HorizMinLenMm) chosen.Add(longest);
                            continue;
                        }
                        int i = 0;
                        foreach (var r in ordered)
                        {
                            if (U.ToMm(LineOf(r).Length) < o.HorizMinLenMm) continue;
                            if (i++ % Math.Max(1, o.HorizEveryN) == 0) chosen.Add(r);
                        }
                    }
                    if (o.DimHoriz)
                    {
                        // размер — один общий на весь пучок: берём все видимые горизонтальные трубы, а не только отобранные для марок
                        var allH = horizontal.Where(p => LineOf(p).Length > U.Mm(150)).ToList();
                        hGroupsForDims = Bundles(allH, U.Mm(o.DimBundleGapMm));
                    }
                    if (!o.Horiz || !tagsOn) chosen = new List<Pipe>();
                    chosen = chosen.Where(p => !(o.SkipTagged && tagged.Contains(p.Id)) && TagsOf(p)?.Horiz != null && TagsOf(p).Horiz != ElementId.InvalidElementId).ToList();

                    // пучки: параллельные, близкие, с перекрытием вдоль оси
                    var groups = o.Bundles ? Bundles(chosen, U.Mm(o.BundleGapMm)) : chosen.Select(c => new List<Pipe> { c }).ToList();
                    foreach (var g in groups)
                    {
                        if (g.Count >= 2 && PlaceBundle(doc, view, g, o, obstacles, created, P, TagsOf)) { nBundle++; nHoriz += g.Count; continue; }
                        foreach (var p in g)
                            if (PlaceSingle(doc, view, p, TagsOf(p).Horiz, Mid(LineOf(p)), o.Leader, Math.Abs(LineOf(p).Direction.Y) > Math.Abs(LineOf(p).Direction.X), obstacles, created, P)) nHoriz++;
                    }
                }

                // ---------------- арматура
                if (tagsOn && o.Accessories && o.AccessoryTag != ElementId.InvalidElementId)
                    foreach (var a in visAcc)
                    {
                        if (o.SkipTagged && tagged.Contains(a.Id)) { skipped++; continue; }
                        if (a.SuperComponent != null) continue;   // вложенные — через родителя
                        var pt = (a.Location as LocationPoint)?.Point ?? Mid3(Box(a, view));
                        if (pt == null) continue;
                        if (PlaceSingle(doc, view, a, o.AccessoryTag, pt, o.Leader, false, obstacles, created, P)) nAcc++;
                    }

                FlushSingles(doc, view, obstacles, P);        // одиночные марки — одним перестроением

                // ---------------- размеры: стояки до стен/колонн, горизонтальные — от стены (пучки цепочкой)
                if (o.DimRisers || o.DimHoriz)
                {
                    var faces = FaceIndex.Build(doc, view, o, cutZ);
                    log.Add($"Опоры для размеров: граней стен и колонн {faces.Faces}, осей {faces.Grids}.");
                    if (faces.Count > 0)
                    {
                        double z0 = view.GenLevel?.ProjectElevation ?? 0;
                        var existing = o.DimSkipExisting ? ExistingDims.Collect(doc, view) : new ExistingDims();
                        var lines = new DimLines();
                        _stBundles = _stBundlePipes = _stNoAxisRef = _stRejected = _stJogSkipped = _stChains = _stNoSupport = _stOccupied = _stAttemptRejected = 0;
                        // горизонтальные — первыми: стояки и подъёмы потом сверяются с уже заданными размерами участков
                        foreach (var p in horizontal)
                        {
                            XYZ u = Flat(LineOf(p).Direction), w = new XYZ(-u.Y,u.X,0);
                            if (existing.Has(p,w,true)) lines.Add(p);
                        }
                        if (o.DimHoriz)
                            foreach (var grp in hGroupsForDims.OrderByDescending(gr => gr.Max(q => LineOf(q).Length)))
                                nDim += DimHorizontal(doc, view, grp, faces, o, cutZ, z0, obstacles, created, P, existing, lines);
                        int riserGroups = 0, riserChains = nDim;
                        if (o.DimRisers)
                            foreach (var grp in ClusterPipes(riserReps, U.Mm(o.DimRiserGroupMm)))
                            {
                                riserGroups++;
                                nDim += DimRiserGroup(doc, view, grp, faces, o, cutZ, z0, obstacles, created, P, existing, lines);
                            }
                        if (o.DimRisers) log.Add($"Размеры стояков: групп {riserGroups} (стояков {riserReps.Count}), поставлено цепочек {nDim - riserChains}.");
                        if (existing.SkippedPipes > 0) log.Add($"Пропущено уже образмеренных направлений труб: {existing.SkippedPipes}.");
                        if (o.DimHoriz) log.Add($"Размеры горизонтальных труб: групп {_stBundles} (труб в них {_stBundlePipes}), поставлено цепочек {_stChains}.");
                        if (_stNoAxisRef > 0) log.Add($"Не получено ссылок на ось: {_stNoAxisRef}.");
                        if (_stNoSupport > 0) log.Add($"Не найдено опоры для направлений/групп: {_stNoSupport}.");
                        if (_stRejected > 0) log.Add($"Не размещено размерных цепочек: {_stRejected}.");
                        if (_stOccupied > 0 || _stAttemptRejected > 0) log.Add($"Попыток: занято позиций {_stOccupied}, отклонено Revit {_stAttemptRejected}.");
                        if (_stJogSkipped > 0) log.Add($"Размеры стояков и подъёмов не ставились там, где их уже задаёт участок трубы: {_stJogSkipped}.");
                    }
                }

                if (o.DimOnly && nDim == 0)
                {
                    if (t.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit не подтвердил отмену образмеривания.");
                    log.Add("Новых размеров нет; прежние размеры сохранены.");
                    return log;
                }
                if (tagsOn && !created.Any(id => doc.GetElement(id) is IndependentTag))
                {
                    if (t.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit не подтвердил отмену маркировки.");
                    log.Add("Новых марок нет; прежнее оформление сохранено.");
                    if (obstacles.SingleRejected > 0) log.Add($"Revit не создал одиночных марок: {obstacles.SingleRejected}.");
                    return log;
                }
                doc.Regenerate();
                var createdSet = new HashSet<ElementId>(created);
                var groupedIds = obstacles.CreatedGroups.SelectMany(ids => ids).ToList();
                if (createdSet.Count != created.Count || groupedIds.Count != created.Count || !createdSet.SetEquals(groupedIds))
                    throw new InvalidOperationException("Не подтверждён состав нового оформления.");
                if (replacing && (obstacles.SingleRejected > 0 || obstacles.SingleUnresolved > 0 ||
                    obstacles.SingleNoBounds > 0 || obstacles.GroupFallbacks > 0 ||
                    (o.DimOnly && (_stRejected > 0 || _stNoSupport > 0 || _stNoAxisRef > 0))))
                {
                    if (t.RollBack() != TransactionStatus.RolledBack) throw new InvalidOperationException("Не удалось отменить неполную замену.");
                    log.Add("Замена не завершена: прежнее оформление восстановлено. Не все ссылки, группы или свободные позиции подтверждены. Частичное оформление возможно только без замены.");
                    return log;
                }
                var createdIdentities = created.ToDictionary(id => id, id => doc.GetElement(id)?.UniqueId ??
                    throw new InvalidOperationException("Новый элемент оформления отсутствует."));
                if (t.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit не подтвердил запись оформления. " + guard.Reason);

                // Revit may finalize geometry during Commit. Capture ownership from committed
                // geometry, but retain the open transaction group so any failure still rolls back.
                void VerifyIdentities()
                {
                    foreach (var priorElement in protectedIds.Concat(createdIdentities))
                    {
                        var element = doc.GetElement(priorElement.Key);
                        if (element == null || element.UniqueId != priorElement.Value || element.OwnerViewId != view.Id)
                            throw new InvalidOperationException("Не подтверждена сохранность прежнего или нового оформления; операция отменена.");
                    }
                    if (deleteIds.Any(id => doc.GetElement(id) != null))
                        throw new InvalidOperationException("Состав удалённого оформления не подтверждён; операция отменена.");
                    var expected = protectedIds.Concat(createdIdentities).ToDictionary(p => p.Key, p => p.Value);
                    if (!AutoTagOwnershipPolicy.ExactIdentities(expected, AutoTagOwnership.ViewIdentities(doc, view)))
                        throw new InvalidOperationException("Обнаружены незапланированные аннотации или их потеря; операция отменена.");
                }
                VerifyIdentities();
                var newGroups = new List<AutoTagOwnershipPolicy.Group>();
                int unverified = 0;
                foreach (var ids in obstacles.CreatedGroups)
                {
                    var recorded = AutoTagOwnership.CaptureGroup(doc, view, ids, o.DimOnly);
                    if (recorded == null) unverified++;
                    else newGroups.Add(recorded);
                }
                var newCoverage = newGroups.SelectMany(g => g.Entries.Select(e => e.Coverage));
                if (replacing && (unverified > 0 || !AutoTagOwnershipPolicy.Covers(deletedCoverage, newCoverage)))
                {
                    if (group.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Не удалось отменить неполную замену.");
                    log.Add("Замена не завершена: прежнее оформление восстановлено. Не все прежние назначения и направления подтверждены. Частичное оформление возможно только без замены.");
                    return log;
                }
                if (unverified > 0)
                    log.Add($"Новые группы без полного подтверждения владения ({unverified}) сохранены как защищённое оформление; автоматически удаляться не будут.");
                var saved = keep.Concat(newGroups).ToList();
                // Only freshly generated and previously positively verified groups enter the new schema.
                using (var metadata = new Transaction(doc, "Запись владения оформлением ВКиПТ"))
                {
                    if (metadata.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Не удалось начать запись владения оформлением.");
                    var metadataGuard = ModelEditSafety.Attach(metadata);
                    AutoTagOwnership.Save(view, saved);
                    if (metadata.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit не подтвердил запись владения. " + metadataGuard.Reason);
                }
                VerifyIdentities();
                if (saved.Any(g => !AutoTagOwnership.Verify(doc, view, g)))
                    throw new InvalidOperationException("Итоговый состав оформления не подтверждён; операция отменена.");
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit не подтвердил оформление вида.");
                committed = true;
                if (replacing) log.Add($"Заменено прежних групп: {replaceGroups.Count}; все прежние назначения подтверждены.");
                if (o.AvoidModel) log.Add($"Учтено элементов модели на виде: {modelObs}.");
                if (obstacles.GroupFallbacks > 0) log.Add($"Не удалось разместить групп: {obstacles.GroupFallbacks}; выполнен переход к одиночным маркам.");
                if (obstacles.SingleRejected > 0) log.Add($"Revit не создал одиночных марок: {obstacles.SingleRejected}.");
                if (obstacles.SingleUnresolved > 0) log.Add($"Внимание: {obstacles.SingleUnresolved} одиночных марок оставлены в исходной позиции — свободное место не найдено.");
                if (obstacles.SingleNoBounds > 0) log.Add($"Не определён габарит одиночных марок: {obstacles.SingleNoBounds}.");
                if (nStack > 0) log.Add($"Групп стояков стопкой: {nStack}.");
                if (o.DimRisers || o.DimHoriz) log.Add($"Размеров: {nDim}.");
                log.Add($"Марок: стояки {nRiser}, подъёмы/опуски {nLift}, горизонтальные {nHoriz} (пучков «этажеркой»: {nBundle}), арматура {nAcc}." +
                        (skipped > 0 ? $" Пропущено (уже есть марка): {skipped}." : ""));
            }
            }
            }
            finally { _pending = null; }
            return log;
        }

        static XYZ Mid(Line l) => (l.GetEndPoint(0) + l.GetEndPoint(1)) / 2;
        static XYZ Mid3(Rect? r) => r.HasValue ? new XYZ((r.Value.X0 + r.Value.X1) / 2, (r.Value.Y0 + r.Value.Y1) / 2, 0) : null;

        // ------------------------------------------------------------ одиночная марка без наложений

        sealed class PendingTag { public IndependentTag Tag; public XYZ At; public bool Leader; }
        [ThreadStatic] static List<PendingTag> _pending;

        /// <summary>
        /// Одиночная марка: создаётся сразу, а размещается позже, в FlushSingles — одним перестроением модели на все марки
        /// (раньше перестроение шло после КАЖДОЙ марки — на планах с сотнями марок это и было основное время работы).
        /// </summary>
        static bool PlaceSingle(Document doc, View v, Element e, ElementId sym, XYZ at, bool leader, bool vertical,
                                Obstacles obstacles, List<ElementId> created, Func<double, double> P)
        {
            IndependentTag tag;
            try
            {
                tag = IndependentTag.Create(doc, sym, v.Id, new Reference(e), leader,
                    vertical ? TagOrientation.Vertical : TagOrientation.Horizontal, new XYZ(at.X + P(8), at.Y + P(8), at.Z));
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
            catch { obstacles.SingleRejected++; return false; }
            if (tag == null) { obstacles.SingleRejected++; return false; }
            created.Add(tag.Id);
            obstacles.CreatedGroups.Add(new List<ElementId> { tag.Id });
            (_pending ?? (_pending = new List<PendingTag>())).Add(new PendingTag { Tag = tag, At = at, Leader = leader });
            return true;
        }

        /// <summary>Разместить все отложенные одиночные марки: одно перестроение, затем подбор свободного места для каждой.</summary>
        static void FlushSingles(Document doc, View v, Obstacles obstacles, Func<double, double> P)
        {
            var list = _pending;
            _pending = null;
            if (list == null || list.Count == 0) return;
            doc.Regenerate();
            foreach (var pt in list.Select(x => (item: x, box: Box(x.Tag, v)))
                .OrderByDescending(x => x.box.HasValue ? x.box.Value.W * x.box.Value.H : 0)
                .ThenBy(x => x.item.Tag.Id.Value))
                PositionSingle(pt.item.Tag, pt.item.At, pt.item.Leader, pt.box, obstacles, P);
        }

        static void PositionSingle(IndependentTag tag, XYZ at, bool leader, Rect? b0, Obstacles obstacles, Func<double, double> P)
        {
            if (!b0.HasValue || b0.Value.W <= 0 || b0.Value.H <= 0) { obstacles.SingleNoBounds++; return; }
            var b = b0.Value;
            foreach (var p in AnnotationPlacement.Candidates(b.W, b.H, P(1), leader))
            {
                var r = new Rect { X0 = at.X + p.Item1, Y0 = at.Y + p.Item2, X1 = at.X + p.Item1 + b.W, Y1 = at.Y + p.Item2 + b.H };
                if (obstacles.Hits(r, P(0.8))) continue;
                MoveTag(tag, r.X0 - b.X0, r.Y0 - b.Y0);
                obstacles.Add(r);
                return;
            }
            obstacles.SingleUnresolved++;
            obstacles.Add(b);
        }

        static void MoveTag(IndependentTag tag, double dx, double dy)
        {
            var h = tag.TagHeadPosition;
            tag.TagHeadPosition = new XYZ(h.X + dx, h.Y + dy, h.Z);
        }

        // ------------------------------------------------------------ пучки

        static List<List<Pipe>> Bundles(List<Pipe> pipes, double gap)
        {
            var geometry=new List<BundleSegment>(pipes.Count);
            foreach(var pipe in pipes)
            {
                var line=LineOf(pipe);
                var a=line.GetEndPoint(0);var b=line.GetEndPoint(1);
                var u=Flat(line.Direction);
                geometry.Add(new BundleSegment(a.X,a.Y,b.X,b.Y,u.X,u.Y,line.Length));
            }
            var result=BundleSearch.Find(geometry,gap,U.Mm(300),CosPar);
            return result.Groups.Select(g=>g.Select(k=>pipes[k]).ToList()).ToList();
        }

        static XYZ Flat(XYZ d) { var f = new XYZ(d.X, d.Y, 0); return f.GetLength() < 1e-9 ? XYZ.BasisX : f.Normalize(); }
        static (double, double) Span(Line l, XYZ u)
        {
            double a = Flat3(l.GetEndPoint(0)).DotProduct(u), b = Flat3(l.GetEndPoint(1)).DotProduct(u);
            return (Math.Min(a, b), Math.Max(a, b));
        }
        static XYZ Flat3(XYZ p) => new XYZ(p.X, p.Y, 0);

        /// <summary>
        /// «Этажерка»: общая выноска поперёк пучка в середине общего участка, марки стопкой за крайней трубой,
        /// у каждой марки — полка (линия детализации). Нижняя полка — для ближней к марке трубы и т. д.
        /// </summary>
        static bool TryGroup(Document doc, View view, Obstacles obstacles, List<ElementId> created, Func<double,double> P,
                             Func<List<ElementId>,List<Rect>,bool> place)
        {
            var ids = new List<ElementId>();
            var planned = new List<Rect>();
            using (var sub = new SubTransaction(doc))
            {
                if (sub.Start() != TransactionStatus.Started) throw new InvalidOperationException("Не удалось начать размещение группы марок.");
                if (!place(ids, planned))
                {
                    if (sub.RollBack() != TransactionStatus.RolledBack) throw new InvalidOperationException("Не удалось отменить размещение группы марок.");
                    obstacles.GroupFallbacks++;
                    return false;
                }
                doc.Regenerate();
                var actual = new List<Rect>();
                bool valid = true;
                foreach (var id in ids)
                {
                    if (!(doc.GetElement(id) is IndependentTag tag)) continue;
                    var box = Box(tag, view);
                    if (!box.HasValue || box.Value.W <= 0 || box.Value.H <= 0 ||
                        obstacles.Hits(box.Value,P(0.5)) || actual.Any(r => r.Hits(box.Value,P(0.5))))
                    { valid = false; break; }
                    actual.Add(box.Value);
                }
                if (!valid || actual.Count != planned.Count)
                {
                    if (sub.RollBack() != TransactionStatus.RolledBack) throw new InvalidOperationException("Не удалось отменить размещение группы марок.");
                    obstacles.GroupFallbacks++;
                    return false;
                }
                if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit не подтвердил размещение группы марок.");
                created.AddRange(ids);
                obstacles.CreatedGroups.Add(ids.ToList());
                foreach (var r in actual) obstacles.Add(r);
                return true;
            }
        }

        static bool PlaceBundle(Document doc, View view, List<Pipe> g, AtOptions o, Obstacles obstacles, List<ElementId> created,
                                Func<double, double> P, Func<Pipe, AtPipeTags> tagsOf)
            => TryGroup(doc, view, obstacles, created, P, (ids,rects) => PlaceBundleCore(doc,view,g,o,obstacles,ids,P,tagsOf,rects));

        static bool PlaceBundleCore(Document doc, View view, List<Pipe> g, AtOptions o, Obstacles obstacles, List<ElementId> created,
                                Func<double, double> P, Func<Pipe, AtPipeTags> tagsOf, List<Rect> planned)
        {
            XYZ u = Flat(LineOf(g[0]).Direction);
            if (u.X < -1e-9 || (Math.Abs(u.X) < 1e-9 && u.Y < 0)) u = u.Negate();
            bool vert = Math.Abs(u.Y) > Math.Abs(u.X);               // трубы идут вертикально на листе
            XYZ stackDir = vert ? new XYZ(-1, 0, 0) : XYZ.BasisY;     // стопка — вверх (или влево)
            XYZ w = new XYZ(-u.Y, u.X, 0);
            if (w.DotProduct(stackDir) < 0) w = w.Negate();

            // общий участок пучка и место выноски — его середина
            double s0 = double.MinValue, s1 = double.MaxValue;
            foreach (var p in g) { var (a0, a1) = Span(LineOf(p), u); s0 = Math.Max(s0, a0); s1 = Math.Min(s1, a1); }
            if (s1 - s0 < U.Mm(300)) return false;
            double s = (s0 + s1) / 2;
            var hits = g.Select(p =>
            {
                var l = LineOf(p);
                XYZ a = Flat3(l.GetEndPoint(0)), d = Flat(l.Direction);
                double k = (s - a.DotProduct(u)) / d.DotProduct(u);
                return (pipe: p, pt: a + d * k);
            }).OrderBy(h => h.pt.DotProduct(w)).ToList();

            XYZ start = hits[0].pt;
            XYZ SpineAt(double val) => start + w * (val - start.DotProduct(w));
            double cur = hits[hits.Count - 1].pt.DotProduct(w) + P(6);
            double gap = P(0.8);
            TagOrientation orient = vert ? TagOrientation.Vertical : TagOrientation.Horizontal;

            // марки без выноски; порядок полок снизу вверх = порядок труб от выноски
            var tags = new List<IndependentTag>();
            foreach (var h in Enumerable.Reverse(hits))
            {
                try
                {
                    var tag = IndependentTag.Create(doc, tagsOf(h.pipe).Horiz, view.Id, new Reference(h.pipe), false, orient, SpineAt(cur));
                    created.Add(tag.Id);
                    tags.Add(tag);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                catch { return false; }
            }
            if (tags.Count != g.Count) return false;
            doc.Regenerate();

            var shelves = new List<(double at, double len)>();
            foreach (var tag in tags)
            {
                var bb = Box(tag, view);
                if (!bb.HasValue || bb.Value.W <= 0 || bb.Value.H <= 0) return false;
                var b = bb.Value;
                double extU = MaxAlong(b, u) - MinAlong(b, u), extW = MaxAlong(b, w) - MinAlong(b, w);
                XYZ shift = XYZ.Zero;
                bool found = false;
                for (int tries = 0; tries < 40; tries++)   // занято моделью или другой маркой — поднимаем стопку выше
                {
                    double targetU = SpineAt(cur).DotProduct(u) + P(1), targetW = cur + gap;
                    shift = u * (targetU - MinAlong(b, u)) + w * (targetW - MinAlong(b, w));
                    var candidate = b.Move(shift.X, shift.Y);
                    if (!obstacles.Hits(candidate, P(0.5)) && !planned.Any(r => r.Hits(candidate,P(0.5)))) { found = true; break; }
                    cur += P(2);
                }
                if (!found) return false;
                MoveTag(tag, shift.X, shift.Y);
                planned.Add(b.Move(shift.X, shift.Y));
                shelves.Add((cur, extU + P(2)));
                cur += extW + gap * 2;
            }
            if (shelves.Count == 0) return false;

            double z = view.GenLevel?.ProjectElevation ?? 0;
            XYZ Z(XYZ p) => new XYZ(p.X, p.Y, z);
            bool DL(XYZ a, XYZ c) => GroupLine(doc, view, Z(a), Z(c), o, created);
            if (!DL(start, SpineAt(shelves[shelves.Count - 1].at))) return false;
            foreach (var (at, len) in shelves)
                if (!DL(SpineAt(at), SpineAt(at) + u * len)) return false;
            return true;
        }

        static bool GroupLine(Document doc, View view, XYZ a, XYZ b, AtOptions o, List<ElementId> created)
        {
            if (a.DistanceTo(b) < U.Mm(1)) return false;
            try
            {
                var dc = doc.Create.NewDetailCurve(view, Line.CreateBound(a,b));
                if (dc == null) return false;
                if (o.ShelfStyle != null) dc.LineStyle = o.ShelfStyle;
                created.Add(dc.Id);
                return true;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
            catch { return false; }
        }

        static double MinAlong(Rect r, XYZ d) =>
            new[] { r.X0 * d.X + r.Y0 * d.Y, r.X1 * d.X + r.Y0 * d.Y, r.X0 * d.X + r.Y1 * d.Y, r.X1 * d.X + r.Y1 * d.Y }.Min();
        static double MaxAlong(Rect r, XYZ d) =>
            new[] { r.X0 * d.X + r.Y0 * d.Y, r.X1 * d.X + r.Y0 * d.Y, r.X0 * d.X + r.Y1 * d.Y, r.X1 * d.X + r.Y1 * d.Y }.Max();

        // ------------------------------------------------------------ группы стояков — стопкой

        static List<List<(Pipe pipe, ElementId sym, bool lift)>> ClusterRisers(List<(Pipe pipe, ElementId sym, bool lift)> items, double dist)
        {
            var pts=items.Select(x=>LineOf(x.pipe).GetEndPoint(0)).Select(p=>Tuple.Create(p.X,p.Y)).ToList();
            return DocumentationSafety.Cluster(pts,dist).Select(g=>g.Select(k=>items[k]).ToList()).ToList();
        }

        /// <summary>
        /// Стопка марок для группы стояков: полка под каждой маркой и линия-выноска от конца полки к своему стояку.
        /// Стопка ставится в свободный угол от группы (вверх-влево, вверх-вправо, вниз-влево, вниз-вправо).
        /// </summary>
        static bool PlaceRiserStack(Document doc, View view, List<(Pipe pipe, ElementId sym, bool lift)> cl, AtOptions o,
                                    Obstacles obstacles, List<ElementId> created, Func<double, double> P)
            => TryGroup(doc, view, obstacles, created, P, (ids,rects) => PlaceRiserStackCore(doc,view,cl,o,obstacles,ids,P,rects));

        static bool PlaceRiserStackCore(Document doc, View view, List<(Pipe pipe, ElementId sym, bool lift)> cl, AtOptions o,
                                    Obstacles obstacles, List<ElementId> created, Func<double, double> P,List<Rect> planned)
        {
            var pts = cl.Select(x => { var q = LineOf(x.pipe).GetEndPoint(0); return new XYZ(q.X, q.Y, 0); }).ToList();
            XYZ c = new XYZ(pts.Average(q => q.X), pts.Average(q => q.Y), 0);
            var tags = new List<(IndependentTag tag, XYZ riser)>();
            for (int i = 0; i < cl.Count; i++)
            {
                try
                {
                    var t = IndependentTag.Create(doc, cl[i].sym, view.Id, new Reference(cl[i].pipe), false, TagOrientation.Horizontal, c);
                    created.Add(t.Id);
                    tags.Add((t, pts[i]));
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                catch { return false; }
            }
            if (tags.Count != cl.Count) return false;
            doc.Regenerate();
            var boxes = tags.Select(t => Box(t.tag, view)).ToList();
            if (boxes.Any(b => !b.HasValue || b.Value.W <= 0 || b.Value.H <= 0)) return false;
            double gap = P(0.8), maxW = boxes.Max(b => b.Value.W) + P(1);
            // ближние к группе полки — для ближних стояков
            var order = Enumerable.Range(0, tags.Count).ToList();

            (double sx, double sy)[] quads = { (-1, 1), (1, 1), (-1, -1), (1, -1) };
            List<Rect> best = null; (double sx, double sy) bq = quads[0]; double bx0 = 0;
            for (int lift = 0; lift < 12 && best == null; lift++)
                foreach (var q in quads)
                {
                    double x0 = c.X + q.sx * P(12) - (q.sx < 0 ? maxW : 0);
                    double y = c.Y + q.sy * (P(10) + lift * P(3));
                    var rects = new List<Rect>();
                    foreach (int k in order)
                    {
                        var b = boxes[k].Value;
                        double y0 = q.sy > 0 ? y + gap : y - gap - b.H;
                        rects.Add(new Rect { X0 = x0, Y0 = y0, X1 = x0 + b.W, Y1 = y0 + b.H });
                        y = q.sy > 0 ? y + b.H + 2 * gap : y - b.H - 2 * gap;
                    }
                    if (rects.All(r => !obstacles.Hits(r, P(0.5)))) { best = rects; bq = q; bx0 = x0; }
                    if (best != null) goto done;
                }
            done:
            if (best == null) return false;
            double z = view.GenLevel?.ProjectElevation ?? 0;
            bool DL(double ax,double ay,double bx,double by) =>
                GroupLine(doc,view,new XYZ(ax,ay,z),new XYZ(bx,by,z),o,created);
            for (int i = 0; i < order.Count; i++)
            {
                int k = order[i];
                var b = boxes[k].Value; var r = best[i];
                MoveTag(tags[k].tag, r.X0 - b.X0, r.Y0 - b.Y0);
                planned.Add(r);
                double shelfY = bq.sy > 0 ? r.Y0 - gap : r.Y0 - gap;
                double sx0 = bx0 - P(0.5), sx1 = bx0 + maxW;
                if (!DL(sx0, shelfY, sx1, shelfY)) return false;
                double ex = bq.sx < 0 ? sx1 : sx0;                               // конец полки со стороны стояков
                if (!DL(ex, shelfY, tags[k].riser.X, tags[k].riser.Y)) return false;
            }
            return true;
        }

        // ------------------------------------------------------------ размеры

        /// <summary>Вертикальные плоские грани стен и колонн (связи АР/КР и/или основная модель) — опоры для размеров.</summary>
        class FaceIndex
        {
            sealed class FaceEntry
            {
                internal PlanarFace Face;
                internal Transform Inverse;
                internal XYZ Normal,Origin;
                internal RevitLinkInstance Link;
                internal double X0,Y0,X1,Y1;
                internal Reference Reference;
            }
            readonly List<FaceEntry> _faces=new List<FaceEntry>();
            AnnotationBoundsIndex _faceBounds;
            readonly AnnotationIndexGate _faceGate=new AnnotationIndexGate();
            readonly List<(XYZ a,double gx,double gy,double len,Reference r)> _grids=new List<(XYZ,double,double,double,Reference)>();
            AtOptions _o;
            public int Count => _faces.Count + _grids.Count;
            public int Faces => _faces.Count;
            public int Grids => _grids.Count;

            public static FaceIndex Build(Document doc, ViewPlan view, AtOptions o, double cutZ)
            {
                var fi = new FaceIndex { _o = o };
                var region = Region.FromView(doc, view);
                var cats = new ElementMulticategoryFilter(new List<BuiltInCategory> { BuiltInCategory.OST_Walls, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns });
                void Take(Document d, Transform tr, RevitLinkInstance inst)
                {
                    var inverse=tr.Inverse;
                    // оси (только прямые)
                    if (o.DimToGrids)
                        foreach (Grid gr in new FilteredElementCollector(d).OfClass(typeof(Grid)))
                        {
                            if (!(gr.Curve is Line gl)) continue;
                            try
                            {
                                var r = new Reference(gr);
                                if (inst != null) r = r.CreateLinkReference(inst);
                                XYZ a = tr.OfPoint(gl.GetEndPoint(0)), b = tr.OfPoint(gl.GetEndPoint(1));
                                double gx=b.X-a.X,gy=b.Y-a.Y,len=Math.Sqrt(gx*gx+gy*gy);
                                if(len>=1e-6)fi._grids.Add((new XYZ(a.X,a.Y,0),gx/len,gy/len,len,r));
                            }
                            catch { }
                        }
                    if (!o.DimToWalls) return;
                    foreach (Element e in new FilteredElementCollector(d).WherePasses(cats).WhereElementIsNotElementType())
                    {
                        var bb = e.get_BoundingBox(null);
                        if (bb == null) continue;
                        var hb = VKiPT.Utilities.Box.FromBoundingBox(bb, tr);
                        if (!region.IntersectsXY(hb) || hb.MaxZ < cutZ - U.Mm(100) || hb.MinZ > cutZ + U.Mm(100)) continue;
                        GeometryElement ge;
                        try { ge = e.get_Geometry(new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine }); }
                        catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                        catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
                        catch{continue;}
                        foreach (var solid in Solids(ge))
                            foreach (Face f in solid.Faces)
                                if (f is PlanarFace pf && pf.Reference != null && Math.Abs(pf.FaceNormal.Z) < 0.01)
                                    fi._faces.Add(new FaceEntry{Face=pf,Inverse=inverse,Normal=tr.OfVector(pf.FaceNormal),
                                        Origin=tr.OfPoint(pf.Origin),Link=inst,X0=hb.MinX,Y0=hb.MinY,X1=hb.MaxX,Y1=hb.MaxY});
                    }
                }
                if (o.DimFromHost) Take(doc, Transform.Identity, null);
                if (o.DimFromLinks)
                {
                    var links = LinkService.ReadLinks(doc, LinkSettings.Load()).Where(l => l.Loaded).ToList();
                    var arkr = links.Where(l => l.Group == "АР" || l.Group == "КР").ToList();
                    foreach (var li in (arkr.Count > 0 ? arkr : links))
                        foreach (var inst in li.Instances)
                        {
                            var ld = inst.GetLinkDocument();
                            if (ld != null) Take(ld, inst.GetTotalTransform(), inst);
                        }
                }
                return fi;
            }

            static IEnumerable<Solid> Solids(GeometryElement ge)
            {
                if (ge == null) yield break;
                foreach (GeometryObject g in ge)
                {
                    if (g is Solid s && s.Faces.Size > 0) yield return s;
                    else if (g is GeometryInstance gi) foreach (var x in Solids(gi.GetInstanceGeometry())) yield return x;
                }
            }

            /// <summary>Опора для размера по лучу p + d·t: стена/колонна и/или ось — по выбранному приоритету.</summary>
            public (double t, Reference r, XYZ hit, int rank)? Hit(XYZ p, XYZ d, double max)
            {
                var w = _o.DimToWalls ? HitFace(p, d, max) : null;
                var g = _o.DimToGrids ? HitGrid(p, d, U.Mm(_o.DimGridMaxMm)) : null;
                int wr = _o.DimPriority == 1 ? 1 : 0, gr = _o.DimPriority == 2 ? 1 : 0;
                if (!w.HasValue && !g.HasValue) return null;
                if (!g.HasValue || (w.HasValue && DimensionPlacement.PreferFirst(wr,w.Value.t,gr,g.Value.t)))
                    return (w.Value.t,w.Value.r,w.Value.hit,wr);
                return (g.Value.t,g.Value.r,g.Value.hit,gr);
            }

            /// <summary>Ближайшая ось, которую пересекает луч (ось перпендикулярна лучу, точка пересечения — в пределах оси).</summary>
            (double t, Reference r, XYZ hit)? HitGrid(XYZ p, XYZ d, double max)
            {
                (double t, Reference r, XYZ hit)? best = null;
                foreach (var (a,gx,gy,len,r) in _grids)
                {
                    if (Math.Abs(gx * d.X + gy * d.Y) > 0.02) continue;          // ось не перпендикулярна лучу
                    double cr = d.X * gy - d.Y * gx;                               // d × g
                    if (Math.Abs(cr) < 1e-9) continue;
                    double t = ((a.X - p.X) * gy - (a.Y - p.Y) * gx) / cr;
                    if (t < U.Mm(5) || t > max || (best.HasValue && t >= best.Value.t)) continue;
                    double qx = p.X + d.X * t, qy = p.Y + d.Y * t;
                    double s = (qx - a.X) * gx + (qy - a.Y) * gy;                  // положение вдоль оси
                    if (s < -U.Mm(500) || s > len + U.Mm(500)) continue;            // мимо оси
                    best = (t, r, new XYZ(qx, qy, p.Z));
                }
                return best;
            }

            IEnumerable<FaceEntry> FaceCandidates(AnnotationBounds query)
            {
                // For short runs retain the original direct list scan, with no index
                // allocation. Long runs build one immutable numeric index at most once.
                if(!_faceGate.UseIndex(_faces.Count))return _faces;
                if(_faceBounds==null)_faceBounds=new AnnotationBoundsIndex(_faces.Select(entry=>
                    new AnnotationBounds(entry.X0,entry.Y0,entry.X1,entry.Y1)));
                return _faceBounds.TryQuery(query,out var candidates,out _)
                    ? candidates.Select(index=>_faces[index]) : _faces;
            }

            (double t, Reference r, XYZ hit)? HitFace(XYZ p, XYZ d, double max)
            {
                (double t, Reference r, XYZ hit)? best = null;
                double sx0 = Math.Min(p.X, p.X + d.X * max), sx1 = Math.Max(p.X, p.X + d.X * max);
                double sy0 = Math.Min(p.Y, p.Y + d.Y * max), sy1 = Math.Max(p.Y, p.Y + d.Y * max);
                foreach(var entry in FaceCandidates(new AnnotationBounds(sx0,sy0,sx1,sy1)))
                {
                    // Both direct and indexed paths keep the identical inclusive guard and original order.
                    if(entry.X1<sx0||entry.X0>sx1||entry.Y1<sy0||entry.Y0>sy1)continue;
                    XYZ n=entry.Normal;
                    double dn = n.DotProduct(d);
                    if (Math.Abs(dn) < 0.99) continue;
                    double t = (entry.Origin - p).DotProduct(n) / dn;
                    if (t < U.Mm(5) || t > max || (best.HasValue && t >= best.Value.t)) continue;
                    XYZ q = p + d * t;
                    var pr = entry.Face.Project(entry.Inverse.OfPoint(q));
                    if (pr == null || pr.Distance > U.Mm(5)) continue;
                    Reference r;
                    try
                    {
                        r=entry.Reference;
                        if(r==null)entry.Reference=r=entry.Link==null?entry.Face.Reference:entry.Face.Reference.CreateLinkReference(entry.Link);
                        if(r==null)continue;
                    }
                    catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                    catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
                    catch{continue;}
                    best = (t, r, q);
                }
                return best;
            }
        }

        /// <summary>
        /// Линии, по которым уже есть размер до параллельной опоры (горизонтальные участки). Стояк или подъём, стоящий на такой линии
        /// рядом с участком (в месте подъёма), в направлении поперёк участка не образмеривается — этот размер уже задан участком.
        /// </summary>
        class DimLines
        {
            struct E { public XYZ U; public double W, S0, S1; }
            readonly List<E> _e = new List<E>();

            public void Add(Pipe p)
            {
                var l = LineOf(p);
                XYZ u = Flat(l.Direction);
                if (u.X < -1e-9 || (Math.Abs(u.X) < 1e-9 && u.Y < 0)) u = u.Negate();
                XYZ w = new XYZ(-u.Y, u.X, 0), a = Flat3(l.GetEndPoint(0)), b = Flat3(l.GetEndPoint(1));
                double sa = a.DotProduct(u), sb = b.DotProduct(u);
                _e.Add(new E { U = u, W = a.DotProduct(w), S0 = Math.Min(sa, sb), S1 = Math.Max(sa, sb) });
            }

            /// <summary>Размер в направлении dir для точки pt уже задан соседним горизонтальным участком.</summary>
            public bool Covers(XYZ dir, XYZ pt, double tolAcross, double gapAlong)
            {
                XYZ p = Flat3(pt);
                foreach (var e in _e)
                {
                    if (Math.Abs(e.U.DotProduct(dir)) > 0.02) continue;          // направление размера должно быть поперёк участка
                    XYZ w = new XYZ(-e.U.Y, e.U.X, 0);
                    if (Math.Abs(p.DotProduct(w) - e.W) > tolAcross) continue;   // стояк не на линии участка
                    double s = p.DotProduct(e.U);
                    if (Math.Max(Math.Max(e.S0 - s, s - e.S1), 0) <= gapAlong) return true;
                }
                return false;
            }
        }

        static int _stBundles, _stBundlePipes, _stNoAxisRef, _stRejected, _stJogSkipped, _stChains, _stNoSupport, _stOccupied, _stAttemptRejected;

        /// <summary>Размеры, уже стоящие на виде (свои и прежние плагина): какие трубы они уже привязывают.</summary>
        class ExistingDims
        {
            readonly DimensionCoverage _coverage = new DimensionCoverage();
            public int SkippedPipes;
            public bool Has(Element p, XYZ axis, bool anchored = false) => _coverage.Has(p.Id.Value,axis.X,axis.Y,anchored);

            public static ExistingDims Collect(Document doc, View view)
            {
                var d = new ExistingDims();
                foreach (Dimension dim in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)))
                {
                    try
                    {
                        if (!(dim.Curve is Line line)) continue;
                        XYZ axis = line.Direction;
                        var pipes = new HashSet<long>();
                        bool anchored = false;
                        foreach (Reference r in dim.References)
                        {
                            if (r == null) continue;
                            var e = doc.GetElement(r.ElementId);
                            if (r.LinkedElementId != ElementId.InvalidElementId)
                            {
                                var ld = (e as RevitLinkInstance)?.GetLinkDocument();
                                e = ld?.GetElement(r.LinkedElementId);
                            }
                            else if (e is Pipe) pipes.Add(e.Id.Value);
                            var cat = e?.Category?.Id.Value;
                            if (cat == (long)BuiltInCategory.OST_Walls || cat == (long)BuiltInCategory.OST_StructuralColumns ||
                                cat == (long)BuiltInCategory.OST_Columns || cat == (long)BuiltInCategory.OST_Grids) anchored = true;
                        }
                        foreach (long id in pipes) d._coverage.Add(id,axis.X,axis.Y,anchored);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                    catch (Exception ex) { throw new InvalidOperationException("Не удалось проверить существующий размер " + dim.Id.Value + ".", ex); }
                }
                return d;
            }
        }

        /// <summary>Ссылка на ось трубы на виде (для размера).</summary>
        static Reference CenterRef(Pipe p, View view)
        {
            var l0 = LineOf(p);
            try
            {
                foreach (GeometryObject g in p.get_Geometry(new Options { ComputeReferences = true, IncludeNonVisibleObjects = true, View = view }))
                    if (g is Line l && l.Reference != null && Math.Abs(l.Direction.DotProduct(l0.Direction)) > 0.999 &&
                        l0.Distance(l.Evaluate(0.5, true)) < U.Mm(2))
                        return l.Reference;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Не получена ссылка на ось: " + ex.Message); }
            return null;
        }

        /// <summary>Размер: опорные ссылки, точки вдоль направления dir, линия сдвинута на side·offset (со свободной стороны).</summary>
        static bool MakeDim(Document doc, View view, ReferenceArray ra, XYZ a, XYZ b, XYZ side, AtOptions o, double z0,
                            Obstacles obstacles, List<ElementId> created, Func<double, double> P, double spread = 0)
        {
            if (a.DistanceTo(b) < U.Mm(20)) return false;
            foreach (double offset in DimensionPlacement.Offsets(P(o.DimOffsetMm),P(4),Math.Max(0,spread)))
            {
                XYZ sh = side * offset;
                XYZ pa = new XYZ(a.X+sh.X,a.Y+sh.Y,z0), pb = new XYZ(b.X+sh.X,b.Y+sh.Y,z0);
                // Symmetric estimated text band, not exact dimension geometry.
                double mx=Math.Abs(side.X)*P(3), my=Math.Abs(side.Y)*P(3);
                var r = new Rect { X0=Math.Min(pa.X,pb.X)-mx, Y0=Math.Min(pa.Y,pb.Y)-my,
                                   X1=Math.Max(pa.X,pb.X)+mx, Y1=Math.Max(pa.Y,pb.Y)+my };
                if (obstacles.Hits(r,P(0.3))) { _stOccupied++; continue; }
                using (var sub = new SubTransaction(doc))
                {
                    if(sub.Start()!=TransactionStatus.Started) throw new InvalidOperationException("Не удалось начать размещение размера.");
                    Dimension dim=null;
                    try
                    {
                        dim = o.DimTypeId != ElementId.InvalidElementId && doc.GetElement(o.DimTypeId) is DimensionType dt
                            ? doc.Create.NewDimension(view,Line.CreateBound(pa,pb),ra,dt)
                            : doc.Create.NewDimension(view,Line.CreateBound(pa,pb),ra);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                    catch (Autodesk.Revit.Exceptions.ArgumentException) { }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
                    catch (System.ArgumentException) { }
                    catch (System.InvalidOperationException) { }
                    if(dim==null)
                    {
                        if(sub.RollBack()!=TransactionStatus.RolledBack) throw new InvalidOperationException("Не удалось отменить попытку создания размера.");
                        _stAttemptRejected++;
                        continue;
                    }
                    var id=dim.Id;
                    if(sub.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Revit не подтвердил создание размера.");
                    created.Add(id);
                    obstacles.CreatedGroups.Add(new List<ElementId> { id });
                    obstacles.Add(r);
                    return true;
                }
            }
            return false;
        }

        static IEnumerable<bool> SupportSides((double t,Reference r,XYZ hit,int rank)? lo,
                                               (double t,Reference r,XYZ hit,int rank)? hi)
        {
            if(lo.HasValue && hi.HasValue)
            {
                bool first=DimensionPlacement.PreferFirst(lo.Value.rank,lo.Value.t,hi.Value.rank,hi.Value.t);
                yield return first; yield return !first;
            }
            else if(lo.HasValue) yield return true;
            else if(hi.HasValue) yield return false;
        }

        /// <summary>Группы стояков, стоящих рядом (не дальше dist друг от друга по цепочке соседей).</summary>
        static List<List<Pipe>> ClusterPipes(List<Pipe> pipes, double dist)
        {
            var pts=pipes.Select(p=>LineOf(p).GetEndPoint(0)).Select(p=>Tuple.Create(p.X,p.Y)).ToList();
            return DocumentationSafety.Cluster(pts,dist).Select(g=>g.Select(k=>pipes[k]).ToList()).ToList();
        }

        /// <summary>
        /// Группа стояков: в каждом направлении листа — одна цепочка «опора → стояк 1 → стояк 2 → …» (одиночный стояк — обычный размер).
        /// Стояки с одинаковой координатой вдоль размера входят в цепочку один раз; стояки, чей размер уже задан горизонтальным участком
        /// (подъём на линии трубы), в этом направлении пропускаются.
        /// </summary>
        static int DimRiserGroup(Document doc, View view, List<Pipe> group, FaceIndex faces, AtOptions o, double cutZ, double z0,
                                 Obstacles obstacles, List<ElementId> created, Func<double, double> P, ExistingDims existing, DimLines lines)
        {
            var reps = group;
            if (reps.Count == 0) return 0;
            var refs = new Dictionary<ElementId, Reference>();
            foreach (var p in reps)
            {
                var r = CenterRef(p, view);
                if (r != null) refs[p.Id] = r; else _stNoAxisRef++;
            }
            int made = 0;
            foreach (var (axis, side) in new[] { (view.RightDirection, view.UpDirection), (view.UpDirection, view.RightDirection) })
            {
                var pts = new List<(Pipe p, XYZ pt, double c)>();
                foreach (var p in reps)
                {
                    if (existing.Has(p,axis)) { existing.SkippedPipes++; continue; }
                    if (!refs.ContainsKey(p.Id)) continue;
                    var q = LineOf(p).GetEndPoint(0);
                    var pt = new XYZ(q.X, q.Y, cutZ);
                    if (o.DimSkipJog && lines.Covers(axis, pt, U.Mm(15), U.Mm(o.DimJogMm))) { _stJogSkipped++; continue; }
                    pts.Add((p, pt, pt.DotProduct(axis)));
                }
                if (pts.Count == 0) continue;
                pts = pts.OrderBy(x => x.c).ToList();
                var uniq = new List<(Pipe p, XYZ pt, double c)>();
                foreach (var x in pts) if (uniq.Count == 0 || x.c - uniq[uniq.Count - 1].c > U.Mm(5)) uniq.Add(x);   // без нулевых отрезков

                var lo = uniq[0]; var hi = uniq[uniq.Count - 1];
                var hLo = faces.Hit(lo.pt, axis.Negate(), U.Mm(o.DimMaxMm));
                var hHi = faces.Hit(hi.pt, axis, U.Mm(o.DimMaxMm));
                if (!hLo.HasValue && !hHi.HasValue) { _stNoSupport++; continue; }
                bool success=false;
                foreach(bool fromLo in SupportSides(hLo,hHi))
                {
                    var sup = (fromLo ? hLo : hHi).Value;
                    var ordered = fromLo ? uniq : Enumerable.Reverse(uniq).ToList();
                    var ra = new ReferenceArray();
                    ra.Append(sup.r);
                    foreach (var x in ordered) ra.Append(refs[x.p.Id]);
                    double sMax=ordered.Max(x=>x.pt.DotProduct(side)), sMin=ordered.Min(x=>x.pt.DotProduct(side));
                    XYZ A=sup.hit+side*(sMax-sup.hit.DotProduct(side));
                    XYZ far=ordered[ordered.Count-1].pt;
                    XYZ B=far+side*(sMax-far.DotProduct(side));
                    if(MakeDim(doc,view,ra,A,B,side,o,z0,obstacles,created,P,sMax-sMin))
                    { made++; success=true; break; }
                }
                if(!success) _stRejected++;
            }
            return made;
        }

        /// <summary>Горизонтальная труба: размер от параллельной стены до оси; пучок — цепочкой (стена → трубы).</summary>
        static int DimHorizontal(Document doc, View view, List<Pipe> g, FaceIndex faces, AtOptions o, double cutZ, double z0,
                                 Obstacles obstacles, List<ElementId> created, Func<double, double> P, ExistingDims existing, DimLines lines)
        {
            // у труб, к которым уже привязан размер, повторный не ставим; цепочка достраивается по остальным
            if (g.Count == 0) return 0;
            XYZ u = Flat(LineOf(g[0]).Direction), w = new XYZ(-u.Y, u.X, 0);
            int before = g.Count;
            g = g.Where(p => !existing.Has(p,w)).ToList();
            existing.SkippedPipes += before - g.Count;
            if (g.Count == 0) return 0;
            double s0 = double.MinValue, s1 = double.MaxValue;
            foreach (var p in g) { var (a0, a1) = Span(LineOf(p), u); s0 = Math.Max(s0, a0); s1 = Math.Min(s1, a1); }
            if (s1 <= s0) { s0 = Span(LineOf(g[0]), u).Item1; s1 = Span(LineOf(g[0]), u).Item2; g = new List<Pipe> { g[0] }; }
            double s = (s0 + s1) / 2;
            var hits = g.Select(p =>
            {
                var l = LineOf(p);
                XYZ a = Flat3(l.GetEndPoint(0)), d = Flat(l.Direction);
                return (pipe: p, pt: a + d * ((s - a.DotProduct(u)) / d.DotProduct(u)));
            }).OrderBy(h => h.pt.DotProduct(w)).ToList();

            XYZ lo = new XYZ(hits[0].pt.X, hits[0].pt.Y, cutZ), hi = new XYZ(hits[hits.Count - 1].pt.X, hits[hits.Count - 1].pt.Y, cutZ);
            var hLo = faces.Hit(lo, w.Negate(), U.Mm(o.DimMaxMm));
            var hHi = faces.Hit(hi, w, U.Mm(o.DimMaxMm));
            if (!hLo.HasValue && !hHi.HasValue) { _stNoSupport++; return 0; }
            var available = new List<(Pipe pipe,XYZ pt,Reference r)>();
            foreach (var h in hits)
            {
                var cr=CenterRef(h.pipe,view);
                if(cr==null) { _stNoAxisRef++; continue; }
                if(available.Count>0 && Math.Abs((h.pt-available[available.Count-1].pt).DotProduct(w))<=U.Mm(5)) continue;
                available.Add((h.pipe,h.pt,cr));
            }
            if(available.Count==0)return 0;
            _stBundles++; _stBundlePipes+=g.Count;
            foreach(bool fromLo in SupportSides(hLo,hHi))
            {
                var sup=(fromLo?hLo:hHi).Value;
                var ordered=fromLo?available:Enumerable.Reverse(available).ToList();
                var ra=new ReferenceArray();
                ra.Append(sup.r);
                foreach(var h in ordered)ra.Append(h.r);
                XYZ far=ordered[ordered.Count-1].pt;
                if(!MakeDim(doc,view,ra,sup.hit,new XYZ(far.X,far.Y,cutZ),u,o,z0,obstacles,created,P))continue;
                _stChains++;
                foreach(var h in ordered)lines.Add(h.pipe);
                return 1;
            }
            _stRejected++;
            return 0;
        }

    }
}
