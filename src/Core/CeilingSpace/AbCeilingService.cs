using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace VKiPT.Utilities
{
    /// <summary>Модель-источник (основная или связь) для проверки запотолочного пространства.</summary>
    public class AbSource
    {
        public string Key = "", Name = "", Group = "";
        public bool IsHost, Use = true;
        public byte R = 255, G = 0, B = 0;
        public Document Doc;
        public List<Transform> Transforms = new List<Transform>();   // по экземплярам связи
        public List<ElementId> InstanceIds = new List<ElementId>();
    }

    public class AbOptions
    {
        // потолки
        public string CeilingLink = "";
        public long CeilingCategoryId;
        public string CeilingWorkset = "";                              // пусто — любые рабочие наборы
        public HashSet<string> CeilingLevels = new HashSet<string>();   // пусто — все уровни
        // что считается нарушением
        public bool ShowBelow = true;      // элементы ниже нижней грани потолка (под потолком)
        public bool ShowAbove;             // элементы над потолком с зазором меньше заданного
        public double GapMm = 50;
        // проверяемые элементы
        public List<BuiltInCategory> Categories = new List<BuiltInCategory>();
        public HashSet<string> ExcludedWorksets = new HashSet<string>();
        public bool SkipVertical;
        public double VerticalDeg = 45;
        public bool VisibleOnly = true;
        // отображение
        public string LabelMask = "{models} — {h} м";
        public ElementId TextTypeId = ElementId.InvalidElementId;
        public bool PaintElements = true, PaintCeiling = true, DeleteOld = true;
        public byte CeilR = 150, CeilG = 150, CeilB = 150;
        public string CeilPattern = "";
        public int LabelMode;                  // 0 — общая на группу; 1 — по разделам; 2 — по элементам
        public double ClusterMm = 2000;
        public double DedupeMm = 5000;
        public bool SpreadLabels = true;
        public bool LightGraphics = true;
        public int HeightFrom;                 // 0 — от уровня; 1 — от перекрытия АР (нет — от уровня); 2 — только от перекрытия
        public string FloorWorkset = "2_Архитектуры";
        public bool AreaMode;
        public Box? Area;
    }

    /// <summary>Участок элемента над или под одним потолком.</summary>
    public class AbPart
    {
        public AbSource Src;
        public ElementId Id;
        public string Category = "";
        public Solid Solid;
        public XYZ Axis;           // направление оси прямого элемента (null — фитинг, арматура…)
        public XYZ Point;          // центр участка в плане
        public double MinZ, MaxZ;
        public string Rel = "below";   // below — ниже потолка; above — над потолком; cross — проходит сквозь
        public AbCeil ByCeiling;
    }

    /// <summary>Потолок (или перекрытие в роли потолка) из связи.</summary>
    public class AbCeil
    {
        public Element Target;
        public List<Solid> Solids = new List<Solid>();
        public Box B;              // габарит в координатах основной модели
        public double LevelZ;      // отметка уровня потолка (верх габарита)
        public double BottomZ, TopZ;
        public HashSet<string> Models = new HashSet<string>();
        public List<AbPart> Parts = new List<AbPart>();
        public bool Hit => Parts.Count > 0;
    }

    /// <summary>Готовая марка: текст и точка выноски. Одинаковая логика с блоком «Занижение высот».</summary>
    public class AbLabel
    {
        public string Text = "", Key = "", Kind = "below";
        public XYZ End;
        public double MinZ, Value;   // Value — мм до потолка (для «над потолком»)
    }

    public static class AbCeilingService
    {
        public const string Prefix = "VKiPT_Запотол_";
        const string SchemaGuidStr = "C7E14A62-9D33-4F7B-8E52-1A6B4D2C8F07";

        // ============================================================ сбор данных

        /// <summary>Категории моделей связи с числом элементов — для выбора «что считать потолком».</summary>
        public static List<(long id, string name, int count)> CeilingCategories(Document d)
        {
            var map = new Dictionary<long, (string name, int count)>();
            if (d == null) return new List<(long, string, int)>();
            foreach (Element e in new FilteredElementCollector(d).WhereElementIsNotElementType())
            {
                var c = e.Category;
                if (c == null || c.CategoryType != CategoryType.Model || c.Parent != null) continue;
                long k = c.Id.Value;
                if (map.TryGetValue(k, out var v)) map[k] = (v.name, v.count + 1);
                else map[k] = (c.Name, 1);
            }
            return map.OrderBy(kv => kv.Value.name, StringComparer.CurrentCultureIgnoreCase)
                      .Select(kv => (kv.Key, kv.Value.name, kv.Value.count)).ToList();
        }

        /// <summary>Имена уровней связи — для отбора потолков по этажам.</summary>
        public static List<(string name, double mm)> LevelList(Document d) =>
            d == null ? new List<(string, double)>() :
            new FilteredElementCollector(d).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation)
                .Select(l => (l.Name, U.ToMm(l.ProjectElevation))).ToList();

        public static List<string> WorksetNames(IEnumerable<Document> docs) =>
            docs.Where(d => d != null && d.IsWorkshared)
                .SelectMany(d => new FilteredWorksetCollector(d).OfKind(WorksetKind.UserWorkset).Select(w => w.Name))
                .Distinct().OrderBy(n => n, NaturalComparer.Instance).ToList();

        /// <summary>Рабочие наборы связи и сколько в каждом потолков выбранной категории.</summary>
        public static List<(string name, int count)> TargetWorksets(Document d, long catId)
        {
            var map = new Dictionary<string, int>();
            if (d == null || !d.IsWorkshared) return new List<(string, int)>();
            foreach (Element e in new FilteredElementCollector(d).OfCategoryId(new ElementId(catId)).WhereElementIsNotElementType())
            {
                string n = WorksetName(e) ?? "";
                map[n] = map.TryGetValue(n, out int c) ? c + 1 : 1;
            }
            return map.OrderBy(kv => kv.Key, NaturalComparer.Instance).Select(kv => (kv.Key, kv.Value)).ToList();
        }

        // ============================================================ геометрия и служебное

        static List<Solid> Solids(Element e, Transform tr)
        {
            var list = new List<Solid>();
            void Walk(GeometryElement ge)
            {
                if (ge == null) return;
                foreach (GeometryObject g in ge)
                {
                    if (g is Solid s && s.Faces.Size > 0 && s.Volume > 1e-9)
                        list.Add(tr.IsIdentity ? s : SolidUtils.CreateTransformed(s, tr));
                    else if (g is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
                }
            }
            try { Walk(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine })); } catch { }
            return list;
        }

        static Box SolidBox(Solid s)
        {
            var bb = s.GetBoundingBox();
            return Box.FromBoundingBox(bb, Transform.Identity);
        }

        static XYZ Axis(Element e, Transform tr)
        {
            Element owner = e;
            try { if (e is InsulationLiningBase ins) owner = e.Document.GetElement(ins.HostElementId) ?? e; } catch { }
            if (owner.Location is LocationCurve lc && lc.Curve is Line l && l.Length > 1e-6)
                return tr.OfVector(l.Direction).Normalize();
            return null;
        }

        static string WorksetName(Element e)
        {
            try
            {
                var d = e.Document;
                if (!d.IsWorkshared) return null;
                return d.GetWorksetTable().GetWorkset(e.WorksetId)?.Name;
            }
            catch { return null; }
        }

        static bool Excluded(Element e)
        {
            try { var d = e.DesignOption; if (d != null && !d.IsPrimary) return true; } catch { }
            try
            {
                var ph = e.get_Parameter(BuiltInParameter.PHASE_DEMOLISHED);
                if (ph != null && ph.AsElementId() != ElementId.InvalidElementId) return true;
            }
            catch { }
            return false;
        }

        static bool OverlapXY(Box a, Box b) => a.MaxX >= b.MinX && a.MinX <= b.MaxX && a.MaxY >= b.MinY && a.MinY <= b.MaxY;

        static RevitLinkInstance Inst(Document doc, AbSource src, int k) =>
            !src.IsHost && k < src.InstanceIds.Count ? doc.GetElement(src.InstanceIds[k]) as RevitLinkInstance : null;

        static IEnumerable<Element> Collect(Document doc, View view, AbSource src, int k, ElementFilter filter,
                                           bool visibleOnly, AbViewVisibility vis)
        {
            if (src.IsHost && visibleOnly)
                return new FilteredElementCollector(doc, view.Id).WherePasses(filter).WhereElementIsNotElementType().ToElements();
            if (!src.IsHost && visibleOnly && k < src.InstanceIds.Count &&
                doc.GetElement(src.InstanceIds[k]) is RevitLinkInstance inst && !vis.InstanceVisible(inst))
                return Enumerable.Empty<Element>();
            return new FilteredElementCollector(src.Doc).WherePasses(filter).WhereElementIsNotElementType().ToElements();
        }

        /// <summary>
        /// Видимость элементов связи на виде основной модели: подрезка и секущий диапазон,
        /// для связей «По основному виду» — скрытые категории и фильтры вида (и его шаблона),
        /// элементы, скрытые плагином. Собрано так же, как в блоке «Занижение высот».
        /// </summary>
        class AbViewVisibility
        {
            readonly View _v;
            readonly Region _region;
            readonly List<View> _views = new List<View>();
            readonly List<(HashSet<long> cats, ElementFilter ef)> _hiddenFilters = new List<(HashSet<long>, ElementFilter)>();
            readonly HashSet<string> _hiddenByPlugin;
            readonly Dictionary<long, bool> _followsHost = new Dictionary<long, bool>();
            readonly Dictionary<long, bool> _catHidden = new Dictionary<long, bool>();

            public AbViewVisibility(Document doc, View v)
            {
                _v = v;
                _region = v is ViewPlan vp ? Region.FromView(doc, vp) : null;
                _views.Add(v);
                if (v.ViewTemplateId != ElementId.InvalidElementId && doc.GetElement(v.ViewTemplateId) is View t) _views.Add(t);
                foreach (var vv in _views)
                {
                    ICollection<ElementId> ids;
                    try { ids = vv.GetFilters(); } catch { continue; }
                    foreach (var fid in ids)
                    {
                        try
                        {
                            if (vv.GetFilterVisibility(fid)) continue;
                            try { if (!vv.GetIsFilterEnabled(fid)) continue; } catch { }
                            if (!(doc.GetElement(fid) is FilterElement fe)) continue;
                            HashSet<long> cats = null;
                            ElementFilter ef = null;
                            if (fe is ParameterFilterElement pfe)
                            {
                                cats = new HashSet<long>(pfe.GetCategories().Select(c => c.Value));
                                ef = pfe.GetElementFilter();
                            }
                            else if (fe is SelectionFilterElement) continue;
                            _hiddenFilters.Add((cats, ef));
                        }
                        catch { }
                    }
                }
                _hiddenByPlugin = new HashSet<string>(LinkHiddenStore.Load(v).Select(r => r.Key));
            }

            public bool InstanceVisible(RevitLinkInstance inst)
            {
                try { return !inst.IsHidden(_v); } catch { return true; }
            }

            bool FollowsHost(RevitLinkInstance inst)
            {
                long k = inst.Id.Value;
                if (_followsHost.TryGetValue(k, out bool f)) return f;
                LinkVisibility Mode(ElementId id)
                {
                    try { return _v.GetLinkOverrides(id)?.LinkVisibilityType ?? LinkVisibility.ByHostView; }
                    catch { return LinkVisibility.ByHostView; }
                }
                var m = Mode(inst.Id);
                if (m == LinkVisibility.ByHostView) m = Mode(inst.GetTypeId());
                return _followsHost[k] = m == LinkVisibility.ByHostView;
            }

            bool CategoryHidden(Category c)
            {
                if (c == null) return false;
                long k = c.Id.Value;
                if (_catHidden.TryGetValue(k, out bool h)) return h;
                h = false;
                foreach (var vv in _views)
                    try { if (vv.GetCategoryHidden(c.Id)) { h = true; break; } } catch { }
                return _catHidden[k] = h;
            }

            public bool Visible(Element e, Box hb, RevitLinkInstance inst)
            {
                if (_region != null)
                {
                    if (!_region.IntersectsXY(hb)) return false;
                    if (hb.MaxZ < _region.MinZ || hb.MinZ > _region.MaxZ) return false;
                }
                if (inst != null && _hiddenByPlugin.Contains(inst.Id.Value + "|" + e.UniqueId)) return false;
                if (inst == null || FollowsHost(inst))
                {
                    if (CategoryHidden(e.Category)) return false;
                    long cat = e.Category?.Id.Value ?? 0;
                    foreach (var (cats, ef) in _hiddenFilters)
                    {
                        if (cats != null && !cats.Contains(cat)) continue;
                        try { if (ef == null || ef.PassesFilter(e)) return false; } catch { }
                    }
                }
                return true;
            }
        }

        // ============================================================ проверка

        /// <summary>
        /// Потолки из выбранной связи; для каждого — участки инженерных элементов над потолком (с зазором меньше заданного)
        /// и под потолком (если элемент проходит над каким-то потолком, но ниже другого — это «под потолком»).
        /// </summary>
        public static List<AbCeil> Analyze(Document doc, ViewPlan view, AbOptions o, List<AbSource> sources, AbSource ceilSrc,
                                           List<string> log, IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            var res = new List<AbCeil>();
            if (ceilSrc?.Doc == null)
            {
                log.Add("Связь с потолками не выбрана — проверять нечего.");
                return res;
            }
            var region = Region.FromView(doc, view);
            var vis = new AbViewVisibility(doc, view);
            string cws = (o.CeilingWorkset ?? "").Trim();

            // 1. потолки
            pr.Phase("Чтение потолков…", 1);
            var catId = new ElementId(o.CeilingCategoryId);
            var catFilter = new ElementCategoryFilter(catId);
            int flatCeil = 0;
            for (int k = 0; k < ceilSrc.Transforms.Count; k++)
            {
                var tr = ceilSrc.Transforms[k];
                var inst = Inst(doc, ceilSrc, k);
                foreach (Element e in Collect(doc, view, ceilSrc, k, catFilter, o.VisibleOnly, vis))
                {
                    if (Excluded(e)) continue;
                    if (cws.Length > 0 && !string.Equals((WorksetName(e) ?? "").Trim(), cws, StringComparison.CurrentCultureIgnoreCase)) continue;
                    var bb = e.get_BoundingBox(null);
                    if (bb == null) continue;
                    var hb = Box.FromBoundingBox(bb, tr);
                    if (!region.IntersectsXY(hb) || hb.MaxZ < region.MinZ || hb.MinZ > region.MaxZ) continue;
                    if (o.Area.HasValue && !OverlapXY(hb, o.Area.Value)) continue;
                    if (o.VisibleOnly && !ceilSrc.IsHost && !vis.Visible(e, hb, inst)) continue;
                    if (o.CeilingLevels.Count > 0)
                    {
                        var lv = e.LevelId != ElementId.InvalidElementId ? ceilSrc.Doc.GetElement(e.LevelId) as Level : null;
                        if (lv == null || !o.CeilingLevels.Contains(lv.Name)) continue;
                    }
                    var sol = Solids(e, tr);
                    if (sol.Count == 0) flatCeil++;
                    double lo = hb.MinZ, hi = hb.MaxZ;
                    if (sol.Count > 0)
                    {
                        lo = double.MaxValue; hi = double.MinValue;
                        foreach (var s in sol)
                        {
                            var b = SolidBox(s);
                            lo = Math.Min(lo, b.MinZ);
                            hi = Math.Max(hi, b.MaxZ);
                        }
                    }
                    res.Add(new AbCeil { Target = e, Solids = sol, B = hb, LevelZ = hb.MaxZ, BottomZ = lo, TopZ = hi });
                }
            }
            string catName = Category.GetCategory(doc, catId)?.Name ?? "потолки";
            log.Add($"Потолков «{catName}» ({ceilSrc.Name}" + (cws.Length > 0 ? $", «{cws}»" : "") +
                    $"{(o.Area.HasValue ? ", в выделенной области" : ", на виде")}: {res.Count}" +
                    (flatCeil > 0 ? $" (без объёма — призмы нет, берётся габарит: {flatCeil})." : "."));
            if (res.Count == 0) return res;

            // 2. габарит всех потолков в плане — грубый отсев элементов, до которых проверка не достанет
            double cell = U.Mm(3000);
            (long, long) K(double x, double y) => ((long)Math.Floor(x / cell), (long)Math.Floor(y / cell));
            Box hotB = res[0].B;
            foreach (var c in res.Skip(1)) hotB = Union(hotB, c.B);

            // 3. элементы-источники рядом (индекс по сетке)
            double sinMax = Math.Sin(o.VerticalDeg * Math.PI / 180);
            var filter = new ElementMulticategoryFilter(o.Categories);
            var cands = new List<(Element e, AbSource src, Transform tr, Box hb, XYZ axis, string kind, int slot)>();
            var grid = new Dictionary<(long, long), List<(Element e, AbSource src, Transform tr, Box hb, XYZ axis, string kind, int slot)>>();
            int hiddenCnt = 0, vertical = 0;
            foreach (var src in sources.Where(s => s.Use))
                for (int k = 0; k < src.Transforms.Count; k++)
                {
                    var tr = src.Transforms[k];
                    var sInst = Inst(doc, src, k);
                    foreach (Element e in Collect(doc, view, src, k, filter, o.VisibleOnly, vis))
                    {
                        if (Excluded(e)) continue;
                        if (o.ExcludedWorksets.Contains(WorksetName(e) ?? "\u0001")) continue;
                        var bb = e.get_BoundingBox(null);
                        if (bb == null) continue;
                        var hb = Box.FromBoundingBox(bb, tr);
                        if (!OverlapXY(hb, hotB)) continue;
                        if (o.VisibleOnly && !src.IsHost && !vis.Visible(e, hb, sInst)) { hiddenCnt++; continue; }
                        XYZ axis = Axis(e, tr);
                        if (o.SkipVertical && axis != null && Math.Abs(axis.Z) > sinMax) { vertical++; continue; }
                        string kind = src.Group.Length > 0 ? src.Group : src.Name;
                        var item = (e, src, tr, hb, axis, kind, sources.IndexOf(src) * 1000 + k);
                        cands.Add(item);
                        for (long i = K(hb.MinX, 0).Item1; i <= K(hb.MaxX, 0).Item1; i++)
                            for (long j = K(0, hb.MinY).Item2; j <= K(0, hb.MaxY).Item2; j++)
                            {
                                if (!grid.TryGetValue((i, j), out var l)) grid[(i, j)] = l = new List<(Element, AbSource, Transform, Box, XYZ, string, int)>();
                                l.Add(item);
                            }
                    }
                }
            log.Add($"Элементов рядом с потолками: {cands.Count}" + (o.VisibleOnly ? " (только видимые на виде)." : ".") +
                    (hiddenCnt > 0 ? $" Не видны на виде (пропущено): {hiddenCnt}." : "") +
                    (vertical > 0 ? $" Вертикальных пропущено: {vertical}." : ""));

            // 4. зазоры
            double tol = U.Mm(1);
            double gapMax = U.Mm(Math.Max(0, o.GapMm));
            double mx = gapMax;
            var solCache = new Dictionary<(ElementId, int), List<Solid>>();
            pr.Phase("Проверка зазоров у потолков…", res.Count);
            int n = 0, below = 0, above = 0, cross = 0, noBody = 0;
            foreach (var c in res)
            {
                pr.Report(++n);
                var seen = new HashSet<(ElementId, int)>();
                for (long i = K(c.B.MinX, 0).Item1; i <= K(c.B.MaxX, 0).Item1; i++)
                    for (long j = K(0, c.B.MinY).Item2; j <= K(0, c.B.MaxY).Item2; j++)
                    {
                        if (!grid.TryGetValue((i, j), out var l)) continue;
                        foreach (var cand in l)
                        {
                            if (!OverlapXY(cand.hb, c.B)) continue;
                            var key = (cand.e.Id, cand.slot);
                            if (!seen.Add(key)) continue;
                            // элемент целиком выше верхней грани потолка и дальше зазора — не наш случай
                            if (cand.hb.MinZ > c.TopZ + mx) continue;
                            if (!solCache.TryGetValue(key, out var sols)) solCache[key] = sols = Solids(cand.e, cand.tr);
                            if (sols.Count == 0) { noBody++; continue; }
                            foreach (var s in sols)
                            {
                                var sb = SolidBox(s);
                                if (!OverlapXY(sb, c.B)) continue;
                                double lo = sb.MinZ, hi = sb.MaxZ;
                                if (hi < c.BottomZ - tol)
                                {
                                    if (!o.ShowBelow) continue;
                                    AddPart(c, cand, s, sb, "below");
                                    below++;
                                }
                                else if (lo > c.TopZ + tol)
                                {
                                    if (!o.ShowAbove || lo - c.TopZ > mx) continue;
                                    AddPart(c, cand, s, sb, "above");
                                    above++;
                                }
                                else
                                {
                                    AddPart(c, cand, s, sb, "cross");
                                    cross++;
                                }
                            }
                        }
                    }
            }
            void AddPart(AbCeil cz, (Element e, AbSource src, Transform tr, Box hb, XYZ axis, string kind, int slot) cand,
                         Solid s, Box sb, string rel)
            {
                cz.Parts.Add(new AbPart
                {
                    Src = cand.src, Id = cand.e.Id, Category = cand.e.Category?.Name ?? "", Solid = s, Axis = cand.axis,
                    MinZ = sb.MinZ, MaxZ = sb.MaxZ, Rel = rel, ByCeiling = cz,
                    Point = new XYZ((sb.MinX + sb.MaxX) / 2, (sb.MinY + sb.MaxY) / 2, sb.MinZ)
                });
                if (rel != "above") cz.Models.Add(cand.kind);
            }
            log.Add($"Участки: под потолком — {below}, над потолком с зазором до {o.GapMm:0} мм — {above}, проходит сквозь потолок — {cross}." +
                    (noBody > 0 ? $" Без объёма (не проверено): {noBody}." : ""));
            log.Add($"Потолков с элементами: {res.Count(z => z.Hit)} из {res.Count}.");
            return res;
        }

        static Box Union(Box a, Box b)
        {
            return new Box
            {
                MinX = Math.Min(a.MinX, b.MinX), MinY = Math.Min(a.MinY, b.MinY), MinZ = Math.Min(a.MinZ, b.MinZ),
                MaxX = Math.Max(a.MaxX, b.MaxX), MaxY = Math.Max(a.MaxY, b.MaxY), MaxZ = Math.Max(a.MaxZ, b.MaxZ)
            };
        }

        // ============================================================ марки

        /// <summary>
        /// Марки — как в блоке «Занижение высот»: группа участков рядом подписывается вместе,
        /// одинаковые марки ближе DedupeMm убираются, отметка — от уровня или от перекрытия АР.
        /// </summary>
        public static List<AbLabel> MakeLabels(Document doc, List<AbCeil> ceils, AbOptions o, List<string> log)
        {
            var res = new List<AbLabel>();
            var ru = CultureInfo.GetCultureInfo("ru-RU");
            var levels = Levels(doc, o);
            var floors = o.HeightFrom > 0 ? CollectFloors(doc, o, log) : new List<AbFloor>();
            int fromFloor = 0, fromLevel = 0, noBase = 0;

            string H(AbPart p)
            {
                double zz = p.MinZ;
                double? baseZ = null;
                if (o.HeightFrom > 0 && floors.Count > 0) baseZ = FloorTopBelow(floors, p.Point.X, p.Point.Y, zz);
                if (baseZ.HasValue) fromFloor++;
                else if (o.HeightFrom == 2) { noBase++; return "?"; }
                else
                {
                    baseZ = levels.Where(l => l.z <= zz + U.Mm(1)).Select(l => (double?)l.z).LastOrDefault();
                    if (baseZ.HasValue) fromLevel++; else { noBase++; return "?"; }
                }
                return (U.ToMm(zz - baseZ.Value) / 1000.0).ToString("0.000", ru);
            }

            string Suffix(AbPart p)
            {
                if (p.Rel == "above") return " · над потолком " + U.ToMm(p.MinZ - p.ByCeiling.TopZ).ToString("0", ru) + " мм";
                if (p.Rel == "cross") return " · проходит сквозь потолок";
                return "";
            }

            string Fill(string models, AbPart p) => (o.LabelMask ?? "{models} — {h} м")
                .Replace("{models}", models).Replace("{h}", H(p))
                .Replace("{cat}", p.Category).Replace("{id}", p.Id.Value.ToString(CultureInfo.InvariantCulture))
                + Suffix(p);

            var pending = new List<AbLabel>();
            foreach (var c in ceils.Where(c => c.Hit))
            {
                var clusters = Cluster(c.Parts, U.Mm(o.ClusterMm));
                foreach (var cl in clusters)
                {
                    if (o.LabelMode == 1)
                        foreach (var g in cl.GroupBy(p => p.Src.Group.Length > 0 ? p.Src.Group : p.Src.Name)
                                                  .OrderBy(g => g.Key, NaturalComparer.Instance))
                        {
                            var low = g.OrderBy(p => p.MinZ).First();
                            pending.Add(Lbl(g.Key, low, Fill(g.Key, low)));
                        }
                    else if (o.LabelMode == 2)
                        foreach (var g in cl.GroupBy(p => (p.Src, p.Id)).Select(g => g.OrderBy(p => p.MinZ).First()))
                        {
                            string m = g.Src.Group.Length > 0 ? g.Src.Group : g.Src.Name;
                            pending.Add(Lbl(m, g, Fill(m, g)));
                        }
                    else
                    {
                        var low = cl.OrderBy(p => p.MinZ).First();
                        var models = cl.Select(p => p.Src.Group.Length > 0 ? p.Src.Group : p.Src.Name)
                                       .Distinct().OrderBy(m => m, NaturalComparer.Instance);
                        string ms = string.Join(", ", models);
                        pending.Add(Lbl(ms, low, Fill(ms, low)));
                    }
                }
            }
            AbLabel Lbl(string models, AbPart p, string text) => new AbLabel
            {
                Text = text, End = p.Point, MinZ = p.MinZ, Kind = p.Rel,
                Key = models + "#" + p.Id.Value.ToString(CultureInfo.InvariantCulture),
                Value = p.Rel == "above" ? U.ToMm(p.MinZ - p.ByCeiling.TopZ) : 0
            };

            // один элемент — одна марка: приоритет нижней части, затем — над потолком
            var chosen = new List<AbLabel>();
            foreach (var g in pending.GroupBy(x => x.Key))
            {
                var pick = g.Where(x => x.Kind != "above").OrderBy(x => x.MinZ).FirstOrDefault()
                           ?? g.OrderBy(x => x.Value).First();
                chosen.Add(pick);
            }
            // одинаковые марки рядом — одна
            double dd = U.Mm(Math.Max(0, o.DedupeMm));
            var result = new List<AbLabel>();
            foreach (var it in chosen.OrderBy(x => x.MinZ))
            {
                if (dd > 0 && result.Any(c => c.Text == it.Text &&
                        new XYZ(c.End.X - it.End.X, c.End.Y - it.End.Y, 0).GetLength() < dd)) continue;
                result.Add(it);
            }
            if (o.HeightFrom > 0)
                log.Add($"Отметки: от перекрытий АР — {fromFloor}" +
                        (fromLevel > 0 ? $", от уровней (перекрытия под элементом нет) — {fromLevel}" : "") +
                        (noBase > 0 ? $", не определено («?») — {noBase}" : "") + ".");
            log.Add($"Марок: {result.Count}" + (pending.Count > result.Count ? $" (повторов убрано {pending.Count - result.Count})." : "."));
            return result;
        }

        /// <summary>Уровни (в координатах основной модели) — для отметки низа элемента.</summary>
        public static List<(double z, string name)> Levels(Document doc, AbOptions o)
        {
            // уровни берём из основной модели: потолки — в потолке связи, отметки нужны в координатах основной модели
            return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .Select(l => (l.ProjectElevation, l.Name)).OrderBy(x => x.Item1).ToList();
        }

        /// <summary>Группы участков: ближе distance друг к другу (в плане) — в одной группе; distance ≤ 0 — одна группа.</summary>
        static List<List<AbPart>> Cluster(List<AbPart> parts, double distance)
        {
            if (distance <= 0 || parts.Count <= 1) return new List<List<AbPart>> { parts };
            var parent = Enumerable.Range(0, parts.Count).ToArray();
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                {
                    double dx = parts[i].Point.X - parts[j].Point.X, dy = parts[i].Point.Y - parts[j].Point.Y;
                    if (dx * dx + dy * dy <= distance * distance) parent[Find(i)] = Find(j);
                }
            return Enumerable.Range(0, parts.Count).GroupBy(Find).Select(g => g.Select(i => parts[i]).ToList()).ToList();
        }

        // ============================================================ отображение

        public static int Draw(Document doc, ViewPlan view, List<AbCeil> ceils, List<AbLabel> labels, AbOptions o,
                               List<AbSource> sources, List<string> log)
        {
            double z0 = view.GenLevel?.ProjectElevation ?? 0;
            var created = new List<ElementId>();
            int regions = 0, vertices = 0;

            using (var t = new Transaction(doc, "Потолки и запотолочное пространство"))
            {
                t.Start();
                var cleaner = FailureCleaner.Attach(t);
                double minEdge = doc.Application.ShortCurveTolerance * 2;
                _simplifyTol = o.LightGraphics ? U.Mm(0.5) * Math.Max(1, view.Scale) : 0;
                ElementId invisible = o.LightGraphics ? InvisibleLineStyle(doc) : null;

                void Make(ElementId type, IList<CurveLoop> loops)
                {
                    try
                    {
                        var fr = FilledRegion.Create(doc, type, view.Id, loops);
                        created.Add(fr.Id);
                        regions++;
                        vertices += loops.Sum(l => l.Count());
                        if (invisible != null)
                            try { if (FilledRegion.IsValidLineStyleIdForFilledRegion(doc, invisible)) fr.SetLineStyleId(invisible); } catch { }
                    }
                    catch { }
                }

                var keep = o.DeleteOld ? DeleteOld(doc, view, o.Area) : StoredIds(doc, view);
                var patterns = FilterGraphicsService.Patterns(doc);
                ElementId solid = patterns.FirstOrDefault(p => p.Solid)?.Id ?? ElementId.InvalidElementId;
                ElementId ceilPat = patterns.FirstOrDefault(p => !p.Solid && p.Name == o.CeilPattern)?.Id ?? solid;
                ElementId ceilType = RegionType(doc, Prefix + "Потолок", ceilPat, new Color(o.CeilR, o.CeilG, o.CeilB));
                ElementId aboveType = RegionType(doc, Prefix + "Над потолком", solid, new Color(220, 0, 0));
                ElementId crossType = RegionType(doc, Prefix + "Сквозь потолок", solid, new Color(160, 0, 200));
                var srcTypes = new Dictionary<AbSource, ElementId>();
                if (o.PaintElements)
                    foreach (var s in sources.Where(s => s.Use))
                        srcTypes[s] = RegionType(doc, Prefix + (s.Group.Length > 0 ? s.Group : s.Name), solid, new Color(s.R, s.G, s.B));
                ElementId textBelow = o.TextTypeId, textAbove = o.TextTypeId;
                if (o.TextTypeId != ElementId.InvalidElementId)
                {
                    textBelow = ColoredTextType(doc, o.TextTypeId, TextTypeName(doc, o.TextTypeId, "Под потолком"), new Color(220, 0, 0), Prefix + "Текст_под");
                    textAbove = ColoredTextType(doc, o.TextTypeId, TextTypeName(doc, o.TextTypeId, "Над потолком"), new Color(0, 90, 220), Prefix + "Текст_над");
                }

                foreach (var c in ceils.Where(c => c.Hit))
                {
                    if (o.PaintCeiling)
                        foreach (var s in c.Solids)
                            foreach (var loops in Footprint(s, z0, minEdge))
                                Make(ceilType, loops);
                    if (o.PaintElements)
                        foreach (var bySrc in c.Parts.GroupBy(p => (p.Src, p.Rel)))
                        {
                            var type = bySrc.Key.Rel == "above" ? aboveType
                                     : bySrc.Key.Rel == "cross" ? crossType
                                     : srcTypes.TryGetValue(bySrc.Key.Src, out var st) ? st : aboveType;
                            foreach (var p in bySrc)
                                foreach (var loops in PartFootprint(p, z0, minEdge))
                                    Make(type, loops);
                        }
                }

                // ---- подписи: свободное место вокруг точки (8 направлений), выноска к точке участка
                double textMm = 2.5;
                try { textMm = U.ToMm((doc.GetElement(o.TextTypeId) as TextNoteType)?.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? U.Mm(2.5)); } catch { }
                double sc = Math.Max(1, view.Scale);
                double hTxt = U.Mm(textMm * 1.45) * sc, charW = U.Mm(textMm * 0.62) * sc, pad = U.Mm(0.8) * sc;
                var placed = new List<(double x0, double y0, double x1, double y1)>();
                foreach (var it in labels) placed.Add((it.End.X - pad, it.End.Y - pad, it.End.X + pad, it.End.Y + pad));
                double Overlap((double x0, double y0, double x1, double y1) r)
                {
                    double sum = 0;
                    foreach (var q in placed)
                    {
                        double w = Math.Min(r.x1, q.x1) - Math.Max(r.x0, q.x0), h = Math.Min(r.y1, q.y1) - Math.Max(r.y0, q.y0);
                        if (w > 0 && h > 0) sum += w * h;
                    }
                    return sum;
                }
                var dirs = new[] { (1.0, 1.0), (-1.0, 1.0), (1.0, -1.0), (-1.0, -1.0), (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) };
                int labelsMade = 0, stillOverlap = 0;
                if (o.TextTypeId != ElementId.InvalidElementId)
                    foreach (var it in labels.OrderBy(x => x.MinZ))
                    {
                        XYZ end = new XYZ(it.End.X, it.End.Y, z0);
                        double w = it.Text.Length * charW + 2 * pad;
                        XYZ bestPos = null;
                        bool bestLeft = true;
                        double bestOv = double.MaxValue;
                        (double, double, double, double) bestRect = default;
                        int rings = o.SpreadLabels ? 7 : 1;
                        for (int k = 1; k <= rings && bestOv > 0; k++)
                            foreach (var (dx, dy) in dirs)
                            {
                                double dist = U.Mm(7) * sc * k;
                                double len = Math.Sqrt(dx * dx + dy * dy);
                                XYZ anchor = end + new XYZ(dx / len * dist, dy / len * dist, 0);
                                bool left = dx >= 0;
                                double x0 = left ? anchor.X : anchor.X - w, x1 = left ? anchor.X + w : anchor.X;
                                double y1 = anchor.Y + hTxt / 2, y0 = y1 - hTxt;
                                var rect = (x0 - pad, y0 - pad, x1 + pad, y1 + pad);
                                double ov = Overlap(rect);
                                if (ov < bestOv) { bestOv = ov; bestPos = new XYZ(anchor.X, y1, z0); bestLeft = left; bestRect = rect; }
                                if (ov <= 0) break;
                            }
                        if (bestOv > 0) stillOverlap++;
                        placed.Add(bestRect);
                        var pos = bestPos; bool endLeft = bestLeft; var txt = it.Text;
                        var tt = it.Kind == "above" ? textAbove : textBelow;
                        try
                        {
                            var tn = TextNote.Create(doc, view.Id, pos, txt, new TextNoteOptions(tt)
                            {
                                HorizontalAlignment = endLeft ? HorizontalTextAlignment.Left : HorizontalTextAlignment.Right
                            });
                            created.Add(tn.Id);
                            labelsMade++;
                            try
                            {
                                var leader = tn.AddLeader(endLeft ? TextNoteLeaderTypes.TNLT_STRAIGHT_L : TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                                leader.End = end;
                            }
                            catch { }
                        }
                        catch { }
                    }

                Save(view, keep.Concat(created).ToList());
                t.Commit();
                _simplifyTol = 0;
                log.Add($"Графика: областей {regions}, вершин контуров {vertices}" + (o.LightGraphics ? " (облегчённый режим)." : "."));
                log.Add($"На плане: подписей {labelsMade}" +
                        (stillOverlap > 0 ? $", без свободного места {stillOverlap} — поставлены с наименьшим наложением" : "") +
                        (cleaner.Deleted > 0 ? $". Revit отклонил и плагин убрал областей: {cleaner.Deleted}" : "") + ".");
                return created.Count;
            }
        }

        // ============================================================ контуры в плане

        static List<IList<CurveLoop>> PartFootprint(AbPart part, double z, double minEdge)
        {
            if (part.Axis != null)
            {
                var u = new XYZ(part.Axis.X, part.Axis.Y, 0);
                if (u.GetLength() > 0.3)
                {
                    u = u.Normalize();
                    var v = new XYZ(-u.Y, u.X, 0);
                    double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
                    try
                    {
                        foreach (Edge e in part.Solid.Edges)
                            foreach (XYZ p in e.Tessellate())
                            {
                                double a = p.X * u.X + p.Y * u.Y, b = p.X * v.X + p.Y * v.Y;
                                a0 = Math.Min(a0, a); a1 = Math.Max(a1, a); b0 = Math.Min(b0, b); b1 = Math.Max(b1, b);
                            }
                    }
                    catch { a0 = double.MaxValue; }
                    if (a0 < a1 && a1 - a0 > minEdge && b1 - b0 > minEdge)
                    {
                        XYZ P(double a, double b) => new XYZ(u.X * a + v.X * b, u.Y * a + v.Y * b, z);
                        try
                        {
                            var loop = new CurveLoop();
                            var pts = new[] { P(a0, b0), P(a1, b0), P(a1, b1), P(a0, b1) };
                            for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                            var loops = new List<CurveLoop> { loop };
                            if (BoundaryValidation.IsValidHorizontalBoundary(loops)) return new List<IList<CurveLoop>> { loops };
                        }
                        catch { }
                    }
                }
            }
            return Footprint(part.Solid, z, minEdge);
        }

        static List<IList<CurveLoop>> Footprint(Solid s, double z, double minEdge)
        {
            var res = new List<IList<CurveLoop>>();
            var pts = new List<XYZ>();
            try
            {
                foreach (Edge e in s.Edges)
                    foreach (XYZ p in e.Tessellate()) pts.Add(new XYZ(p.X, p.Y, z));
            }
            catch { }
            if (pts.Count < 3) return res;
            var hull = ConvexHull(pts);
            var clean = new List<XYZ>();
            foreach (var p in hull)
                if (clean.Count == 0 || clean[clean.Count - 1].DistanceTo(p) > minEdge) clean.Add(p);
            while (clean.Count > 2 && clean[0].DistanceTo(clean[clean.Count - 1]) <= minEdge) clean.RemoveAt(clean.Count - 1);
            if (_simplifyTol > 0) clean = Simplify(clean, _simplifyTol, 24);
            if (clean.Count < 3 || PolyArea(clean) < minEdge * minEdge * 4) return res;
            try
            {
                var loop = new CurveLoop();
                for (int i = 0; i < clean.Count; i++) loop.Append(Line.CreateBound(clean[i], clean[(i + 1) % clean.Count]));
                var loops = new List<CurveLoop> { loop };
                if (BoundaryValidation.IsValidHorizontalBoundary(loops)) res.Add(loops);
            }
            catch { }
            return res;
        }

        [ThreadStatic] static double _simplifyTol;

        static List<XYZ> Simplify(List<XYZ> poly, double tol, int maxVertices)
        {
            var p = poly.ToList();
            while (p.Count > 3)
            {
                int best = -1; double bestDev = double.MaxValue;
                for (int i = 0; i < p.Count; i++)
                {
                    XYZ a = p[(i - 1 + p.Count) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                    double len = Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y));
                    double dev = len < 1e-9 ? 0 : Math.Abs((c.X - a.X) * (a.Y - b.Y) - (a.X - b.X) * (c.Y - a.Y)) / len;
                    if (dev < bestDev) { bestDev = dev; best = i; }
                }
                if (bestDev >= tol && p.Count <= maxVertices) break;
                p.RemoveAt(best);
            }
            return p;
        }

        static List<XYZ> ConvexHull(List<XYZ> pts)
        {
            var p = pts.OrderBy(a => a.X).ThenBy(a => a.Y).ToList();
            double Cross(XYZ o, XYZ a, XYZ b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            var lower = new List<XYZ>();
            foreach (var q in p)
            {
                while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], q) <= 1e-12) lower.RemoveAt(lower.Count - 1);
                lower.Add(q);
            }
            var upper = new List<XYZ>();
            for (int i = p.Count - 1; i >= 0; i--)
            {
                var q = p[i];
                while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], q) <= 1e-12) upper.RemoveAt(upper.Count - 1);
                upper.Add(q);
            }
            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;
        }

        static double PolyArea(List<XYZ> poly)
        {
            double a = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                a += p.X * q.Y - q.X * p.Y;
            }
            return Math.Abs(a) / 2;
        }

        static ElementId InvisibleLineStyle(Document doc)
        {
            try
            {
                var c = Category.GetCategory(doc, BuiltInCategory.OST_InvisibleLines);
                return c?.GetGraphicsStyle(GraphicsStyleType.Projection)?.Id;
            }
            catch { return null; }
        }

        // ============================================================ перекрытия АР для отметок

        sealed class AbFloor { public List<Solid> Solids; public Box B; }

        static List<AbFloor> CollectFloors(Document doc, AbOptions o, List<string> log)
        {
            var res = new List<AbFloor>();
            string ws = (o.FloorWorkset ?? "").Trim();
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                var ld = li.GetLinkDocument();
                if (ld == null) continue;
                if (ws.Length > 0 && !ld.IsWorkshared) continue;
                var tr = li.GetTotalTransform();
                foreach (Element e in new FilteredElementCollector(ld).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType())
                {
                    if (ws.Length > 0 && !string.Equals((WorksetName(e) ?? "").Trim(), ws, StringComparison.CurrentCultureIgnoreCase)) continue;
                    var sol = Solids(e, tr);
                    if (sol.Count == 0) continue;
                    var b = SolidBox(sol[0]);
                    foreach (var x in sol.Skip(1)) b = Union(b, SolidBox(x));
                    res.Add(new AbFloor { Solids = sol, B = b });
                }
            }
            if (o.HeightFrom > 0)
                log.Add(res.Count > 0
                    ? $"Отметки — от перекрытий АР: {res.Count} шт." + (ws.Length > 0 ? $" (рабочий набор «{ws}»)" : "") + "."
                    : $"Перекрытия АР" + (ws.Length > 0 ? $" в рабочем наборе «{ws}»" : "") + " не найдены — отметки " +
                      (o.HeightFrom == 2 ? "не определены («?»)." : "от уровней."));
            return res;
        }

        static double? FloorTopBelow(List<AbFloor> floors, double x, double y, double z)
        {
            double? best = null;
            Line ray = null;
            foreach (var f in floors)
            {
                if (x < f.B.MinX || x > f.B.MaxX || y < f.B.MinY || y > f.B.MaxY || f.B.MinZ > z + U.Mm(1)) continue;
                if (best.HasValue && f.B.MaxZ <= best.Value) continue;
                if (ray == null) ray = Line.CreateBound(new XYZ(x, y, z + U.Mm(1)), new XYZ(x, y, z - U.Mm(60000)));
                foreach (var sol in f.Solids)
                    try
                    {
                        var r = sol.IntersectWithCurve(ray, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside });
                        for (int i = 0; i < r.SegmentCount; i++)
                        {
                            var c = r.GetCurveSegment(i);
                            double top = Math.Max(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z);
                            if (top <= z + U.Mm(1) && (!best.HasValue || top > best.Value)) best = top;
                        }
                    }
                    catch { }
            }
            return best;
        }

        // ============================================================ типы графики и текста

        static string TextTypeName(Document doc, ElementId baseId, string where)
        {
            string size = "2.5";
            try
            {
                var p = (doc.GetElement(baseId) as TextNoteType)?.get_Parameter(BuiltInParameter.TEXT_SIZE);
                if (p != null && p.HasValue) size = Math.Round(U.ToMm(p.AsDouble()), 1).ToString("0.#", CultureInfo.InvariantCulture);
            }
            catch { }
            return "SMNX_" + size + "_Запотол_" + where;
        }

        static ElementId ColoredTextType(Document doc, ElementId baseId, string name, Color c, string oldName = null)
        {
            try
            {
                var baseType = doc.GetElement(baseId) as TextNoteType;
                if (baseType == null) return baseId;
                var all = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
                var tt = all.FirstOrDefault(t => t.Name == name);
                if (tt == null && !string.IsNullOrEmpty(oldName))
                {
                    tt = all.FirstOrDefault(t => t.Name == oldName);
                    if (tt != null) try { tt.Name = name; } catch { tt = null; }
                }
                if (tt == null) tt = baseType.Duplicate(name) as TextNoteType;
                if (tt == null) return baseId;
                foreach (var bip in new[] { BuiltInParameter.TEXT_SIZE, BuiltInParameter.TEXT_FONT, BuiltInParameter.TEXT_WIDTH_SCALE,
                                            BuiltInParameter.TEXT_BACKGROUND, BuiltInParameter.TEXT_STYLE_BOLD, BuiltInParameter.TEXT_STYLE_ITALIC,
                                            BuiltInParameter.TEXT_STYLE_UNDERLINE, BuiltInParameter.LEADER_OFFSET_SHEET, BuiltInParameter.LEADER_ARROWHEAD,
                                            BuiltInParameter.LINE_PEN })
                    try
                    {
                        Parameter src = baseType.get_Parameter(bip), dst = tt.get_Parameter(bip);
                        if (src == null || dst == null || dst.IsReadOnly || !src.HasValue) continue;
                        switch (src.StorageType)
                        {
                            case StorageType.Double: dst.Set(src.AsDouble()); break;
                            case StorageType.Integer: dst.Set(src.AsInteger()); break;
                            case StorageType.String: dst.Set(src.AsString() ?? ""); break;
                            case StorageType.ElementId: dst.Set(src.AsElementId()); break;
                        }
                    }
                    catch { }
                tt.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(c.Red + c.Green * 256 + c.Blue * 65536);
                return tt.Id;
            }
            catch { return baseId; }
        }

        static ElementId RegionType(Document doc, string name, ElementId pattern, Color color)
        {
            foreach (char ch in "\\:{}[]|;<>?`~") name = name.Replace(ch, '_');
            var types = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
            var frt = types.FirstOrDefault(x => x.Name == name) ?? (FilledRegionType)types.First().Duplicate(name);
            frt.ForegroundPatternId = pattern;
            frt.ForegroundPatternColor = color;
            frt.BackgroundPatternId = ElementId.InvalidElementId;
            frt.IsMasking = false;
            return frt.Id;
        }

        // ============================================================ метки плагина на виде

        static Guid SchemaGuid => new Guid(SchemaGuidStr);

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("VKiPT_AboveCeilingMarks");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddArrayField("Ids", typeof(string));
            return b.Finish();
        }

        static void Save(View v, List<ElementId> ids)
        {
            var e = new Entity(GetSchema());
            e.Set<IList<string>>("Ids", ids.Select(i => i.Value.ToString(CultureInfo.InvariantCulture)).ToList());
            v.SetEntity(e);
        }

        static List<ElementId> StoredIds(Document doc, View v)
        {
            var sch = Schema.Lookup(SchemaGuid);
            if (sch == null) return new List<ElementId>();
            try
            {
                var e = v.GetEntity(sch);
                if (!e.IsValid()) return new List<ElementId>();
                return e.Get<IList<string>>("Ids").Select(x => long.TryParse(x, out long l) ? new ElementId(l) : null)
                    .Where(id => id != null && doc.GetElement(id) != null).ToList();
            }
            catch { return new List<ElementId>(); }
        }

        /// <summary>Удалить прежние метки плагина: все или только те, что внутри рамки. Возвращает оставшиеся.</summary>
        public static List<ElementId> DeleteOld(Document doc, View v, Box? area = null)
        {
            var ids = StoredIds(doc, v);
            var del = new List<ElementId>();
            var keep = new List<ElementId>();
            foreach (var id in ids)
            {
                bool inside = true;
                if (area.HasValue)
                {
                    var bb = doc.GetElement(id)?.get_BoundingBox(v);
                    if (bb != null)
                    {
                        double cx = (bb.Min.X + bb.Max.X) / 2, cy = (bb.Min.Y + bb.Max.Y) / 2;
                        inside = cx >= area.Value.MinX && cx <= area.Value.MaxX && cy >= area.Value.MinY && cy <= area.Value.MaxY;
                    }
                }
                (inside ? del : keep).Add(id);
            }
            if (del.Count > 0) doc.Delete(del);
            return keep;
        }
    }
}
