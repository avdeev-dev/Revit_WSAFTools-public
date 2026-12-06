using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    public class MultiBuildOptions
    {
        public bool KeepDz;                  // false — все ведомые на отметке нового участка; true — сохранять разницу отметок в пучке
        public bool Connect = true;          // подключать новые трубы к прежним (отвод / вертикальный участок)
        public double SearchMm = 600;        // на каком расстоянии от конца трубы пучка искать начало нового участка
        public bool HideHint;                // не показывать подсказку при включении

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "multibuild.ini");

        public static MultiBuildOptions Load()
        {
            var o = new MultiBuildOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath))
                {
                    var p = l.Split('\t');
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "KeepDz": o.KeepDz = p[1] == "1"; break;
                        case "Connect": o.Connect = p[1] == "1"; break;
                        case "HideHint": o.HideHint = p[1] == "1"; break;
                        case "Search": double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out o.SearchMm); break;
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
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[]
                {
                    "KeepDz\t" + (KeepDz ? 1 : 0), "Connect\t" + (Connect ? 1 : 0), "HideHint\t" + (HideHint ? 1 : 0),
                    "Search\t" + SearchMm.ToString(CultureInfo.InvariantCulture)
                });
            }
            catch { }
        }
    }

    /// <summary>
    /// «Мультипостроение»: выбран пучок параллельных труб; пользователь чертит продолжение одной из них — обработчик Revit в той же
    /// операции строит остальные параллельно новой трубе, с теми же расстояниями между осями и на отметке нового участка,
    /// подключает их к прежним трубам, и пучок «переезжает» на новые трубы (следующий участок продолжает его).
    /// </summary>
    public sealed class MultiBuildUpdater : IUpdater
    {
        readonly UpdaterId _id;
        public MultiBuildUpdater(UpdaterId id) { _id = id; }

        public void Execute(UpdaterData data)
        {
            try
            {
                if (!ExperimentalMode.Enabled || !MultiBuild.Active) return;
                var doc = data.GetDocument();
                foreach (var id in data.GetAddedElementIds())
                    try { if (doc.GetElement(id) is Pipe p) MultiBuild.OnPipeAdded(doc, p); }
                    catch (Exception ex) { CrashLog.Write(ex, "мультипостроение"); }
            }
            catch (Exception ex) { CrashLog.Write(ex, "мультипостроение"); }
        }

        public UpdaterId GetUpdaterId() => _id;
        public ChangePriority GetChangePriority() => ChangePriority.MEPAccessoriesFittingsSegmentsWires;
        public string GetUpdaterName() => "ВКиПТ: мультипостроение";
        public string GetAdditionalInformation() => "Строит параллельные трубы пучка вслед за начерченной (плагин «ВКиПТ Утилиты»; необязательно для открытия модели).";
    }

    public static class MultiBuild
    {
        static readonly Guid UpdaterGuid = new Guid("3E9A5C17-6B2D-4E80-A4F1-7C0D8B2E6A95");
        public static bool Active { get; private set; }
        public static int Built;                         // сколько труб достроено за сеанс
        static List<ElementId> _bundle = new List<ElementId>();
        static string _docTitle = "";

        static UpdaterId Id(UIApplication app) => new UpdaterId(app.ActiveAddInId, UpdaterGuid);

        public static void UpdateButton()
        {
            try { (AppDomain.CurrentDomain.GetData("VKiPT.MultiBuildButton") as Action<bool>)?.Invoke(Active); } catch { }
        }

        static Line LineOf(Pipe p) => (p.Location as LocationCurve)?.Curve as Line;
        static XYZ Flat(XYZ v) => new XYZ(v.X, v.Y, 0);
        static double Dot2(XYZ a, XYZ b) => a.X * b.X + a.Y * b.Y;

        /// <summary>Включить: пучок — параллельные в плане невертикальные трубы (не меньше двух).</summary>
        public static string Start(UIApplication app, Document doc, IEnumerable<ElementId> ids)
        {
            if(!ExperimentalMode.Enabled)return "Переключите ленту в режим «Тест».";
            var pipes = ids.Select(doc.GetElement).OfType<Pipe>().Where(p => LineOf(p) != null && Flat(LineOf(p).Direction).GetLength() > 0.05).ToList();
            if (pipes.Count < 2) return "Выберите пучок: не меньше двух горизонтальных труб.";
            var d0 = Flat(LineOf(pipes[0]).Direction).Normalize();
            if (pipes.Any(p => Math.Abs(Dot2(Flat(LineOf(p).Direction).Normalize(), d0)) < 0.9995))
                return "Трубы пучка должны быть параллельны друг другу в плане.";
            _bundle = pipes.Select(p => p.Id).ToList();
            _docTitle = doc.Title;
            var id = Id(app);
            try { if (UpdaterRegistry.IsUpdaterRegistered(id)) UpdaterRegistry.UnregisterUpdater(id); } catch { }
            UpdaterRegistry.RegisterUpdater(new MultiBuildUpdater(id), true);
            UpdaterRegistry.AddTrigger(id, new ElementCategoryFilter(BuiltInCategory.OST_PipeCurves), Element.GetChangeTypeElementAddition());
            Active = true;
            UpdateButton();
            return null;
        }

        public static void Stop(UIApplication app)
        {
            try { var id = Id(app); if (UpdaterRegistry.IsUpdaterRegistered(id)) UpdaterRegistry.UnregisterUpdater(id); } catch { }
            Active = false;
            _bundle = new List<ElementId>();
            UpdateButton();
        }

        public static int BundleCount => _bundle.Count;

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

        static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "multibuild_log.txt");
        static readonly List<string> _log = new List<string>();
        static void L(string s) => _log.Add(s);
        static string P(XYZ p) => p == null ? "—" : $"({U.ToMm(p.X):0},{U.ToMm(p.Y):0},{U.ToMm(p.Z):0})";
        static void FlushLog()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(LogPath)); File.WriteAllLines(LogPath, _log); } catch { }
            _log.Clear();
        }

        /// <summary>
        /// Ведущая труба пучка — по соединению: от новой трубы через соединительные детали (до 3 переходов) к трубе пучка.
        /// Возвращает трубу пучка, её соединитель у стыка и соединитель новой трубы со стороны стыка.
        /// </summary>
        static Pipe LeadByConnection(Pipe n, HashSet<ElementId> bundle, out Connector leadEnd, out Connector newEnd)
        {
            leadEnd = null; newEnd = null;
            foreach (Connector c0 in n.ConnectorManager.Connectors)
            {
                if (c0.ConnectorType != ConnectorType.End || !c0.IsConnected) continue;
                var seen = new HashSet<ElementId> { n.Id };
                var front = new List<Connector> { c0 };
                for (int hop = 0; hop < 4 && front.Count > 0; hop++)
                {
                    var next = new List<Connector>();
                    foreach (var c in front)
                        foreach (Connector r in c.AllRefs)
                        {
                            var ow = r.Owner;
                            if (ow == null || ow is MEPSystem || r.ConnectorType == ConnectorType.Logical || !seen.Add(ow.Id)) continue;
                            if (ow is Pipe bp && bundle.Contains(bp.Id)) { leadEnd = r; newEnd = c0; return bp; }
                            if (ow is FamilyInstance fi && fi.MEPModel?.ConnectorManager != null)
                                foreach (Connector oc in fi.MEPModel.ConnectorManager.Connectors)
                                    if (oc.Id != r.Id && oc.IsConnected && oc.ConnectorType == ConnectorType.End) next.Add(oc);
                        }
                    front = next;
                }
            }
            return null;
        }

        /// <summary>Начерчена труба: если она продолжает одну из труб пучка — достроить остальные.</summary>
        internal static void OnPipeAdded(Document doc, Pipe n)
        {
            if (doc.Title != _docTitle || _bundle.Contains(n.Id)) return;
            var o = MultiBuildOptions.Load();
            var bundle = _bundle.Select(doc.GetElement).OfType<Pipe>().Where(p => p.IsValidObject && LineOf(p) != null).ToList();
            if (bundle.Count < 2) return;
            var nl = LineOf(n);
            if (nl == null) return;
            XYZ a = nl.GetEndPoint(0), b = nl.GetEndPoint(1);
            if (Flat(b - a).GetLength() < U.Mm(20)) return;                          // вертикальный участок — не продолжаем
            _log.Clear();
            L($"{DateTime.Now:HH:mm:ss} новая труба ID {n.Id.Value}: {P(a)} → {P(b)}; пучок: {string.Join(", ", bundle.Select(x => x.Id.Value))}");

            // 1. ведущая труба — по соединению с новой; если новая не присоединена — по близости концов в плане
            Pipe lead = LeadByConnection(n, new HashSet<ElementId>(bundle.Select(x => x.Id)), out var lc, out var nc);
            XYZ le = null, ns = null;
            var ll0 = lead != null ? LineOf(lead) : null;
            if (lead != null && ll0 != null)
            {
                le = lc.Origin.DistanceTo(ll0.GetEndPoint(0)) <= lc.Origin.DistanceTo(ll0.GetEndPoint(1)) ? ll0.GetEndPoint(0) : ll0.GetEndPoint(1);
                ns = nc.Origin.DistanceTo(a) <= nc.Origin.DistanceTo(b) ? a : b;
                L($"ведущая по соединению: ID {lead.Id.Value}");
            }
            else
            {
                lead = null; double best = U.Mm(Math.Max(50, o.SearchMm));
                foreach (var p in bundle)
                {
                    var l = LineOf(p);
                    foreach (var pe in new[] { l.GetEndPoint(0), l.GetEndPoint(1) })
                        foreach (var ne in new[] { a, b })
                        {
                            double dist = Flat(pe - ne).GetLength();
                            if (dist < best) { best = dist; lead = p; le = pe; ns = ne; }
                        }
                }
                if (lead == null) { L("новая труба не продолжает пучок (не присоединена и нет конца пучка рядом) — пропуск"); FlushLog(); return; }
                L($"ведущая по близости ({U.ToMm(best):0} мм): ID {lead.Id.Value}");
            }
            XYZ nEnd = ns.IsAlmostEqualTo(a) ? b : a;
            var ll = LineOf(lead);
            XYZ lf = le.IsAlmostEqualTo(ll.GetEndPoint(0)) ? ll.GetEndPoint(1) : ll.GetEndPoint(0);
            XYZ d0 = Flat(le - lf).Normalize(), d1 = Flat(nEnd - ns).Normalize();    // направления «хода» — к стыку и от стыка
            XYZ n0 = XYZ.BasisZ.CrossProduct(d0), n1 = XYZ.BasisZ.CrossProduct(d1);
            double cross = d0.X * d1.Y - d0.Y * d1.X;
            double leadZ = (le.Z + lf.Z) / 2;
            L($"ведущая: {P(lf)} → стык {P(le)}; новая: {P(ns)} → {P(nEnd)}; поворот {Math.Asin(Math.Max(-1, Math.Min(1, cross))) * 180 / Math.PI:0.#}°");

            var newBundle = new List<ElementId> { n.Id };
            foreach (var f in bundle)
            {
                if (f.Id == lead.Id) continue;
                try
                {
                    var fl = LineOf(f);
                    XYZ f0 = fl.GetEndPoint(0), f1 = fl.GetEndPoint(1);
                    XYZ df = Flat(f1 - f0);
                    if (df.GetLength() < 1e-6 || Math.Abs(df.Normalize().X * d0.Y - df.Normalize().Y * d0.X) > 0.01)
                    { L($"ID {f.Id.Value}: не параллельна ведущей — пропуск"); continue; }
                    bool f0IsEnd = Dot2(f0, d0) > Dot2(f1, d0);
                    XYZ fe = f0IsEnd ? f0 : f1, fo = f0IsEnd ? f1 : f0;                           // конец у стыка и дальний конец
                    double s = Dot2(Flat(fe - le), n0);                                           // смещение оси от ведущей (со знаком, «влево» по ходу)
                    double dz = o.KeepDz ? (f0.Z + f1.Z) / 2 - leadZ : 0;

                    XYZ q = Flat(ns) + n1 * s;                                                    // точка на оси новой ведомой
                    XYZ c;                                                                         // угол: пересечение оси ведомой и новой оси
                    if (Math.Abs(cross) > 0.02)
                    {
                        XYZ w = q - Flat(fe);
                        double t = (w.X * d1.Y - w.Y * d1.X) / cross;
                        c = Flat(fe) + d0 * t;
                    }
                    else c = Flat(fe) + d0 * Dot2(q - Flat(fe), d0);                              // прямое продолжение
                    // угол обязан лежать на оси ведомой недалеко от её конца: иначе геометрия не та — ведомую не трогаем
                    double tc = Dot2(c - Flat(fe), d0);
                    double reach = Math.Abs(s) * 3 + U.Mm(Math.Max(50, o.SearchMm)) + U.Mm(1500);
                    double flen = Flat(fe - fo).GetLength();
                    if (tc > reach || tc < -(flen - U.Mm(50)))
                    { L($"ID {f.Id.Value}: угол {P(c)} далеко от конца {P(fe)} ({U.ToMm(tc):0} мм) — пропуск"); continue; }

                    XYZ e2 = Flat(nEnd) + n1 * s;
                    if (Dot2(e2 - c, d1) < U.Mm(30)) { L($"ID {f.Id.Value}: внутри крутого поворота участок не помещается — пропуск"); continue; }
                    XYZ start = new XYZ(c.X, c.Y, ns.Z + dz), end = new XYZ(e2.X, e2.Y, nEnd.Z + dz);
                    // отметка угла на оси прежней ведомой (с её уклоном); разница меньше 100 мм — вертикальный участок не поместится, новая труба начинается с отметки угла
                    double cornerZ = fe.Z + (fe.Z - fo.Z) * (flen > 1e-6 ? tc / flen : 0);
                    double dzc = cornerZ - start.Z;
                    if (o.Connect && Math.Abs(dzc) > U.Mm(1) && Math.Abs(dzc) < U.Mm(100))
                    { start = new XYZ(start.X, start.Y, cornerZ); end = new XYZ(end.X, end.Y, end.Z + dzc); }

                    var sys = f.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
                    var lvl = f.ReferenceLevel?.Id ?? n.ReferenceLevel?.Id ?? f.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)?.AsElementId();
                    var np = Pipe.Create(doc, sys, f.GetTypeId(), lvl, start, end);
                    try { np.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.Set(f.Diameter); } catch { }
                    newBundle.Add(np.Id);
                    Built++;
                    L($"ID {f.Id.Value}: смещение {U.ToMm(s):0} мм, угол {P(c)}, новая ID {np.Id.Value}: {P(start)} → {P(end)}");

                    if (!o.Connect) continue;
                    try
                    {
                        // прежнюю ведомую — до угла по её же оси (удлинить или укоротить; дальний конец не трогаем)
                        XYZ corner = new XYZ(c.X, c.Y, cornerZ);
                        var cfe = Nearest(f, fe);
                        bool endFree = cfe != null && !cfe.IsConnected;
                        if (endFree && Flat(corner - fo).GetLength() > U.Mm(20))
                            (f.Location as LocationCurve).Curve = f0IsEnd ? Line.CreateBound(corner, fo) : Line.CreateBound(fo, corner);
                        else if (!endFree) { L($"ID {f.Id.Value}: конец у стыка уже присоединён — не подключаю"); continue; }
                        doc.Regenerate();
                        var cf = Nearest(f, corner);
                        var cn = Nearest(np, start);
                        if (cf == null || cn == null || cf.IsConnected) continue;
                        if (Math.Abs(corner.Z - start.Z) < U.Mm(1))
                        {
                            if (Math.Abs(cross) > 0.02) doc.Create.NewElbowFitting(cf, cn);
                            else try { doc.Create.NewUnionFitting(cf, cn); } catch { cf.ConnectTo(cn); }
                        }
                        else
                        {
                            // отметка изменилась — вертикальный участок в углу и два отвода
                            var v = Pipe.Create(doc, sys, f.GetTypeId(), lvl, corner, start);
                            try { v.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.Set(f.Diameter); } catch { }
                            doc.Regenerate();
                            try { doc.Create.NewElbowFitting(cf, Nearest(v, corner)); } catch { }
                            try { doc.Create.NewElbowFitting(Nearest(v, start), cn); } catch { }
                        }
                    }
                    catch (Exception ex) { L($"ID {f.Id.Value}: подключение не удалось — {ex.Message}"); CrashLog.Write(ex, "мультипостроение: подключение"); }
                }
                catch (Exception ex) { L($"ID {f.Id.Value}: ошибка — {ex.Message}"); CrashLog.Write(ex, "мультипостроение: труба пучка"); }
            }
            if (newBundle.Count >= 2) _bundle = newBundle;                                       // пучок — на новых трубах
            L($"пучок теперь: {string.Join(", ", _bundle.Select(x => x.Value))}");
            FlushLog();
        }
    }
}
