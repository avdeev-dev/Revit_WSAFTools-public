using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    internal sealed class MeasurementFloorResult
    {
        internal bool Success;
        internal XYZ Lower, Floor;
        internal string Summary = "", Detail = "";
        internal int Probes, Confirmed, Missing;
        internal long LinkId, FloorId;
    }

    // Read-only, synchronous Revit API work. All solids / elements / transforms
    // are scoped to one calculation. Nothing here changes the active view or
    // writes to either the host document or a linked AR document.
    internal static class MeasurementFloor
    {
        const int MaxProbes = 85, MaxFloorCandidates = 600, MaxGeometryObjects = 16000, MaxIntersections = 16000;
        const int MaxInsulation = 32, MaxLinkInstances = 128;
        const double LevelToleranceMm = 600, RayPadMm = 100, ContactToleranceMm = 0.1;
        static double Mm(double n) => UnitUtils.ConvertToInternalUnits(n, UnitTypeId.Millimeters);
        static double ToMm(double n) => UnitUtils.ConvertFromInternalUnits(n, UnitTypeId.Millimeters);
        static bool Finite(XYZ p) => p != null && MeasurementFloorPolicy.Finite(p.X) && MeasurementFloorPolicy.Finite(p.Y) && MeasurementFloorPolicy.Finite(p.Z);

        sealed class Budget
        {
            readonly Stopwatch elapsed = Stopwatch.StartNew();
            int objects, intersections, floorCandidates;
            internal void Check()
            {
                if (elapsed.ElapsedMilliseconds > 4500)
                    throw new InvalidOperationException("Превышено время измерения геометрии; уменьшите глубину поиска или выделите один элемент.");
            }
            internal void FloorCandidate()
            {
                Check(); if (++floorCandidates > MaxFloorCandidates)
                    throw new InvalidOperationException("Слишком много перекрытий рядом во всех связях; уточните связь или уменьшите глубину поиска.");
            }
            internal void Geometry()
            {
                Check(); if (++objects > MaxGeometryObjects) throw new InvalidOperationException("Слишком сложная геометрия для безопасного замера.");
            }
            internal void Intersection()
            {
                Check(); if (++intersections > MaxIntersections) throw new InvalidOperationException("Превышен предел геометрических пересечений.");
            }
        }

        sealed class Body
        {
            internal Element Element;
            internal Transform ToHost, ToLocal;
            internal Box Bounds;
            internal List<Solid> Solids;
            internal bool GeometryRead, GeometryComplete;
            internal double? Level;
            internal long LinkId;
            internal string WorksetName = "";
        }
        sealed class Probe
        {
            internal XYZ Point;
            internal MeasurementProbeDecision Decision;
            internal int CandidateCount;
        }

        // Used by both the UI and the calculation to avoid divergent name rules.
        internal static bool IsCandidateLink(RevitLinkInstance link, bool structural)
        {
            if (link == null || !link.IsValidObject) return false;
            var linked = link.GetLinkDocument();
            if (linked == null) return false;
            var typeName = link.Document.GetElement(link.GetTypeId())?.Name;
            return MeasurementLinkRolePolicy.Matches(structural, link.Name, linked.Title, typeName);
        }

        static List<RevitLinkInstance> FindSources(Document host, RevitLinkInstance explicitLink, bool structural, Budget budget)
        {
            if (explicitLink != null)
            {
                if (!explicitLink.IsValidObject || !explicitLink.Document.Equals(host) || explicitLink.GetLinkDocument() == null)
                    throw new InvalidOperationException("Выбранная связь выгружена или недоступна.");
                return new List<RevitLinkInstance> { explicitLink };
            }
            var sources = new List<RevitLinkInstance>();
            using (var collector = new FilteredElementCollector(host).OfClass(typeof(RevitLinkInstance)))
            {
                int visited = 0;
                foreach (var link in collector.Cast<RevitLinkInstance>())
                {
                    budget.Check();
                    if (++visited > MaxLinkInstances)
                        throw new InvalidOperationException("Более 128 экземпляров связей; выберите нужную связь вручную.");
                    if (IsCandidateLink(link, structural)) sources.Add(link);
                }
            }
            return sources.OrderBy(x => x.Id.Value).ToList();
        }

        internal static MeasurementFloorResult Calculate(Document host, View3D view, Element element,
            Transform elementToHost, XYZ pickedHost, RevitLinkInstance floorLink, string floorWorkset,
            bool includeInsulation, bool whole, double maxSearchMm, bool structural = false)
        {
            try
            {
                if (host == null || view == null || view.IsTemplate || !view.Document.Equals(host)) return Fail("Откройте 3D-вид исходной модели.");
                if (element == null || elementToHost == null || !Finite(pickedHost)) return Fail("Не удалось определить элемент и координаты щелчка.");
                if (!MeasurementFloorPolicy.Finite(maxSearchMm) || maxSearchMm < 100 || maxSearchMm > 30000)
                    return Fail("Глубина поиска должна быть от 100 до 30000 мм.");
                string discipline = structural ? "КР" : "АР";
                floorWorkset = floorWorkset ?? "";
                var budget = new Budget();
                var sources = FindSources(host, floorLink, structural, budget);
                if (sources.Count == 0)
                    return Fail("Не найдено загруженных связей " + discipline + " по наименованию. Выберите связь вручную.");
                var owner = ResolveOwner(element);
                if (owner == null || !owner.IsValidObject) return Fail("Не обнаружен элемент-хозяин изоляции.");
                var parts = new List<Body> { CreateBody(owner, elementToHost) };
                int insulationCount = 0;
                if (includeInsulation && element is InsulationLiningBase && !IsInsulationHost(owner))
                    return Fail("Категория хозяина выбранной изоляции не поддерживает подтверждённый замер с изоляцией.");
                if (includeInsulation && IsInsulationHost(owner))
                {
                    var ids = InsulationLiningBase.GetInsulationIds(owner.Document, owner.Id);
                    if (ids.Count > MaxInsulation) return Fail("Слишком много объектов изоляции; геометрия не подтверждена.");
                    if (element is InsulationLiningBase && !ids.Contains(element.Id))
                        return Fail("Выбранная изоляция не подтверждена среди объектов изоляции хозяина.");
                    foreach (var id in ids)
                    {
                        budget.Check();
                        var insulation = owner.Document.GetElement(id) as InsulationLiningBase;
                        if (insulation == null || insulation.HostElementId != owner.Id)
                            return Fail("Связь изоляции с элементом не подтверждена.");
                        parts.Add(CreateBody(insulation, elementToHost));
                        insulationCount++;
                    }
                }
                foreach (var part in parts)
                    if (!ReadGeometry(part, budget)) return Fail("Не удалось получить полное объёмное тело элемента" + (includeInsulation ? " или изоляции." : "."));
                var bounds = Combine(parts.Select(x => x.Bounds));
                var points = ProbePoints(owner, elementToHost, pickedHost, bounds, whole, out string sampleDescription);
                if (points.Count == 0) return Fail("Не найдены точки для геометрического замера.");

                double depth = Mm(maxSearchMm), levelTol = Mm(LevelToleranceMm), tol = Mm(ContactToleranceMm);
                var candidates = new List<Body>();
                int participating = 0;
                foreach (var source in sources)
                {
                    budget.Check();
                    var linked = source.GetLinkDocument();
                    if (linked == null) return Fail("Связь " + source.Name + " стала недоступна; повторите замер.");
                    if (floorWorkset.Length != 0 && !linked.IsWorkshared) continue;
                    var floorTransform = source.GetTotalTransform();
                    if (floorTransform == null) return Fail("Не удалось получить координаты связи " + source.Name + ".");
                    participating++;
                    candidates.AddRange(FindFloors(linked, floorTransform, source.Id.Value, floorWorkset, points, bounds, depth, budget));
                }
                if (participating == 0)
                    return Fail("Выбранный рабочий набор отсутствует в доступных моделях " + discipline + " без рабочих наборов.");

                var level = HostLevel(owner, elementToHost);
                var probes = new List<Probe>();
                foreach (var point in points)
                {
                    budget.Check();
                    var elementIntervals = new List<MeasurementVerticalInterval>();
                    bool uncertain = false;
                    foreach (var part in parts)
                    {
                        if (!Contains(part.Bounds, point, tol)) continue;
                        if (!Ray(part, point, budget, out var intervals)) { uncertain = true; break; }
                        elementIntervals.AddRange(intervals);
                    }
                    if (uncertain || elementIntervals.Count == 0)
                    {
                        probes.Add(new Probe { Point = point, Decision = new MeasurementProbeDecision {
                            Status = uncertain ? MeasurementProbeStatus.Uncertain : MeasurementProbeStatus.NoElement } });
                        continue;
                    }
                    double lower = elementIntervals.Min(x => x.Low);
                    double top = elementIntervals.Max(x => x.High);
                    int rayCandidates = 0;
                    var floorIntervals = new List<MeasurementFloorSegment>();
                    foreach (var floor in candidates)
                    {
                        budget.Check();
                        if (!Contains(floor.Bounds, point, tol) || floor.Bounds.MaxZ < lower - depth - tol || floor.Bounds.MinZ > top + tol) continue;
                        // A nominal MEP reference level can be the storey above
                        // this physical pipe. It is metadata for the report only:
                        // never skip an actual candidate below due to its level.
                        ++rayCandidates;
                        bool sameLevel = MeasurementFloorPolicy.SameReferenceLevel(level, floor.Level, levelTol);
                        if (!ReadGeometry(floor, budget) || !Ray(floor, point, budget, out var intervals)) { uncertain = true; break; }
                        floorIntervals.AddRange(intervals.Select(seg => new MeasurementFloorSegment(floor.Element.Id.Value, seg, sameLevel, floor.LinkId)));
                    }
                    probes.Add(new Probe { Point = point, CandidateCount = rayCandidates,
                        Decision = MeasurementFloorPolicy.Resolve(elementIntervals, floorIntervals, depth, tol, uncertain) });
                }
                return Finish(probes, whole, sampleDescription, insulationCount, includeInsulation,
                    sources, floorLink != null, floorWorkset, maxSearchMm, level, owner, structural, candidates);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return Fail("Геометрический замер не выполнен: " + ex.Message); }
        }

        static Element ResolveOwner(Element element)
        {
            if (!(element is InsulationLiningBase insulation)) return element;
            return element.Document.GetElement(insulation.HostElementId);
        }
        static bool IsInsulationHost(Element e)
        {
            long category = e.Category?.Id.Value ?? 0;
            return category == (long)BuiltInCategory.OST_PipeCurves || category == (long)BuiltInCategory.OST_FlexPipeCurves ||
                   category == (long)BuiltInCategory.OST_PipeFitting || category == (long)BuiltInCategory.OST_PipeAccessory ||
                   category == (long)BuiltInCategory.OST_DuctCurves || category == (long)BuiltInCategory.OST_FlexDuctCurves ||
                   category == (long)BuiltInCategory.OST_DuctFitting || category == (long)BuiltInCategory.OST_DuctAccessory;
        }
        static Body CreateBody(Element e, Transform transform)
        {
            var bb = e.get_BoundingBox(null);
            if (bb == null) throw new InvalidOperationException("Отсутствуют границы геометрии элемента " + e.Id.Value + ".");
            var b = Box.FromBoundingBox(bb, transform);
            if (!ValidBounds(b)) throw new InvalidOperationException("Некорректные границы геометрии элемента " + e.Id.Value + ".");
            return new Body { Element = e, ToHost = transform, ToLocal = transform.Inverse, Bounds = b };
        }
        static bool ValidBounds(Box b) => MeasurementFloorPolicy.Finite(b.MinX) && MeasurementFloorPolicy.Finite(b.MaxX) &&
            MeasurementFloorPolicy.Finite(b.MinY) && MeasurementFloorPolicy.Finite(b.MaxY) && MeasurementFloorPolicy.Finite(b.MinZ) &&
            MeasurementFloorPolicy.Finite(b.MaxZ) && b.MinX <= b.MaxX && b.MinY <= b.MaxY && b.MinZ <= b.MaxZ;
        static Box Combine(IEnumerable<Box> source)
        {
            var a = source.ToArray();
            return new Box { MinX = a.Min(x => x.MinX), MinY = a.Min(x => x.MinY), MinZ = a.Min(x => x.MinZ),
                MaxX = a.Max(x => x.MaxX), MaxY = a.Max(x => x.MaxY), MaxZ = a.Max(x => x.MaxZ) };
        }
        static bool Contains(Box b, XYZ p, double tol) => p.X >= b.MinX - tol && p.X <= b.MaxX + tol && p.Y >= b.MinY - tol && p.Y <= b.MaxY + tol;

        static bool ReadGeometry(Body body, Budget budget)
        {
            if (body.GeometryRead) return body.GeometryComplete;
            body.GeometryRead = true;
            var solids = new List<Solid>();
            bool complete = true;
            void Flatten(GeometryElement geometry, int depth)
            {
                if (geometry == null || depth > 12) { complete = false; return; }
                foreach (var g in geometry)
                {
                    budget.Geometry();
                    if (g is GeometryInstance instance) Flatten(instance.GetInstanceGeometry(), depth + 1);
                    else if (g is Solid solid && solid.Faces.Size > 0)
                    {
                        if (Math.Abs(solid.Volume) > 1e-9) solids.Add(solid);
                        else complete = false; // a surface alone cannot prove a volume interval
                    }
                    else if (g is Mesh mesh && mesh.NumTriangles > 0) complete = false;
                }
            }
            // GetInstanceGeometry yields nested geometry in owning document
            // coordinates; do not transform a Solid (reflection can fail). The
            // vertical line is transformed into its document instead.
            try
            {
                using (var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false, ComputeReferences = false })
                    Flatten(body.Element.get_Geometry(options), 0);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (System.InvalidOperationException) { throw; } // budget or bad state: never use partial data
            catch { complete = false; }
            body.Solids = solids;
            body.GeometryComplete = complete && solids.Count > 0;
            return body.GeometryComplete;
        }

        static bool Ray(Body body, XYZ p, Budget budget, out List<MeasurementVerticalInterval> intervals)
        {
            intervals = new List<MeasurementVerticalInterval>();
            double bottom = body.Bounds.MinZ - Mm(RayPadMm), top = body.Bounds.MaxZ + Mm(RayPadMm);
            XYZ a = body.ToLocal.OfPoint(new XYZ(p.X, p.Y, bottom)), b = body.ToLocal.OfPoint(new XYZ(p.X, p.Y, top));
            try
            {
                using (var line = Line.CreateBound(a, b))
                using (var options = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside })
                    foreach (var solid in body.Solids)
                    {
                        budget.Intersection();
                        using (var hit = solid.IntersectWithCurve(line, options))
                        {
                            if (hit == null) return false;
                            for (int i = 0; i < hit.SegmentCount; i++)
                            {
                                budget.Geometry();
                                using (var segment = hit.GetCurveSegment(i))
                                {
                                    var x = body.ToHost.OfPoint(segment.GetEndPoint(0)); var y = body.ToHost.OfPoint(segment.GetEndPoint(1));
                                    var interval = new MeasurementVerticalInterval(x.Z, y.Z);
                                    // A ray clipped by its own end is not a proven face.
                                    if (!Finite(x) || !Finite(y) || interval.Low <= bottom + Mm(0.1) || interval.High >= top - Mm(0.1)) return false;
                                    if (interval.Valid) intervals.Add(interval);
                                }
                            }
                        }
                    }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (System.InvalidOperationException) { throw; }
            catch { return false; }
            return true;
        }

        static double? HostLevel(Element e, Transform toHost)
        {
            // A level is a horizontal plane. If a link is tilted, a single
            // transformed elevation would be misleading; leave unconfirmed.
            if (Math.Abs(toHost.BasisZ.Z) < 0.999999) return null;
            try
            {
                var level = e.Document.GetElement(e.LevelId) as Level;
                if (level == null && e is MEPCurve mep) level = mep.ReferenceLevel;
                if (level == null) return null;
                double z = toHost.OfPoint(new XYZ(0, 0, level.ProjectElevation)).Z;
                return MeasurementFloorPolicy.Finite(z) ? (double?)z : null;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch { return null; }
        }

        static List<XYZ> ProbePoints(Element owner, Transform transform, XYZ pick, Box bounds, bool whole, out string description)
        {
            var raw = new List<XYZ>();
            var axis = (owner.Location as LocationCurve)?.Curve;
            if (!whole)
            {
                if (axis != null && axis.IsBound)
                {
                    // Along a linear MEP element the click means the station on
                    // the physical centreline (not an arbitrary tangent on a side).
                    var projected = axis.Project(transform.Inverse.OfPoint(pick));
                    if (projected == null) throw new InvalidOperationException("Не удалось спроецировать щелчок на ось элемента.");
                    double t = axis.ComputeNormalizedParameter(projected.Parameter);
                    if (!MeasurementFloorPolicy.Finite(t)) throw new InvalidOperationException("Не удалось подтвердить сечение по щелчку.");
                    raw.Add(transform.OfPoint(axis.Evaluate(Math.Max(0, Math.Min(1, t)), true)));
                    XYZ a = transform.OfPoint(axis.GetEndPoint(0)), b = transform.OfPoint(axis.GetEndPoint(1));
                    bool vertical = Math.Abs(a.Z - b.Z) > Mm(1) && Math.Abs(a.X - b.X) <= Mm(.01) && Math.Abs(a.Y - b.Y) <= Mm(.01);
                    description = vertical ? "Вертикальный участок: низ тела вдоль вертикали оси, не отметка щелчка" : "Сечение по оси элемента в месте щелчка";
                }
                else { raw.Add(pick); description = "Вертикаль в точке щелчка"; }
            }
            else if (axis != null && axis.IsBound)
            {
                double length = axis.Length;
                if (!MeasurementFloorPolicy.Finite(length) || length <= 0) throw new InvalidOperationException("Не удалось определить длину оси.");
                int steps = (int)Math.Min(80, Math.Max(2, Math.Ceiling(length / Mm(250))));
                for (int i = 0; i <= steps; i++) raw.Add(transform.OfPoint(axis.Evaluate((double)i / steps, true)));
                // Vertical risers have identical XY probes, deliberately deduped below.
                description = "Выборка вдоль оси, шаг около " + ToMm(length / steps).ToString("0", CultureInfo.GetCultureInfo("ru-RU")) + " мм (только вертикали оси, не непрерывный минимум)";
            }
            else
            {
                // A finite 7x7 interior grid plus actual clicked XY is an
                // exploratory sample only. Empty rays are not element hits.
                for (int x = 0; x < 7; x++) for (int y = 0; y < 7; y++)
                    raw.Add(new XYZ(bounds.MinX + (x + .5) / 7 * (bounds.MaxX - bounds.MinX),
                        bounds.MinY + (y + .5) / 7 * (bounds.MaxY - bounds.MinY), pick.Z));
                raw.Add(pick); description = "Выборка вертикалей по габариту 7×7 и точке щелчка (не непрерывный минимум)";
            }
            var result = new List<XYZ>();
            foreach (var p in raw)
            {
                if (!Finite(p)) throw new InvalidOperationException("Некорректные координаты точки замера.");
                if (!result.Any(q => Math.Abs(q.X - p.X) <= Mm(.01) && Math.Abs(q.Y - p.Y) <= Mm(.01))) result.Add(p);
            }
            if (result.Count > MaxProbes) throw new InvalidOperationException("Превышен предел точек замера.");
            return result;
        }

        static List<Body> FindFloors(Document arch, Transform toHost, long linkId, string workset, List<XYZ> points, Box elementBounds,
            double depth, Budget budget)
        {
            // Local broad phase: inverse-transform all eight corners of the
            // host-space prism. AABB is only an exclusion filter, never a face.
            double pad = Mm(2);
            var inverse = toHost.Inverse;
            var local = new List<XYZ>();
            foreach (double x in new[] { points.Min(p => p.X) - pad, points.Max(p => p.X) + pad })
            foreach (double y in new[] { points.Min(p => p.Y) - pad, points.Max(p => p.Y) + pad })
            foreach (double z in new[] { elementBounds.MinZ - depth - pad, elementBounds.MaxZ + pad })
                local.Add(inverse.OfPoint(new XYZ(x, y, z)));
            using (var outline = new Outline(new XYZ(local.Min(p => p.X), local.Min(p => p.Y), local.Min(p => p.Z)),
                new XYZ(local.Max(p => p.X), local.Max(p => p.Y), local.Max(p => p.Z))))
            using (var filter = new BoundingBoxIntersectsFilter(outline))
            using (var collector = new FilteredElementCollector(arch).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType().WherePasses(filter))
            {
                var found = new List<Body>();
                foreach (var e in collector)
                {
                    budget.FloorCandidate();
                    string worksetName = arch.IsWorkshared ? arch.GetWorksetTable().GetWorkset(e.WorksetId)?.Name : "";
                    if (workset.Length > 0)
                    {
                        if (worksetName == null) throw new InvalidOperationException("Рабочий набор перекрытия не подтверждён.");
                        if (!string.Equals(worksetName, workset, StringComparison.Ordinal)) continue;
                    }
                    var item = CreateBody(e, toHost);
                    item.Level = HostLevel(e, toHost);
                    item.LinkId = linkId;
                    item.WorksetName = worksetName ?? "";
                    found.Add(item);
                }
                return found;
            }
        }

        static MeasurementFloorResult Finish(List<Probe> probes, bool whole, string description, int insulationCount,
            bool includeInsulation, List<RevitLinkInstance> sources, bool manual, string workset, double depthMm, double? referenceLevel, Element owner,
            bool structural, List<Body> candidates)
        {
            var confirmed = probes.Where(x => x.Decision.Status == MeasurementProbeStatus.Confirmed || x.Decision.Status == MeasurementProbeStatus.Contact)
                .OrderBy(x => x.Decision.Lower - x.Decision.Floor).ThenBy(x => x.Decision.LinkId).ThenBy(x => x.Decision.FloorId).ToList();
            int penetration = probes.Count(x => x.Decision.Status == MeasurementProbeStatus.Penetration);
            int missing = probes.Count(x => x.Decision.Status == MeasurementProbeStatus.NoFloor || x.Decision.Status == MeasurementProbeStatus.Uncertain);
            int empty = probes.Count(x => x.Decision.Status == MeasurementProbeStatus.NoElement);
            string discipline = structural ? "КР" : "АР";
            string surface = structural ? "плиты КР" : "пола АР";
            string detail = description + ". " + discipline + ": " +
                (manual ? sources[0].Name + ", экземпляр " + sources[0].Id.Value : "авто, загруженных подходящих экземпляров: " + sources.Count) +
                (workset.Length == 0 ? ", все рабочие наборы" : ", набор «" + workset + "»") + ". Поиск вниз: " + depthMm.ToString("0") + " мм." +
                (includeInsulation ? " Учтено объектов изоляции: " + insulationCount + "." : " Без изоляции.");
            if (!structural && workset.Length == 0) detail += " Верх фактической поверхности перекрытия; чистый пол отдельно не подтверждён.";
            detail += " Измеряемый элемент: " + owner.Document.Title + ", ID " + owner.Id.Value + "."
                + " Отметка уровня привязки в координатах основной модели: " + FormatElevation(referenceLevel) + "."
                + " Перекрытий в области поиска: " + candidates.Count + ".";
            if (whole) detail += " Проб: " + probes.Count + ", подтверждено: " + confirmed.Count + ", без пола/достоверной геометрии: " + missing + ", вне тела: " + empty + ".";
            if (penetration > 0)
            {
                var hit = probes.First(p => p.Decision.Status == MeasurementProbeStatus.Penetration);
                detail += ProbeEvidence(hit) + SourceEvidence(hit, sources, candidates, referenceLevel);
                return Fail("Вертикальная проба пересекает элемент и перекрытие " + discipline + (whole ? " (проб: " + penetration + ")" : "") + ".", detail + " Положительный просвет не подтверждён.", probes.Count, confirmed.Count, missing);
            }
            if (confirmed.Count == 0)
            {
                var noFloor = probes.FirstOrDefault(p => p.Decision.Status == MeasurementProbeStatus.NoFloor);
                if (noFloor != null) detail += ProbeEvidence(noFloor);
                string reason = probes.All(p => p.Decision.Status == MeasurementProbeStatus.NoElement) ? "Вертикаль не пересекает объёмное тело элемента; выберите другую точку." :
                    probes.Any(p => p.Decision.Status == MeasurementProbeStatus.Uncertain) ? "Полная геометрия не подтверждена; число не выдано." :
                    "Под элементом в заданной глубине не найден фактический верх " + surface + " (возможное отверстие).";
                return Fail(reason, detail, probes.Count, 0, missing);
            }
            var best = confirmed[0];
            double height = best.Decision.Status == MeasurementProbeStatus.Contact ? 0 : ToMm(best.Decision.Lower - best.Decision.Floor);
            bool partial = whole && (missing > 0 || (description.StartsWith("Выборка вдоль оси", StringComparison.Ordinal) && empty > 0));
            string title = (whole ? (partial ? "Частичный минимум подтверждённых проб: " : "Минимум выборки: ") : "Высота от " + surface + ": ") + height.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " мм";
            detail += ProbeEvidence(best) + SourceEvidence(best, sources, candidates, referenceLevel);
            if (whole && confirmed.Select(x => x.Decision.LinkId).Distinct().Count() > 1)
                detail += " Подтверждённые пробы относятся к нескольким экземплярам; указан источник минимального значения.";
            if (whole && confirmed.Any(x => !x.Decision.SameLevel))
                detail += " Не все подтверждённые пробы относятся к уровню привязки; минимальное значение найдено по фактическим поверхностям.";
            if (best.Decision.Status == MeasurementProbeStatus.Contact) detail += " Контакт с перекрытием (допуск 0,1 мм).";
            if (partial) detail += " Не все требуемые вертикали подтверждены; общий минимум не установлен.";
            return new MeasurementFloorResult { Success = true, Lower = new XYZ(best.Point.X, best.Point.Y, best.Decision.Lower),
                Floor = new XYZ(best.Point.X, best.Point.Y, best.Decision.Floor), Summary = title, Detail = detail,
                Probes = probes.Count, Confirmed = confirmed.Count, Missing = missing, LinkId = best.Decision.LinkId, FloorId = best.Decision.FloorId };
        }
        static string FormatElevation(double? value) => value.HasValue && MeasurementFloorPolicy.Finite(value.Value)
            ? ToMm(value.Value).ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " мм" : "не определена";

        static string ProbeEvidence(Probe probe)
        {
            var decision = probe.Decision;
            return " Отметка фактического низа элемента (внутренний ноль основной модели): " + FormatElevation(decision.Lower)
                + ". Кандидатов на вертикали: " + probe.CandidateCount + ", пересечённых перекрытий: " + decision.IntersectedFloorCount
                + ", пригодных поверхностей ниже: " + decision.EligibleFloorCount + ".";
        }

        static string SourceEvidence(Probe probe, List<RevitLinkInstance> sources, List<Body> candidates, double? referenceLevel)
        {
            var decision = probe.Decision;
            // ElementId is document-local; never identify a result by floor ID alone.
            var source = sources.Single(x => x.Id.Value == decision.LinkId);
            var body = candidates.Single(x => x.LinkId == decision.LinkId && x.Element.Id.Value == decision.FloorId);
            string detail = " Источник: " + source.Name + ", экземпляр " + source.Id.Value +
                ", перекрытие ID " + decision.FloorId + (body.WorksetName.Length == 0 ? "." : ", рабочий набор «" + body.WorksetName + "».")
                + " Отметка фактического верха перекрытия: " + FormatElevation(decision.Floor)
                + "; уровень его привязки: " + FormatElevation(body.Level) + ".";
            switch (MeasurementFloorPolicy.ReferenceRelation(referenceLevel, decision.Lower, body.Level, Mm(LevelToleranceMm), Mm(ContactToleranceMm)))
            {
                case MeasurementReferenceRelation.ReferenceAboveElement:
                    return detail + " Уровень привязки элемента расположен выше его низа: не ограничивает поиск фактического пола ниже.";
                case MeasurementReferenceRelation.DifferentLevel:
                    return detail + (decision.SameLevelEligibleFloorCount == 0
                        ? " Внимание: поверхность уровня привязки не найдена. Результат до ближайшей фактической поверхности другого уровня, возможен проём или перепад; этаж не подтверждён."
                        : " Внимание: ближайшая фактическая поверхность относится к другому уровню привязки перекрытия; проверьте отметку и этаж.");
                case MeasurementReferenceRelation.UnknownElementLevel:
                case MeasurementReferenceRelation.UnknownFloorLevel:
                    return detail + " Уровни привязки не подтверждены: расстояние до фактической поверхности, этаж не определяется по уровню.";
                default:
                    return detail;
            }
        }

        static MeasurementFloorResult Fail(string summary, string detail = "", int probes = 0, int confirmed = 0, int missing = 0)
            => new MeasurementFloorResult { Summary = summary, Detail = detail, Probes = probes, Confirmed = confirmed, Missing = missing };
    }
}
