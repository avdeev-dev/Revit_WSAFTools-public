using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace VKiPT.Utilities
{
    public static partial class OpeningService
    {
        /// <summary>Параметры семейства бокса по осям: 0 — X (вдоль конструкции), 1 — Y (поперёк плиты / сквозь стену), 2 — Z (по высоте).</summary>
        sealed class BoxAxes
        {
            public readonly string[] Name = new string[3];
            public readonly double[] K = { 1, 1, 1 };      // рост габарита на единицу параметра (2 — параметр задаёт половину размера)
            public string X => Name[0]; public string Y => Name[1]; public string Z => Name[2];
            public bool Set(FamilyInstance fi, int ax, double v) => SetLen(fi, Name[ax], v / (K[ax] > 0 ? K[ax] : 1));
        }

        static readonly Regex SizeName = new Regex("ширин|длин|высот|глубин|толщ|размер|width|height|length|depth|thick", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Определить по самому семейству, какой параметр меняет габарит по какой оси: временный экземпляр, каждый параметр длины
        /// (с «размерным» именем или указанный в окне) увеличивается на 137 мм — смотрим, какая сторона габарита выросла. Всё откатывается.
        /// Так имена в окне могут не совпадать со смыслом в семействе (например, SMNX_Длина / SMNX_Ширина / SMNX_Высота) — размеры всё равно встанут верно.
        /// </summary>
        static BoxAxes CalibrateBox(Document doc, FamilySymbol sym, OpeningOptions o, Level lvl, List<string> log)
        {
            var res = new BoxAxes();
            res.Name[0] = (o.PW ?? "").Trim(); res.Name[1] = (o.PD ?? "").Trim(); res.Name[2] = (o.PH ?? "").Trim();
            var user = new HashSet<string>(res.Name.Where(n => n.Length > 0));
            var found = new List<(string name, int ax, double k, int pri)>();
            using var st = new SubTransaction(doc);
            try
            {
                if(st.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать проверку параметров бокса.");
                var fi = lvl != null ? doc.Create.NewFamilyInstance(XYZ.Zero, sym, lvl, StructuralType.NonStructural)
                                     : doc.Create.NewFamilyInstance(XYZ.Zero, sym, StructuralType.NonStructural);
                doc.Regenerate();
                var bb0 = fi.get_BoundingBox(null);
                if (bb0 == null) return res;
                double[] Size(BoundingBoxXYZ b) => new[] { b.Max.X - b.Min.X, b.Max.Y - b.Min.Y, b.Max.Z - b.Min.Z };
                var s0 = Size(bb0);
                var cands = new List<Parameter>();
                foreach (Parameter p in fi.Parameters)
                {
                    try
                    {
                        if (p.IsReadOnly || p.StorageType != StorageType.Double || p.Definition == null) continue;
                        if (p.Definition.GetDataType() != SpecTypeId.Length) continue;
                        string n = p.Definition.Name;
                        if (user.Contains(n) || SizeName.IsMatch(n)) cands.Add(p);
                    }
                    catch { }
                }
                double d = U.Mm(137);
                foreach (var p in cands)
                {
                    string n = p.Definition.Name;
                    double old = p.AsDouble();
                    BoundingBoxXYZ bb1 = null;
                    try
                    {
                        if (!p.Set(old + d)) continue;
                        doc.Regenerate();
                        bb1 = fi.get_BoundingBox(null);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch { }
                    try { p.Set(old); doc.Regenerate(); }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch { }
                    if (bb1 == null) continue;
                    var s1 = Size(bb1);
                    var g = new[] { s1[0] - s0[0], s1[1] - s0[1], s1[2] - s0[2] };
                    int grown = g.Count(x => x > d * 0.5);
                    if (grown != 1) continue;                     // не меняет размер или меняет сразу несколько сторон
                    int ax = Array.IndexOf(g, g.Max());
                    double k = g[ax] / d;
                    k = Math.Abs(k - 2) < 0.3 ? 2 : 1;
                    int pri = user.Contains(n) ? 0 : n.StartsWith("SMNX_", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                    found.Add((n, ax, k, pri));
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch { }
            finally { if (st.HasStarted() && !st.HasEnded() && st.RollBack()!=TransactionStatus.RolledBack) throw new InvalidOperationException("Не подтверждён откат проверки параметров бокса."); }

            bool changed = false;
            for (int ax = 0; ax < 3; ax++)
            {
                var best = found.Where(f => f.ax == ax).OrderBy(f => f.pri).ThenBy(f => f.k).FirstOrDefault();
                if (best.name == null) continue;
                if (best.name != res.Name[ax]) changed = true;
                res.Name[ax] = best.name; res.K[ax] = best.k;
            }
            if (changed)
            {
                log.Add($"Параметры размеров бокса определены по семейству: вдоль конструкции — «{res.X}», поперёк / толщина стены — «{res.Y}», по высоте — «{res.Z}» " +
                        "(в окне были указаны другие — исправлено в настройках).");
                o.PW = res.X; o.PD = res.Y; o.PH = res.Z;
                o.Save();
            }
            return res;
        }
    }
}
