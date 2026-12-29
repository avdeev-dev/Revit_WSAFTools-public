using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Параметры создаваемого фильтра вида.</summary>
    public class VfFilterSpec
    {
        public bool ByWorkset;
        public long CategoryId; public string CategoryName = "";
        public string Family = "", Type = "";                  // пусто — не учитывать
        public HlAction ParamRule;                             // null — без условия по параметру
        public WorksetId Workset; public string WorksetName = "";
        public List<long> WorksetCategories = new List<long>();
        public VfGraphic G = new VfGraphic { UseColor = true };
        public string Mask = "{cat}_{family}_{type}";   // суть фильтра; префикс «1_ВКиПТ_» добавляется автоматически
        public bool OnlyFiltered;                              // остальные элементы этих категорий — скрыть
        public string GroupParam = "SMNX_Группа вида", GroupValue = "", SetParam = "SMNX_Комплект", SetValue = "";
        public bool FillViewParams;

        /// <summary>Имя фильтра: «1_ВКиПТ_» + суть по маске (фильтры видов — рабочие).</summary>
        public string Name() => FilterNames.Work(RawName());

        /// <summary>Суть по маске (так назывались фильтры до введения префикса).</summary>
        public string RawName()
        {
            string n = (Mask ?? "{cat}")
                .Replace("{cat}", ByWorkset ? "РН" : CategoryName).Replace("{family}", Family).Replace("{type}", Type)
                .Replace("{param}", ParamRule?.ParamName ?? "").Replace("{value}", ParamRule?.Value ?? "")
                .Replace("{workset}", WorksetName);
            foreach (char c in "\\:{}[]|;<>?`~") n = n.Replace(c, '_');
            while (n.Contains("__")) n = n.Replace("__", "_");
            n = n.Trim(' ', '_', '-');
            return n.Length > 0 ? n : "Фильтр";
        }
    }

    public static class VfFilterService
    {
        static ParameterFilterElement Upsert(Document doc, string name, ICollection<ElementId> cats, ElementFilter ef, string oldName = null)
        {
            var pfe = FilterNames.Find(doc, name, oldName, "VF_" + FilterNames.Essence(name));
            if (pfe == null)
                return ef != null ? ParameterFilterElement.Create(doc, name, cats, ef) : ParameterFilterElement.Create(doc, name, cats);
            pfe.SetCategories(cats);
            if (ef != null) pfe.SetElementFilter(ef); else pfe.ClearRules();
            return pfe;
        }

        public static List<string> Create(Document doc, IList<View> views, VfFilterSpec sp)
        {
            var log = new List<string>();
            var cats = sp.ByWorkset ? sp.WorksetCategories.Select(c => new ElementId(c)).ToList() : new List<ElementId> { new ElementId(sp.CategoryId) };
            if (cats.Count == 0) { log.Add("Нет категорий для фильтра."); return log; }

            using (var t = new Transaction(doc, "Фильтры видов: новый фильтр"))
            {
                if (t.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Не удалось начать создание фильтра.");
                var guard = ModelEditSafety.Attach(t);

                // правила (все одновременно — «И»)
                var rules = new List<FilterRule>();
                if (sp.ByWorkset)
                    rules.Add(ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ELEM_PARTITION_PARAM), sp.Workset.IntegerValue));
                else
                {
                    if (sp.Family.Length > 0) rules.Add(ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ALL_MODEL_FAMILY_NAME), sp.Family));
                    if (sp.Type.Length > 0) rules.Add(ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME), sp.Type));
                    if (sp.ParamRule != null)
                    {
                        var pid = FilterGraphicsService.ResolveParamId(doc, sp.ParamRule);
                        if (pid == null) throw new InvalidOperationException($"Параметр «{sp.ParamRule.ParamName}» не найден у категории.");
                        rules.Add(FilterGraphicsService.MakeRule(doc, sp.ParamRule, pid));
                    }
                }

                // проверка: по всем ли параметрам правил можно фильтровать эти категории
                var filterable = new HashSet<ElementId>(ParameterFilterUtilities.GetFilterableParametersInCommon(doc, cats));
                foreach (var r in rules)
                {
                    var pid = r.GetRuleParameter();
                    if (!filterable.Contains(pid))
                        throw new InvalidOperationException($"По параметру «{FilterGraphicsService.ParamName(doc, pid) ?? pid.ToString()}» нельзя фильтровать выбранные категории.");
                }

                string name = sp.Name();
                var main = Upsert(doc, name, cats, rules.Count > 0 ? new ElementParameterFilter(rules) : null, sp.RawName());
                ParameterFilterElement rest = null;
                if (sp.OnlyFiltered)
                {
                    if (rules.Count == 0) log.Add("«Оставить только отфильтрованные»: у фильтра нет условий — скрывать нечего.");
                    else rest = Upsert(doc, name + "_прочие", cats, new ElementParameterFilter(rules, true), sp.RawName() + "_прочие");
                }
                log.Add($"Фильтр «{main.Name}»" + (rest != null ? $" и «{rest.Name}» (скрывает остальные)" : "") + " создан/обновлён.");

                var ogs = sp.G.Ogs(doc);
                foreach (var v in views)
                {
                    try
                    {
                        var viewLog = new List<string>();
                        using (var item = new SubTransaction(doc))
                        {
                            if (item.Start() != TransactionStatus.Started)
                                throw new InvalidOperationException("Не удалось начать изменение вида.");
                            if (!v.IsFilterApplied(main.Id)) v.AddFilter(main.Id);
                            v.SetFilterOverrides(main.Id, ogs);
                            v.SetFilterVisibility(main.Id, sp.G.Visible);
                            if (rest != null)
                            {
                                if (!v.IsFilterApplied(rest.Id)) v.AddFilter(rest.Id);
                                v.SetFilterVisibility(rest.Id, false);
                            }
                            if (sp.FillViewParams)
                            {
                                void Set(string pn, string val)
                                {
                                    if (string.IsNullOrWhiteSpace(pn)) return;
                                    var p = v.LookupParameter(pn.Trim());
                                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.String)
                                        viewLog.Add($"У вида «{v.Name}» параметр «{pn}» отсутствует или недоступен для записи.");
                                    else if (!p.Set(val ?? "") && p.AsString() != (val ?? ""))
                                        throw new InvalidOperationException($"Не удалось записать параметр «{pn}».");
                                }
                                Set(sp.GroupParam, sp.GroupValue);
                                Set(sp.SetParam, sp.SetValue);
                            }
                            if (item.Commit() != TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit не подтвердил применение фильтра.");
                        }
                        log.AddRange(viewLog);
                        log.Add($"Вид «{v.Name}»: применено.");
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        string tm = v.ViewTemplateId != ElementId.InvalidElementId ? $" (шаблон «{doc.GetElement(v.ViewTemplateId)?.Name}»)" : "";
                        log.Add($"Вид «{v.Name}»: применение изменений отменено — {ex.Message}{tm}");
                    }
                }
                if (t.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit отменил создание фильтра; изменения не сохранены. " + guard.Reason);
            }
            if (sp.ByWorkset) log.Add("Фильтр по рабочему набору действует на элементы основной модели (у связей — свои рабочие наборы).");
            return log;
        }

        /// <summary>Категории, которые можно фильтровать по рабочему набору (из используемых в модели).</summary>
        public static List<HlCategory> WorksetCategories(Document doc)
        {
            var ws = new ElementId(BuiltInParameter.ELEM_PARTITION_PARAM);
            var res = new List<HlCategory>();
            foreach (var c in FilterGraphicsService.UsedCategories(doc))
            {
                try
                {
                    if (ParameterFilterUtilities.GetFilterableParametersInCommon(doc, new List<ElementId> { c.Id }).Contains(ws)) res.Add(c);
                }
                catch { }
            }
            return res;
        }

        /// <summary>Семейства и типоразмеры элементов категории.</summary>
        public static SortedDictionary<string, SortedSet<string>> FamiliesAndTypes(Document doc, ElementId cat)
        {
            var d = new SortedDictionary<string, SortedSet<string>>(NaturalComparer.Instance);
            foreach (Element e in new FilteredElementCollector(doc).OfCategoryId(cat).WhereElementIsNotElementType())
            {
                string f = FilterGraphicsService.FamilyName(doc, e) ?? "", t = FilterGraphicsService.TypeName(doc, e) ?? "";
                if (f.Length == 0) continue;
                if (!d.TryGetValue(f, out var set)) d[f] = set = new SortedSet<string>(NaturalComparer.Instance);
                if (t.Length > 0) set.Add(t);
            }
            return d;
        }
    }
}
