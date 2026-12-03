using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Одна точка замера (координаты — в системе текущей модели, футы).</summary>
    public class SamplePoint
    {
        public double X, Y;
        public double BottomZ;     // низ инженерного элемента
        public double FloorZ;      // верх пола под ним
        public double RequiredFt;  // требуемая высота в чистоте для этой точки
        public double Clear => BottomZ - FloorZ;
        public double Deficit => RequiredFt - Clear;
        public bool IsViolation => Clear < RequiredFt;

        public string Source, Category, Discipline;
        public long ElementId;

        public string RoomKey;     // null — вне помещений
        public string RoomNumber, RoomName;
        public string RoomType = RoomReader.Outside;
    }

    /// <summary>Точка замера вдоль конкретного элемента (для закраски участков).</summary>
    public class SampleHit
    {
        public int Index;
        public double T;            // нормированный параметр на оси элемента
        public double X, Y;
        public double Lo, Hi;       // низ и верх элемента по вертикали в этой точке
        public SamplePoint Sp;      // null — точка не проверялась
        public bool Viol => Sp != null && Sp.IsViolation;
    }

    /// <summary>Элемент, у которого есть хотя бы одна точка с нарушением.</summary>
    public class ViolatingElement
    {
        internal SolidItem Item;
        public Curve Curve;         // ось в координатах текущей модели (null — семейство)
        public int N;               // число участков вдоль оси
        public List<SampleHit> Hits;
        public DisciplineColor Discipline;
        public string Source, Category;
        public long ElementId;
        public SamplePoint Worst;   // точка с наибольшим дефицитом
        public double ViolLengthFt; // длина нарушающих участков (для линейных)
    }

    public class AnalysisResult
    {
        public int FloorCount, MepCount, NoFloorCount, SkippedByRoomType;
        public double LevelZ;
        public bool UsedRooms;
        public List<RoomInfo> Rooms = new List<RoomInfo>();
        public List<SamplePoint> Samples = new List<SamplePoint>();   // только проверенные точки
        public List<SamplePoint> Violations = new List<SamplePoint>();
        public List<ViolatingElement> Elements = new List<ViolatingElement>();
    }

    internal class SampleSet
    {
        public Curve Curve;
        public int N;
        public List<XYZ> Pts = new List<XYZ>();
        public List<double> Ts = new List<double>();
    }

    internal class SolidItem
    {
        public Element Element;
        public ModelSource Src;
        public List<Solid> Solids;
        public Transform ToHost, ToLocal;
        public Box B;
    }

    /// <summary>Область анализа по активному плану: подрезка (XY) + секущий диапазон (Z).</summary>
    internal class Region
    {
        public Box B = new Box { MinX = -1e12, MinY = -1e12, MaxX = 1e12, MaxY = 1e12 };
        public double LevelZ;
        public double MinZ { get => B.MinZ; set => B.MinZ = value; }
        public double MaxZ { get => B.MaxZ; set => B.MaxZ = value; }

        public bool ContainsXY(double x, double y) => B.ContainsXY(x, y);
        public bool IntersectsXY(Box o) => !(o.MaxX < B.MinX || o.MinX > B.MaxX || o.MaxY < B.MinY || o.MinY > B.MaxY);

        public static Region FromView(Document doc, ViewPlan view)
        {
            var r = new Region();
            if (view.CropBoxActive)
            {
                BoundingBoxXYZ cb = view.CropBox;
                var b = Box.FromBoundingBox(cb, Transform.Identity);
                r.B.MinX = b.MinX; r.B.MaxX = b.MaxX; r.B.MinY = b.MinY; r.B.MaxY = b.MaxY;
            }

            r.LevelZ = view.GenLevel?.ProjectElevation ?? 0;
            r.MinZ = r.LevelZ - U.Mm(1500);
            r.MaxZ = r.LevelZ + U.Mm(8000);
            try
            {
                PlanViewRange vr = view.GetViewRange();
                double? top = PlaneZ(doc, vr, PlanViewPlane.TopClipPlane);
                double? bottom = PlaneZ(doc, vr, PlanViewPlane.ViewDepthPlane);
                if (top.HasValue && top.Value > r.LevelZ) r.MaxZ = top.Value;
                if (bottom.HasValue && bottom.Value < r.LevelZ) r.MinZ = bottom.Value;
            }
            catch { /* значения по умолчанию */ }
            return r;
        }

        static double? PlaneZ(Document doc, PlanViewRange vr, PlanViewPlane p)
        {
            ElementId id = vr.GetLevelId(p);
            if (id != null && doc.GetElement(id) is Level l) return l.ProjectElevation + vr.GetOffset(p);
            return null;
        }
    }

    /// <summary>Пересечение отрезка (в координатах текущей модели) с телами элемента.</summary>
    internal static class SolidRay
    {
        static readonly SolidCurveIntersectionOptions Opt = new SolidCurveIntersectionOptions
        {
            ResultType = SolidCurveIntersectionMode.CurveSegmentsInside
        };

        public static List<(XYZ a, XYZ b)> Segments(SolidItem it, XYZ hostA, XYZ hostB)
        {
            var result = new List<(XYZ a, XYZ b)>();
            XYZ a = it.ToLocal.OfPoint(hostA), b = it.ToLocal.OfPoint(hostB);
            if (a.DistanceTo(b) < 1e-3) return result;
            Line ln = Line.CreateBound(a, b);

            foreach (Solid s in it.Solids)
            {
                SolidCurveIntersection sci;
                try { sci = s.IntersectWithCurve(ln, Opt); }
                catch { continue; }
                if (sci == null) continue;
                for (int i = 0; i < sci.SegmentCount; i++)
                {
                    Curve seg = sci.GetCurveSegment(i);
                    result.Add((it.ToHost.OfPoint(seg.GetEndPoint(0)), it.ToHost.OfPoint(seg.GetEndPoint(1))));
                }
            }
            return result;
        }
    }

    public class ClearHeightAnalyzer
    {
        readonly CheckSettings _s;
        readonly Options _opt = new Options
        {
            DetailLevel = ViewDetailLevel.Fine,
            ComputeReferences = false,
            IncludeNonVisibleObjects = false
        };
        public ClearHeightAnalyzer(CheckSettings s) { _s = s; }

        public AnalysisResult Run(Document hostDoc, ViewPlan view,
                                  IList<ModelSource> floorSources, IList<ModelSource> mepSources,
                                  ModelSource roomSource, IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            var res = new AnalysisResult();
            Region region = Region.FromView(hostDoc, view);
            res.LevelZ = region.LevelZ;

            double searchDepth = U.Mm(_s.MaxSearchDepthMm);
            double step = U.Mm(Math.Max(50, _s.SampleStepMm));
            double maxSlope = _s.MaxSlopeDeg * Math.PI / 180.0;
            double defaultReq = U.Mm(_s.MinClearHeightMm);
            double roomProbe = U.Mm(300); // точка проверки «в помещении» — на 300 мм выше пола

            // 1. Помещения
            RoomIndex rooms = null;
            if (_s.UseRooms && roomSource != null)
            {
                pr.Phase("Чтение помещений…", 1);
                res.Rooms = RoomReader.Read(roomSource, _s.RoomParam)
                    .Where(r => region.IntersectsXY(r.B)).ToList();
                rooms = new RoomIndex(res.Rooms);
                res.UsedRooms = true;
                pr.Report(1);
            }

            // 2. Полы
            var floorEls = floorSources
                .SelectMany(src => Collect(src.Doc, _s.FloorCategories).Select(e => (src, e))).ToList();
            pr.Phase("Чтение перекрытий…", floorEls.Count);
            var floors = new Grid2D<SolidItem>(U.Mm(5000));
            int n = 0;
            foreach (var (src, e) in floorEls)
            {
                pr.Report(++n);
                var it = MakeItem(e, src, region, region.MinZ - searchDepth, region.MaxZ);
                if (it == null) continue;
                floors.Add(it, it.B);
                res.FloorCount++;
            }
            if (res.FloorCount == 0) return res;

            // 3. Инженерные элементы
            var disc = new Dictionary<ModelSource, DisciplineColor>();
            foreach (var src in mepSources) disc[src] = _s.ResolveDiscipline(src);

            var mepEls = mepSources
                .SelectMany(src => Collect(src.Doc, _s.MepCategories).Select(e => (src, e))).ToList();
            pr.Phase("Анализ инженерных систем…", mepEls.Count);
            n = 0;
            foreach (var (src, e) in mepEls)
            {
                pr.Report(++n);
                var it = MakeItem(e, src, region, region.MinZ, region.MaxZ);
                if (it == null) continue;

                SampleSet ss = BuildSamples(it, step, maxSlope);
                if (ss == null || ss.Pts.Count == 0) continue;
                res.MepCount++;

                string cat = e.Category?.Name ?? "";
                DisciplineColor dc = disc[src];
                var hits = new List<SampleHit>(ss.Pts.Count);
                bool anyViolation = false;

                for (int k = 0; k < ss.Pts.Count; k++)
                {
                    XYZ p = ss.Pts[k];
                    var hit = new SampleHit { Index = k, T = ss.Ts[k], X = p.X, Y = p.Y };
                    hits.Add(hit);
                    if (!region.ContainsXY(p.X, p.Y)) continue;

                    var ext = VerticalExtent(it, p.X, p.Y);
                    if (ext == null) continue;
                    hit.Lo = ext.Value.lo;
                    hit.Hi = ext.Value.hi;
                    double b = hit.Lo;
                    if (b < region.MinZ || b > region.MaxZ) continue;

                    double? floor = HighestFloorBelow(floors, p.X, p.Y, b, b - searchDepth);
                    if (floor == null) { res.NoFloorCount++; continue; }

                    var sp = new SamplePoint
                    {
                        X = p.X, Y = p.Y, BottomZ = b, FloorZ = floor.Value, RequiredFt = defaultReq,
                        Source = src.Doc.Title, Category = cat, ElementId = e.Id.Value, Discipline = dc.Name
                    };

                    if (rooms != null && !ApplyRoomRule(sp, rooms.Find(p.X, p.Y, floor.Value + roomProbe)))
                    {
                        res.SkippedByRoomType++;
                        continue;
                    }

                    hit.Sp = sp;
                    res.Samples.Add(sp);
                    if (sp.IsViolation)
                    {
                        res.Violations.Add(sp);
                        anyViolation = true;
                    }
                }

                if (anyViolation)
                {
                    var viol = hits.Where(h => h.Viol).ToList();
                    res.Elements.Add(new ViolatingElement
                    {
                        Item = it, Curve = ss.Curve, N = ss.N, Hits = hits, Discipline = dc,
                        Source = src.Doc.Title, Category = cat, ElementId = e.Id.Value,
                        Worst = viol.OrderByDescending(h => h.Sp.Deficit).First().Sp,
                        ViolLengthFt = ss.Curve != null ? ss.Curve.Length * viol.Count / ss.N : 0
                    });
                }
            }
            return res;
        }

        /// <summary>Назначает требуемую высоту по типу помещения. false — точку не проверять.</summary>
        bool ApplyRoomRule(SamplePoint sp, RoomInfo room)
        {
            if (room == null) return _s.CheckOutsideRooms; // общая минимальная высота

            sp.RoomKey = room.UniqueKey;
            sp.RoomNumber = room.Number;
            sp.RoomName = room.Name;
            sp.RoomType = room.TypeKey;

            if (_s.RoomRules.TryGetValue(room.TypeKey, out RoomRule rule))
            {
                if (!rule.Check) return false;
                sp.RequiredFt = U.Mm(rule.MinMm);
            }
            return true;
        }

        // ---------------------------------------------------------------------------------

        static IList<Element> Collect(Document d, IList<BuiltInCategory> cats)
        {
            if (cats == null || cats.Count == 0) return new List<Element>();
            return new FilteredElementCollector(d)
                .WherePasses(new ElementMulticategoryFilter(cats))
                .WhereElementIsNotElementType()
                .ToElements();
        }

        SolidItem MakeItem(Element e, ModelSource src, Region region, double zMin, double zMax)
        {
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            if (bb == null) return null;

            Box b = Box.FromBoundingBox(bb, src.Transform);
            if (!region.IntersectsXY(b) || b.MaxZ < zMin || b.MinZ > zMax) return null;

            var it = new SolidItem
            {
                Element = e, Src = src, B = b,
                ToHost = src.Transform, ToLocal = src.Transform.Inverse,
                Solids = GetSolids(e)
            };
            return it.Solids.Count > 0 ? it : null;
        }

        List<Solid> GetSolids(Element e)
        {
            var list = new List<Solid>();
            try { Flatten(e.get_Geometry(_opt), list); } catch { }
            return list;
        }

        static void Flatten(GeometryElement ge, List<Solid> acc)
        {
            if (ge == null) return;
            foreach (GeometryObject go in ge)
            {
                if (go is Solid s && s.Faces.Size > 0 && s.Volume > 1e-9) acc.Add(s);
                else if (go is GeometryInstance gi) Flatten(gi.GetInstanceGeometry(), acc);
            }
        }

        /// <summary>Точки XY вдоль оси (линейные элементы) или сеткой по габариту (семейства).</summary>
        static SampleSet BuildSamples(SolidItem it, double step, double maxSlope)
        {
            Element e = it.Element;
            Element curveOwner = e;
            if (e is InsulationLiningBase ins)
                curveOwner = it.Src.Doc.GetElement(ins.HostElementId) ?? e;

            var ss = new SampleSet();
            if (curveOwner.Location is LocationCurve lc && lc.Curve != null)
            {
                Curve c = lc.Curve.CreateTransformed(it.ToHost);
                XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                double dxy = Math.Sqrt((p1.X - p0.X) * (p1.X - p0.X) + (p1.Y - p0.Y) * (p1.Y - p0.Y));
                double dz = Math.Abs(p1.Z - p0.Z);
                if (dxy < 1e-6 || Math.Atan2(dz, dxy) > maxSlope) return null; // стояк

                ss.Curve = c;
                ss.N = Math.Max(1, (int)Math.Ceiling(c.Length / step));
                for (int i = 0; i < ss.N; i++)
                {
                    double t = (i + 0.5) / ss.N;
                    ss.Ts.Add(t);
                    ss.Pts.Add(c.Evaluate(t, true));
                }
                return ss;
            }

            Box b = it.B;
            double w = b.MaxX - b.MinX, h = b.MaxY - b.MinY, st = step;
            while ((w / st + 1) * (h / st + 1) > 400) st *= 1.5;
            for (double x = b.MinX + Math.Min(st, w) / 2; x <= b.MaxX; x += st)
                for (double y = b.MinY + Math.Min(st, h) / 2; y <= b.MaxY; y += st)
                {
                    ss.Pts.Add(new XYZ(x, y, 0));
                    ss.Ts.Add(0);
                }
            ss.N = ss.Pts.Count;
            return ss;
        }

        List<(double lo, double hi)> Intersect(SolidItem it, double x, double y, double zTop, double zBottom)
        {
            var result = new List<(double lo, double hi)>();
            foreach (var (a, b) in SolidRay.Segments(it, new XYZ(x, y, zTop), new XYZ(x, y, zBottom)))
                result.Add((Math.Min(a.Z, b.Z), Math.Max(a.Z, b.Z)));
            return result;
        }

        (double lo, double hi)? VerticalExtent(SolidItem it, double x, double y)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var seg in Intersect(it, x, y, it.B.MaxZ + 0.1, it.B.MinZ - 0.1))
            {
                lo = Math.Min(lo, seg.lo);
                hi = Math.Max(hi, seg.hi);
            }
            return lo <= hi ? (lo, hi) : ((double, double)?)null;
        }

        double? HighestFloorBelow(Grid2D<SolidItem> grid, double x, double y, double fromZ, double toZ)
        {
            double? best = null;
            foreach (SolidItem f in grid.Query(x, y))
            {
                if (!f.B.ContainsXY(x, y)) continue;
                if (f.B.MaxZ < toZ || f.B.MinZ > fromZ) continue;
                foreach (var seg in Intersect(f, x, y, fromZ, toZ))
                    if (best == null || seg.hi > best) best = seg.hi;
            }
            return best;
        }
    }
}
