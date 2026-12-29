using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    public class LinkInfo
    {
        public RevitLinkType Type;
        public List<RevitLinkInstance> Instances = new List<RevitLinkInstance>();
        public string TypeName, Title, Group;
        public bool Loaded;
        public override string ToString() => TypeName;
    }

    public class LinkCategory
    {
        public ElementId Id; public string Name;
        public override string ToString() => Name;
    }

    public enum LinkOp { Hide, Show, HalftoneOn, HalftoneOff, ByHost, ByLinkView, Reset, HideInLinks }

    /// <summary>Операции со связями на видах (то, что позволяет Revit API).</summary>
    public static class LinkService
    {
        // ------------------------------------------------------------ чтение

        public static List<LinkInfo> ReadLinks(Document doc, LinkSettings s)
        {
            // Resolve each instance type once, not once for every link type.
            var instances = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToLookup(i=>i.GetTypeId());
            var list = new List<LinkInfo>();
            foreach (RevitLinkType t in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)))
            {
                if (t.IsNestedLink) continue;
                var li = new LinkInfo { Type = t, TypeName = t.Name };
                li.Instances = instances[t.Id].ToList();
                var ld = li.Instances.Select(i => i.GetLinkDocument()).FirstOrDefault(d => d != null);
                li.Loaded = ld != null;
                li.Title = ld?.Title ?? System.IO.Path.GetFileNameWithoutExtension(t.Name);
                li.Group = s.GroupOf(li.TypeName, li.Title);
                list.Add(li);
            }
            return list.OrderBy(l => l.TypeName, NaturalComparer.Instance).ToList();
        }

        static readonly BuiltInCategory[] Common =
        {
            BuiltInCategory.OST_Grids, BuiltInCategory.OST_Levels, BuiltInCategory.OST_RevisionClouds,
            BuiltInCategory.OST_RevisionCloudTags, BuiltInCategory.OST_TextNotes, BuiltInCategory.OST_Dimensions,
            BuiltInCategory.OST_SpotElevations, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Elev,
            BuiltInCategory.OST_Callouts, BuiltInCategory.OST_GenericAnnotation, BuiltInCategory.OST_Rooms,
            BuiltInCategory.OST_Areas, BuiltInCategory.OST_CLines
        };

        /// <summary>Категории для переключения: оси, уровни, облака, тексты и все категории марок.</summary>
        public static List<LinkCategory> Categories(Document doc)
        {
            var res = new List<LinkCategory>();
            var seen = new HashSet<long>();
            foreach (var bic in Common)
            {
                Category c = null;
                try { c = Category.GetCategory(doc, bic); } catch { }
                if (c != null && seen.Add(c.Id.Value)) res.Add(new LinkCategory { Id = c.Id, Name = c.Name });
            }
            var tags = new List<LinkCategory>();
            foreach (Category c in doc.Settings.Categories)
                if (c.CategoryType == CategoryType.Annotation && c.IsTagCategory && seen.Add(c.Id.Value))
                    tags.Add(new LinkCategory { Id = c.Id, Name = c.Name });
            res.AddRange(tags.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase));
            return res;
        }

        // ------------------------------------------------------------ предупреждения

        static string ModeName(LinkVisibility v) =>
            v == LinkVisibility.ByLinkView ? "«По связанному виду»" : v == LinkVisibility.Custom ? "«Пользовательский»" : "«По основному виду»";

        static LinkVisibility ModeOf(View v, ElementId id)
        {
            try { return v.GetLinkOverrides(id)?.LinkVisibilityType ?? LinkVisibility.ByHostView; }
            catch { return LinkVisibility.ByHostView; }
        }

        /// <summary>
        /// Предупреждения: шаблон вида, связи с собственными настройками видимости/графики,
        /// скрытые связи; для категорий — кого ещё затронет скрытие через основной вид.
        /// </summary>
        public static List<string> Check(Document doc, IList<View> views, List<LinkInfo> chosen, List<LinkInfo> all, LinkOp op)
        {
            var w = new List<string>();
            foreach (var v in views)
            {
                if (v.ViewTemplateId != ElementId.InvalidElementId)
                    w.Add($"Вид «{v.Name}»: управляется шаблоном «{doc.GetElement(v.ViewTemplateId)?.Name}» — часть настроек может быть заблокирована.");

                foreach (var li in chosen)
                    foreach (var inst in li.Instances)
                    {
                        bool hidden = false;
                        try { hidden = inst.IsHidden(v); } catch { }
                        if (hidden && op != LinkOp.Show) w.Add($"Вид «{v.Name}»: связь «{li.TypeName}» скрыта на виде.");

                        var mode = ModeOf(v, inst.Id);
                        if (mode == LinkVisibility.ByHostView) mode = ModeOf(v, li.Type.Id);
                        if (mode != LinkVisibility.ByHostView)
                            w.Add($"Вид «{v.Name}»: у связи «{li.TypeName}» заданы свои параметры видимости/графики — режим {ModeName(mode)}.");

                        try
                        {
                            var o = v.GetElementOverrides(inst.Id);
                            if (o.Halftone && op != LinkOp.HalftoneOff && op != LinkOp.HalftoneOn && op != LinkOp.HideInLinks)
                                w.Add($"Вид «{v.Name}»: связь «{li.TypeName}» уже показана полутоном.");
                        }
                        catch { }
                    }

            }
            return w.Distinct().ToList();
        }

        // ------------------------------------------------------------ применение

        public static List<string> Apply(Document doc, IList<View> views, List<LinkInfo> chosen, LinkOp op,
                                         string linkedViewPattern)
        {
            VfScopeGuard.Require(doc,views);
            var log = new List<string>();
            int ok = 0, fail = 0;
            using (var t = new Transaction(doc, "Настройки связанных файлов"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать настройку связей.");
                var guard=ModelEditSafety.Attach(t);
                // One operation-local lookup. No linked-document/view API objects survive this call.
                var linkedViews=new LinkedViewSearch(linkedViewPattern);

                foreach (var v in views)
                {
                    foreach (var li in chosen)
                        foreach (var inst in li.Instances)
                        {
                            try
                            {
                                switch (op)
                                {
                                    case LinkOp.Hide:
                                        if (!inst.IsHidden(v) && inst.CanBeHidden(v)) v.HideElements(new List<ElementId> { inst.Id });
                                        break;
                                    case LinkOp.Show:
                                        if (inst.IsHidden(v)) v.UnhideElements(new List<ElementId> { inst.Id });
                                        break;
                                    case LinkOp.HalftoneOn:
                                    case LinkOp.HalftoneOff:
                                        var o = v.GetElementOverrides(inst.Id);
                                        o.SetHalftone(op == LinkOp.HalftoneOn);
                                        v.SetElementOverrides(inst.Id, o);
                                        break;
                                    case LinkOp.ByHost:
                                        SetByHost(v, inst, li);
                                        break;
                                    case LinkOp.ByLinkView:
                                        var linkDoc=inst.GetLinkDocument();
                                        var lv=linkedViews.Find(linkDoc,v);
                                        if (lv == null)
                                        {
                                            log.Add($"«{v.Name}»: в связи «{li.TypeName}» нет вида типа {v.ViewType} с «{linkedViewPattern}» в имени" +
                                                    (linkDoc == null ? " (связь выгружена)." : "."));
                                            fail++;
                                            continue;
                                        }
                                        var live=linkDoc.GetElement(new ElementId(lv.Id)) as View;
                                        if(live==null||live.UniqueId!=lv.UniqueId||live.Name!=lv.Name||live.ViewType!=v.ViewType||live.IsTemplate)
                                            throw new InvalidOperationException("Вид связанной модели изменился; повторите операцию.");
                                        v.SetLinkOverrides(inst.Id, new RevitLinkGraphicsSettings
                                        {
                                            LinkVisibilityType = LinkVisibility.ByLinkView,
                                            LinkedViewId = live.Id
                                        });
                                        log.Add($"«{v.Name}»: «{li.TypeName}» → вид связи «{lv.Name}».");
                                        break;
                                    case LinkOp.Reset:
                                        try { v.RemoveLinkOverrides(inst.Id); } catch { }
                                        v.SetElementOverrides(inst.Id, new OverrideGraphicSettings());
                                        if (inst.IsHidden(v)) v.UnhideElements(new List<ElementId> { inst.Id });
                                        break;
                                }
                                ok++;
                            }
                            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                fail++;
                                string tmpl = v.ViewTemplateId != ElementId.InvalidElementId ? $" (шаблон «{doc.GetElement(v.ViewTemplateId)?.Name}»)" : "";
                                log.Add($"«{v.Name}» / «{li.TypeName}»: {ex.Message}{tmpl}");
                            }
                        }
                }
                if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit отменил настройку связей. "+guard.Reason);
            }
            log.Add($"Готово: успешно {ok}, ошибок {fail}.");
            return log;
        }

        /// <summary>Перевести связь в «По основному виду» (с учётом переопределений на уровне типа связи).</summary>
        static void SetByHost(View v, RevitLinkInstance inst, LinkInfo li)
        {
            if (ModeOf(v, inst.Id) != LinkVisibility.ByHostView || ModeOf(v, li.Type.Id) != LinkVisibility.ByHostView)
                v.SetLinkOverrides(inst.Id, new RevitLinkGraphicsSettings { LinkVisibilityType = LinkVisibility.ByHostView });
        }

        /// <summary>Вид того же типа и шаблона имени; для планов — прежний выбор уровня.
        /// Каталог связан с точным Document, а не с именем файла, и существует только внутри Apply.</summary>
        sealed class LinkedViewSearch
        {
            internal sealed class Fact { internal long Id;internal string Name,UniqueId; }
            readonly string pattern;
            readonly VisibilityOperationMemo<Document,ILookup<ViewType,long>> byDocument=new VisibilityOperationMemo<Document,ILookup<ViewType,long>>();
            readonly VisibilityOperationMemo<(Document doc,ViewType type),List<Fact>> byType=new VisibilityOperationMemo<(Document,ViewType),List<Fact>>();
            readonly VisibilityOperationMemo<(Document doc,long id),VisibilityLinkedLevel> levels=new VisibilityOperationMemo<(Document,long),VisibilityLinkedLevel>();
            readonly VisibilityOperationMemo<(Document doc,long host),Fact> choices=new VisibilityOperationMemo<(Document,long),Fact>();
            internal LinkedViewSearch(string pattern){this.pattern=pattern;}
            internal Fact Find(Document linkDoc,View host)
            {
                if(linkDoc==null)return null;
                return choices.Get((linkDoc,host.Id.Value),()=>Choose(linkDoc,host));
            }
            Fact Choose(Document linkDoc,View host)
            {
                // The linked documents are read-only here. Keep scalar IDs/facts, not live
                // View/Level objects, while host view overrides are written in this call.
                var cands=byType.Get((linkDoc,host.ViewType),()=>byDocument.Get(linkDoc,()=>
                    new FilteredElementCollector(linkDoc).OfClass(typeof(View)).Cast<View>()
                        .Where(v=>!v.IsTemplate).ToLookup(v=>v.ViewType,v=>v.Id.Value))[host.ViewType]
                    .Select(id=>linkDoc.GetElement(new ElementId(id)) as View)
                    .Where(v=>v!=null&&(string.IsNullOrEmpty(pattern)||v.Name.IndexOf(pattern,StringComparison.CurrentCultureIgnoreCase)>=0))
                    .Select(v=>new Fact{Id=v.Id.Value,Name=v.Name,UniqueId=v.UniqueId}).ToList());
                if(cands.Count==0)return null;
                var hostLevel=(host as ViewPlan)?.GenLevel;
                return VisibilityOperationIndex.ChooseLinkedView(cands,hostLevel?.Name,hostLevel?.ProjectElevation,f=>
                    levels.Get((linkDoc,f.Id),()=>{
                        var lv=(linkDoc.GetElement(new ElementId(f.Id)) as ViewPlan)?.GenLevel;
                        return lv==null?null:new VisibilityLinkedLevel{Name=lv.Name,Elevation=lv.ProjectElevation};
                    }));
            }
        }

        // ------------------------------------------------------------ рабочие наборы (во всём проекте)

        public class WsInfo { public string Name; public int Links; public int Open; }

        /// <summary>Пользовательские рабочие наборы выбранных связей (по имени) и сколько из них сейчас открыто.</summary>
        public static List<WsInfo> ReadWorksets(List<LinkInfo> links, List<string> log)
        {
            var map = new Dictionary<string, WsInfo>();
            foreach (var li in links)
            {
                try
                {
                    ModelPath mp = li.Type.GetExternalFileReference()?.GetAbsolutePath();
                    if (mp == null) { log.Add($"«{li.TypeName}»: не удалось определить путь к файлу."); continue; }
                    var infos = WorksharingUtils.GetUserWorksetInfo(mp);
                    Document ld = li.Instances.Select(i => i.GetLinkDocument()).FirstOrDefault(d => d != null);
                    var open = new HashSet<string>();
                    if (ld != null && ld.IsWorkshared)
                        foreach (Workset w in new FilteredWorksetCollector(ld).OfKind(WorksetKind.UserWorkset))
                            if (w.IsOpen) open.Add(w.Name);
                    foreach (var wp in infos)
                    {
                        if (!map.TryGetValue(wp.Name, out var wi)) map[wp.Name] = wi = new WsInfo { Name = wp.Name };
                        wi.Links++;
                        if (open.Contains(wp.Name)) wi.Open++;
                    }
                }
                catch (Exception ex) { log.Add($"«{li.TypeName}»: рабочие наборы недоступны — {ex.Message}"); }
            }
            return map.Values.OrderBy(w => w.Name, NaturalComparer.Instance).ToList();
        }

        /// <summary>Перезагрузить связи, открыв только отмеченные рабочие наборы (вне транзакции).</summary>
        public static List<string> ApplyWorksets(List<LinkInfo> links, HashSet<string> openNames, IProgressSink pr)
        {
            var log = new List<string>();
            pr = pr ?? NullProgress.Instance;
            pr.Phase("Перезагрузка связей…", links.Count);
            int n = 0;
            foreach (var li in links)
            {
                pr.Report(++n);
                try
                {
                    ModelPath mp = li.Type.GetExternalFileReference().GetAbsolutePath();
                    var infos = WorksharingUtils.GetUserWorksetInfo(mp);
                    var cfg = new WorksetConfiguration(WorksetConfigurationOption.CloseAllWorksets);
                    var ids = infos.Where(w => openNames.Contains(w.Name)).Select(w => w.Id).ToList();
                    if (ids.Count > 0) cfg.Open(ids);
                    var res = li.Type.LoadFrom(mp, cfg);
                    log.Add($"«{li.TypeName}»: открыто наборов {ids.Count} из {infos.Count} — {res.LoadResult}.");
                }
                catch (Exception ex) { log.Add($"«{li.TypeName}»: {ex.Message}"); }
            }
            return log;
        }
    }
}
