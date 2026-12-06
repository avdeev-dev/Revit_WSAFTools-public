using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Модель-источник (основная или связь) для проверки.</summary>
    public class LhSource
    {
        public string Key = "", Name = "", Group = "";
        public bool IsHost, Use = true;
        public byte R = 255, G = 0, B = 0;
        public Document Doc;
        public List<Transform> Transforms = new List<Transform>();   // по экземплярам связи
        public List<ElementId> InstanceIds = new List<ElementId>();  // экземпляры связи (для основной модели — пусто)
    }

    public class LhOptions
    {
        public string TargetLink = "";
        public long TargetCategoryId;
        public bool PrismMode;                 // зона — призма по габариту в плане
        public double PrismHeightMm = 3000;
        public List<BuiltInCategory> Categories = new List<BuiltInCategory>();
        public HashSet<string> ExcludedWorksets = new HashSet<string>();
        public string LevelsLink = "";         // уровни АР для отметки («» — уровни основной модели)
        public HashSet<string> LevelNames = new HashSet<string>();   // отмеченные уровни (пусто — все)
        public string TargetWorkset = "";      // рабочий набор зон в связи («» — все)
        public bool UseTarget2;                // вторая связь зон (например АР «Парковка» + ЭОМ «Зоны светильников»)
        public string TargetLink2 = "";
        public long TargetCategoryId2;
        public string TargetWorkset2 = "";
        public bool PaintZone = true;          // закрашивать контур зоны
        public bool ZoneColors;                // разные цвета текста: зоны светильников — синий, зоны проезда — красный
        public bool LightDepth;                // дописывать, насколько элемент заходит в зону светильников (от верха зоны до низа элемента)
        public int LightSet = 1;               // какая связь зон — «зоны светильников»: 0 — первая, 1 — вторая
        public double DedupeMm = 5000;         // одинаковые подписи (та же модель, та же отметка) ближе этого — не повторять
        public bool SpreadLabels = true;       // раздвигать подписи, чтобы не накладывались
        public bool CombineZones = true;       // элемент в зоне проезда и в зоне светильников — одна марка (проезд) с глубиной в обеих зонах
        public bool DriveDepth;                // к марке в зоне проезда дописывать глубину попадания в зону проезда
        public int HeightFrom;                 // отметка: 0 — от уровня; 1 — от перекрытия АР под элементом, нет перекрытия — от уровня; 2 — только от перекрытия
        public string FloorWorkset = "2_Архитектуры";   // рабочий набор перекрытий в связях (пусто — любые перекрытия связей)
        public string LabelMask = "{models} — {h} м";
        public ElementId TextTypeId = ElementId.InvalidElementId;
        public byte ZoneR = 255, ZoneG = 0, ZoneB = 0;
        public string ZonePattern = "";
        public bool PaintElements = true, DeleteOld = true;
        public int LabelMode;                  // 0 — общая на зону; 1 — по разделам; 2 — по элементам
        public double ClusterMm = 2000;        // группировать подписи в пределах (0 — одна группа на зону)
        public bool SkipVertical;              // не учитывать вертикальные элементы
        public double VerticalDeg = 45;        // наклон оси к горизонту, выше которого элемент считается вертикальным
        public bool VisibleOnly = true;
        public bool LightGraphics = true;      // облегчённая графика для печати/DWG: упрощение контуров, объединение областей, невидимые контуры
        public bool AreaMode;                  // проверка в области, выделенной рамкой
        public Box? Area;                      // рамка в плане (координаты основной модели)        // только элементы, видимые на виде (фильтры, категории, скрытые, режим связи)
    }

    /// <summary>Участок элемента внутри зоны.</summary>
    public class LhPart
    {
        public LhSource Src;
        public Solid Solid;
        public ElementId Id;
        public string Category = "";
        public double MinZ;
        public XYZ Point;              // план: центр участка
        public XYZ Axis;               // направление оси прямого элемента (null — фитинг, арматура…)
    }

    public class LhZone
    {
        public Element Target;
        public int Set;                               // из какой связи зон: 0 — первая, 1 — вторая
        public Solid ZoneSolid;                       // в координатах основной модели
        public Box B;
        public double LowestZ = double.MaxValue;
        public XYZ LowestPoint;                       // план: центр участка с самой низкой точкой
        public HashSet<string> Models = new HashSet<string>();
        public List<LhPart> Parts = new List<LhPart>();
        public bool Hit => Parts.Count > 0;
    }

    public static class LowHeightService
    {
        public const string Prefix = "VKiPT_Занижение_";
        static readonly Guid SchemaGuid = new Guid("3F5A9C21-7B44-4E0A-9D2E-6C18B7F0A145");

        // ------------------------------------------------------------ геометрия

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

        static Solid Prism(Box b, double height)
        {
            var loop = new CurveLoop();
            XYZ p0 = new XYZ(b.MinX, b.MinY, b.MinZ), p1 = new XYZ(b.MaxX, b.MinY, b.MinZ),
                p2 = new XYZ(b.MaxX, b.MaxY, b.MinZ), p3 = new XYZ(b.MinX, b.MaxY, b.MinZ);
            loop.Append(Line.CreateBound(p0, p1)); loop.Append(Line.CreateBound(p1, p2));
            loop.Append(Line.CreateBound(p2, p3)); loop.Append(Line.CreateBound(p3, p0));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, height);
        }

        /// <summary>Направление оси прямого элемента (для изоляции — ось трубы/воздуховода), в координатах основной модели.</summary>
        static XYZ Axis(Element e, Transform tr)
        {
            Element owner = e;
            try { if (e is InsulationLiningBase ins) owner = e.Document.GetElement(ins.HostElementId) ?? e; } catch { }
            if (owner.Location is LocationCurve lc && lc.Curve is Line l && l.Length > 1e-6)
                return tr.OfVector(l.Direction).Normalize();
            return null;
        }

        /// <summary>
        /// Видимость элементов связи на виде основной модели — проверяется самим плагином
        /// (сборщик Revit «элементы связи на виде» на части моделей возвращает пустой результат):
        /// подрезка и секущий диапазон вида; для связей «По основному виду» — скрытые категории
        /// и фильтры вида (и его шаблона) с выключенной видимостью; элементы, скрытые плагином.
        /// </summary>
        class ViewVisibility
        {
            readonly View _v;
            readonly Region _region;
            readonly List<View> _views = new List<View>();
            readonly List<(HashSet<long> cats, ElementFilter ef)> _hiddenFilters = new List<(HashSet<long>, ElementFilter)>();
            readonly HashSet<string> _hiddenByPlugin;
            readonly Dictionary<long, bool> _followsHost = new Dictionary<long, bool>();
            readonly Dictionary<long, bool> _catHidden = new Dictionary<long, bool>();

            public ViewVisibility(Document doc, View v)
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
                            else if (fe is SelectionFilterElement) continue;   // выбор элементов основной модели — к связям не относится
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

        /// <summary>Элементы модели-источника (k — номер экземпляра связи). Для основной модели при VisibleOnly — штатный сборщик вида.</summary>
        static IEnumerable<Element> Collect(Document doc, View view, LhSource src, int k, ElementFilter filter, bool visibleOnly, ViewVisibility vis)
        {
            if (src.IsHost && visibleOnly)
                return new FilteredElementCollector(doc, view.Id).WherePasses(filter).WhereElementIsNotElementType().ToElements();
            if (!src.IsHost && visibleOnly && k < src.InstanceIds.Count &&
                doc.GetElement(src.InstanceIds[k]) is RevitLinkInstance inst && !vis.InstanceVisible(inst))
                return Enumerable.Empty<Element>();
            return new FilteredElementCollector(src.Doc).WherePasses(filter).WhereElementIsNotElementType().ToElements();
        }

        static RevitLinkInstance Inst(Document doc, LhSource src, int k) =>
            !src.IsHost && k < src.InstanceIds.Count ? doc.GetElement(src.InstanceIds[k]) as RevitLinkInstance : null;

        /// <summary>Элементы неосновных вариантов конструкции и снесённые — не учитываются никогда.</summary>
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

        static bool Overlap(Box a, Box b) =>
            a.MaxX >= b.MinX && a.MinX <= b.MaxX && a.MaxY >= b.MinY && a.MinY <= b.MaxY && a.MaxZ >= b.MinZ && a.MinZ <= b.MaxZ;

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

        public static List<string> WorksetNames(IEnumerable<Document> docs) =>
            docs.Where(d => d != null && d.IsWorkshared)
                .SelectMany(d => new FilteredWorksetCollector(d).OfKind(WorksetKind.UserWorkset).Select(w => w.Name))
                .Distinct().OrderBy(n => n, NaturalComparer.Instance).ToList();

        // ------------------------------------------------------------ проверка

        public static List<LhZone> Analyze(Document doc, ViewPlan view, LhOptions o, List<LhSource> sources, LhSource target,
                                           List<string> log, IProgressSink pr, LhSource target2 = null)
        {
            pr = pr ?? NullProgress.Instance;
            var region = Region.FromView(doc, view);
            double prismH = U.Mm(o.PrismHeightMm);
            var zones = new List<LhZone>();
            // 1. Зоны из выбранной связи (и из второй связи зон, если включена)
            pr.Phase("Чтение зон…", 1);
            var vis = new ViewVisibility(doc, view);
            var zoneSets = new List<(LhSource src, long cat, string ws)> { (target, o.TargetCategoryId, o.TargetWorkset ?? "") };
            if (o.UseTarget2 && target2 != null && o.TargetCategoryId2 != 0) zoneSets.Add((target2, o.TargetCategoryId2, o.TargetWorkset2 ?? ""));
            int setIdx = -1;
            foreach (var (zt, zcat, zws) in zoneSets)
            {
            setIdx++;
            int before = zones.Count, flat = 0;
            var catId = new ElementId(zcat);
            var catFilter = new ElementCategoryFilter(catId);
            for (int k = 0; k < zt.Transforms.Count; k++)
            {
                var tr = zt.Transforms[k];
                var tInst = Inst(doc, zt, k);
                foreach (Element e in Collect(doc, view, zt, k, catFilter, o.VisibleOnly, vis))
                {
                    if (Excluded(e)) continue;
                    if (zws.Length > 0 && WorksetName(e) != zws) continue;
                    var bb = e.get_BoundingBox(null);
                    if (bb == null) continue;
                    var hb = Box.FromBoundingBox(bb, tr);
                    if (!region.IntersectsXY(hb) || hb.MaxZ < region.MinZ || hb.MinZ > region.MaxZ) continue;
                    if (o.Area.HasValue && !OverlapXY(hb, o.Area.Value)) continue;
                    if (o.VisibleOnly && !zt.IsHost && !vis.Visible(e, hb, tInst)) continue;

                    Solid zs = null;
                    if (!o.PrismMode)
                    {
                        var sol = Solids(e, tr);
                        if (sol.Count > 0) zs = sol.OrderByDescending(s => s.Volume).First();
                        if (sol.Count > 1)
                            try { foreach (var s in sol.Skip(1)) zs = BooleanOperationsUtils.ExecuteBooleanOperation(zs, s, BooleanOperationsType.Union); } catch { }
                    }
                    if (zs == null || zs.Volume < 1e-6)
                    {
                        if (!o.PrismMode) flat++;
                        try { zs = Prism(hb, prismH); } catch { continue; }
                    }
                    zones.Add(new LhZone { Target = e, ZoneSolid = zs, B = SolidBox(zs), Set = setIdx });
                }
            }
            log.Add($"Зон «{Category.GetCategory(doc, catId)?.Name ?? zt.Name}» ({zt.Name}" + (zws.Length > 0 ? $", «{zws}»" : "") + ") " +
                    $"{(o.Area.HasValue ? "в выделенной области" : "на виде")}: {zones.Count - before}" +
                    (flat > 0 ? $" (без объёма — призма {o.PrismHeightMm:0} мм: {flat})." : "."));
            }
            if (zones.Count == 0) return zones;

            // 2. Элементы-источники рядом с зонами (индекс по сетке 3 м)
            double cell = U.Mm(3000);
            var grid = new Dictionary<(long, long), List<(Element e, LhSource src, Transform tr, Box hb, XYZ axis)>>();
            (long, long) K(double x, double y) => ((long)Math.Floor(x / cell), (long)Math.Floor(y / cell));
            Box all = zones.Aggregate(zones[0].B, (acc, z) => new Box
            {
                MinX = Math.Min(acc.MinX, z.B.MinX), MinY = Math.Min(acc.MinY, z.B.MinY), MinZ = Math.Min(acc.MinZ, z.B.MinZ),
                MaxX = Math.Max(acc.MaxX, z.B.MaxX), MaxY = Math.Max(acc.MaxY, z.B.MaxY), MaxZ = Math.Max(acc.MaxZ, z.B.MaxZ)
            });
            int cand = 0, vertical = 0, hiddenCnt = 0;
            double sinMax = Math.Sin(o.VerticalDeg * Math.PI / 180);
            var filter = new ElementMulticategoryFilter(o.Categories);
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
                        if (!Overlap(hb, all)) continue;
                        if (o.VisibleOnly && !src.IsHost && !vis.Visible(e, hb, sInst)) { hiddenCnt++; continue; }
                        XYZ axis = Axis(e, tr);
                        if (o.SkipVertical && axis != null && Math.Abs(axis.Z) > sinMax) { vertical++; continue; }
                        for (long i = K(hb.MinX, 0).Item1; i <= K(hb.MaxX, 0).Item1; i++)
                            for (long j = K(0, hb.MinY).Item2; j <= K(0, hb.MaxY).Item2; j++)
                            {
                                if (!grid.TryGetValue((i, j), out var l)) grid[(i, j)] = l = new List<(Element, LhSource, Transform, Box, XYZ)>();
                                l.Add((e, src, tr, hb, axis));
                            }
                        cand++;
                    }
                }
            log.Add($"Элементов-кандидатов рядом с зонами: {cand}" + (o.VisibleOnly ? " (только видимые на виде)." : ".") +
                    (hiddenCnt > 0 ? $" Не видны на виде (пропущено): {hiddenCnt}." : "") +
                    (vertical > 0 ? $" Вертикальных пропущено: {vertical}." : ""));

            // 3. Пересечения тел
            var solidCache = new Dictionary<(ElementId, int), List<Solid>>();
            pr.Phase("Проверка пересечений…", zones.Count);
            int n = 0, boolFail = 0;
            foreach (var z in zones)
            {
                pr.Report(++n);
                var seen = new HashSet<(ElementId, int)>();
                for (long i = K(z.B.MinX, 0).Item1; i <= K(z.B.MaxX, 0).Item1; i++)
                    for (long j = K(0, z.B.MinY).Item2; j <= K(0, z.B.MaxY).Item2; j++)
                    {
                        if (!grid.TryGetValue((i, j), out var l)) continue;
                        foreach (var (e, src, tr, hb, axis) in l)
                        {
                            var key = (e.Id, src.Transforms.IndexOf(tr) * 1000 + sources.IndexOf(src));
                            if (!seen.Add(key) || !Overlap(hb, z.B)) continue;
                            if (!solidCache.TryGetValue(key, out var sols)) solidCache[key] = sols = Solids(e, tr);
                            foreach (var s in sols)
                            {
                                Solid part = null;
                                try { part = BooleanOperationsUtils.ExecuteBooleanOperation(s, z.ZoneSolid, BooleanOperationsType.Intersect); }
                                catch { boolFail++; }
                                if (part == null || part.Volume < 1e-7) continue;
                                IList<Solid> lumps;
                                try { lumps = SolidUtils.SplitVolumes(part); } catch { lumps = new List<Solid> { part }; }
                                foreach (var lump in lumps.Where(x => x != null && x.Volume > 1e-7))
                                {
                                    var pb = SolidBox(lump);
                                    z.Parts.Add(new LhPart
                                    {
                                        Src = src, Solid = lump, Id = e.Id, Category = e.Category?.Name ?? "", MinZ = pb.MinZ, Axis = axis,
                                        Point = new XYZ((pb.MinX + pb.MaxX) / 2, (pb.MinY + pb.MaxY) / 2, pb.MinZ)
                                    });
                                    z.Models.Add(src.Group.Length > 0 ? src.Group : src.Name);
                                    if (pb.MinZ < z.LowestZ)
                                    {
                                        z.LowestZ = pb.MinZ;
                                        z.LowestPoint = new XYZ((pb.MinX + pb.MaxX) / 2, (pb.MinY + pb.MaxY) / 2, pb.MinZ);
                                    }
                                }
                            }
                        }
                    }
            }
            if (boolFail > 0) log.Add($"Сложная геометрия: пересечение не рассчитано для {boolFail} тел.");
            log.Add($"Зон с элементами: {zones.Count(z => z.Hit)} из {zones.Count}.");
            return zones;
        }

        /// <summary>Отметки уровней (в координатах основной модели) — из связи АР или основной модели.</summary>
        public static List<(double z, string name)> Levels(Document doc, LhSource ar, HashSet<string> names = null)
        {
            Document d = ar?.Doc ?? doc;
            Transform tr = ar?.Transforms.FirstOrDefault() ?? Transform.Identity;
            return new FilteredElementCollector(d).OfClass(typeof(Level)).Cast<Level>()
                .Where(l => names == null || names.Count == 0 || names.Contains(l.Name))
                .Select(l => (tr.OfPoint(new XYZ(0, 0, l.ProjectElevation)).Z, l.Name)).OrderBy(x => x.Item1).ToList();
        }

        /// <summary>Имена уровней модели (снизу вверх) — для выбора в окне.</summary>
        public static List<(string name, double mm)> LevelList(Document d) =>
            d == null ? new List<(string, double)>() :
            new FilteredElementCollector(d).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation)
                .Select(l => (l.Name, U.ToMm(l.ProjectElevation))).ToList();

        /// <summary>Рабочие наборы связи и сколько в каждом элементов категории.</summary>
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

        // ------------------------------------------------------------ отображение

        public static int Draw(Document doc, ViewPlan view, List<LhZone> zones, LhOptions o, List<LhSource> sources,
                               List<(double z, string name)> levels, List<string> log)
        {
            double z0 = view.GenLevel?.ProjectElevation ?? 0;
            var created = new List<ElementId>();
            var ru = CultureInfo.GetCultureInfo("ru-RU");

            using (var t = new Transaction(doc, "Отображение занижения высот"))
            {
                t.Start();
                var cleaner = FailureCleaner.Attach(t);
                double minEdge = doc.Application.ShortCurveTolerance * 2;
                _simplifyTol = o.LightGraphics ? U.Mm(0.5) * Math.Max(1, view.Scale) : 0;   // 0,5 мм на листе
                ElementId invisible = o.LightGraphics ? InvisibleLineStyle(doc) : null;
                int regions = 0, vertices = 0;
                // одна цветовая область на группу непересекающихся контуров (иначе — по одной)
                void Region(ElementId type, List<IList<CurveLoop>> shapes)
                {
                    var groups = new List<List<IList<CurveLoop>>>();
                    if (!o.LightGraphics) groups.AddRange(shapes.Select(x => new List<IList<CurveLoop>> { x }));
                    else
                    {
                        var boxes = new List<(List<IList<CurveLoop>> g, List<(double x0, double y0, double x1, double y1)> b)>();
                        foreach (var sh in shapes)
                        {
                            var bb = BoxOf(sh);
                            var target = boxes.FirstOrDefault(g => g.b.All(x => !Touch(x, bb)));
                            if (target.g == null) boxes.Add((new List<IList<CurveLoop>> { sh }, new List<(double, double, double, double)> { bb }));
                            else { target.g.Add(sh); target.b.Add(bb); }
                        }
                        groups.AddRange(boxes.Select(x => x.g));
                    }
                    foreach (var g in groups)
                    {
                        var loops = g.SelectMany(x => x).ToList();
                        bool ok = false;
                        if (g.Count > 1)
                            try
                            {
                                if (BoundaryValidation.IsValidHorizontalBoundary(loops)) { Make(type, loops); ok = true; }
                            }
                            catch { }
                        if (!ok) foreach (var one in g) Make(type, one.ToList());
                    }
                }
                void Make(ElementId type, IList<CurveLoop> loops)
                {
                    Try(() =>
                    {
                        var fr = FilledRegion.Create(doc, type, view.Id, loops);
                        created.Add(fr.Id);
                        regions++;
                        vertices += loops.Sum(l => l.Count());
                        if (invisible != null)
                            try { if (FilledRegion.IsValidLineStyleIdForFilledRegion(doc, invisible)) fr.SetLineStyleId(invisible); } catch { }
                    });
                }

                var keep = o.DeleteOld ? DeleteOld(doc, view, o.Area) : StoredIds(doc, view);

                var patterns = FilterGraphicsService.Patterns(doc);
                ElementId solid = patterns.FirstOrDefault(p => p.Solid)?.Id ?? ElementId.InvalidElementId;
                ElementId zonePat = patterns.FirstOrDefault(p => !p.Solid && p.Name == o.ZonePattern)?.Id ?? solid;
                ElementId zoneType = RegionType(doc, Prefix + "Зона", zonePat, new Color(o.ZoneR, o.ZoneG, o.ZoneB));
                var srcTypes = new Dictionary<LhSource, ElementId>();
                if (o.PaintElements)
                    foreach (var s in sources.Where(s => s.Use))
                        srcTypes[s] = RegionType(doc, Prefix + (s.Group.Length > 0 ? s.Group : s.Name), solid, new Color(s.R, s.G, s.B));

                // цвет текста по виду зоны: светильники — синий, проезд — красный (копии выбранного типа текста)
                ElementId textLight = o.TextTypeId, textDrive = o.TextTypeId;
                if (o.ZoneColors && o.TextTypeId != ElementId.InvalidElementId)
                {
                    textLight = ColoredTextType(doc, o.TextTypeId, TextTypeName(doc, o.TextTypeId, "Светильники"), new Color(0, 90, 220), Prefix + "Текст_светильники");
                    textDrive = ColoredTextType(doc, o.TextTypeId, TextTypeName(doc, o.TextTypeId, "Проезд"), new Color(220, 0, 0), Prefix + "Текст_проезд");
                }
                int labels = 0, dupSkipped = 0, stillOverlap = 0, fromFloor = 0, fromLevel = 0, noBase = 0;
                var floors = o.HeightFrom > 0 ? CollectFloors(doc, o, log) : new List<LhFloor>();
                var hCache = new Dictionary<LhPart, string>();
                // подписи всех зон собираются здесь и ставятся после — без повторов и без наложений
                var pending = new List<LhLabel>();
                double sc = Math.Max(1, view.Scale);
                double textMm = 2.5;
                try { textMm = U.ToMm((doc.GetElement(o.TextTypeId) as TextNoteType)?.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? U.Mm(2.5)); } catch { }
                double step = U.Mm(textMm * 2.0) * sc;
                foreach (var z in zones.Where(z => z.Hit))
                {
                    bool isLight = z.Set == o.LightSet;
                    // контур зоны (по галке)
                    if (o.PaintZone)
                        foreach (var loops in Footprint(z.ZoneSolid, z0, minEdge))
                            Make(zoneType, loops);

                    // участки элементов в зоне — цветом модели
                    if (o.PaintElements)
                        foreach (var bySrc in z.Parts.GroupBy(pt => pt.Src))
                            Region(srcTypes[bySrc.Key], bySrc.SelectMany(pt => PartFootprint(pt, z0, minEdge)).ToList());

                    // подписи: общая на зону / по разделам / по элементам — каждая с выноской к самой низкой точке
                    // отметка низа элемента: от перекрытия АР под ним (по настройке) или от уровня
                    string H(LhPart p)
                    {
                        if (hCache.TryGetValue(p, out var cached)) return cached;
                        double zz = p.MinZ;
                        double? baseZ = null;
                        if (o.HeightFrom > 0 && floors.Count > 0) baseZ = FloorTopBelow(floors, p.Point.X, p.Point.Y, zz);
                        if (baseZ.HasValue) fromFloor++;
                        else if (o.HeightFrom == 2) noBase++;
                        else
                        {
                            baseZ = levels.Where(l => l.z <= zz + U.Mm(1)).Select(l => (double?)l.z).LastOrDefault();
                            if (baseZ.HasValue) fromLevel++; else noBase++;
                        }
                        string txt = baseZ.HasValue ? (U.ToMm(zz - baseZ.Value) / 1000.0).ToString("0.000", ru) : "?";
                        hCache[p] = txt;
                        return txt;
                    }
                    string ModelOf(LhSource src) => src.Group.Length > 0 ? src.Group : src.Name;
                    // подпись без глубин; глубина попадания — отдельно (от верха зоны в этой точке плана до низа элемента)
                    string Fill(string models, LhPart p) => (o.LabelMask ?? "{models} — {h} м")
                        .Replace("{models}", models).Replace("{h}", H(p))
                        .Replace("{cat}", p.Category).Replace("{id}", p.Id.Value.ToString(CultureInfo.InvariantCulture));
                    LhLabel Lbl(string models, LhPart p) => new LhLabel
                    {
                        Base = Fill(models, p), End = p.Point, MinZ = p.MinZ, Light = isLight,
                        Depth = Math.Max(0, ZoneTopAt(z, p.Point) - p.MinZ),
                        Key = ModelOf(p.Src) + "#" + p.Id.Value.ToString(CultureInfo.InvariantCulture)
                    };

                    // группы участков внутри зоны: близкие (в пределах ClusterMm) подписываются вместе
                    var clusters = Cluster(z.Parts, U.Mm(o.ClusterMm));

                    foreach (var cl in clusters)
                    {
                        if (o.LabelMode == 1)
                            foreach (var g in cl.GroupBy(p => ModelOf(p.Src)).OrderBy(g => g.Key, NaturalComparer.Instance))
                            {
                                var low = g.OrderBy(p => p.MinZ).First();
                                pending.Add(Lbl(g.Key, low));
                            }
                        else if (o.LabelMode == 2)
                            foreach (var g in cl.GroupBy(p => (p.Src, p.Id)).Select(g => g.OrderBy(p => p.MinZ).First()))
                                pending.Add(Lbl(ModelOf(g.Src), g));
                        else
                        {
                            var low = cl.OrderBy(p => p.MinZ).First();
                            var models = cl.Select(p => ModelOf(p.Src)).Distinct().OrderBy(m => m, NaturalComparer.Instance);
                            pending.Add(Lbl(string.Join(", ", models), low));
                        }
                    }
                }

                // ---- 2. один элемент в нескольких зонах — одна марка: предпочтение зоне проезда; если элемент заходит и в зону светильников —
                //         та же марка указывает обе глубины («· в зоне проезда N мм · в зоне светильников M мм», по настройке).
                //         Одинаковые марки ближе DedupeMm — одна.
                string Compose(LhLabel drive, LhLabel light)
                {
                    string t = (drive ?? light).Base;
                    string dzp = drive != null ? U.ToMm(drive.Depth).ToString("0", ru) : null;
                    string dz = light != null ? U.ToMm(light.Depth).ToString("0", ru) : null;
                    bool showDrive = drive != null && (o.DriveDepth || (light != null && o.CombineZones && o.LightDepth));
                    bool showLight = light != null && o.LightDepth;
                    if (showDrive) t = t.Contains("{dzp}") ? t.Replace("{dzp}", dzp) : t + " · в зоне проезда " + dzp + " мм";
                    if (showLight) t = t.Contains("{dz}") ? t.Replace("{dz}", dz) : t + " · в зоне светильников " + dz + " мм";
                    return t.Replace("{dzp}", "").Replace("{dz}", "");
                }
                var merged = new List<(string text, XYZ end, ElementId type, double prio)>();
                foreach (var g in pending.GroupBy(x => x.Key))
                {
                    var drive = g.Where(x => !x.Light).OrderBy(x => x.MinZ).FirstOrDefault();
                    var light = g.Where(x => x.Light).OrderByDescending(x => x.Depth).FirstOrDefault();
                    if (drive != null && light != null)
                    {
                        dupSkipped += g.Count() - 1;
                        merged.Add((Compose(drive, o.CombineZones ? light : null), drive.End, textDrive, drive.MinZ));   // марка зоны проезда
                    }
                    else
                    {
                        var one = drive ?? light;
                        dupSkipped += g.Count() - 1;
                        merged.Add((Compose(drive, light), one.End, one.Light ? textLight : textDrive, one.MinZ));
                    }
                }
                var chosen = new List<(string text, XYZ end, ElementId type, double prio)>();
                double dd = U.Mm(Math.Max(0, o.DedupeMm));
                foreach (var it in merged.OrderBy(x => x.prio))
                {
                    if (dd > 0 && chosen.Any(c => c.text == it.text && new XYZ(c.end.X - it.end.X, c.end.Y - it.end.Y, 0).GetLength() < dd))
                    { dupSkipped++; continue; }
                    chosen.Add(it);
                }

                // ---- 3. размещение: свободное место вокруг точки (8 направлений, всё дальше); самые низкие — первыми
                double hTxt = U.Mm(textMm * 1.45) * sc, charW = U.Mm(textMm * 0.62) * sc, pad = U.Mm(0.8) * sc;
                var placed = new List<(double x0, double y0, double x1, double y1)>();
                // точки выносок — тоже не закрывать текстом
                foreach (var it in chosen) placed.Add((it.end.X - pad, it.end.Y - pad, it.end.X + pad, it.end.Y + pad));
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
                if (o.TextTypeId != ElementId.InvalidElementId)
                    foreach (var it in chosen.OrderBy(x => x.prio))
                    {
                        XYZ end = new XYZ(it.end.X, it.end.Y, z0);
                        double w = it.text.Length * charW + 2 * pad;
                        XYZ bestPos = null; bool bestLeft = true; double bestOv = double.MaxValue;
                        (double, double, double, double) bestRect = default;
                        int rings = o.SpreadLabels ? 7 : 1;
                        for (int k = 1; k <= rings && bestOv > 0; k++)
                            foreach (var (dx, dy) in dirs)
                            {
                                double dist = U.Mm(7) * sc * k;
                                double len = Math.Sqrt(dx * dx + dy * dy);
                                XYZ anchor = end + new XYZ(dx / len * dist, dy / len * dist, 0);
                                bool left = dx >= 0;                                     // текст справа от точки — выравнивание по левому краю
                                double x0 = left ? anchor.X : anchor.X - w, x1 = left ? anchor.X + w : anchor.X;
                                double y1 = anchor.Y + hTxt / 2, y0 = y1 - hTxt;
                                var rect = (x0 - pad, y0 - pad, x1 + pad, y1 + pad);
                                double ov = Overlap(rect);
                                if (ov < bestOv) { bestOv = ov; bestPos = new XYZ(anchor.X, y1, z0); bestLeft = left; bestRect = rect; }
                                if (ov <= 0) break;
                            }
                        if (bestOv > 0) stillOverlap++;
                        placed.Add(bestRect);
                        var pos = bestPos; bool endLeft = bestLeft; var txt = it.text; var tt = it.type;
                        Try(() =>
                        {
                            var tn = TextNote.Create(doc, view.Id, pos, txt, new TextNoteOptions(tt)
                            {
                                HorizontalAlignment = endLeft ? HorizontalTextAlignment.Left : HorizontalTextAlignment.Right
                            });
                            created.Add(tn.Id);
                            labels++;
                            try
                            {
                                var leader = tn.AddLeader(endLeft ? TextNoteLeaderTypes.TNLT_STRAIGHT_L : TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                                leader.End = end;
                            }
                            catch { /* выноска не поставилась — текст остаётся */ }
                        });
                    }
                Save(view, keep.Concat(created).ToList());
                t.Commit();
                _simplifyTol = 0;
                log.Add($"Графика: цветовых областей {regions}, вершин контуров {vertices}" + (o.LightGraphics ? " (облегчённый режим для печати/DWG)." : "."));
                if (o.HeightFrom > 0)
                    log.Add($"Отметки: от перекрытий АР — {fromFloor}" + (fromLevel > 0 ? $", от уровней (перекрытия под элементом нет) — {fromLevel}" : "") +
                            (noBase > 0 ? $", не определено («?») — {noBase}" : "") + ".");
                log.Add($"На плане: подписей {labels}" + (dupSkipped > 0 ? $" (повторов убрано {dupSkipped})" : "") +
                        (stillOverlap > 0 ? $", без свободного места {stillOverlap} — поставлены с наименьшим наложением" : "") +
                        $", цветовых областей {created.Count - labels - cleaner.Deleted}." +
                        (cleaner.Deleted > 0 ? $" Revit отклонил и плагин убрал {cleaner.Deleted} обл. (слишком сложный или мелкий контур)." : ""));
                return created.Count;
            }

            void Try(Action a) { try { a(); } catch { } }
        }

        /// <summary>Группы участков: участки ближе distance друг к другу (в плане) — в одной группе; distance ≤ 0 — одна группа.</summary>
        static List<List<LhPart>> Cluster(List<LhPart> parts, double distance)
        {
            if (distance <= 0 || parts.Count <= 1) return new List<List<LhPart>> { parts };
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

        /// <summary>
        /// Контур участка: для прямых труб, воздуховодов, лотков — точная полоса вдоль оси
        /// (по фактической длине и ширине участка), для остальных — выпуклая оболочка.
        /// </summary>
        static List<IList<CurveLoop>> PartFootprint(LhPart part, double z, double minEdge)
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

        /// <summary>
        /// Контур тела в плане — выпуклая оболочка проекции его рёбер: всегда простой многоугольник
        /// без самопересечений (у пересечений тел точный контур бывает некорректным для цветовой области).
        /// Короткие рёбра склеиваются, контур проверяется Revit до создания области.
        /// </summary>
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
            if (clean.Count < 3 || Area(clean) < minEdge * minEdge * 4) return res;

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

        /// <summary>Допуск упрощения контуров, футы (0 — без упрощения). Задаётся в Draw по масштабу вида.</summary>
        [ThreadStatic] static double _simplifyTol;

        /// <summary>
        /// Упрощение выпуклого многоугольника: убираются вершины, отклоняющиеся от прямой между соседями меньше допуска;
        /// число вершин — не больше maxVertices. Для печати разница не видна, а вершин в DWG в разы меньше.
        /// </summary>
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

        /// <summary>Выпуклая оболочка точек в плане (алгоритм Эндрю), против часовой стрелки.</summary>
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

        static double Area(List<XYZ> poly)
        {
            double a = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                a += p.X * q.Y - q.X * p.Y;
            }
            return System.Math.Abs(a) / 2;
        }

        static (double x0, double y0, double x1, double y1) BoxOf(IList<CurveLoop> loops)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var l in loops)
                foreach (Curve c in l)
                    for (int i = 0; i < 2; i++)
                    {
                        var p = c.GetEndPoint(i);
                        x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
                    }
            return (x0, y0, x1, y1);
        }

        /// <summary>Габариты касаются или пересекаются (с запасом) — такие контуры в одну область не объединяем.</summary>
        static bool Touch((double x0, double y0, double x1, double y1) a, (double x0, double y0, double x1, double y1) b)
        {
            double g = U.Mm(5);
            return a.x1 + g >= b.x0 && b.x1 + g >= a.x0 && a.y1 + g >= b.y0 && b.y1 + g >= a.y0;
        }

        /// <summary>Стиль «Невидимые линии» — для контуров цветовых областей (не экспортируются отдельными полилиниями).</summary>
        static ElementId InvisibleLineStyle(Document doc)
        {
            try
            {
                var c = Category.GetCategory(doc, BuiltInCategory.OST_InvisibleLines);
                return c?.GetGraphicsStyle(GraphicsStyleType.Projection)?.Id;
            }
            catch { return null; }
        }

        /// <summary>Перекрытие из связи: тела и габарит (в координатах основной модели).</summary>
        sealed class LhFloor { public List<Solid> Solids; public Box B; }

        /// <summary>Перекрытия связей из заданного рабочего набора (в связи без совместной работы набора нет — перекрытия берутся, если набор не задан).</summary>
        static List<LhFloor> CollectFloors(Document doc, LhOptions o, List<string> log)
        {
            var res = new List<LhFloor>();
            string ws = (o.FloorWorkset ?? "").Trim();
            int links = 0;
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                var ld = li.GetLinkDocument();
                if (ld == null) continue;
                if (ws.Length > 0 && !ld.IsWorkshared) continue;
                var tr = li.GetTotalTransform();
                int before = res.Count;
                foreach (Element e in new FilteredElementCollector(ld).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType())
                {
                    if (ws.Length > 0 && !string.Equals((WorksetName(e) ?? "").Trim(), ws, StringComparison.CurrentCultureIgnoreCase)) continue;
                    var sol = Solids(e, tr);
                    if (sol.Count == 0) continue;
                    Box b = SolidBox(sol[0]);
                    foreach (var x in sol.Skip(1))
                    {
                        var bx = SolidBox(x);
                        b = new Box
                        {
                            MinX = Math.Min(b.MinX, bx.MinX), MinY = Math.Min(b.MinY, bx.MinY), MinZ = Math.Min(b.MinZ, bx.MinZ),
                            MaxX = Math.Max(b.MaxX, bx.MaxX), MaxY = Math.Max(b.MaxY, bx.MaxY), MaxZ = Math.Max(b.MaxZ, bx.MaxZ)
                        };
                    }
                    res.Add(new LhFloor { Solids = sol, B = b });
                }
                if (res.Count > before) links++;
            }
            log.Add(res.Count > 0
                ? $"Отметки — от перекрытий АР: перекрытий {res.Count} из {links} связ." + (ws.Length > 0 ? $" (рабочий набор «{ws}»)" : "")
                : $"Перекрытия АР" + (ws.Length > 0 ? $" в рабочем наборе «{ws}»" : "") + " не найдены — отметки " + (o.HeightFrom == 2 ? "не определены («?»)." : "от уровней."));
            return res;
        }

        /// <summary>Верх перекрытия под точкой (x, y) не выше z: ближайший снизу; null — перекрытия под элементом нет.</summary>
        static double? FloorTopBelow(List<LhFloor> floors, double x, double y, double z)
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

        /// <summary>Марка занижения до объединения: подпись без глубин, точка выноски, низ элемента, зона, глубина попадания в зону.</summary>
        sealed class LhLabel
        {
            public string Base, Key;
            public XYZ End;
            public double MinZ, Depth;
            public bool Light;
        }

        /// <summary>Верх зоны в точке плана (зона может быть наклонной); если не найден — верх габарита зоны.</summary>
        static double ZoneTopAt(LhZone z, XYZ p)
        {
            try
            {
                var line = Line.CreateBound(new XYZ(p.X, p.Y, z.B.MinZ - 1), new XYZ(p.X, p.Y, z.B.MaxZ + 1));
                var r = z.ZoneSolid.IntersectWithCurve(line, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside });
                double top = double.MinValue;
                for (int i = 0; i < r.SegmentCount; i++)
                {
                    var c = r.GetCurveSegment(i);
                    top = Math.Max(top, Math.Max(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z));
                }
                if (top > double.MinValue) return top;
            }
            catch { }
            return z.B.MaxZ;
        }

        /// <summary>
        /// Тип текста заданного цвета — копия выбранного типа (размер, шрифт, фон и т. п. копируются при каждом запуске,
        /// чтобы смена основного типа сразу отражалась).
        /// </summary>
        /// <summary>Имя типа текста по маске SMNX: «SMNX_<высота текста, мм>_Занижение_<где>» (высота — из выбранного типа текста).</summary>
        static string TextTypeName(Document doc, ElementId baseId, string where)
        {
            string size = "2.5";
            try
            {
                var p = (doc.GetElement(baseId) as TextNoteType)?.get_Parameter(BuiltInParameter.TEXT_SIZE);
                if (p != null && p.HasValue) size = Math.Round(U.ToMm(p.AsDouble()), 1).ToString("0.#", CultureInfo.InvariantCulture);
            }
            catch { }
            return "SMNX_" + size + "_Занижение_" + where;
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
                    // прежнее имя («VKiPT_Занижение_Текст_…») — переименовать: отметки на видах сохраняют свой тип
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

        // ------------------------------------------------------------ метки плагина на виде

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("VKiPT_LowHeightMarks");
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
