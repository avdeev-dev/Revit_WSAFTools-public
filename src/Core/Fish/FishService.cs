using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace VKiPT.Utilities
{
    /// <summary>Помещение из связи АР — в координатах основной модели.</summary>
    internal class FishRoom
    {
        public string Link, Floor, Name;
        public double Z;                 // отметка уровня помещения (внутренние координаты основной модели)
        public double Elev;              // отметка уровня в связи относительно базовой точки проекта (для подписи)
        public double U0, U1, V0, V1;    // габарит в плане: U — ось развёртки схемы, V — поперёк
        public double Uc => (U0 + U1) / 2;
        public bool Under;
        public int Group = -1;           // корпус (0..), подземная часть — отдельно
    }

    /// <summary>Этаж (по имени уровня) — для списка выбора.</summary>
    internal class FishFloor
    {
        public string Name;
        public double Z, Elev;
        public bool Under;
        public SortedDictionary<string, int> Names = new SortedDictionary<string, int>(NaturalComparer.Instance);
    }

    internal class FishOptions
    {
        public string Symbol = "SMNX_DC_ВК_т_Помещение";   // «Семейство : Тип» или только семейство
        public int Scale = 100;
        public double FloorMm = 4000;        // высота этажа на схеме
        public double BoxHMm = 2500;         // высота кубика помещения
        public double BoxMinWMm = 1500, BoxMaxWMm = 3000;   // ширина кубика — по помещению, но в этих пределах
        public double BoxGapMm = 300;        // зазор между кубиками
        public int Axis;                     // 0 — по X модели, 1 — по Y
        public int Groups;                   // 0 — корпуса по расположению, 1 — каждая связь отдельно
        public double ClusterMm = 3000;      // помещения ближе этого — один корпус
        public double ArchMm = 3000;         // разрыв на этаже больше этого — проём (арка)
        public double BuildGapMm = 6000;     // зазор между корпусами на схеме, если они накладываются
        public bool PerGroup;                // помещение — в каждом корпусе (иначе один раз на этаж)
        public string LineStyle = "";
        public string Keywords = "санузел;с/у;ванн;душ;туалет;уборн;wc;кухн;пуи;уборочн;мусор;итп;тепловой пункт;насосн;водомер;водомерн;мойк;кафе;пищеблок;прачечн;бассейн";
        public HashSet<string> Checked = new HashSet<string>(), Unchecked = new HashSet<string>();
        public HashSet<string> Links = new HashSet<string>();

        static string Ini => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "fish.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Key(string floor, string name) => floor + "\u001F" + name;

        public static FishOptions Load()
        {
            var o = new FishOptions();
            try
            {
                if (!File.Exists(Ini)) return o;
                foreach (var line in File.ReadAllLines(Ini))
                {
                    int i = line.IndexOf('='); if (i <= 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    double D(double def) => double.TryParse(v, NumberStyles.Float, Inv, out var d) ? d : def;
                    switch (k)
                    {
                        case "Symbol": o.Symbol = v; break;
                        case "Scale": o.Scale = (int)D(o.Scale); break;
                        case "FloorMm": o.FloorMm = D(o.FloorMm); break;
                        case "BoxHMm": o.BoxHMm = D(o.BoxHMm); break;
                        case "BoxMinWMm": o.BoxMinWMm = D(o.BoxMinWMm); break;
                        case "BoxMaxWMm": o.BoxMaxWMm = D(o.BoxMaxWMm); break;
                        case "BoxGapMm": o.BoxGapMm = D(o.BoxGapMm); break;
                        case "Axis": o.Axis = (int)D(0); break;
                        case "Groups": o.Groups = (int)D(0); break;
                        case "ClusterMm": o.ClusterMm = D(o.ClusterMm); break;
                        case "ArchMm": o.ArchMm = D(o.ArchMm); break;
                        case "BuildGapMm": o.BuildGapMm = D(o.BuildGapMm); break;
                        case "PerGroup": o.PerGroup = v == "1"; break;
                        case "LineStyle": o.LineStyle = v; break;
                        case "Keywords": o.Keywords = v; break;
                        case "On": o.Checked.Add(v.Replace("\\t", "\u001F")); break;
                        case "Off": o.Unchecked.Add(v.Replace("\\t", "\u001F")); break;
                        case "Link": o.Links.Add(v); break;
                    }
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Ini));
                var l = new List<string>
                {
                    "Symbol=" + Symbol, "Scale=" + Scale, "FloorMm=" + FloorMm.ToString(Inv), "BoxHMm=" + BoxHMm.ToString(Inv),
                    "BoxMinWMm=" + BoxMinWMm.ToString(Inv), "BoxMaxWMm=" + BoxMaxWMm.ToString(Inv), "BoxGapMm=" + BoxGapMm.ToString(Inv),
                    "Axis=" + Axis, "Groups=" + Groups, "ClusterMm=" + ClusterMm.ToString(Inv), "ArchMm=" + ArchMm.ToString(Inv),
                    "BuildGapMm=" + BuildGapMm.ToString(Inv), "PerGroup=" + (PerGroup ? "1" : "0"), "LineStyle=" + LineStyle, "Keywords=" + Keywords
                };
                l.AddRange(Links.Select(x => "Link=" + x));
                l.AddRange(Checked.Take(5000).Select(x => "On=" + x.Replace("\u001F", "\\t").Replace("\n", " ")));
                l.AddRange(Unchecked.Take(5000).Select(x => "Off=" + x.Replace("\u001F", "\\t").Replace("\n", " ")));
                File.WriteAllLines(Ini, l);
            }
            catch { }
        }

        public bool KeywordMatch(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            return Keywords.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToLowerInvariant())
                .Any(x => x.Length > 0 && n.Contains(x));
        }
    }

    internal static class FishService
    {
        public static string LinkName(RevitLinkInstance li)
        {
            try { var t = li.Document.GetElement(li.GetTypeId()) as RevitLinkType; if (t != null) return t.Name; } catch { }
            return li.Name;
        }

        public static List<RevitLinkInstance> Links(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Where(li => li.GetLinkDocument() != null).OrderBy(LinkName, NaturalComparer.Instance).ToList();

        /// <summary>Помещения выбранных связей (площадь &gt; 0, есть имя и уровень).</summary>
        public static List<FishRoom> Collect(Document doc, IEnumerable<RevitLinkInstance> links, int axis)
        {
            var res = new List<FishRoom>();
            foreach (var li in links)
            {
                var ld = li.GetLinkDocument(); if (ld == null) continue;
                var t = li.GetTotalTransform();
                string ln = LinkName(li);
                foreach (var r in new FilteredElementCollector(ld).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>())
                {
                    try
                    {
                        if (r.Area <= 1e-6 || r.Level == null || !(r.Location is LocationPoint lp)) continue;
                        string name = (r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "").Trim();
                        if (name.Length == 0) continue;
                        var bb = r.get_BoundingBox(null); if (bb == null) continue;
                        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                        foreach (var p in new[] { new XYZ(bb.Min.X, bb.Min.Y, 0), new XYZ(bb.Max.X, bb.Min.Y, 0), new XYZ(bb.Min.X, bb.Max.Y, 0), new XYZ(bb.Max.X, bb.Max.Y, 0) })
                        {
                            var q = t.OfPoint(p);
                            x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y);
                        }
                        var fr = new FishRoom
                        {
                            Link = ln, Floor = r.Level.Name.Trim(), Name = name,
                            Z = t.OfPoint(lp.Point).Z,
                            Elev = r.Level.ProjectElevation
                        };
                        if (axis == 0) { fr.U0 = x0; fr.U1 = x1; fr.V0 = y0; fr.V1 = y1; }
                        else { fr.U0 = y0; fr.U1 = y1; fr.V0 = x0; fr.V1 = x1; }
                        string lv = fr.Floor.ToLowerInvariant();
                        fr.Under = fr.Elev < -U.Mm(1500) || lv.Contains("подзем") || lv.Contains("паркинг") || lv.Contains("автостоян") || lv.Contains("подвал");
                        res.Add(fr);
                    }
                    catch { /* испорченное помещение — пропуск */ }
                }
            }
            return res;
        }

        /// <summary>Этажи по имени уровня, снизу вверх; в каждом — уникальные наименования помещений.</summary>
        public static List<FishFloor> Floors(List<FishRoom> rooms) =>
            rooms.GroupBy(r => r.Floor).Select(g =>
            {
                var f = new FishFloor { Name = g.Key, Z = g.Min(r => r.Z), Elev = g.Min(r => r.Elev), Under = g.Any(r => r.Under) };
                foreach (var r in g) f.Names[r.Name] = f.Names.TryGetValue(r.Name, out var n) ? n + 1 : 1;
                return f;
            }).OrderBy(f => f.Z).ThenBy(f => f.Name, NaturalComparer.Instance).ToList();

        // ---------- построение схемы ----------

        class Grp
        {
            public string Label;
            public List<FishRoom> Rooms = new List<FishRoom>();
            public double U0, U1, Shift;
        }

        static double Median(List<double> v) { if (v.Count == 0) return 0; v.Sort(); return v[v.Count / 2]; }

        /// <summary>Отрезки, разрыв меньше tol — сливаются.</summary>
        static List<(double a, double b)> Merge(IEnumerable<(double a, double b)> src, double tol)
        {
            var res = new List<(double a, double b)>();
            foreach (var s in src.OrderBy(x => x.a))
            {
                if (res.Count > 0 && s.a <= res[res.Count - 1].b + tol)
                {
                    var last = res[res.Count - 1];
                    res[res.Count - 1] = (last.a, Math.Max(last.b, s.b));
                }
                else res.Add(s);
            }
            return res;
        }

        /// <summary>Корпуса: связность помещений надземной части в плане (зазор ≤ ClusterMm) или по связям.</summary>
        static List<Grp> Cluster(List<FishRoom> rooms, FishOptions o)
        {
            var above = rooms.Where(r => !r.Under).ToList();
            var groups = new List<Grp>();
            if (o.Groups == 1)
            {
                foreach (var g in above.GroupBy(r => r.Link).OrderBy(x => x.Min(r => r.U0)))
                    groups.Add(new Grp { Label = g.Key, Rooms = g.ToList() });
            }
            else
            {
                double gap = U.Mm(o.ClusterMm);
                int n = above.Count; var parent = Enumerable.Range(0, n).ToArray();
                int Find(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
                var idx = Enumerable.Range(0, n).OrderBy(i => above[i].U0).ToList();
                var active = new List<int>();
                foreach (int i in idx)
                {
                    var a = above[i];
                    active.RemoveAll(j => above[j].U1 + gap < a.U0);
                    foreach (int j in active)
                    {
                        var b = above[j];
                        if (a.V0 <= b.V1 + gap && b.V0 <= a.V1 + gap) { int ri = Find(i), rj = Find(j); if (ri != rj) parent[ri] = rj; }
                    }
                    active.Add(i);
                }
                foreach (var g in Enumerable.Range(0, n).GroupBy(Find).OrderBy(x => x.Min(i => above[i].U0)))
                    groups.Add(new Grp { Rooms = g.Select(i => above[i]).ToList() });
                for (int k = 0; k < groups.Count; k++) groups[k].Label = groups.Count == 1 ? "" : "Корпус " + (k + 1);
            }
            foreach (var g in groups) { g.U0 = g.Rooms.Min(r => r.U0); g.U1 = g.Rooms.Max(r => r.U1); }
            // раздвинуть корпуса, накладывающиеся по оси развёртки
            double prevEnd = double.MinValue, bgap = U.Mm(o.BuildGapMm);
            foreach (var g in groups.OrderBy(x => x.U0))
            {
                double start = prevEnd == double.MinValue ? g.U0 : Math.Max(g.U0, prevEnd + bgap);
                g.Shift = start - g.U0;
                prevEnd = g.U1 + g.Shift;
            }
            for (int k = 0; k < groups.Count; k++) groups[k].Rooms.ForEach(r => r.Group = k);
            return groups;
        }

        public class BuildResult
        {
            public ViewDrafting View;
            public int Boxes, Lines, Groups;
            public List<string> Log = new List<string>();
        }

        public static BuildResult Build(Document doc, List<FishRoom> rooms, FishOptions o, FamilySymbol sym, GraphicsStyle lineStyle)
        {
            var res = new BuildResult();
            if (rooms.Count == 0) { res.Log.Add("В выбранных связях нет помещений."); return res; }
            double eps = U.Mm(1);

            var groups = Cluster(rooms, o);
            var under = rooms.Where(r => r.Under).ToList();
            res.Groups = groups.Count;

            // отображение оси развёртки: сдвиг корпуса, в котором (или ближе всего к которому) лежит точка
            double MapU(double u)
            {
                if (groups.Count == 0) return u;
                var g = groups.FirstOrDefault(x => u >= x.U0 - eps && u <= x.U1 + eps)
                        ?? groups.OrderBy(x => Math.Min(Math.Abs(u - x.U0), Math.Abs(u - x.U1))).First();
                return u + g.Shift;
            }

            // вертикальный масштаб: типовая высота этажа → высота этажа на схеме
            var zs = rooms.GroupBy(r => r.Floor).Select(g => g.Min(r => r.Z)).Distinct().OrderBy(z => z).ToList();
            var dz = new List<double>();
            for (int i = 1; i < zs.Count; i++) if (zs[i] - zs[i - 1] > U.Mm(1500)) dz.Add(zs[i] - zs[i - 1]);
            double typ = dz.Count > 0 ? Median(dz) : U.Mm(3000);
            double kz = U.Mm(o.FloorMm) / typ;
            double z0 = zs.Count > 0 ? zs[0] : 0;
            double Y(double z) => (z - z0) * kz;

            var hor = new List<(double y, double a, double b)>();
            var ver = new List<(double x, double a, double b)>();
            var labels = new List<(XYZ p, string text, bool right)>();
            var boxes = new List<(double x, double y, double w, double h, string name)>();
            double arch = U.Mm(o.ArchMm);
            double minX = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;

            // помещения, отмеченные пользователем; «один раз на этаж» — первое попадание (слева направо)
            var placedOnce = new HashSet<string>();

            void DrawPart(List<FishRoom> part, string label, bool mapped)
            {
                var floors = part.GroupBy(r => r.Floor).Select(g => new { Name = g.Key, Z = g.Min(r => r.Z), Rooms = g.ToList() }).OrderBy(f => f.Z).ToList();
                if (floors.Count == 0) return;
                double partTop = double.MinValue, partL = double.MaxValue, partR = double.MinValue;
                for (int i = 0; i < floors.Count; i++)
                {
                    var f = floors[i];
                    double zTop = i + 1 < floors.Count ? floors[i + 1].Z : f.Z + typ;
                    if (zTop - f.Z > 2.5 * typ) zTop = f.Z + typ;   // пропуск этажей (нет помещений) — не тянем стены через пустоту
                    double yb = Y(f.Z), yt = Y(zTop);
                    var iv = Merge(f.Rooms.Select(r => (mapped ? MapU(r.U0) : r.U0, mapped ? MapU(r.U1) : r.U1)), arch);
                    foreach (var s in iv)
                    {
                        hor.Add((yb, s.a, s.b)); hor.Add((yt, s.a, s.b));
                        ver.Add((s.a, yb, yt)); ver.Add((s.b, yb, yt));
                        partL = Math.Min(partL, s.a); partR = Math.Max(partR, s.b);
                    }
                    partTop = Math.Max(partTop, yt);

                    // кубики помещений этого этажа
                    var sel = f.Rooms.Where(r => o.Checked.Contains(FishOptions.Key(r.Floor, r.Name))).GroupBy(r => r.Name)
                        .Select(g => g.OrderBy(r => r.Uc).First()).OrderBy(r => r.Uc).ToList();
                    double band = yt - yb;
                    double h = Math.Min(U.Mm(o.BoxHMm), band * 0.8);
                    var row = new List<(double x, double w, string name)>();
                    foreach (var r in sel)
                    {
                        string key = FishOptions.Key(r.Floor, r.Name);
                        if (!o.PerGroup && !placedOnce.Add(key)) continue;
                        double w = Math.Max(U.Mm(o.BoxMinWMm), Math.Min(U.Mm(o.BoxMaxWMm), r.U1 - r.U0));
                        double c = mapped ? MapU(r.Uc) : r.Uc;
                        row.Add((c - w / 2, w, r.Name));
                    }
                    if (row.Count == 0) continue;
                    double gap = U.Mm(o.BoxGapMm), pad = U.Mm(300);
                    double L = iv.Min(s => s.a) + pad, R = iv.Max(s => s.b) - pad;
                    var xs = new double[row.Count];
                    double prev = double.MinValue;
                    for (int k = 0; k < row.Count; k++)
                    {
                        xs[k] = Math.Max(row[k].x, Math.Max(L, prev == double.MinValue ? L : prev + gap));
                        prev = xs[k] + row[k].w;
                    }
                    double over = xs[row.Count - 1] + row[row.Count - 1].w - R;
                    if (over > 0)
                    {
                        // прижать к правому краю, сохраняя порядок и зазоры
                        double lim = R;
                        for (int k = row.Count - 1; k >= 0; k--) { xs[k] = Math.Min(xs[k], lim - row[k].w); lim = xs[k] - gap; }
                        if (xs[0] < L - eps) res.Log.Add($"«{f.Name}»{(label.Length > 0 ? " (" + label + ")" : "")}: помещения не помещаются в габарит этажа — выходят за контур.");
                    }
                    for (int k = 0; k < row.Count; k++) boxes.Add((xs[k], yb + (band - h) / 2, row[k].w, h, row[k].name));
                }
                minX = Math.Min(minX, partL); maxX = Math.Max(maxX, partR); maxY = Math.Max(maxY, partTop);
                if (label.Length > 0) labels.Add((new XYZ((partL + partR) / 2, partTop + U.Mm(o.FloorMm) * 0.25, 0), label, false));
            }

            foreach (var g in groups.OrderBy(x => x.U0 + x.Shift)) DrawPart(g.Rooms, g.Label, true);
            if (under.Count > 0) DrawPart(under, "", true);
            if (under.Count > 0)
            {
                var uf = under.GroupBy(r => r.Floor).OrderBy(g => g.Min(r => r.Z)).First();
                var iv = under.Select(r => (MapU(r.U0), MapU(r.U1))).ToList();
                double cx = (iv.Min(s => s.Item1) + iv.Max(s => s.Item2)) / 2;
                labels.Add((new XYZ(cx, Y(uf.Min(r => r.Z)) - U.Mm(o.FloorMm) * 0.35, 0), "Подземная часть / паркинг", false));
            }

            // подписи этажей слева
            double lx = minX - U.Mm(1500);
            foreach (var f in rooms.GroupBy(r => r.Floor).Select(g => new { Name = g.Key, Z = g.Min(r => r.Z), E = g.Min(r => r.Elev) }).OrderBy(x => x.Z))
            {
                string el = (f.E >= 0 ? "+" : "") + (U.ToMm(f.E) / 1000.0).ToString("0.000", CultureInfo.InvariantCulture);
                labels.Add((new XYZ(lx, Y(f.Z) + U.Mm(o.FloorMm) * 0.15, 0), f.Name + "   " + el, true));
            }

            // линии: слить совпадающие горизонтальные и вертикальные отрезки
            var hs = hor.GroupBy(s => Math.Round(s.y / eps)).SelectMany(g => Merge(g.Select(s => (s.a, s.b)), eps).Select(m => (g.First().y, m.a, m.b))).ToList();
            var vs = ver.GroupBy(s => Math.Round(s.x / eps)).SelectMany(g => Merge(g.Select(s => (s.a, s.b)), eps).Select(m => (g.First().x, m.a, m.b))).ToList();

            using (var tr = new Transaction(doc, "Рыба для схем"))
            {
                tr.Start();
                FailureCleaner.Attach(tr);
                var vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(v => v.ViewFamily == ViewFamily.Drafting);
                if (vft == null) { tr.RollBack(); res.Log.Add("В проекте нет типа чертёжного вида."); return res; }
                var view = ViewDrafting.Create(doc, vft.Id);
                var existing = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name));
                string baseName = "ВК_Рыба для схем", name = baseName;
                for (int n = 2; existing.Contains(name); n++) name = baseName + " (" + n + ")";
                view.Name = name;
                try { view.Scale = Math.Max(1, o.Scale); } catch { }
                res.View = view;

                void LineOf(XYZ a, XYZ b)
                {
                    if (a.DistanceTo(b) < U.Mm(5)) return;
                    var dc = doc.Create.NewDetailCurve(view, Line.CreateBound(a, b));
                    if (lineStyle != null) try { dc.LineStyle = lineStyle; } catch { }
                    res.Lines++;
                }
                foreach (var s in hs) LineOf(new XYZ(s.a, s.Item1, 0), new XYZ(s.b, s.Item1, 0));
                foreach (var s in vs) LineOf(new XYZ(s.Item1, s.a, 0), new XYZ(s.Item1, s.b, 0));

                var tt = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                foreach (var l in labels)
                    try
                    {
                        var opt = new TextNoteOptions(tt) { HorizontalAlignment = l.right ? HorizontalTextAlignment.Right : HorizontalTextAlignment.Center };
                        TextNote.Create(doc, view.Id, l.p, l.text, opt);
                    }
                    catch { }

                if (sym != null && boxes.Count > 0)
                {
                    if (!sym.IsActive) sym.Activate();
                    var placed = new List<(FamilyInstance fi, double cx, double cy)>();
                    var missing = new HashSet<string>();
                    foreach (var b in boxes)
                    {
                        var fi = doc.Create.NewFamilyInstance(new XYZ(b.x + b.w / 2, b.y + b.h / 2, 0), sym, view);
                        SetPar(fi, "SMNX_Ширина", b.w, missing);
                        SetPar(fi, "SMNX_Высота", b.h, missing);
                        SetPar(fi, "SMNX_Наименование", b.name, missing);
                        placed.Add((fi, b.x + b.w / 2, b.y + b.h / 2));
                    }
                    // точка вставки семейства неизвестна — выравниваем центр габарита по центру места
                    doc.Regenerate();
                    foreach (var p in placed)
                    {
                        var bb = p.fi.get_BoundingBox(view); if (bb == null) continue;
                        var d = new XYZ(p.cx - (bb.Min.X + bb.Max.X) / 2, p.cy - (bb.Min.Y + bb.Max.Y) / 2, 0);
                        if (d.GetLength() > U.Mm(1)) ElementTransformUtils.MoveElement(doc, p.fi.Id, d);
                    }
                    res.Boxes = placed.Count;
                    if (missing.Count > 0) res.Log.Add("У экземпляра семейства нет параметров (или они параметры типа): " + string.Join(", ", missing) + ".");
                }
                tr.Commit();
            }
            return res;
        }

        static void SetPar(FamilyInstance fi, string name, object val, HashSet<string> missing)
        {
            var p = fi.LookupParameter(name);
            if (p == null || p.IsReadOnly) { missing.Add(name); return; }
            try
            {
                if (val is string s) { if (p.StorageType == StorageType.String) p.Set(s); else missing.Add(name); }
                else if (val is double d) { if (p.StorageType == StorageType.Double) p.Set(d); else if (p.StorageType == StorageType.Integer) p.Set((int)Math.Round(U.ToMm(d))); }
            }
            catch { missing.Add(name); }
        }

        /// <summary>Типоразмеры элементов узлов (семейства на чертёжный вид).</summary>
        public static List<FamilySymbol> Symbols(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_DetailComponents).Cast<FamilySymbol>()
                .OrderBy(s => s.FamilyName, NaturalComparer.Instance).ThenBy(s => s.Name, NaturalComparer.Instance).ToList();

        public static string SymName(FamilySymbol s) => s.FamilyName + " : " + s.Name;

        public static List<GraphicsStyle> LineStyles(Document doc)
        {
            var res = new List<GraphicsStyle>();
            try
            {
                var cat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                foreach (Category c in cat.SubCategories)
                {
                    var gs = c.GetGraphicsStyle(GraphicsStyleType.Projection);
                    if (gs != null) res.Add(gs);
                }
            }
            catch { }
            return res.OrderBy(g => g.Name, NaturalComparer.Instance).ToList();
        }
    }
}
