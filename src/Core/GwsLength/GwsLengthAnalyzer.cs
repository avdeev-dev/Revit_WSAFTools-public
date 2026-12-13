using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using VKiPT.Utilities;

namespace VKiPT.Utilities.GwsLength
{
    internal sealed class GwsModelSource
    {
        public string Key;
        public string DisplayName;
        public Document Doc;
        public RevitLinkInstance Instance;
        public Transform ToHost;

        public static List<GwsModelSource> Collect(Document host)
        {
            var result = new List<GwsModelSource>();
            foreach (Element element in new FilteredElementCollector(host).OfClass(typeof(RevitLinkInstance)))
            {
                var instance = element as RevitLinkInstance;
                if (instance == null) continue;
                Document linked = null;
                try { linked = instance.GetLinkDocument(); } catch { }
                if (linked == null) continue;
                result.Add(new GwsModelSource
                {
                    Key = linked.Title + "#" + instance.UniqueId,
                    DisplayName = instance.Name,
                    Doc = linked,
                    Instance = instance,
                    ToHost = instance.GetTotalTransform()
                });
            }
            return result.OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    internal sealed class GwsRoomRecord
    {
        public Room Room;
        public GwsModelSource Source;
        public Transform ToLocal;
        public Box Bounds;
        public double Area;
        public string LotName;
        public string LotNumber;
        public string LotKey;
    }

    internal sealed class GwsRoomIndex
    {
        readonly List<GwsRoomRecord> rooms = new List<GwsRoomRecord>();

        public void AddSource(GwsModelSource source)
        {
            if (source == null || source.Doc == null) return;
            Transform inverse = source.ToHost.Inverse;
            foreach (Element element in new FilteredElementCollector(source.Doc)
                .OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType())
            {
                var room = element as Room;
                if (room == null || room.Location == null || room.Area <= 0) continue;
                BoundingBoxXYZ bb = null;
                try { bb = room.get_BoundingBox(null); } catch { }
                if (bb == null) continue;
                string lotName = ReadParameter(room, "SMNX_Имя лота");
                string lotNumber = ReadParameter(room, "SMNX_Номер лота");
                if (string.IsNullOrWhiteSpace(lotName) || string.IsNullOrWhiteSpace(lotNumber)) continue;
                lotName = Normalize(lotName);
                lotNumber = Normalize(lotNumber);
                rooms.Add(new GwsRoomRecord
                {
                    Room = room,
                    Source = source,
                    ToLocal = inverse,
                    Bounds = Box.FromBoundingBox(bb, source.ToHost),
                    Area = room.Area,
                    LotName = lotName,
                    LotNumber = lotNumber,
                    LotKey = lotName.ToUpperInvariant() + "\u001f" + lotNumber.ToUpperInvariant()
                });
            }
        }

        public GwsRoomRecord Find(XYZ hostPoint)
        {
            foreach (GwsRoomRecord record in rooms.Where(r => r.Bounds.ContainsXY(hostPoint.X, hostPoint.Y)).OrderBy(r => r.Area))
            {
                try
                {
                    XYZ local = record.ToLocal.OfPoint(hostPoint);
                    if (record.Room.IsPointInRoom(local)) return record;
                }
                catch { /* некорректная геометрия помещения в связи — пропускаем */ }
            }
            return null;
        }

        static string ReadParameter(Element element, string name)
        {
            try
            {
                Parameter p = element.LookupParameter(name);
                if (p == null || !p.HasValue) return null;
                return p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
            }
            catch { return null; }
        }

        static string Normalize(string value) =>
            string.Join(" ", (value ?? "").Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }

    internal sealed class GwsSolidItem
    {
        public Element Element;
        public GwsModelSource Source;
        public Box Bounds;
        public List<Solid> Solids;
    }

    internal sealed class GwsSolidIndex
    {
        readonly double cell = UnitUtils.ConvertToInternalUnits(5000, UnitTypeId.Millimeters);
        readonly Dictionary<long, List<GwsSolidItem>> cells = new Dictionary<long, List<GwsSolidItem>>();
        readonly List<GwsSolidItem> large = new List<GwsSolidItem>();

        public void Add(GwsSolidItem item)
        {
            if (item == null) return;
            int x0 = (int)Math.Floor(item.Bounds.MinX / cell), x1 = (int)Math.Floor(item.Bounds.MaxX / cell);
            int y0 = (int)Math.Floor(item.Bounds.MinY / cell), y1 = (int)Math.Floor(item.Bounds.MaxY / cell);
            long count = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
            if (count > 10000) { large.Add(item); return; }
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    long key = Key(x, y);
                    if (!cells.TryGetValue(key, out List<GwsSolidItem> list))
                        cells[key] = list = new List<GwsSolidItem>();
                    list.Add(item);
                }
        }

        public IEnumerable<GwsSolidItem> Query(double x, double y)
        {
            var result = new HashSet<GwsSolidItem>(large);
            int ix = (int)Math.Floor(x / cell), iy = (int)Math.Floor(y / cell);
            if (cells.TryGetValue(Key(ix, iy), out List<GwsSolidItem> list))
                foreach (var item in list) result.Add(item);
            return result;
        }

        static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
    }

    internal sealed class GwsFixture
    {
        public string FamilyName;
        public string TypeName;
        public FixtureKind Kind;
        public double DropMm;
        public XYZ Point;
        public double FloorZ;
        public string LotKey;
        public string LotName;
        public string LotNumber;
        public string SourceName;
        public string SourceKey;
        public long ElementId;
    }

    internal sealed class GwsShaft
    {
        public Element Element;
        public XYZ Point;
        public double FloorZ;
        public double SlabUndersideZ;
        public double RouteZ;
        public double RiseMm;
        public string LotKey;
        public string LotName;
        public string LotNumber;
        public string DisplayName;
    }

    internal sealed class GwsRouteCandidate
    {
        public GwsShaft Shaft;
        public GwsFixture Fixture;
        public RoutePlan Plan;
        public double RiseMm;
        public double HorizontalMm;
        public double DropMm;
        public double TotalMm;
    }

    internal sealed class GwsShaftResult
    {
        public GwsShaft Shaft;
        public List<GwsRouteCandidate> Reachable = new List<GwsRouteCandidate>();
        public GwsRouteCandidate DisplayRoute;
        public bool HasMatchingFixtures;
        public int MatchingFixtureCount;
    }

    internal sealed class GwsAnalysisResult
    {
        public List<GwsShaftResult> Shafts = new List<GwsShaftResult>();
        public List<GwsRouteCandidate> Assignments = new List<GwsRouteCandidate>();
        public List<GwsFixture> Unserved = new List<GwsFixture>();
        public List<ElementId> FailedShaftIds = new List<ElementId>();
        public List<string> Warnings = new List<string>();
        public int FloorCount, SlabCount, ObstacleCount, RoomCount, FixtureCount, CandidateCount, RouteCount;
    }

    internal sealed class GwsLengthAnalyzer
    {
        const double GeometryTolerance = 1e-5;

        readonly GwsLengthSettings settings;
        readonly Options geometryOptions = new Options
        {
            DetailLevel = ViewDetailLevel.Fine,
            ComputeReferences = false,
            IncludeNonVisibleObjects = false
        };

        internal GwsLengthAnalyzer(GwsLengthSettings settings) { this.settings = settings; }

        internal GwsAnalysisResult Run(Document hostDoc, IList<GwsModelSource> arSources,
            IList<GwsModelSource> krSources, IList<Element> shaftElements,
            IProgressSink progress, Func<bool> cancelRequested)
        {
            progress = progress ?? NullProgress.Instance;
            cancelRequested = cancelRequested ?? (() => false);
            var result = new GwsAnalysisResult();
            var floors = new GwsSolidIndex();
            var slabs = new GwsSolidIndex();

            progress.Phase("Чтение помещений АР…", arSources.Count);
            var roomIndex = new GwsRoomIndex();
            int progressCount = 0;
            foreach (var source in arSources)
            {
                CheckCancel(cancelRequested);
                roomIndex.AddSource(source);
                progress.Report(++progressCount);
            }

            progress.Phase("Поиск полов АР…", arSources.Count);
            progressCount = 0;
            foreach (var source in arSources)
            {
                CheckCancel(cancelRequested);
                foreach (GwsSolidItem item in CollectSolids(source, new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation }))
                {
                    floors.Add(item);
                    result.FloorCount++;
                }
                progress.Report(++progressCount);
            }

            progress.Phase("Поиск перекрытий КР…", krSources.Count);
            progressCount = 0;
            foreach (var source in krSources)
            {
                CheckCancel(cancelRequested);
                foreach (GwsSolidItem item in CollectSolids(source, new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation }))
                {
                    slabs.Add(item);
                    result.SlabCount++;
                }
                progress.Report(++progressCount);
            }

            if (result.FloorCount == 0)
                throw new InvalidOperationException("В выбранных моделях АР не найдены полы/перекрытия. Невозможно определить УЧП.");
            if (result.SlabCount == 0)
                throw new InvalidOperationException("В выбранных моделях КР не найдены плиты перекрытия. Невозможно определить отметку низа перекрытия.");

            progress.Phase("Чтение сантехнических приборов…", arSources.Count);
            progressCount = 0;
            var familyRules = settings.Families.Where(x => x.Enabled)
                .GroupBy(x => x.FamilyName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var fixtures = new List<GwsFixture>();
            foreach (var source in arSources)
            {
                CheckCancel(cancelRequested);
                foreach (Element element in new FilteredElementCollector(source.Doc)
                    .OfCategory(BuiltInCategory.OST_PlumbingFixtures).WhereElementIsNotElementType())
                {
                    CheckCancel(cancelRequested);
                    var instance = element as FamilyInstance;
                    if (instance == null) continue;
                    string family = instance.Symbol?.Family?.Name;
                    if (string.IsNullOrWhiteSpace(family) || !familyRules.TryGetValue(family, out GwsFamilyRule rule)) continue;
                    XYZ point = HostPoint(element, source);
                    if (point == null) { result.Warnings.Add("Не удалось определить точку сантехнического прибора: " + family); continue; }
                    double? floorZ = HighestFloorBelow(floors, point.X, point.Y,
                        point.Z + Mm(settings.FloorProbeAboveMm), point.Z - Mm(settings.FloorSearchDepthMm));
                    if (!floorZ.HasValue) { result.Warnings.Add("Не найден пол АР под прибором «" + family + "», ID " + element.Id.Value + "."); continue; }
                    var room = roomIndex.Find(new XYZ(point.X, point.Y, floorZ.Value + Mm(settings.RoomProbeMm)));
                    if (room == null)
                    {
                        result.Warnings.Add("Прибор «" + family + "», ID " + element.Id.Value + " не попал в помещение АР с параметрами лота.");
                        continue;
                    }
                    fixtures.Add(new GwsFixture
                    {
                        FamilyName = family,
                        TypeName = instance.Symbol?.Name ?? element.Name,
                        Kind = rule.Kind,
                        DropMm = rule.DropMm,
                        Point = point,
                        FloorZ = floorZ.Value,
                        LotKey = room.LotKey,
                        LotName = room.LotName,
                        LotNumber = room.LotNumber,
                        SourceName = source.DisplayName,
                        SourceKey = source.Key,
                        ElementId = element.Id.Value
                    });
                }
                progress.Report(++progressCount);
            }
            result.FixtureCount = fixtures.Count;
            result.RoomCount = fixtures.Select(x => x.LotKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();

            progress.Phase("Чтение конструктивных препятствий…", arSources.Count + krSources.Count);
            var obstacleSources = arSources.Concat(krSources).GroupBy(x => x.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
            var obstacles = new List<GwsObstacle>();
            progressCount = 0;
            foreach (var source in obstacleSources)
            {
                CheckCancel(cancelRequested);
                obstacles.AddRange(CollectObstacles(source));
                progress.Report(++progressCount);
            }
            result.ObstacleCount = obstacles.Count;

            progress.Phase("Определение шахт и помещений…", shaftElements.Count);
            foreach (Element element in shaftElements)
            {
                CheckCancel(cancelRequested);
                XYZ point = HostPoint(element, null);
                if (point == null) { result.Warnings.Add("Не удалось определить положение выбранной шахты, ID " + element.Id.Value + "."); continue; }
                double? floorZ = HighestFloorBelow(floors, point.X, point.Y,
                    point.Z + Mm(settings.FloorProbeAboveMm), point.Z - Mm(settings.FloorSearchDepthMm));
                if (!floorZ.HasValue)
                {
                    result.Warnings.Add("Не найден УЧП под шахтой «" + element.Name + "», ID " + element.Id.Value + ".");
                    continue;
                }
                var room = roomIndex.Find(new XYZ(point.X, point.Y, floorZ.Value + Mm(settings.RoomProbeMm)));
                if (room == null)
                {
                    result.Warnings.Add("Шахта «" + element.Name + "», ID " + element.Id.Value + " не находится в помещении АР с заполненными параметрами лота.");
                    continue;
                }
                double baseConnectionZ = floorZ.Value + Mm(settings.ShaftConnectionMm);
                double? underside = NearestSlabUndersideAbove(slabs, point.X, point.Y, baseConnectionZ, baseConnectionZ + Mm(settings.SlabSearchHeightMm));
                if (!underside.HasValue)
                {
                    result.Warnings.Add("Не найден низ перекрытия КР над шахтой «" + element.Name + "», ID " + element.Id.Value + ".");
                    continue;
                }
                double routeZ = underside.Value - Mm(settings.SlabClearanceMm);
                double rise = ToMm(routeZ - baseConnectionZ);
                if (rise <= 0)
                {
                    result.Warnings.Add("Недостаточная высота от точки подключения шахты до перекрытия: " + element.Name + ", ID " + element.Id.Value + ".");
                    continue;
                }
                result.Shafts.Add(new GwsShaft
                {
                    Element = element,
                    Point = point,
                    FloorZ = floorZ.Value,
                    SlabUndersideZ = underside.Value,
                    RouteZ = routeZ,
                    RiseMm = rise,
                    LotKey = room.LotKey,
                    LotName = room.LotName,
                    LotNumber = room.LotNumber,
                    DisplayName = element.Name + " (ID " + element.Id.Value + ")"
                }.ToResult());
            }

            if (result.Shafts.Count == 0)
                result.Warnings.Add("Ни одна выбранная шахта не прошла проверку помещения, УЧП и перекрытия КР.");

            // Only report fixtures in lots represented by the selected shafts.
            var selectedLots = new HashSet<string>(result.Shafts.Select(x => x.Shaft.LotKey), StringComparer.OrdinalIgnoreCase);
            fixtures = fixtures.Where(f => selectedLots.Contains(f.LotKey)).ToList();
            result.FixtureCount = fixtures.Count;
            result.RoomCount = fixtures.Select(f => f.LotKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int totalPairs = result.Shafts.Sum(s => fixtures.Count(f => string.Equals(f.LotKey, s.Shaft.LotKey, StringComparison.OrdinalIgnoreCase)));
            progress.Phase("Поиск маршрутов ГВС…", totalPairs);
            progressCount = 0;
            foreach (GwsShaftResult shaftResult in result.Shafts)
            {
                CheckCancel(cancelRequested);
                var shaft = shaftResult.Shaft;
                var lotFixtures = fixtures.Where(f => string.Equals(f.LotKey, shaft.LotKey, StringComparison.OrdinalIgnoreCase)).ToList();
                shaftResult.HasMatchingFixtures = lotFixtures.Count > 0;
                shaftResult.MatchingFixtureCount = lotFixtures.Count;
                if (lotFixtures.Count == 0) continue;

                var routeObstacles = obstacles
                    .Where(o => o.Bounds.MinZ <= shaft.RouteZ + GeometryTolerance && o.Bounds.MaxZ >= shaft.RouteZ - GeometryTolerance)
                    .Select(o => new RouteRect(ToMm(o.Bounds.MinX), ToMm(o.Bounds.MinY), ToMm(o.Bounds.MaxX), ToMm(o.Bounds.MaxY)))
                    .ToList();

                foreach (GwsFixture fixture in lotFixtures)
                {
                    CheckCancel(cancelRequested);
                    double dx = fixture.Point.X - shaft.Point.X;
                    double dy = fixture.Point.Y - shaft.Point.Y;
                    double radiusDistance = Math.Sqrt(dx * dx + dy * dy);
                    if (radiusDistance > Mm(settings.SearchRadiusMm) + GeometryTolerance)
                    {
                        progress.Report(++progressCount);
                        continue;
                    }
                    double drop = ToMm(shaft.RouteZ - (fixture.FloorZ + Mm(fixture.DropMm)));
                    double horizontalBudget = settings.MaxRouteLengthMm - shaft.RiseMm - drop;
                    if (drop < 0 || horizontalBudget <= 0)
                    {
                        progress.Report(++progressCount);
                        continue;
                    }
                    var start = new RoutePoint(ToMm(shaft.Point.X), ToMm(shaft.Point.Y));
                    var end = new RoutePoint(ToMm(fixture.Point.X), ToMm(fixture.Point.Y));
                    RoutePlan plan = GwsRoutePlanner.Find(start, end, routeObstacles,
                        settings.ObstacleClearanceMm, settings.GridStepMm, horizontalBudget);
                    if (plan.Success)
                    {
                        var candidate = new GwsRouteCandidate
                        {
                            Shaft = shaft,
                            Fixture = fixture,
                            Plan = plan,
                            RiseMm = shaft.RiseMm,
                            HorizontalMm = plan.LengthMm,
                            DropMm = drop,
                            TotalMm = shaft.RiseMm + plan.LengthMm + drop
                        };
                        if (candidate.TotalMm <= settings.MaxRouteLengthMm + 1e-6)
                            shaftResult.Reachable.Add(candidate);
                    }
                    progress.Report(++progressCount);
                }

                if (shaftResult.Reachable.Count > 0)
                    shaftResult.DisplayRoute = shaftResult.Reachable.OrderByDescending(x => x.TotalMm).First();
                else
                {
                    result.FailedShaftIds.Add(shaft.Element.Id);
                    result.Warnings.Add("От шахты «" + shaft.DisplayName + "» не найдено ни одного допустимого маршрута ГВС в лоте " + shaft.LotName + " №" + shaft.LotNumber + ".");
                }
            }

            foreach (GwsFixture fixture in fixtures)
            {
                var options = result.Shafts.SelectMany(x => x.Reachable)
                    .Where(x => x.Fixture.ElementId == fixture.ElementId &&
                                string.Equals(x.Fixture.SourceKey, fixture.SourceKey, StringComparison.Ordinal))
                    .OrderBy(x => x.TotalMm).ToList();
                if (options.Count > 0) result.Assignments.Add(options[0]);
                else result.Unserved.Add(fixture);
            }
            foreach (GwsShaftResult shaftResult in result.Shafts)
            {
                var assigned = result.Assignments.Where(x => x.Shaft.Element.Id == shaftResult.Shaft.Element.Id).ToList();
                if (assigned.Count > 0)
                    shaftResult.DisplayRoute = assigned.OrderByDescending(x => x.TotalMm).First();
            }

            result.RouteCount = result.Shafts.Sum(x => x.Reachable.Count);
            return result;
        }

        List<GwsSolidItem> CollectSolids(GwsModelSource source, IList<BuiltInCategory> categories)
        {
            var result = new List<GwsSolidItem>();
            var filter = new ElementMulticategoryFilter(categories);
            foreach (Element element in new FilteredElementCollector(source.Doc)
                .WherePasses(filter).WhereElementIsNotElementType())
            {
                BoundingBoxXYZ bb = null;
                try { bb = element.get_BoundingBox(null); } catch { }
                if (bb == null) continue;
                Box bounds = Box.FromBoundingBox(bb, source.ToHost);
                List<Solid> solids = GetSolids(element);
                if (solids.Count == 0) continue;
                result.Add(new GwsSolidItem { Element = element, Source = source, Bounds = bounds, Solids = solids });
            }
            return result;
        }

        List<GwsObstacle> CollectObstacles(GwsModelSource source)
        {
            var categories = new List<BuiltInCategory>();
            if (settings.UseWalls) categories.Add(BuiltInCategory.OST_Walls);
            if (settings.UseStructuralColumns) categories.Add(BuiltInCategory.OST_StructuralColumns);
            if (settings.UseColumns) categories.Add(BuiltInCategory.OST_Columns);
            if (settings.UseGenericModels) categories.Add(BuiltInCategory.OST_GenericModel);
            if (settings.UseSlabsAsObstacles)
            {
                categories.Add(BuiltInCategory.OST_Floors);
                categories.Add(BuiltInCategory.OST_StructuralFoundation);
            }
            if (categories.Count == 0) return new List<GwsObstacle>();
            var result = new List<GwsObstacle>();
            var filter = new ElementMulticategoryFilter(categories);
            foreach (Element element in new FilteredElementCollector(source.Doc)
                .WherePasses(filter).WhereElementIsNotElementType())
            {
                if (!IsConcreteObstacle(element)) continue;
                BoundingBoxXYZ bb = null;
                try { bb = element.get_BoundingBox(null); } catch { }
                if (bb == null) continue;
                Box bounds = Box.FromBoundingBox(bb, source.ToHost);
                if (bounds.MaxX - bounds.MinX < GeometryTolerance || bounds.MaxY - bounds.MinY < GeometryTolerance) continue;
                result.Add(new GwsObstacle { Bounds = bounds, Category = element.Category?.Name ?? "", Name = element.Name });
            }
            return result;
        }

        bool IsConcreteObstacle(Element element)
        {
            var keywords = (settings.ConcreteKeywords ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var materialNames = new List<string>();
            try
            {
                foreach (ElementId id in element.GetMaterialIds(false))
                    if (element.Document.GetElement(id) is Material material) materialNames.Add(material.Name ?? "");
            }
            catch { }
            if (materialNames.Count > 0)
                return materialNames.Any(name => keywords.Any(k => name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0));

            BuiltInCategory category = (BuiltInCategory)element.Category.Id.Value;
            if (category == BuiltInCategory.OST_StructuralColumns || category == BuiltInCategory.OST_Columns ||
                category == BuiltInCategory.OST_Floors || category == BuiltInCategory.OST_StructuralFoundation)
                return true;

            if (category == BuiltInCategory.OST_GenericModel)
            {
                string family = "";
                try { family = (element as FamilyInstance)?.Symbol?.Family?.Name ?? element.Name ?? ""; } catch { }
                return family.IndexOf("пилон", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       family.IndexOf("колон", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return false;
        }

        List<Solid> GetSolids(Element element)
        {
            var solids = new List<Solid>();
            try { Flatten(element.get_Geometry(geometryOptions), solids); } catch { }
            return solids;
        }

        static void Flatten(GeometryElement geometry, List<Solid> solids)
        {
            if (geometry == null) return;
            foreach (GeometryObject item in geometry)
            {
                if (item is Solid solid && solid.Faces.Size > 0 && solid.Volume > 1e-9) solids.Add(solid);
                else if (item is GeometryInstance instance) Flatten(instance.GetInstanceGeometry(), solids);
            }
        }

        static XYZ HostPoint(Element element, GwsModelSource source)
        {
            try
            {
                XYZ local = null;
                if (element.Location is LocationPoint lp) local = lp.Point;
                else if (element.Location is LocationCurve lc && lc.Curve != null) local = lc.Curve.Evaluate(0.5, true);
                if (local == null)
                {
                    BoundingBoxXYZ bb = element.get_BoundingBox(null);
                    if (bb == null) return null;
                    local = bb.Transform.OfPoint((bb.Min + bb.Max) * 0.5);
                }
                return source == null ? local : source.ToHost.OfPoint(local);
            }
            catch { return null; }
        }

        static double? HighestFloorBelow(GwsSolidIndex index, double x, double y, double fromZ, double toZ)
        {
            double? best = null;
            foreach (GwsSolidItem item in index.Query(x, y))
            {
                if (!item.Bounds.ContainsXY(x, y) || item.Bounds.MaxZ < toZ || item.Bounds.MinZ > fromZ) continue;
                foreach (var segment in SolidSegments(item, new XYZ(x, y, fromZ), new XYZ(x, y, toZ)))
                {
                    double high = Math.Max(segment.Item1.Z, segment.Item2.Z);
                    if (high <= fromZ + GeometryTolerance && high >= toZ - GeometryTolerance &&
                        (!best.HasValue || high > best.Value))
                        best = high;
                }
            }
            return best;
        }

        static double? NearestSlabUndersideAbove(GwsSolidIndex index, double x, double y, double fromZ, double toZ)
        {
            double? best = null;
            foreach (GwsSolidItem item in index.Query(x, y))
            {
                if (!item.Bounds.ContainsXY(x, y) || item.Bounds.MaxZ < fromZ || item.Bounds.MinZ > toZ) continue;
                foreach (var segment in SolidSegments(item, new XYZ(x, y, fromZ), new XYZ(x, y, toZ)))
                {
                    double low = Math.Min(segment.Item1.Z, segment.Item2.Z);
                    if (low >= fromZ - GeometryTolerance && low <= toZ + GeometryTolerance &&
                        (!best.HasValue || low < best.Value))
                        best = low;
                }
            }
            return best;
        }

        static List<Tuple<XYZ, XYZ>> SolidSegments(GwsSolidItem item, XYZ hostA, XYZ hostB)
        {
            var result = new List<Tuple<XYZ, XYZ>>();
            XYZ localA = item.Source.ToHost.Inverse.OfPoint(hostA);
            XYZ localB = item.Source.ToHost.Inverse.OfPoint(hostB);
            if (localA.DistanceTo(localB) < 1e-6) return result;
            Line line;
            try { line = Line.CreateBound(localA, localB); } catch { return result; }
            var options = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
            foreach (Solid solid in item.Solids)
            {
                SolidCurveIntersection intersection;
                try { intersection = solid.IntersectWithCurve(line, options); }
                catch { continue; }
                if (intersection == null) continue;
                for (int i = 0; i < intersection.SegmentCount; i++)
                {
                    Curve segment = intersection.GetCurveSegment(i);
                    result.Add(Tuple.Create(
                        item.Source.ToHost.OfPoint(segment.GetEndPoint(0)),
                        item.Source.ToHost.OfPoint(segment.GetEndPoint(1))));
                }
            }
            return result;
        }

        static double Mm(double value) => UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters);
        static double ToMm(double value) => UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.Millimeters);

        static void CheckCancel(Func<bool> cancel)
        {
            if (cancel()) throw new OperationCanceledException("Расчёт длины ГВС отменён пользователем.");
        }

        sealed class GwsObstacle
        {
            public Box Bounds;
            public string Category, Name;
        }
    }

    internal static class GwsShaftResultExtensions
    {
        internal static GwsShaftResult ToResult(this GwsShaft shaft) => new GwsShaftResult { Shaft = shaft };
    }
}