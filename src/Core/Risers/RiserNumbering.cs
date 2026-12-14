using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public enum RiserMode { Rewrite = 0, StartFrom = 1, KeepExisting = 2 }
    public enum RiserScope { Project = 0, ActiveView = 1, Selected = 2, RiserStart = 3 }

    public class RiserNumberingOptions
    {
        public RiserMode Mode;
        public string NumberParam = "SMNX_Номер стояка";
        public string Format = "{n}";
        public string ShortFormat = "ПО{n}";
        public bool NumberShort;
        public bool IncludeFittings = true;
        public int Order;
        public double BandMm = 500;
        public XYZ Right = XYZ.BasisX, Up = XYZ.BasisY;
        public Dictionary<string, int> Start = new Dictionary<string, int>();
    }

    public class RiserReport
    {
        public int Risers, Branches, Shorts, Changed, Same, NoParam;
        public Dictionary<string, (int risers, int branches, int shorts)> BySystem =
            new Dictionary<string, (int, int, int)>();
        public List<string> Notes = new List<string>();
    }

    public static class RiserNumbering
    {
        public static readonly string[] OrderNames =
        {
            "Слева направо, снизу вверх", "Слева направо, сверху вниз",
            "Справа налево, снизу вверх", "Справа налево, сверху вниз",
            "Снизу вверх, слева направо", "Снизу вверх, справа налево",
            "Сверху вниз, слева направо", "Сверху вниз, справа налево",
        };

        // (первичная ось: 0 = вправо, 1 = вверх; знак), (вторичная ось; знак)
        static readonly (int a1, int s1, int a2, int s2)[] Orders =
        {
            (0, 1, 1, 1), (0, 1, 1, -1), (0, -1, 1, 1), (0, -1, 1, -1),
            (1, 1, 0, 1), (1, 1, 0, -1), (1, -1, 0, 1), (1, -1, 0, -1),
        };

        public static string Fmt(string format, string sys, int n) =>
            format.Replace("{sys}", sys).Replace("{n}", n.ToString());

        /// <summary>Номер n из значения по формату (null — не подходит).</summary>
        public static int? Parse(string format, string sys, string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            string esc = Regex.Escape(format)
                .Replace(Regex.Escape("{sys}"), Regex.Escape(sys))
                .Replace(Regex.Escape("{n}"), @"(?<n>\d+)");
            var m = Regex.Match(value, "^" + esc + "$");
            return m.Success && int.TryParse(m.Groups["n"].Value, out int n) ? n : (int?)null;
        }

        static int? ParseSuffix(string parentValue, string value)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(parentValue)) return null;
            var m = Regex.Match(value, "^" + Regex.Escape(parentValue) + @"\.(?<k>\d+)$");
            return m.Success && int.TryParse(m.Groups["k"].Value, out int k) ? k : (int?)null;
        }

        public static List<T> Sort<T>(IEnumerable<T> items, Func<T, XYZ> pos, RiserNumberingOptions o)
        {
            var (a1, s1, a2, s2) = Orders[Math.Max(0, Math.Min(Orders.Length - 1, o.Order))];
            XYZ ax1 = a1 == 0 ? o.Right : o.Up, ax2 = a2 == 0 ? o.Right : o.Up;
            double Dot(XYZ p, XYZ a) => p.X * a.X + p.Y * a.Y;
            double band = U.Mm(o.BandMm);

            var list = items.Select(it => (it, p: s1 * Dot(pos(it), ax1), q: s2 * Dot(pos(it), ax2)))
                            .OrderBy(t => t.p).ToList();
            var result = new List<T>();
            int i = 0;
            while (i < list.Count)
            {
                int j = i;
                double start = list[i].p;
                while (j < list.Count && list[j].p - start <= band) j++;
                result.AddRange(list.GetRange(i, j - i).OrderBy(t => t.q).Select(t => t.it));
                i = j;
            }
            return result;
        }

        /// <summary>Первый непустой номер снизу вверх по физическому стояку.</summary>
        public static void ReadExisting(IEnumerable<RiserUnit> units, string param)
        {
            foreach (var u in units)
            {
                var candidates=u.Pipes.Select(pipe=>
                {
                    var p=pipe.LookupParameter(param);
                    return new RiserNumberAnchor(pipe.Id.Value,RiserModel.BottomZ(pipe),
                        p!=null&&p.StorageType==StorageType.String?p.AsString():null);
                }).ToList();
                var anchor=RiserContinuityPolicy.LowestAnchor(candidates);
                u.Existing=anchor?.Value;
                u.ExistingZ=anchor?.Z??double.PositiveInfinity;
                u.ExistingConflict=candidates.Where(x=>!string.IsNullOrWhiteSpace(x.Value))
                    .Select(x=>x.Value.Trim()).Distinct(StringComparer.Ordinal).Count()>1;
            }
        }

        // ------------------------------------------------------------------------------

        public static RiserReport Apply(Document doc, RiserModel m, List<RiserUnit> roots, List<RiserUnit> shorts,
                                        RiserNumberingOptions o, IProgressSink pr)
        {
            pr = pr ?? NullProgress.Instance;
            var rep = new RiserReport();
            ReadExisting(m.Units, o.NumberParam);
            ReadExisting(m.ShortUnits, o.NumberParam);
            bool keep = o.Mode == RiserMode.KeepExisting;
            rep.Notes.AddRange(m.Warnings);
            if(keep)
                foreach(var u in roots.SelectMany(x=>x.Subtree()).Where(x=>x.ExistingConflict))
                    rep.Notes.Add("Разные номера по высоте стояка "+u.System+"; принят нижний номер "+u.Existing+".");

            // --- стояки
            foreach (var g in roots.GroupBy(r => r.System))
            {
                string sys = g.Key;
                var ordered = Sort(g, u => u.Bottom, o);
                int start = o.Mode == RiserMode.Rewrite ? 1 : (o.Start.TryGetValue(sys, out int st) ? st : 1);

                var selected=new HashSet<RiserUnit>(ordered);
                // Reserve existing root numbers outside the scope in all modes.
                var reserved=m.Units.Where(u=>u.Parent==null&&u.System==sys&&!selected.Contains(u))
                    .Select(u=>Parse(o.Format,sys,u.Existing)).Where(value=>value.HasValue).Select(value=>value.Value).ToList();
                var requests=ordered.Select((u,index)=>new RiserNumberRequest(index,Parse(o.Format,sys,u.Existing),u.ExistingZ)).ToList();
                var numbers=RiserContinuityPolicy.AssignNumbers(requests,reserved,start,keep);
                for(int rootIndex=0;rootIndex<ordered.Count;rootIndex++)
                {
                    var u=ordered[rootIndex];int number=numbers[rootIndex];
                    if(keep&&Parse(o.Format,sys,u.Existing)==number)u.NewValue=u.Existing;
                    else
                    {
                        u.NewValue=Fmt(o.Format,sys,number);
                        if(keep&&!string.IsNullOrEmpty(u.Existing))
                            rep.Notes.Add("Номер "+u.Existing+" системы "+sys+" занят или не соответствует формату; присвоен "+u.NewValue+".");
                    }
                }

                int branches = 0;
                foreach (var u in ordered) branches += AssignChildren(u, keep, o);
                rep.Risers += ordered.Count;
                rep.Branches += branches;
                rep.BySystem[sys] = (ordered.Count, branches, 0);
            }

            // --- подъёмы и опуски
            if (o.NumberShort)
                foreach (var g in shorts.GroupBy(r => r.System))
                {
                    string sys = g.Key;
                    var ordered = Sort(g, u => u.Bottom, o);
                    if (keep)
                    {
                        var selected = new HashSet<RiserUnit>(ordered);
                        var taken = new HashSet<int>(m.ShortUnits.Where(u => u.System == sys && !selected.Contains(u))
                            .Select(u => Parse(o.ShortFormat, sys, u.Existing)).Where(x => x.HasValue).Select(x => x.Value));
                        int next = taken.Concat(ordered.Select(u => Parse(o.ShortFormat, sys, u.Existing) ?? 0)).DefaultIfEmpty(0).Max() + 1;
                        var newOnes = new List<RiserUnit>();
                        foreach (var u in ordered)
                        {
                            int? n = Parse(o.ShortFormat, sys, u.Existing);
                            if (n.HasValue && taken.Add(n.Value)) u.NewValue = u.Existing; else newOnes.Add(u);
                        }
                        foreach (var u in newOnes) u.NewValue = Fmt(o.ShortFormat, sys, next++);
                    }
                    else
                    {
                        int n = 1;
                        foreach (var u in ordered) u.NewValue = Fmt(o.ShortFormat, sys, n++);
                    }
                    rep.Shorts += ordered.Count;
                    var cur = rep.BySystem.TryGetValue(sys, out var t) ? t : (0, 0, 0);
                    rep.BySystem[sys] = (cur.Item1, cur.Item2, ordered.Count);
                }

            // --- запись
            var all = roots.SelectMany(r => r.Subtree()).Concat(o.NumberShort ? shorts : Enumerable.Empty<RiserUnit>())
                           .Where(u => u.NewValue != null).Distinct().ToList();
            // A parameter write must have one owner. Do not silently overwrite.
            var conflicts=new HashSet<ElementId>(all.SelectMany(u=>u.Elements.Select(e=>new{e.Id,u.NewValue}))
                .GroupBy(x=>x.Id).Where(g=>g.Select(x=>x.NewValue).Distinct(StringComparer.Ordinal).Count()>1)
                .Select(g=>g.Key));
            if(conflicts.Count>0)rep.Notes.Add("Пропущены элементы с конфликтом номеров: "+conflicts.Count);
            var written=new HashSet<ElementId>();
            pr.Phase("Запись номеров стояков…", all.Count);
            int i = 0;
            foreach (var u in all)
            {
                pr.Report(++i);
                foreach (var e in u.Elements)
                {
                    if (!o.IncludeFittings && !(e is MEPCurve)) continue;
                    if(conflicts.Contains(e.Id)||!written.Add(e.Id))continue;
                    Parameter p = e.LookupParameter(o.NumberParam);
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.String) { rep.NoParam++; continue; }
                    if (p.AsString() == u.NewValue) { rep.Same++; continue; }
                    if(!p.Set(u.NewValue))
                        throw new InvalidOperationException("Revit не подтвердил запись номера элемента "+e.Id.Value+".");
                    rep.Changed++;
                }
            }
            return rep;
        }

        /// <summary>Ответвления на разных высотах — снизу вверх; на одной высоте (±500 мм) — по направлению.</summary>
        static List<RiserUnit> SortBranches(List<RiserUnit> kids, RiserNumberingOptions o)
        {
            var byZ = kids.OrderBy(k => k.Bottom.Z).ToList();
            var result = new List<RiserUnit>();
            int i = 0;
            while (i < byZ.Count)
            {
                int j = i;
                while (j < byZ.Count && byZ[j].Bottom.Z - byZ[i].Bottom.Z <= U.Mm(500)) j++;
                result.AddRange(Sort(byZ.GetRange(i, j - i), c => c.Bottom, o));
                i = j;
            }
            return result;
        }

        /// <summary>Ответвления: номер родителя + «.1», «.2»… по выбранному порядку.</summary>
        static int AssignChildren(RiserUnit u, bool keep, RiserNumberingOptions o)
        {
            if (u.Children.Count == 0) return 0;
            int count = u.Children.Count;
            var kids = SortBranches(u.Children, o);
            if (keep)
            {
                var used = new HashSet<int>();
                var newOnes = new List<RiserUnit>();
                foreach (var c in kids)
                {
                    int? k = ParseSuffix(u.NewValue, c.Existing);
                    if (k.HasValue && used.Add(k.Value)) c.NewValue = c.Existing; else newOnes.Add(c);
                }
                int next = used.DefaultIfEmpty(0).Max() + 1;
                foreach (var c in newOnes) c.NewValue = $"{u.NewValue}.{next++}";
            }
            else
            {
                int k = 1;
                foreach (var c in kids) c.NewValue = $"{u.NewValue}.{k++}";
            }
            foreach (var c in kids) count += AssignChildren(c, keep, o);
            return count;
        }
    }
}
