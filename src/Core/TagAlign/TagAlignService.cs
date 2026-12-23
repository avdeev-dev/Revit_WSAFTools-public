using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    public class TagAlignOptions
    {
        public double StepMm = 400;          // шаг между полками марок, мм модели (как на рабочих чертежах — 400)
        public double GapMm;                 // (прежняя настройка, не используется)
        public bool UniformStep = true;      // одинаковый шаг (по самой высокой марке)
        public bool SortByElements;          // порядок — по положению элементов (иначе — как стоят сейчас)
        public int LeaderMode;               // 0 — линии детализации (как на чертежах), 1 — выноски марок, 2 — не трогать
        public string LineStyle = "";        // стиль линий детализации

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "align_tags.ini");

        public static TagAlignOptions Load()
        {
            var o = new TagAlignOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = l.Split('\t');
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "Step": double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out o.StepMm); break;
                        case "Uniform": o.UniformStep = p[1] == "1"; break;
                        case "SortEl": o.SortByElements = p[1] == "1"; break;
                        case "LeaderMode": int.TryParse(p[1], out o.LeaderMode); break;
                        case "LineStyle": o.LineStyle = p[1]; break;
                    }
                }
            }
            catch { }
            if(double.IsNaN(o.StepMm)||double.IsInfinity(o.StepMm)||o.StepMm<=0)o.StepMm=400;
            if(o.LeaderMode<0||o.LeaderMode>2)o.LeaderMode=2;
            return o;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[]
                {
                    "Step\t" + StepMm.ToString(CultureInfo.InvariantCulture), "Uniform\t" + (UniformStep ? 1 : 0),
                    "SortEl\t" + (SortByElements ? 1 : 0), "LeaderMode\t" + LeaderMode, "LineStyle\t" + (LineStyle ?? "")
                }, Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>
    /// Выравнивание марок, как на рабочих чертежах ВК. Марки выравниваются по началу полки со стороны выноски (левый или правый край), размер марки — без выноски.
    /// «Друг под другом»: столбик марок, общая линия идёт вдоль столбика — от дальней трубы до последней полки.
    /// «Друг за другом»: общая линия идёт поперёк труб на уровне полки первой марки, от начала полки вниз — стойка до последней полки,
    /// остальные марки — под первой. Линии — линиями детализации (по умолчанию, не зависят от семейства марки) или выносками марок.
    /// Группа запоминается в марках — «Обновить марки» выстраивает её заново после сдвига элементов.
    /// </summary>
    public static class TagAlignService
    {
        sealed class TagInfo
        {
            public IndependentTag Tag;
            public XYZ Head;
            public double U0, U1, D0, D1;       // габарит марки без выноски: вдоль текста (u) и вниз (d)
            public double ShelfD, ShelfU0;      // уровень и фактический край со стороны выноски
            public double ShelfLeft, ShelfRight;
            public bool RightSide;
            public bool HasShelf;
            public Reference Ref;
            public XYZ ElemPt;
            public Curve ElemCurve;
        }

        sealed class LeaderState
        {
            public bool Has;
            public LeaderEndCondition Cond = LeaderEndCondition.Attached;
            public Reference Ref;
            public XYZ End, Elbow;

            public static LeaderState Save(IndependentTag t)
            {
                var s = new LeaderState();
                s.Has=t.HasLeader;
                var refs=t.GetTaggedReferences();
                if(refs==null||refs.Count!=1)throw new InvalidOperationException("Выравнивание поддерживает марки с одной ссылкой.");
                s.Ref=refs[0];
                if(s.Has)
                {
                    s.Cond=t.LeaderEndCondition;
                    if(s.Cond==LeaderEndCondition.Free)s.End=t.GetLeaderEnd(s.Ref);
                    if(t.HasLeaderElbow(s.Ref))s.Elbow=t.GetLeaderElbow(s.Ref);
                }
                return s;
            }

            public void Restore(IndependentTag t)
            {
                t.HasLeader=Has;
                if(!Has||Ref==null)return;
                if(t.LeaderEndCondition!=Cond)
                {
                    if(!t.CanLeaderEndConditionBeAssigned(Cond))throw new InvalidOperationException("Не удалось восстановить тип выноски.");
                    t.LeaderEndCondition=Cond;
                }
                if(Cond==LeaderEndCondition.Free&&End!=null)t.SetLeaderEnd(Ref,End);
                if(Elbow!=null)t.SetLeaderElbow(Ref,Elbow);
            }
        }

        static void ValidateTags(Document doc,View view,List<IndependentTag> tags,bool completeGroups)
        {
            if(tags.Any(t=>t==null||!t.IsValidObject||t.OwnerViewId!=view.Id||t.Pinned||t.IsOrphaned))
                throw new InvalidOperationException("Выберите незакреплённые марки активного вида с действительными ссылками.");
            if(tags.Select(t=>t.Id).Distinct().Count()!=tags.Count||tags.Any(t=>t.TagOrientation!=tags[0].TagOrientation)||
                (tags[0].TagOrientation!=TagOrientation.Horizontal&&tags[0].TagOrientation!=TagOrientation.Vertical))
                throw new InvalidOperationException("Выберите разные марки одинаковой ориентации.");
            if(!completeGroups)return;
            var selected=new HashSet<ElementId>(tags.Select(t=>t.Id));
            var groups=new HashSet<string>(tags.Select(GroupData.Read).Where(g=>g!=null).Select(g=>g.Group));
            if(groups.Count==0)return;
            foreach(var t in new FilteredElementCollector(doc,view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                if(t.OwnerViewId!=view.Id||selected.Contains(t.Id))continue;
                var g=GroupData.Read(t);
                if(g!=null&&groups.Contains(g.Group))throw new InvalidOperationException("Выберите все марки ранее созданной группы. Частичная перестройка удалит общие линии.");
            }
        }

        public static List<IndependentTag> PickTags(UIDocument uidoc)
        {
            var doc = uidoc.Document;
            var tags = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<IndependentTag>().ToList();
            if (tags.Count >= 2) return tags;
            try
            {
                return uidoc.Selection.PickObjects(ObjectType.Element, new TagFilter(), "Выберите марки (щелчками или рамкой) и нажмите «Готово»")
                    .Select(r => doc.GetElement(r) as IndependentTag).Where(t => t != null).ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return new List<IndependentTag>(); }
        }

        class TagFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is IndependentTag;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        static double Dot(XYZ p, XYZ v) => p.X * v.X + p.Y * v.Y + p.Z * v.Z;

        /// <summary>
        /// Выровнять марки. fixedOrder — порядок из сохранённой группы (при обновлении): первая — опорная.
        /// groupId — идентификатор группы (при обновлении — прежний; иначе новый). Группа запоминается в марках.
        /// </summary>
        public static string Align(Document doc, View view, List<IndependentTag> tags, bool stacked, TagAlignOptions o,
                                   List<IndependentTag> fixedOrder = null, string groupId = null)
        {
            if (tags.Count < 2) return "Выберите не меньше двух марок.";
            ValidateTags(doc,view,tags,true);
            bool vertical = tags[0].TagOrientation == TagOrientation.Vertical;
            XYZ u = vertical ? view.UpDirection : view.RightDirection;          // вдоль текста
            XYZ d = vertical ? view.RightDirection : view.UpDirection.Negate(); // «вниз» по столбику
            XYZ n = view.ViewDirection;
            double w = view is ViewPlan vp && vp.GenLevel != null ? vp.GenLevel.ProjectElevation : Dot(view.Origin, n);
            XYZ PV(double uu, double dd) => u * uu + d * dd + n * (w - Dot(u * uu + d * dd, n));   // точка в плоскости вида

            int moved = 0, leaders = 0, leaderFail = 0, lines = 0, noShelf = 0;
            using (var tr = new Transaction(doc, stacked ? "Марки друг под другом" : "Марки друг за другом"))
            {
                if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать выравнивание.");

                // 0. прежние линии групп этих марок — удалить (перерисуем)
                DeleteGroupLines(doc, tags);

                // 1. выноски — на время выключить: габарит марки нужен без выноски (иначе шаг становится длиной выноски)
                var saved = tags.ToDictionary(t => t.Id, LeaderState.Save);
                foreach (var t in tags) if(t.HasLeader)t.HasLeader=false;
                doc.Regenerate();

                var infos = new List<TagInfo>();
                foreach (var t in tags)
                {
                    var bb = t.get_BoundingBox(view);
                    if(bb==null)throw new InvalidOperationException("Не определён габарит марки; выравнивание отменено.");
                    var corners = new List<XYZ>();
                    foreach (double cx in new[] { bb.Min.X, bb.Max.X })
                        foreach (double cy in new[] { bb.Min.Y, bb.Max.Y })
                            foreach (double cz in new[] { bb.Min.Z, bb.Max.Z })
                                corners.Add(bb.Transform.OfPoint(new XYZ(cx,cy,cz)));
                    var ti = new TagInfo
                    {
                        Tag = t, Head = t.TagHeadPosition, Ref = saved[t.Id].Ref,
                        U0 = corners.Min(c => Dot(c, u)), U1 = corners.Max(c => Dot(c, u)),
                        D0 = corners.Min(c => Dot(c, d)), D1 = corners.Max(c => Dot(c, d))
                    };
                    try
                    {
                        var el = ti.Ref == null ? null : doc.GetElement(ti.Ref);
                        if (el != null && !(el is RevitLinkInstance))
                        {
                            if (el.Location is LocationCurve lc) { ti.ElemCurve = lc.Curve; ti.ElemPt = lc.Curve.Evaluate(0.5, true); }
                            else if (el.Location is LocationPoint lp) ti.ElemPt = lp.Point;
                        }
                    }
                    catch { }
                    MeasureShelf(ti,view,u,d,saved[t.Id]);
                    infos.Add(ti);
                }
                noShelf = infos.Count(x => !x.HasShelf);
                if (infos.Count < 2)
                {
                    if(tr.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить выравнивание.");
                    return "У выбранных марок не удалось определить размеры на виде.";
                }

                // 2. порядок и опорная марка
                Func<TagInfo, double> key = o.SortByElements
                    ? (Func<TagInfo, double>)(x => x.ElemPt != null ? Dot(x.ElemPt, stacked ? d : u) : x.D0)
                    : x => x.D0;
                TagInfo first;
                if (fixedOrder != null)
                {
                    infos = infos.OrderBy(x => { int i = fixedOrder.FindIndex(t => t.Id == x.Tag.Id); return i < 0 ? int.MaxValue : i; }).ToList();
                    first = infos[0];
                }
                else
                {
                    first = infos.OrderBy(x => x.D0).First();                 // опорная — верхняя марка
                    infos = stacked ? infos.OrderBy(key).ToList() : new[] { first }.Concat(infos.Where(x => x != first).OrderBy(key)).ToList();
                }
                double step = U.Mm(o.StepMm > 0 ? o.StepMm : 400);   // шаг между полками — в модели
                double lineU = first.ShelfU0;                  // начало полок — общая линия / стойка
                double topShelf = first.ShelfD;

                void Move(TagInfo x, double du, double dd)
                {
                    if (Math.Abs(du) < 1e-9 && Math.Abs(dd) < 1e-9) return;
                    try
                    {
                        x.Tag.TagHeadPosition = x.Head + u * du + d * dd;
                        x.Head = x.Head + u * du + d * dd;
                        x.U0 += du; x.U1 += du; x.D0 += dd; x.D1 += dd; x.ShelfU0 += du; x.ShelfD += dd;
                        x.ShelfLeft += du; x.ShelfRight += du;
                        moved++;
                    }
                    catch (Exception ex) { throw new InvalidOperationException("Не удалось переместить марку.",ex); }
                }

                // 3. раскладка: начала полок — на одной линии, полки — с шагом step от полки опорной (верхней) марки
                //    друг под другом: опорная задаёт верх столбика; друг за другом: опорная — первая, на общей линии
                for (int k = 0; k < infos.Count; k++)
                {
                    var x = infos[k];
                    Move(x, TagShelfEdge.Translation(lineU,x.ShelfLeft,x.ShelfRight,x.RightSide),
                        topShelf + k * step - x.ShelfD);
                }
                first = infos[0];
                double lineD = topShelf;                       // «друг за другом»: общая линия поперёк труб — на уровне полки первой марки
                double lastShelf = topShelf + (infos.Count - 1) * step;

                // 4. линии / выноски
                var created = new List<ElementId>();
                if (o.LeaderMode == 0)
                {
                    var style = string.IsNullOrEmpty(o.LineStyle) ? null : SystemLegendService.LineStyles(doc).FirstOrDefault(g => g.Name == o.LineStyle);
                    void DL(XYZ a, XYZ b)
                    {
                        if (a.DistanceTo(b) < U.Mm(1)) return;
                        try
                        {
                            var dc = doc.Create.NewDetailCurve(view, Line.CreateBound(a, b));
                            if (style != null) dc.LineStyle = style;
                            created.Add(dc.Id);
                            lines++;
                        }
                        catch (Exception ex) { throw new InvalidOperationException("Не удалось создать общую линию.",ex); }
                    }
                    var withEl = infos.Where(x => x.ElemPt != null).ToList();
                    if(withEl.Count!=infos.Count)throw new InvalidOperationException("Для общих линий нужны доступные локальные элементы. Используйте режим сохранения выносок.");
                    if (stacked)
                    {
                        // вдоль столбика: от самой дальней трубы до последней полки
                        var ends = withEl.Select(x => Dot(EndOnElement(x, u, lineU), d)).ToList();
                        double a = Math.Min(ends.Count > 0 ? ends.Min() : topShelf, topShelf), b = Math.Max(ends.Count > 0 ? ends.Max() : lastShelf, lastShelf);
                        DL(PV(lineU, a), PV(lineU, b));
                    }
                    else
                    {
                        // поперёк труб на уровне полки первой марки + стойка от начала полки до последней полки
                        var ends = withEl.Select(x => Dot(EndOnElement(x, d, lineD), u)).ToList();
                        if (ends.Count > 0)
                        {
                            double a = Math.Min(ends.Min(), lineU), b = Math.Max(ends.Max(), lineU);
                            DL(PV(a, lineD), PV(b, lineD));
                        }
                        DL(PV(lineU, lineD), PV(lineU, lastShelf));
                    }
                }
                else if (o.LeaderMode == 1)
                {
                    foreach (var x in infos)
                    {
                        if(x.Ref==null||x.ElemPt==null){saved[x.Tag.Id].Restore(x.Tag);leaderFail++;continue;}
                        try
                        {
                            x.Tag.HasLeader = true;
                            if (x.Tag.LeaderEndCondition != LeaderEndCondition.Free)
                            {
                                if (!x.Tag.CanLeaderEndConditionBeAssigned(LeaderEndCondition.Free)) { saved[x.Tag.Id].Restore(x.Tag); leaderFail++; continue; }
                                x.Tag.LeaderEndCondition = LeaderEndCondition.Free;
                            }
                            XYZ end = stacked ? EndOnElement(x, u, lineU) : EndOnElement(x, d, lineD);
                            // излом — на линии начала полок (у полки марки / вверху стойки); ставится всегда заново — без старых изломов
                            XYZ target = end + u * (lineU - Dot(end, u)) + d * ((stacked ? x.ShelfD : lineD) - Dot(end, d));
                            XYZ elbow = target.DistanceTo(end) < U.Mm(1) ? end + (end + u * (lineU - Dot(end, u)) + d * (x.ShelfD - Dot(end, d)) - end) * 0.5 : target;
                            x.Tag.SetLeaderEnd(x.Ref, end);
                            x.Tag.SetLeaderElbow(x.Ref, elbow);
                            leaders++;
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch { saved[x.Tag.Id].Restore(x.Tag); leaderFail++; }
                    }
                }
                else
                {
                    foreach (var x in infos) saved[x.Tag.Id].Restore(x.Tag);   // выноски — как были
                }

                // 5. группа — в марки
                XYZ anchorRef = first.ElemPt == null ? null : stacked ? EndOnElement(first, u, lineU) : EndOnElement(first, d, lineD);
                string gid = groupId ?? Guid.NewGuid().ToString("N");
                for (int i = 0; i < infos.Count; i++)
                    try
                    {
                        GroupData.Write(infos[i].Tag, new GroupData
                        {
                            Group = gid, Stacked = stacked, Index = i, Gap = o.StepMm, Uniform = o.UniformStep, LeaderMode = o.LeaderMode,
                            Ref = i == 0 ? anchorRef : null, Lines = i == 0 ? created : new List<ElementId>()
                        });
                    }
                    catch (Exception ex) { throw new InvalidOperationException("Не удалось записать данные группы марок.",ex); }
                if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил выравнивание.");
            }
            return $"Марок выровнено: {tags.Count} (передвинуто {moved}), шаг между полками {o.StepMm:0.#} мм." +
                   (noShelf > 0 ? $" У {noShelf} марок полка в семействе не найдена — начало полки оценено по габариту без выноски." : "") +
                   (o.LeaderMode == 0 ? $" Линий нарисовано: {lines}." :
                    o.LeaderMode == 1 ? $" Выносок выстроено: {leaders}" + (leaderFail > 0 ? $", не удалось: {leaderFail} (семейство не допускает свободный конец)" : "") + "." : "");
        }

        /// <summary>
        /// «Выровнять между собой»: марки — в линию (полки на уровне полки образца) или в столбец (начала полок на одной вертикали),
        /// выноски — параллельно под заданным углом от начала полки к элементу (90° — перпендикулярно полке; angleDeg &lt; 0 — как у образца).
        /// tagMode: 0 — не двигать, 1 — в линию, 2 — в столбец. leaderMode: 0 — не трогать, 1 — выровнять под углом.
        /// </summary>
        public static string AlignTogether(Document doc, View view, List<IndependentTag> tags, IndependentTag reference,
                                           int tagMode, int leaderMode, double angleDeg)
        {
            if (tags.Count == 0) return "Выберите марки.";
            bool vertical = (reference ?? tags[0]).TagOrientation == TagOrientation.Vertical;
            XYZ u = vertical ? view.UpDirection : view.RightDirection;
            XYZ d = vertical ? view.RightDirection : view.UpDirection.Negate();
            var all = tags.ToList();
            if (reference != null && all.All(t => t.Id != reference.Id)) all.Add(reference);
            ValidateTags(doc,view,all,false);
            int moved = 0, leaders = 0, leaderFail = 0, noShelf = 0;

            using (var tr = new Transaction(doc, "Выровнять марки и выноски"))
            {
                if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать выравнивание.");
                var saved = all.ToDictionary(t => t.Id, LeaderState.Save);
                foreach (var t in all) if(t.HasLeader)t.HasLeader=false;
                doc.Regenerate();

                var infos = new Dictionary<ElementId, TagInfo>();
                foreach (var t in all)
                {
                    var bb = t.get_BoundingBox(view);
                    if(bb==null)throw new InvalidOperationException("Не определён габарит марки; выравнивание отменено.");
                    var ti = new TagInfo { Tag = t, Head = t.TagHeadPosition, Ref = saved[t.Id].Ref };
                    if (bb != null)
                    {
                        var c = new List<XYZ>();
                        foreach (double cx in new[] { bb.Min.X, bb.Max.X })
                            foreach (double cy in new[] { bb.Min.Y, bb.Max.Y })
                                foreach (double cz in new[] { bb.Min.Z, bb.Max.Z })
                                    c.Add(bb.Transform.OfPoint(new XYZ(cx,cy,cz)));
                        ti.U0 = c.Min(p => Dot(p, u)); ti.U1 = c.Max(p => Dot(p, u)); ti.D0 = c.Min(p => Dot(p, d)); ti.D1 = c.Max(p => Dot(p, d));
                    }
                    try
                    {
                        var el = ti.Ref == null ? null : doc.GetElement(ti.Ref);
                        if (el != null && !(el is RevitLinkInstance))
                        {
                            if (el.Location is LocationCurve lc) { ti.ElemCurve = lc.Curve; ti.ElemPt = lc.Curve.Evaluate(0.5, true); }
                            else if (el.Location is LocationPoint lp) ti.ElemPt = lp.Point;
                        }
                    }
                    catch { }
                    MeasureShelf(ti,view,u,d,saved[t.Id]);
                    if(!ti.HasShelf)noShelf++;
                    infos[t.Id] = ti;
                }
                var refInfo = reference != null && infos.ContainsKey(reference.Id) ? infos[reference.Id] : null;

                // 1. марки
                if (tagMode != 0 && refInfo != null)
                    foreach (var t in tags)
                    {
                        if (t.Id == reference.Id) continue;
                        var x = infos[t.Id];
                        double du = tagMode == 2 ? TagShelfEdge.Translation(refInfo.ShelfU0,x.ShelfLeft,x.ShelfRight,x.RightSide) : 0,
                            dd = tagMode == 1 ? refInfo.ShelfD - x.ShelfD : 0;
                        if (Math.Abs(du) < 1e-9 && Math.Abs(dd) < 1e-9) continue;
                        try
                        {
                            var nh = x.Head + u * du + d * dd;
                            t.TagHeadPosition = nh;
                            x.Head = nh; x.ShelfU0 += du; x.ShelfD += dd;
                            x.ShelfLeft += du; x.ShelfRight += du;
                            x.U0 += du; x.U1 += du; x.D0 += dd; x.D1 += dd;
                            moved++;
                        }
                        catch (Exception ex) { throw new InvalidOperationException("Не удалось переместить марку.",ex); }
                    }

                // 2. выноски
                if (leaderMode == 0)
                    foreach (var t in all) saved[t.Id].Restore(t);
                else
                {
                    double ang = angleDeg;
                    if (ang < 0)   // как у образца: угол его выноски от начала полки к концу на элементе
                    {
                        ang = 45;
                        if (refInfo != null)
                        {
                            var rs = saved[reference.Id];
                            XYZ e = rs.End ?? (refInfo.ElemPt != null ? Nearest(refInfo, ShelfPoint(refInfo, u, d)) : null);
                            if (e != null)
                            {
                                XYZ s0 = rs.Elbow ?? ShelfPoint(refInfo, u, d);
                                if(s0.DistanceTo(e)<1e-9)s0=ShelfPoint(refInfo,u,d);
                                double au = Math.Abs(Dot(e, u) - Dot(s0, u)), ad = Math.Abs(Dot(e, d) - Dot(s0, d));
                                if (au + ad > 1e-6) ang = Math.Atan2(ad, au) * 180 / Math.PI;
                            }
                        }
                    }
                    ang = Math.Max(5, Math.Min(90, ang));
                    foreach (var t in all)
                    {
                        if (leaderMode == 0) break;
                        if(reference!=null&&t.Id==reference.Id){saved[t.Id].Restore(t);continue;}
                        var x = infos[t.Id];
                        if (x.Ref == null || x.ElemPt == null) { saved[t.Id].Restore(t); continue; }
                        try
                        {
                            t.HasLeader = true;
                            if (t.LeaderEndCondition != LeaderEndCondition.Free)
                            {
                                if (!t.CanLeaderEndConditionBeAssigned(LeaderEndCondition.Free)) { saved[t.Id].Restore(t); leaderFail++; continue; }
                                t.LeaderEndCondition = LeaderEndCondition.Free;
                            }
                            XYZ s0 = ShelfPoint(x, u, d);
                            XYZ end = EndAtAngle(x, s0, u, d, ang);
                            XYZ elbow = s0 + (end - s0) * 0.5;      // излом посередине — выноска прямая
                            t.SetLeaderEnd(x.Ref, end);
                            t.SetLeaderElbow(x.Ref, elbow);
                            leaders++;
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch { saved[t.Id].Restore(t); leaderFail++; }
                    }
                }
                if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил выравнивание.");
            }
            return (tagMode != 0 ? $"Марок выровнено: {moved}. " : "") +
                   (leaderMode != 0 ? $"Выносок выровнено: {leaders}" + (leaderFail > 0 ? $", не удалось: {leaderFail}" : "") + ". " : "") +
                   (noShelf > 0 ? $"У {noShelf} марок полка в семействе не найдена — край оценён по габариту без выноски." : "");
        }

        /// <summary>Начало полки марки — точка в пространстве (в плоскости марки).</summary>
        static XYZ ShelfPoint(TagInfo x, XYZ u, XYZ d) =>
            x.Head + u * (x.ShelfU0 - Dot(x.Head, u)) + d * (x.ShelfD - Dot(x.Head, d));

        static XYZ Nearest(TagInfo x, XYZ p)
        {
            if(x.ElemCurve is Line l&&l.IsBound)
            {
                XYZ a=l.GetEndPoint(0), dir=l.GetEndPoint(1)-a;
                double square=dir.DotProduct(dir);
                if(square>1e-12)return a+dir*Math.Max(0,Math.Min(1,(p-a).DotProduct(dir)/square));
            }
            return x.ElemPt;
        }

        /// <summary>
        /// Конец выноски на элементе так, чтобы выноска от начала полки шла под углом ang к полке (в сторону элемента).
        /// Для точечного элемента (стояк в плане, арматура) — сам элемент; если луч не попадает в трубу — ближайшая точка.
        /// </summary>
        static XYZ EndAtAngle(TagInfo x, XYZ s0, XYZ u, XYZ d, double ang)
        {
            if (!(x.ElemCurve is Line l)) return x.ElemPt;
            XYZ near = l.Project(s0)?.XYZPoint ?? x.ElemPt;
            double su = Dot(s0, u), sd = Dot(s0, d);
            double hs = Math.Sign(Dot(near, u) - su), vs = Math.Sign(Dot(near, d) - sd);
            if (hs == 0) hs = 1;
            if (vs == 0) return near;                               // труба на уровне полки
            double rad = ang * Math.PI / 180;
            double ru = hs * Math.Cos(rad), rd = vs * Math.Sin(rad);  // направление выноски в осях (u, d)
            XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1);
            double au = Dot(a, u) - su, ad = Dot(a, d) - sd, bu = Dot(b - a, u), bd = Dot(b - a, d);
            // s0 + r·t = a + (b−a)·s   →   решаем в осях вида
            double det = ru * (-bd) - rd * (-bu);
            if (Math.Abs(det) < 1e-9) return near;                  // труба параллельна выноске
            double t = (au * (-bd) - ad * (-bu)) / det;
            double sPar = (ru * ad - rd * au) / det;
            if (t <= 0 || sPar < 0 || sPar > 1) return near;        // луч мимо трубы
            return a + (b - a) * sPar;
        }

        /// <summary>
        /// Полка марки — самая длинная линия семейства вдоль текста (геометрия марки на этом виде): её уровень и начало.
        /// Габарит марки для этого не годится — у семейств поле подписи обычно больше самой надписи.
        /// </summary>
        static void MeasureShelf(TagInfo x,View view,XYZ u,XYZ d,LeaderState previous)
        {
            x.HasShelf=Shelf(x.Tag,view,u,d,out x.ShelfD,out x.ShelfLeft,out x.ShelfRight);
            if(!x.HasShelf)
            {
                x.ShelfD=x.D1;
                x.ShelfLeft=x.U0;
                x.ShelfRight=x.U1;
            }
            XYZ element=x.ElemPt==null?null:Nearest(x,x.Head);
            double? Project(XYZ p)=>p==null?(double?)null:Dot(p,u);
            x.RightSide=TagShelfEdge.Right(x.ShelfLeft,x.ShelfRight,U.Mm(0.5),
                Project(previous.Elbow),Project(previous.End),Project(element));
            x.ShelfU0=TagShelfEdge.Anchor(x.ShelfLeft,x.ShelfRight,x.RightSide);
        }

        static bool Shelf(IndependentTag t, View view, XYZ u, XYZ d, out double shelfD, out double shelfLeft,out double shelfRight)
        {
            shelfD = shelfLeft = shelfRight = 0;
            try
            {
                Line best = null;
                foreach (var l in Lines(t.get_Geometry(new Options { View = view })))
                {
                    if (!l.IsBound || Math.Abs(Dot(l.Direction, u)) < 0.999) continue;
                    // In a family with equal top/bottom frame lines prefer the lower one.
                    if (best == null || l.Length > best.Length+1e-9 ||
                        (Math.Abs(l.Length-best.Length)<1e-9 && Dot(l.GetEndPoint(0),d)>Dot(best.GetEndPoint(0),d))) best = l;
                }
                if (best == null) return false;
                double a = Dot(best.GetEndPoint(0), u), b = Dot(best.GetEndPoint(1), u);
                shelfLeft = Math.Min(a, b);
                shelfRight = Math.Max(a, b);
                shelfD = (Dot(best.GetEndPoint(0), d)+Dot(best.GetEndPoint(1),d))*0.5;
                return true;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch { return false; }
        }

        static IEnumerable<Line> Lines(GeometryElement ge)
        {
            if (ge == null) yield break;
            foreach (GeometryObject g in ge)
            {
                if (g is Line l) yield return l;
                else if (g is GeometryInstance gi)
                    foreach (var x in Lines(gi.GetInstanceGeometry())) yield return x;
            }
        }

        /// <summary>Точка элемента на линии {p·axis = value} (где элемент её пересекает); иначе — ближайшая точка.</summary>
        static XYZ EndOnElement(TagInfo x, XYZ axis, double value)
        {
            if (x.ElemCurve is Line l)
            {
                XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1), dir = b - a;
                double da = Dot(dir, axis);
                if (Math.Abs(da) > 1e-6)
                {
                    double t = Math.Max(0, Math.Min(1, (value - Dot(a, axis)) / da));
                    return a + dir * t;
                }
                var pr = l.Project(x.ElemPt + axis * (value - Dot(x.ElemPt, axis)));
                return pr?.XYZPoint ?? x.ElemPt;
            }
            return x.ElemPt;
        }

        static void DeleteGroupLines(Document doc, List<IndependentTag> tags)
        {
            var ids = new List<ElementId>();
            foreach (var t in tags)
            {
                var g = GroupData.Read(t);
                if (g?.Lines != null) ids.AddRange(g.Lines.Where(id => doc.GetElement(id) != null));
            }
            var own=ids.Distinct().Where(id=>doc.GetElement(id) is DetailCurve dc && dc.OwnerViewId==tags[0].OwnerViewId).ToList();
            if(own.Count>0)doc.Delete(own);
        }

        /// <summary>Сведения о группе выровненных марок — в каждой марке (расширенное хранилище, одна строка).</summary>
        sealed class GroupData
        {
            static readonly Guid SchemaGuid = new Guid("8B1E4D2C-6A37-4F0E-9C51-2D7A3E6F9B14");
            public string Group = "";
            public bool Stacked, Uniform;
            public int Index, LeaderMode;
            public double Gap, Step;
            public XYZ Ref;                                     // только у опорной марки: точка на элементе при выравнивании
            public List<ElementId> Lines = new List<ElementId>(); // только у опорной марки: линии группы

            static Schema GetSchema()
            {
                var s = Schema.Lookup(SchemaGuid);
                if (s != null) return s;
                var b = new SchemaBuilder(SchemaGuid);
                b.SetSchemaName("VKiPT_TagGroup");
                b.SetReadAccessLevel(AccessLevel.Public);
                b.SetWriteAccessLevel(AccessLevel.Public);
                b.AddSimpleField("Data", typeof(string));
                return b.Finish();
            }

            static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

            public static void Write(IndependentTag t, GroupData g)
            {
                var e = new Entity(GetSchema());
                e.Set("Data", string.Join("|", "v3", g.Group, g.Stacked ? "1" : "0", g.Index.ToString(CultureInfo.InvariantCulture), F(g.Gap),
                    g.Uniform ? "1" : "0", g.LeaderMode.ToString(CultureInfo.InvariantCulture),
                    g.Ref == null ? "" : F(g.Ref.X), g.Ref == null ? "" : F(g.Ref.Y), g.Ref == null ? "" : F(g.Ref.Z),
                    string.Join(",", g.Lines.Select(id => id.Value.ToString(CultureInfo.InvariantCulture)))));
                t.SetEntity(e);
            }

            public static GroupData Read(IndependentTag t)
            {
                try
                {
                    var s = Schema.Lookup(SchemaGuid);
                    if (s == null) return null;
                    var e = t.GetEntity(s);
                    if (!e.IsValid()) return null;
                    var p = (e.Get<string>("Data") ?? "").Split('|');
                    if (p.Length < 10 || (p[0] != "v1" && p[0] != "v2" && p[0] != "v3")) return null;
                    var inv = CultureInfo.InvariantCulture;
                    var g = new GroupData
                    {
                        Group = p[1], Stacked = p[2] == "1", Index = int.Parse(p[3], inv), Gap = double.Parse(p[4], inv), Uniform = p[5] == "1",
                        LeaderMode = p[0] == "v1" ? (p[6] == "1" ? 1 : 2) : int.Parse(p[6], inv)
                    };
                    g.Step = p[0] == "v3" ? g.Gap : 0;      // в v3 в этом поле — шаг между полками (мм модели)
                    if (p[7].Length > 0) g.Ref = new XYZ(double.Parse(p[7], inv), double.Parse(p[8], inv), double.Parse(p[9], inv));
                    if (p.Length > 10 && p[10].Length > 0)
                        g.Lines = p[10].Split(',').Select(v => long.TryParse(v, out long l) ? new ElementId(l) : null).Where(x => x != null).ToList();
                    return g;
                }
                catch { return null; }
            }
        }

        /// <summary>Где сейчас точка привязки опорной марки: на сдвинутой трубе — ближайшая к прежней точке; у точечного элемента — его точка.</summary>
        static XYZ CurrentRef(Document doc, IndependentTag t, XYZ oldRef)
        {
            try
            {
                var refs = t.GetTaggedReferences();
                if (refs == null || refs.Count == 0) return null;
                var el = doc.GetElement(refs[0]);
                if (el == null || el is RevitLinkInstance) return null;
                if (el.Location is LocationCurve lc) return lc.Curve.Project(oldRef)?.XYZPoint;
                if (el.Location is LocationPoint lp) return lp.Point;
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Обновить выровненные группы: выделенные марки — их группы; ничего не выделено — все группы на виде.
        /// Опорная марка сдвигается вслед за своим элементом, затем группа выстраивается заново (линии перерисовываются).
        /// </summary>
        public static string Update(UIDocument uidoc)
        {
            var doc = uidoc.Document;
            var view = uidoc.ActiveView;
            var all = new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
                .Select(t => new KeyValuePair<IndependentTag, GroupData>(t, GroupData.Read(t))).Where(x => x.Value != null).ToList();
            if (all.Count == 0) return "На виде нет марок, выровненных плагином. Сначала выровняйте их кнопкой «Друг под другом» или «Друг за другом».";
            var sel = new HashSet<ElementId>(uidoc.Selection.GetElementIds());
            var groups = all.Where(x => sel.Count == 0 || sel.Contains(x.Key.Id)).Select(x => x.Value.Group).Distinct().ToList();
            if (groups.Count == 0) return "Среди выделенных нет марок, выровненных плагином.";
            var current = TagAlignOptions.Load();

            int done = 0, skipped = 0, movedAnchors = 0;
            using (var tg = new TransactionGroup(doc, "Обновить марки"))
            {
                if(tg.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать обновление марок.");
                foreach (var g in groups)
                {
                    var members = all.Where(x => x.Value.Group == g).OrderBy(x => x.Value.Index).ToList();
                    if (members.Count < 2) { skipped++; continue; }
                    var anchor = members[0];
                    if (anchor.Value.Ref != null)
                    {
                        var now = CurrentRef(doc, anchor.Key, anchor.Value.Ref);
                        if (now != null)
                        {
                            XYZ delta = now - anchor.Value.Ref;
                            XYZ dv = view.RightDirection * Dot(delta, view.RightDirection) + view.UpDirection * Dot(delta, view.UpDirection);
                            if (dv.GetLength() > U.Mm(0.5))
                                using (var t = new Transaction(doc, "Сдвиг опорной марки"))
                                {
                                    if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать сдвиг марки.");
                                    anchor.Key.TagHeadPosition = anchor.Key.TagHeadPosition + dv;
                                    if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил сдвиг марки.");
                                    movedAnchors++;
                                }
                        }
                    }
                    var o = new TagAlignOptions
                    {
                        StepMm = anchor.Value.Step > 0 ? anchor.Value.Step : current.StepMm, UniformStep = anchor.Value.Uniform,
                        LeaderMode = anchor.Value.LeaderMode, LineStyle = current.LineStyle
                    };
                    var order = members.Select(x => x.Key).ToList();
                    var result=Align(doc, view, order, anchor.Value.Stacked, o, order, g);
                    if(result.StartsWith("У выбранных")||result.StartsWith("Выберите"))throw new InvalidOperationException(result);
                    done++;
                }
                if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил обновление марок.");
            }
            return $"Обновлено групп марок: {done}" + (movedAnchors > 0 ? $" (сдвинуто вслед за элементами: {movedAnchors})" : "") +
                   (skipped > 0 ? $"; пропущено (в группе осталась одна марка): {skipped}" : "") + ".";
        }
    }
}
