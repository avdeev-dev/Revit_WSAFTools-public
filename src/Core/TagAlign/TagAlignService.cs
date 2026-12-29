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

            static bool SamePoint(XYZ a,XYZ b)=>a==null?b==null:b!=null&&a.DistanceTo(b)<=U.Mm(0.1);

            public void Verify(IndependentTag t)
            {
                var current=Save(t);
                if(current.Has!=Has||(Has&&(current.Cond!=Cond||!SamePoint(current.End,End)||!SamePoint(current.Elbow,Elbow))))
                    throw new InvalidOperationException("Revit не сохранил ожидаемое положение выноски марки.");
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
            if(doc==null||!doc.IsValidObject||doc.IsReadOnly||doc.IsLinked||doc.IsFamilyDocument||
                view==null||!view.IsValidObject||view.Document!=doc||doc.ActiveView.Id!=view.Id||
                tags==null||tags.Count==0||tags.Any(t=>t==null||!t.IsValidObject||t.Document!=doc||
                    t.OwnerViewId!=view.Id||t.Pinned||t.IsOrphaned||t.GroupId!=ElementId.InvalidElementId))
                throw new InvalidOperationException("Выберите незакреплённые марки активного вида вне групп Revit с действительными ссылками.");
            if(tags.Select(t=>t.Id).Distinct().Count()!=tags.Count||tags.Any(t=>t.TagOrientation!=tags[0].TagOrientation)||
                (tags[0].TagOrientation!=TagOrientation.Horizontal&&tags[0].TagOrientation!=TagOrientation.Vertical))
                throw new InvalidOperationException("Выберите разные марки одинаковой ориентации.");
            foreach(var t in tags) TagReference(t);
            if(completeGroups) CheckedGroups(doc,view,tags);
        }

        static string TagReference(IndependentTag t)
        {
            var refs=t.GetTaggedReferences();
            if(refs==null||refs.Count!=1||refs[0]==null)
                throw new InvalidOperationException("Выравнивание поддерживает марки с одной действительной ссылкой.");
            var r=refs[0];
            var el=t.Document.GetElement(r.ElementId);
            if(el==null)throw new InvalidOperationException("Не найден элемент марки.");
            if(el is RevitLinkInstance link)
            {
                var linked=link.GetLinkDocument();
                if(linked==null||linked.GetElement(r.LinkedElementId)==null)
                    throw new InvalidOperationException("Связанный элемент марки недоступен.");
            }
            return r.ConvertToStableRepresentation(t.Document);
        }

        static string Context(Document doc,View view)
        {
            // Records are stored inside the model, not in external settings. A Save As retains
            // the complete model; copies of elements into another document cannot match exact UIDs.
            var project=doc.ProjectInformation?.UniqueId;
            if(string.IsNullOrEmpty(project)||string.IsNullOrEmpty(view.UniqueId))
                throw new InvalidOperationException("Не удалось определить документ и вид группы марок.");
            return project+"/"+view.UniqueId;
        }

        // Revit 2024 ExtensibleStorageFilter is a native quick filter: no managed
        // wrapper expansion/GetEntity for tags which cannot contain this group schema.
        // Malformed records with the same schema still reach GroupData.Read unchanged.
        static List<IndependentTag> ViewTags(Document doc,View view)
        {
            if(Schema.Lookup(GroupData.SchemaGuid)==null)return new List<IndependentTag>();
            using(var collector=new FilteredElementCollector(doc))
                return collector.OfClass(typeof(IndependentTag)).WherePasses(new ElementOwnerViewFilter(view.Id))
                    .WherePasses(new ExtensibleStorageFilter(GroupData.SchemaGuid)).Cast<IndependentTag>().ToList();
        }

        static ILookup<string,(IndependentTag Tag,GroupData Data)> ViewGroupIndex(Document doc,View view) =>
            TagAlignOwnershipPolicy.IndexGroups(ViewTags(doc,view).Select(t=>(Tag:t,Data:GroupData.Read(t)))
                .Where(x=>x.Data!=null),x=>x.Data.Group);

        static List<GroupData> CheckedGroups(Document doc,View view,List<IndependentTag> selected,
            ILookup<string,(IndependentTag Tag,GroupData Data)> readIndex=null)
        {
            var picked=selected.Select(t=>GroupData.Read(t)).Where(g=>g!=null).ToList();
            var groups=new List<GroupData>();
            if(picked.Count==0)return groups;
            // Re-read the view for every independent validation, especially across a
            // transaction boundary. Only callers in an uninterrupted read phase pass a snapshot.
            var all=readIndex??ViewGroupIndex(doc,view);
            var context=Context(doc,view);
            var selectedUids=new HashSet<string>(selected.Select(t=>t.UniqueId),StringComparer.Ordinal);
            foreach(var byGroup in TagAlignOwnershipPolicy.IndexGroups(picked,x=>x.Group))
            {
                var g=byGroup.Key;
                var expected=byGroup.First();
                if(!expected.Proven)
                    throw new InvalidOperationException("Группа сохранена старой версией. Нельзя подтвердить состав и принадлежность линий; марки и линии оставлены без изменений. Эти марки нельзя автоматически перестроить. Для нового выравнивания нужны заново созданные марки; прежние марки и линии проверяйте вручную.");
                var members=all[g].OrderBy(x=>x.Data.Index).ToList();
                var actual=members.Select(x=>x.Tag.UniqueId).ToArray();
                if(!TagAlignOwnershipPolicy.ExactOrder(expected.Members,actual)||
                    !TagAlignOwnershipPolicy.FullSelection(actual,selectedUids)||
                    members.Select((x,i)=>x.Data.Proven && x.Data.Index==i && x.Data.Context==context &&
                        x.Data.Self==x.Tag.UniqueId && x.Data.Reference==TagReference(x.Tag) &&
                        x.Data.SettingsMatch(expected) && TagAlignOwnershipPolicy.ExactOrder(expected.Members,x.Data.Members) &&
                        TagAlignOwnershipPolicy.Exact(expected.LineUids,x.Data.LineUids,0) &&
                        (i==0||x.Data.Ref==null)).Any(ok=>!ok))
                    throw new InvalidOperationException("Состав группы марок изменился или выбрана неполная группа. Выберите все исходные марки; неоднозначная группа оставлена без изменений.");
                if(expected.LeaderMode!=0 && expected.LineUids.Length!=0)
                    throw new InvalidOperationException("Данные линий группы противоречивы.");
                foreach(var uid in expected.LineUids) RequireLine(doc,view,expected,uid);
                groups.Add(members[0].Data);
            }
            var lineUids=groups.SelectMany(g=>g.LineUids).ToArray();
            if(!TagAlignOwnershipPolicy.Exact(lineUids,lineUids,0))
                throw new InvalidOperationException("Одна линия записана в нескольких группах.");
            return groups;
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
            if (tags==null||tags.Count<2)throw new InvalidOperationException("Выберите не меньше двух марок.");
            ValidateTags(doc,view,tags,false);
            var priorGroups=CheckedGroups(doc,view,tags);
            if(fixedOrder!=null && (!TagAlignOwnershipPolicy.ExactOrder(fixedOrder.Select(t=>t.UniqueId),tags.Select(t=>t.UniqueId))||
                priorGroups.Count!=1||priorGroups[0].Group!=groupId))
                throw new InvalidOperationException("Порядок обновления группы не подтверждён.");
            if(o==null||double.IsNaN(o.StepMm)||double.IsInfinity(o.StepMm)||o.StepMm<=0||o.LeaderMode<0||o.LeaderMode>2)
                throw new InvalidOperationException("Некорректные настройки выравнивания.");
            var context=Context(doc,view);
            var references=tags.ToDictionary(t=>t.Id,TagReference);
            bool vertical = tags[0].TagOrientation == TagOrientation.Vertical;
            XYZ u = vertical ? view.UpDirection : view.RightDirection;          // вдоль текста
            XYZ d = vertical ? view.RightDirection : view.UpDirection.Negate(); // «вниз» по столбику
            XYZ n = view.ViewDirection;
            double w = view is ViewPlan vp && vp.GenLevel != null ? vp.GenLevel.ProjectElevation : Dot(view.Origin, n);
            XYZ PV(double uu, double dd) => u * uu + d * dd + n * (w - Dot(u * uu + d * dd, n));   // точка в плоскости вида

            int moved = 0, leaders = 0, leaderFail = 0, lines = 0, noShelf = 0;
            using (var tg = new TransactionGroup(doc,"Проверенное выравнивание марок"))
            {
                if(tg.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать проверку выравнивания.");
                Action verify=null;
            using (var tr = new Transaction(doc, stacked ? "Марки друг под другом" : "Марки друг за другом"))
            {
                if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать выравнивание.");

                ModelEditSafety.Attach(tr);
                // Only exact, locally owned, unchanged lines; reject cascade before committing.
                var deleted=DeleteGroupLines(doc,view,priorGroups);

                // 1. выноски — на время выключить: габарит марки нужен без выноски (иначе шаг становится длиной выноски)
                var saved = tags.ToDictionary(t => t.Id, LeaderState.Save);
                var expectedLeaders=new Dictionary<ElementId,LeaderState>(saved);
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
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch { }
                    MeasureShelf(ti,view,u,d,saved[t.Id]);
                    infos.Add(ti);
                }
                noShelf = infos.Count(x => !x.HasShelf);
                if (infos.Count < 2)
                {
                    throw new InvalidOperationException("У выбранных марок не удалось определить размеры на виде.");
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
                var expectedLines=new Dictionary<ElementId,(XYZ A,XYZ B,ElementId Style)>();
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
                            expectedLines[dc.Id]=(a,b,style?.Id);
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
                            expectedLeaders[x.Tag.Id]=new LeaderState{Has=true,Cond=LeaderEndCondition.Free,Ref=x.Ref,End=end,Elbow=elbow};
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

                if(o.LeaderMode==0)
                    foreach(var x in infos)expectedLeaders[x.Tag.Id]=new LeaderState{Has=false};
                // 5. группа — в марки
                XYZ anchorRef = first.ElemPt == null ? null : stacked ? EndOnElement(first, u, lineU) : EndOnElement(first, d, lineD);
                string gid = groupId ?? Guid.NewGuid().ToString("N");
                doc.Regenerate();
                var memberUids=infos.Select(x=>x.Tag.UniqueId).ToArray();
                var lineUids=created.Select(id=>doc.GetElement(id).UniqueId).ToArray();
                void VerifyLines()
                {
                    foreach(var pair in expectedLines)
                    {
                        var dc=doc.GetElement(pair.Key) as DetailCurve;
                        if(dc==null||!(dc.GeometryCurve is Line l)||!l.IsBound||dc.OwnerViewId!=view.Id||
                            (pair.Value.Style!=null&&dc.LineStyle?.Id!=pair.Value.Style))
                            throw new InvalidOperationException("Revit не подтвердил новую линию группы.");
                        var a=l.GetEndPoint(0);var b=l.GetEndPoint(1);
                        bool Near(XYZ x,XYZ y)=>x.DistanceTo(y)<=U.Mm(0.1);
                        if(!((Near(a,pair.Value.A)&&Near(b,pair.Value.B))||(Near(a,pair.Value.B)&&Near(b,pair.Value.A))))
                            throw new InvalidOperationException("Revit изменил геометрию новой линии группы.");
                    }
                }
                VerifyLines();
                foreach(var id in created)
                    WriteLine((DetailCurve)doc.GetElement(id),context,gid);
                for (int i = 0; i < infos.Count; i++)
                    try
                    {
                        GroupData.Write(infos[i].Tag, new GroupData
                        {
                            Group = gid, Stacked = stacked, Index = i, Gap = o.StepMm, Uniform = o.UniformStep, LeaderMode = o.LeaderMode,
                            Ref = i == 0 ? anchorRef : null, Context=context, Self=infos[i].Tag.UniqueId,
                            Reference=references[infos[i].Tag.Id], Members=memberUids, LineUids=lineUids, Proven=true
                        });
                    }
                    catch (Exception ex) { throw new InvalidOperationException("Не удалось записать данные группы марок.",ex); }
                verify=()=>{
                    if(deleted.Any(id=>doc.GetElement(id)!=null))
                        throw new InvalidOperationException("Revit не удалил прежние линии группы.");
                    foreach(var x in infos)
                        if(!x.Tag.IsValidObject||x.Tag.TagHeadPosition.DistanceTo(x.Head)>U.Mm(0.1)||
                            TagReference(x.Tag)!=references[x.Tag.Id])
                            throw new InvalidOperationException("Revit изменил положение или ссылку марки.");
                    VerifyLines();
                    foreach(var x in infos)expectedLeaders[x.Tag.Id].Verify(x.Tag);
                    var actual=CheckedGroups(doc,view,tags);
                    if(actual.Count!=1||actual[0].Group!=gid||!TagAlignOwnershipPolicy.ExactOrder(memberUids,actual[0].Members)||
                        !TagAlignOwnershipPolicy.Exact(lineUids,actual[0].LineUids,0))
                        throw new InvalidOperationException("Revit не сохранил точный состав группы.");
                };
                verify();
                if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил выравнивание.");
            }
                verify();
                if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил группу выравнивания.");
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
            if(tags==null||tags.Count==0)throw new InvalidOperationException("Выберите марки.");
            if(tagMode<0||tagMode>2||leaderMode<0||leaderMode>1||
                ((tagMode!=0||angleDeg<0&&leaderMode!=0)&&reference==null))
                throw new InvalidOperationException("Не задана действительная марка-образец.");
            bool vertical = (reference ?? tags[0]).TagOrientation == TagOrientation.Vertical;
            XYZ u = vertical ? view.UpDirection : view.RightDirection;
            XYZ d = vertical ? view.RightDirection : view.UpDirection.Negate();
            var all = tags.ToList();
            if (reference != null && all.All(t => t.Id != reference.Id)) all.Add(reference);
            ValidateTags(doc,view,all,false);
            var verifiedGroups=new HashSet<string>();
            ILookup<string,(IndependentTag Tag,GroupData Data)> readIndex=null;
            foreach(var tag in tags)
            {
                bool sample=reference!=null&&tag.Id==reference.Id;
                bool changesRequested=tagMode!=0||leaderMode!=0;
                if(sample||!changesRequested)continue; // sample is measured and restored, never a target
                var group=GroupData.Read(tag);
                if(!TagAlignOwnershipPolicy.CanAlignIndividually(sample,changesRequested,group!=null,
                    group?.Proven??false,group?.LineUids.Length??0))
                    throw new InvalidOperationException("Марка входит в прежнюю или выровненную общими линиями группу. Отдельное выравнивание нарушит линии группы. Используйте «Обновить марки» для подтверждённой полной группы; старые марки и линии проверяйте вручную.");
                // A seemingly line-free record alone is not proof: confirm the whole roster
                // and all its matching records before allowing a member to move independently.
                if(group!=null&&verifiedGroups.Add(group.Group))
                {
                    var roster=group.Members.Select(uid=>doc.GetElement(uid) as IndependentTag).ToList();
                    if(roster.Any(t=>t==null))
                        throw new InvalidOperationException("Не найден полный состав группы марок. Отдельное выравнивание отменено.");
                    if(readIndex==null)readIndex=ViewGroupIndex(doc,view);
                    var checkedGroups=CheckedGroups(doc,view,roster,readIndex);
                    if(checkedGroups.Count!=1||checkedGroups[0].Group!=group.Group||checkedGroups[0].LineUids.Length!=0)
                        throw new InvalidOperationException("Принадлежность марки группе без общих линий не подтверждена.");
                }
            }
            readIndex=null; // no read-phase ownership snapshot survives a write
            if(tagMode==0&&leaderMode==0)return "Изменения не выбраны; марки оставлены без изменений.";
            int moved = 0, leaders = 0, leaderFail = 0, noShelf = 0;

            var references=all.ToDictionary(t=>t.Id,TagReference);
            using(var tg=new TransactionGroup(doc,"Проверенное выравнивание марок и выносок"))
            {
                if(tg.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать проверку выравнивания.");
                Action verify=null;
            using (var tr = new Transaction(doc, "Выровнять марки и выноски"))
            {
                if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать выравнивание.");
                ModelEditSafety.Attach(tr);
                var saved = all.ToDictionary(t => t.Id, LeaderState.Save);
                var expectedLeaders=new Dictionary<ElementId,LeaderState>(saved);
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
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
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
                        if (x.Ref == null || x.ElemPt == null) { saved[t.Id].Restore(t); leaderFail++; continue; }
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
                            expectedLeaders[t.Id]=new LeaderState{Has=true,Cond=LeaderEndCondition.Free,Ref=x.Ref,End=end,Elbow=elbow};
                            leaders++;
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch { saved[t.Id].Restore(t); leaderFail++; }
                    }
                }
                doc.Regenerate();
                verify=()=>{
                    foreach(var x in infos.Values)
                    {
                        if(!x.Tag.IsValidObject||x.Tag.TagHeadPosition.DistanceTo(x.Head)>U.Mm(0.1)||TagReference(x.Tag)!=references[x.Tag.Id])
                            throw new InvalidOperationException("Revit не подтвердил положение или ссылку марки.");
                        expectedLeaders[x.Tag.Id].Verify(x.Tag);
                    }
                };
                verify();
                if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил выравнивание.");
            }
                verify();
                if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил группу выравнивания.");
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

        static List<ElementId> DeleteGroupLines(Document doc,View view,List<GroupData> groups)
        {
            var ids=groups.SelectMany(g=>g.LineUids.Select(uid=>RequireLine(doc,view,g,uid).Id)).ToList();
            if(ids.Count==0)return ids;
            var actual=doc.Delete(ids);
            if(actual==null||!TagAlignOwnershipPolicy.Exact(ids.Select(x=>x.Value.ToString(CultureInfo.InvariantCulture)),
                actual.Select(x=>x.Value.ToString(CultureInfo.InvariantCulture)),1))
                throw new InvalidOperationException("Удаление линий повлияло на другие элементы. Операция отменена.");
            return ids;
        }

        static readonly Guid LineSchemaGuid=new Guid("1244D05A-C68E-4389-A759-597EE0E1E36B");

        static Schema DataSchema(Guid guid,string name)
        {
            var s=Schema.Lookup(guid);
            if(s!=null)return s;
            var b=new SchemaBuilder(guid);
            b.SetSchemaName(name);
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("Data",typeof(string));
            return b.Finish();
        }

        static string ReadData(Element el,Guid guid)
        {
            var s=Schema.Lookup(guid);
            if(s==null)return null;
            var e=el.GetEntity(s);
            return e.IsValid()?e.Get<string>("Data"):null;
        }

        static void WriteData(Element el,Guid guid,string name,string value)
        {
            var e=new Entity(DataSchema(guid,name));
            e.Set("Data",value);
            el.SetEntity(e);
        }

        static string F(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
        static string Point(XYZ p)=>string.Join(",",F(p.X),F(p.Y),F(p.Z));

        static string ColorKey(Autodesk.Revit.DB.Color c)=>c==null||!c.IsValid?"-":$"{c.Red},{c.Green},{c.Blue}";

        static string Fingerprint(DetailCurve dc)
        {
            if(!(dc.GeometryCurve is Line l)||!l.IsBound||dc.Pinned||dc.GroupId!=ElementId.InvalidElementId||
                dc.LineStyle==null||dc.GetDependentElements(null).Any(id=>id!=dc.Id))
                throw new InvalidOperationException("Линия закреплена, изменена, сгруппирована или имеет зависимые элементы.");
            var ends=new[]{Point(l.GetEndPoint(0)),Point(l.GetEndPoint(1))};
            Array.Sort(ends,StringComparer.Ordinal);
            var view=dc.Document.GetElement(dc.OwnerViewId) as View;
            if(view==null||dc.IsHidden(view))
                throw new InvalidOperationException("Линия скрыта или её вид недоступен.");
            using(var ogs=view.GetElementOverrides(dc.Id))
            {
                // Capture all element-level Revit 2024 overrides, not just line style/geometry.
                return string.Join(";",dc.LineStyle.UniqueId,ends[0],ends[1],
                    ogs.ProjectionLinePatternId.Value,ColorKey(ogs.ProjectionLineColor),ogs.ProjectionLineWeight,
                    ogs.CutLinePatternId.Value,ColorKey(ogs.CutLineColor),ogs.CutLineWeight,
                    ogs.CutForegroundPatternId.Value,ColorKey(ogs.CutForegroundPatternColor),ogs.IsCutForegroundPatternVisible,
                    ogs.CutBackgroundPatternId.Value,ColorKey(ogs.CutBackgroundPatternColor),ogs.IsCutBackgroundPatternVisible,
                    ogs.SurfaceForegroundPatternId.Value,ColorKey(ogs.SurfaceForegroundPatternColor),ogs.IsSurfaceForegroundPatternVisible,
                    ogs.SurfaceBackgroundPatternId.Value,ColorKey(ogs.SurfaceBackgroundPatternColor),ogs.IsSurfaceBackgroundPatternVisible,
                    ogs.Transparency,ogs.DetailLevel,ogs.Halftone);
            }
        }

        static void WriteLine(DetailCurve dc,string context,string group)
        {
            WriteData(dc,LineSchemaGuid,"WFAS_TagAlignLine",string.Join("|","v1",context,group,dc.UniqueId,Fingerprint(dc)));
        }

        static DetailCurve RequireLine(Document doc,View view,GroupData group,string uid)
        {
            var dc=doc.GetElement(uid) as DetailCurve;
            if(dc==null||!dc.IsValidObject||dc.Document!=doc||dc.OwnerViewId!=view.Id||dc.UniqueId!=uid)
                throw new InvalidOperationException("Не найдена исходная линия группы; обновление отменено.");
            var p=(ReadData(dc,LineSchemaGuid)??"").Split('|');
            if(p.Length!=5||p[0]!="v1"||!TagAlignOwnershipPolicy.OwnLine(Context(doc,view),group.Group,uid,Fingerprint(dc),
                p[1],p[2],p[3],p[4]))
                throw new InvalidOperationException("Линия группы не подтверждена или изменена вручную; обновление отменено.");
            return dc;
        }

        /// <summary>v4: exact model/view, ordered original members, their references and owned line UIDs.
        /// Older records are recognized, never silently promoted to ownership evidence.</summary>
        sealed class GroupData
        {
            internal static readonly Guid SchemaGuid=new Guid("8B1E4D2C-6A37-4F0E-9C51-2D7A3E6F9B14");
            public string Group="",Context="",Self="",Reference="";
            public bool Stacked,Uniform,Proven;
            public int Index,LeaderMode;
            public double Gap,Step;
            public XYZ Ref;
            public string[] Members=Array.Empty<string>(),LineUids=Array.Empty<string>();

            public bool SettingsMatch(GroupData other)=>Stacked==other.Stacked&&Uniform==other.Uniform&&
                Step==other.Step&&LeaderMode==other.LeaderMode;

            static string Encode(string s)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s??""));
            static string Decode(string s)=>Encoding.UTF8.GetString(Convert.FromBase64String(s));

            public static void Write(IndependentTag t,GroupData g)
            {
                WriteData(t,SchemaGuid,"VKiPT_TagGroup",string.Join("|","v4",g.Group,g.Stacked?"1":"0",
                    g.Index.ToString(CultureInfo.InvariantCulture),F(g.Gap),g.Uniform?"1":"0",
                    g.LeaderMode.ToString(CultureInfo.InvariantCulture),g.Ref==null?"":F(g.Ref.X),
                    g.Ref==null?"":F(g.Ref.Y),g.Ref==null?"":F(g.Ref.Z),Encode(g.Context),g.Self,
                    Encode(g.Reference),string.Join(",",g.Members),string.Join(",",g.LineUids)));
            }

            public static GroupData Read(IndependentTag t)
            {
                var raw=ReadData(t,SchemaGuid);
                if(raw==null)return null;
                var p=raw.Split('|');
                // Even malformed records are marked unproven, not treated as fresh tags.
                var g=new GroupData{Group=p.Length>1&&!string.IsNullOrWhiteSpace(p[1])?p[1]:"invalid:"+t.UniqueId};
                if(p.Length!=15||p[0]!="v4")return g;
                try
                {
                    if(!Guid.TryParseExact(g.Group,"N",out _)||(p[2]!="0"&&p[2]!="1")||(p[5]!="0"&&p[5]!="1"))return g;
                    var inv=CultureInfo.InvariantCulture;
                    g.Stacked=p[2]=="1";g.Index=int.Parse(p[3],inv);g.Gap=g.Step=double.Parse(p[4],inv);
                    g.Uniform=p[5]=="1";g.LeaderMode=int.Parse(p[6],inv);
                    if(g.Index<0||g.Step<=0||double.IsNaN(g.Step)||double.IsInfinity(g.Step)||g.LeaderMode<0||g.LeaderMode>2)return g;
                    if(p[7].Length>0||p[8].Length>0||p[9].Length>0)
                    {
                        var xyz=p.Skip(7).Take(3).Select(v=>double.Parse(v,inv)).ToArray();
                        if(xyz.Any(v=>double.IsNaN(v)||double.IsInfinity(v)))return g;
                        g.Ref=new XYZ(xyz[0],xyz[1],xyz[2]);
                    }
                    g.Context=Decode(p[10]);g.Self=p[11];g.Reference=Decode(p[12]);
                    g.Members=p[13].Split(',');g.LineUids=p[14].Length==0?Array.Empty<string>():p[14].Split(',');
                    g.Proven=!string.IsNullOrEmpty(g.Context)&&!string.IsNullOrEmpty(g.Self)&&!string.IsNullOrEmpty(g.Reference)&&
                        TagAlignOwnershipPolicy.Exact(g.Members,g.Members,2)&&TagAlignOwnershipPolicy.Exact(g.LineUids,g.LineUids,0);
                }
                catch(FormatException){}
                catch(OverflowException){}
                return g;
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
            var all = ViewTags(doc,view)
                .Select(t => new KeyValuePair<IndependentTag, GroupData>(t, GroupData.Read(t))).Where(x => x.Value != null).ToList();
            if (all.Count == 0) return "На виде нет марок, выровненных плагином. Сначала выровняйте их кнопкой «Друг под другом» или «Друг за другом».";
            var sel = new HashSet<ElementId>(uidoc.Selection.GetElementIds());
            var byGroup = TagAlignOwnershipPolicy.IndexGroups(all,x=>x.Value.Group);
            var groups = all.Where(x => sel.Count == 0 || sel.Contains(x.Key.Id)).Select(x => x.Value.Group).Distinct().ToList();
            if (groups.Count == 0) return "Среди выделенных нет марок, выровненных плагином.";
            var current = TagAlignOptions.Load();

            int done = 0, movedAnchors = 0;
            var skipped=new List<string>();
            var warnings=new List<string>();
            using (var tg = new TransactionGroup(doc, "Обновить марки"))
            {
                if(tg.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать обновление марок.");
                foreach (var g in groups)
                {
                    var members = byGroup[g].OrderBy(x => x.Value.Index).ToList();
                    var order=members.Select(x=>x.Key).ToList();
                    try
                    {
                        // Selecting any saved member is an explicit request to update its entire group.
                        // Validate the full actual roster, never the UI subset.
                        if(members.Count<2)
                            throw new InvalidOperationException("Не найден полный состав группы марок.");
                        ValidateTags(doc,view,order,true);
                    }
                    catch(InvalidOperationException ex){skipped.Add(ex.Message);continue;}
                    var anchor = members[0];
                    if (anchor.Value.Ref != null)
                    {
                        var now = CurrentRef(doc, anchor.Key, anchor.Value.Ref);
                        if(now==null){skipped.Add("Не найдена исходная точка привязки опорной марки.");continue;}
                        {
                            XYZ delta = now - anchor.Value.Ref;
                            XYZ dv = view.RightDirection * Dot(delta, view.RightDirection) + view.UpDirection * Dot(delta, view.UpDirection);
                            if (dv.GetLength() > U.Mm(0.5))
                                using (var t = new Transaction(doc, "Сдвиг опорной марки"))
                                {
                                    if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать сдвиг марки.");
                                    ModelEditSafety.Attach(t);
                                    var target=anchor.Key.TagHeadPosition+dv;
                                    anchor.Key.TagHeadPosition=target;
                                    if(t.Commit()!=TransactionStatus.Committed||anchor.Key.TagHeadPosition.DistanceTo(target)>U.Mm(0.1))
                                        throw new InvalidOperationException("Revit не подтвердил сдвиг марки.");
                                    movedAnchors++;
                                }
                        }
                    }
                    var o = new TagAlignOptions
                    {
                        StepMm = anchor.Value.Step > 0 ? anchor.Value.Step : current.StepMm, UniformStep = anchor.Value.Uniform,
                        LeaderMode = anchor.Value.LeaderMode, LineStyle = current.LineStyle
                    };
                    string result=Align(doc,view,order,anchor.Value.Stacked,o,order,g);
                    if(result.Contains("не удалось")||result.Contains("полка в семействе не найдена"))
                        warnings.Add(result);
                    done++;
                }
                if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил обновление марок.");
            }
            return $"Обновлено групп марок: {done}" + (movedAnchors > 0 ? $" (сдвинуто вслед за элементами: {movedAnchors})" : "") +
                   (skipped.Count>0?$"; пропущено групп: {skipped.Count}. Причины: "+string.Join(" ",skipped.Distinct()):".")+(warnings.Count>0?" Предупреждения: "+string.Join(" ",warnings.Distinct()):"");
        }
    }
}
