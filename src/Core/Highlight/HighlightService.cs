using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    public class HlCategory
    {
        public ElementId Id; public string Name; public int Count;
        public override string ToString() => $"{Name}  ({Count})";
    }

    public class HlParam
    {
        public ElementId Id; public string Name;
        public override string ToString() => Name;
    }

    public class HlPattern
    {
        public ElementId Id; public string Name; public bool Solid; public bool Model;
        public override string ToString() => Solid ? "<Сплошная заливка>" : Name + (Model ? "  (модель)" : "");
    }

    public class HlResult
    {
        public int Views, Elements, Failed;
        public List<string> Log = new List<string>();
        public List<string> AppliedViews = new List<string>();
    }

    public static class HighlightService
    {
        // ------------------------------------------------------------ справочники

        /// <summary>
        /// Категории модели, в которых есть элементы, с их количеством. Быстрый фильтр по каждой категории вместо перебора
        /// всех элементов модели (на больших моделях — в разы быстрее).
        /// </summary>
        public static List<HlCategory> UsedCategories(Document doc)
        {
            var res = new List<HlCategory>();
            foreach (Category c in doc.Settings.Categories)
            {
                if (c == null || c.CategoryType != CategoryType.Model || c.Parent != null) continue;
                int n;
                try { n = new FilteredElementCollector(doc).OfCategoryId(c.Id).WhereElementIsNotElementType().GetElementCount(); }
                catch { continue; }
                if (n > 0) res.Add(new HlCategory { Id = c.Id, Name = c.Name, Count = n });
            }
            return res.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static List<HlParam> FilterableParams(Document doc, ElementId catId)
        {
            var res = new List<HlParam>();
            try
            {
                foreach (ElementId id in ParameterFilterUtilities.GetFilterableParametersInCommon(doc, new List<ElementId> { catId }))
                {
                    string name = ParamName(doc, id);
                    if (!string.IsNullOrEmpty(name)) res.Add(new HlParam { Id = id, Name = name });
                }
            }
            catch { }
            return res.GroupBy(p => p.Name).Select(g => g.First())
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static string ParamName(Document doc, ElementId id)
        {
            try
            {
                // современный способ (Revit 2022+): ForgeTypeId встроенного параметра
                if (id.Value < 0)
                    return LabelUtils.GetLabelForBuiltInParameter(ParameterUtils.GetParameterTypeId((BuiltInParameter)(int)id.Value));
                return (doc.GetElement(id) as ParameterElement)?.GetDefinition()?.Name;
            }
            catch { return null; }
        }

        public static List<HlPattern> Patterns(Document doc)
        {
            var list = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .Select(f => { var fp = f.GetFillPattern(); return new HlPattern { Id = f.Id, Name = f.Name, Solid = fp.IsSolidFill, Model = fp.Target == FillPatternTarget.Model }; })
                .ToList();
            var solid = list.FirstOrDefault(p => p.Solid);
            var rest = list.Where(p => !p.Solid).OrderBy(p => p.Model).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (solid != null) rest.Insert(0, solid);
            return rest;
        }

        static ElementId PatternId(Document doc, string name)
        {
            var all = Patterns(doc);
            var p = string.IsNullOrEmpty(name) ? null : all.FirstOrDefault(x => !x.Solid && x.Name == name);
            return (p ?? all.FirstOrDefault(x => x.Solid) ?? all.FirstOrDefault())?.Id ?? ElementId.InvalidElementId;
        }

        /// <summary>Значения для выпадающего списка (что реально есть в модели).</summary>
        public static List<string> Values(Document doc, ElementId catId, HlCond cond, HlParam param)
        {
            var set = new HashSet<string>();
            foreach (Element e in new FilteredElementCollector(doc).OfCategoryId(catId).WhereElementIsNotElementType())
            {
                string v = cond == HlCond.Family ? FamilyName(doc, e)
                         : cond == HlCond.Type ? TypeName(doc, e)
                         : cond == HlCond.Param ? Text(GetParam(doc, e, param?.Id, param?.Name)) : null;
                if (!string.IsNullOrEmpty(v)) set.Add(v);
                if (set.Count >= 500) break;
            }
            return set.OrderBy(x => x, NaturalComparer.Instance).ToList();
        }

        // ------------------------------------------------------------ чтение и сравнение

        public static string FamilyName(Document doc, Element e) =>
            e is FamilyInstance fi ? fi.Symbol?.FamilyName : (doc.GetElement(e.GetTypeId()) as ElementType)?.FamilyName;

        public static string TypeName(Document doc, Element e) => doc.GetElement(e.GetTypeId())?.Name;

        public static Parameter GetParam(Document doc, Element e, ElementId pid, string name)
        {
            Parameter Find(Element x)
            {
                if (x == null) return null;
                Parameter p = null;
                try
                {
                    if (pid != null && pid.Value < 0) p = x.get_Parameter((BuiltInParameter)(int)pid.Value);
                    else if (pid != null && doc.GetElement(pid) is ParameterElement pe) p = x.get_Parameter(pe.GetDefinition());
                }
                catch { }
                return p ?? (string.IsNullOrEmpty(name) ? null : x.LookupParameter(name));
            }
            return Find(e) ?? Find(doc.GetElement(e.GetTypeId()));
        }

        static string Text(Parameter p)
        {
            if (p == null || !p.HasValue) return null;
            return p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
        }

        static bool TryNum(string s, out double v) =>
            double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        static double ToInternal(Parameter p, double v)
        {
            try { return UnitUtils.ConvertToInternalUnits(v, p.GetUnitTypeId()); } catch { return v; }
        }

        public static bool Match(Document doc, Element e, HlAction a, ElementId pid)
        {
            switch (a.Cond)
            {
                case HlCond.All: return true;
                case HlCond.Family: return CompareText(FamilyName(doc, e), a.Op, a.Value);
                case HlCond.Type: return CompareText(TypeName(doc, e), a.Op, a.Value);
            }
            Parameter p = GetParam(doc, e, pid, a.ParamName);
            if (p == null) return false;
            if ((p.StorageType == StorageType.Double || p.StorageType == StorageType.Integer) &&
                a.Op != HlOp.Contains && a.Op != HlOp.NotContains && a.Op != HlOp.BeginsWith && TryNum(a.Value, out double num))
            {
                double cur = p.StorageType == StorageType.Double ? p.AsDouble() : p.AsInteger();
                double target = p.StorageType == StorageType.Double ? ToInternal(p, num) : num;
                double eps = Math.Max(1e-6, Math.Abs(target) * 1e-6);
                switch (a.Op)
                {
                    case HlOp.Equals: return Math.Abs(cur - target) <= eps;
                    case HlOp.NotEquals: return Math.Abs(cur - target) > eps;
                    case HlOp.Greater: return cur > target + eps;
                    case HlOp.Less: return cur < target - eps;
                }
            }
            return CompareText(Text(p), a.Op, a.Value);
        }

        static bool CompareText(string s, HlOp op, string v)
        {
            s = s ?? ""; v = v ?? "";
            var ic = StringComparison.CurrentCultureIgnoreCase;
            switch (op)
            {
                case HlOp.Equals: return string.Equals(s, v, ic);
                case HlOp.NotEquals: return !string.Equals(s, v, ic);
                case HlOp.Contains: return s.IndexOf(v, ic) >= 0;
                case HlOp.NotContains: return s.IndexOf(v, ic) < 0;
                case HlOp.BeginsWith: return s.StartsWith(v, ic);
                case HlOp.Greater:
                case HlOp.Less:
                    int c = TryNum(s, out double a) && TryNum(v, out double b) ? a.CompareTo(b) : string.Compare(s, v, ic);
                    return op == HlOp.Greater ? c > 0 : c < 0;
            }
            return false;
        }

        // ------------------------------------------------------------ графика

        public static OverrideGraphicSettings Graphics(Document doc, HlAction a)
        {
            var ogs = new OverrideGraphicSettings();
            var c = new Color(a.R, a.G, a.B);
            ElementId pat = PatternId(doc, a.Pattern);
            if (a.Surface)
            {
                ogs.SetSurfaceForegroundPatternId(pat);
                ogs.SetSurfaceForegroundPatternColor(c);
                ogs.SetSurfaceForegroundPatternVisible(true);
            }
            if (a.Cut)
            {
                ogs.SetCutForegroundPatternId(pat);
                ogs.SetCutForegroundPatternColor(c);
                ogs.SetCutForegroundPatternVisible(true);
            }
            if (a.Lines)
            {
                ogs.SetProjectionLineColor(c);
                ogs.SetCutLineColor(c);
            }
            ogs.SetSurfaceTransparency(Math.Max(0, Math.Min(100, a.Transparency)));
            return ogs;
        }

        // ------------------------------------------------------------ фильтр

        internal static ElementId ResolveParamId(Document doc, HlAction a)
        {
            if (a.Cond == HlCond.Family) return new ElementId(BuiltInParameter.ALL_MODEL_FAMILY_NAME);
            if (a.Cond == HlCond.Type) return new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME);
            if (a.Cond != HlCond.Param) return null;
            var cat = new ElementId(a.CategoryId);
            var list = FilterableParams(doc, cat);
            // встроенные параметры — по id (одинаковы во всех проектах), остальные — по имени
            return (a.ParamId < 0 ? list.FirstOrDefault(p => p.Id.Value == a.ParamId) : null)?.Id
                   ?? list.FirstOrDefault(p => p.Name == a.ParamName)?.Id
                   ?? (a.ParamId < 0 ? new ElementId((BuiltInParameter)(int)a.ParamId) : null);
        }

        internal static FilterRule MakeRule(Document doc, HlAction a, ElementId pid)
        {
            var cat = new ElementId(a.CategoryId);
            Parameter sample = null;
            if (a.Cond == HlCond.Param)
                foreach (Element e in new FilteredElementCollector(doc).OfCategoryId(cat).WhereElementIsNotElementType())
                    if ((sample = GetParam(doc, e, pid, a.ParamName)) != null) break;
            StorageType st = sample?.StorageType ?? StorageType.String;
            string v = a.Value ?? "";

            if (st == StorageType.Double || st == StorageType.Integer)
            {
                if (a.Op == HlOp.Contains || a.Op == HlOp.NotContains || a.Op == HlOp.BeginsWith)
                    throw new InvalidOperationException($"Для числового параметра «{a.ParamName}» в фильтре доступны только =, ≠, >, <.");
                double num;
                if (!TryNum(v, out num))
                {
                    if (st == StorageType.Integer && (v.Equals("да", StringComparison.CurrentCultureIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase))) num = 1;
                    else if (st == StorageType.Integer && (v.Equals("нет", StringComparison.CurrentCultureIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase))) num = 0;
                    else throw new InvalidOperationException($"Значение «{v}» не число (параметр «{a.ParamName}»).");
                }
                if (st == StorageType.Integer)
                {
                    int iv = (int)Math.Round(num);
                    switch (a.Op)
                    {
                        case HlOp.NotEquals: return ParameterFilterRuleFactory.CreateNotEqualsRule(pid, iv);
                        case HlOp.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(pid, iv);
                        case HlOp.Less: return ParameterFilterRuleFactory.CreateLessRule(pid, iv);
                        default: return ParameterFilterRuleFactory.CreateEqualsRule(pid, iv);
                    }
                }
                double dv = ToInternal(sample, num), eps = 1e-4;
                switch (a.Op)
                {
                    case HlOp.NotEquals: return ParameterFilterRuleFactory.CreateNotEqualsRule(pid, dv, eps);
                    case HlOp.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(pid, dv, eps);
                    case HlOp.Less: return ParameterFilterRuleFactory.CreateLessRule(pid, dv, eps);
                    default: return ParameterFilterRuleFactory.CreateEqualsRule(pid, dv, eps);
                }
            }

            if (st == StorageType.ElementId)
            {
                if (a.Op != HlOp.Equals && a.Op != HlOp.NotEquals)
                    throw new InvalidOperationException($"Для параметра «{a.ParamName}» в фильтре доступны только «равно» и «не равно».");
                ElementId target = null;
                foreach (Element e in new FilteredElementCollector(doc).OfCategoryId(cat).WhereElementIsNotElementType())
                {
                    var p = GetParam(doc, e, pid, a.ParamName);
                    if (p != null && string.Equals(p.AsValueString(), v, StringComparison.CurrentCultureIgnoreCase)) { target = p.AsElementId(); break; }
                }
                if (target == null) throw new InvalidOperationException($"Значение «{v}» параметра «{a.ParamName}» не найдено в модели.");
                return a.Op == HlOp.NotEquals
                    ? ParameterFilterRuleFactory.CreateNotEqualsRule(pid, target)
                    : ParameterFilterRuleFactory.CreateEqualsRule(pid, target);
            }

            switch (a.Op)
            {
                case HlOp.NotEquals: return ParameterFilterRuleFactory.CreateNotEqualsRule(pid, v);
                case HlOp.Contains: return ParameterFilterRuleFactory.CreateContainsRule(pid, v);
                case HlOp.NotContains: return ParameterFilterRuleFactory.CreateNotContainsRule(pid, v);
                case HlOp.BeginsWith: return ParameterFilterRuleFactory.CreateBeginsWithRule(pid, v);
                case HlOp.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(pid, v);
                case HlOp.Less: return ParameterFilterRuleFactory.CreateLessRule(pid, v);
                default: return ParameterFilterRuleFactory.CreateEqualsRule(pid, v);
            }
        }

        static ParameterFilterElement FindFilter(Document doc, HlAction a) =>
            FilterNames.Find(doc, a.FilterName(), a.RawFilterName(), "ВКиПТ_" + FilterNames.Essence(a.RawFilterName()));

        static ParameterFilterElement GetOrCreateFilter(Document doc, HlAction a, out bool created)
        {
            string name = a.FilterName();
            var cats = new List<ElementId> { new ElementId(a.CategoryId) };
            ElementFilter ef = null;
            if (a.Cond != HlCond.All)
            {
                ElementId pid = ResolveParamId(doc, a)
                    ?? throw new InvalidOperationException($"Параметр «{a.ParamName}» не найден у категории «{a.CategoryName}».");
                var filterable = ParameterFilterUtilities.GetFilterableParametersInCommon(doc, cats);
                if (!filterable.Contains(pid))
                    throw new InvalidOperationException($"По параметру «{(a.Cond == HlCond.Param ? a.ParamName : HlAction.CondNames[(int)a.Cond])}» " +
                                                        $"нельзя фильтровать категорию «{a.CategoryName}». Используйте режим «Элементы».");
                ef = new ElementParameterFilter(MakeRule(doc, a, pid));
            }

            var pfe = FindFilter(doc, a);
            created = pfe == null;
            if (pfe == null)
                pfe = ef != null ? ParameterFilterElement.Create(doc, name, cats, ef) : ParameterFilterElement.Create(doc, name, cats);
            else
            {
                pfe.SetCategories(cats);
                if (ef != null) pfe.SetElementFilter(ef); else pfe.ClearRules();
            }
            return pfe;
        }

        // ------------------------------------------------------------ применение

        /// <param name="reset">true — снять подсветку (убрать фильтр с вида / сбросить переопределения)</param>
        public static HlResult Apply(UIDocument uidoc, HlAction a, IList<View> views, bool useTemplate, bool reset, IProgressSink pr)
        {
            Document doc = uidoc.Document;
            pr = pr ?? NullProgress.Instance;
            var r = new HlResult();
            var cat = new ElementId(a.CategoryId);
            if (doc.GetElement(cat) == null && Category.GetCategory(doc, cat) == null)
            {
                r.Log.Add($"Категория «{a.CategoryName}» не найдена в этом проекте.");
                return r;
            }

            using (var t = new Transaction(doc, reset ? "Снять подсветку" : "Подсветка элементов"))
            {
                t.Start();
                FailureCleaner.Attach(t);

                OverrideGraphicSettings ogs = reset ? new OverrideGraphicSettings() : Graphics(doc, a);
                ParameterFilterElement filter = null;
                if (a.Mode == HlMode.Filter)
                {
                    if (reset)
                    {
                        filter = FindFilter(doc, a);
                        if (filter == null) { r.Log.Add($"Фильтр «{a.FilterName()}» не найден."); t.RollBack(); return r; }
                    }
                    else
                    {
                        filter = GetOrCreateFilter(doc, a, out bool created);
                        r.Log.Add($"Фильтр «{filter.Name}» {(created ? "создан" : "обновлён")}.");
                    }
                }

                // элементы для режима «Элементы» (кроме «на виде» — их собираем по каждому виду)
                List<ElementId> modelEls = null;
                ElementId pid = a.Mode == HlMode.Elements && a.Cond == HlCond.Param ? ResolveParamId(doc, a) : null;
                if (a.Mode == HlMode.Elements && a.Scope != HlScope.InView)
                {
                    IEnumerable<Element> src = a.Scope == HlScope.Selected
                        ? uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e?.Category != null && e.Category.Id == cat)
                        : new FilteredElementCollector(doc).OfCategoryId(cat).WhereElementIsNotElementType();
                    modelEls = src.Where(e => Match(doc, e, a, pid)).Select(e => e.Id).ToList();
                    if (modelEls.Count == 0) r.Log.Add("Нет элементов, подходящих под условие" + (a.Scope == HlScope.Selected ? " среди выбранных." : "."));
                }

                pr.Phase(reset ? "Снятие подсветки…" : "Подсветка…", views.Count);
                int n = 0;
                foreach (View v in views)
                {
                    pr.Report(++n);
                    View target = v;
                    try
                    {
                        r.Elements += ApplyToView(doc, target, a, cat, filter, ogs, modelEls, pid, reset);
                    }
                    catch (Exception ex) when (useTemplate && a.Mode != HlMode.Elements && v.ViewTemplateId != ElementId.InvalidElementId)
                    {
                        target = doc.GetElement(v.ViewTemplateId) as View;
                        try
                        {
                            ApplyToView(doc, target, a, cat, filter, ogs, null, pid, reset);
                            r.Log.Add($"«{v.Name}» управляется шаблоном — применено к шаблону «{target.Name}».");
                        }
                        catch (Exception ex2) { r.Failed++; r.Log.Add($"«{v.Name}»: {ex.Message} / шаблон: {ex2.Message}"); continue; }
                    }
                    catch (Exception ex)
                    {
                        r.Failed++;
                        string tmpl = v.ViewTemplateId != ElementId.InvalidElementId ? $" (вид управляется шаблоном «{doc.GetElement(v.ViewTemplateId)?.Name}»)" : "";
                        r.Log.Add($"«{v.Name}»: {ex.Message}{tmpl}");
                        continue;
                    }
                    r.Views++;
                    r.AppliedViews.Add(target.Name);
                }
                t.Commit();
            }

            string what = a.Mode == HlMode.Elements ? $", элементов: {r.Elements}" : "";
            r.Log.Add((reset ? "Подсветка снята" : "Подсветка применена") + $" — видов: {r.Views}{what}" + (r.Failed > 0 ? $", ошибок: {r.Failed}." : "."));
            return r;
        }

        static int ApplyToView(Document doc, View v, HlAction a, ElementId cat, ParameterFilterElement filter,
                               OverrideGraphicSettings ogs, List<ElementId> modelEls, ElementId pid, bool reset)
        {
            if (!v.AreGraphicsOverridesAllowed())
                throw new InvalidOperationException("на этом виде нельзя переопределять графику");

            switch (a.Mode)
            {
                case HlMode.Filter:
                    if (reset) { if (v.IsFilterApplied(filter.Id)) v.RemoveFilter(filter.Id); return 0; }
                    if (!v.IsFilterApplied(filter.Id)) v.AddFilter(filter.Id);
                    v.SetFilterOverrides(filter.Id, ogs);
                    v.SetFilterVisibility(filter.Id, true);
                    return 0;

                case HlMode.Category:
                    if (!v.IsCategoryOverridable(cat)) throw new InvalidOperationException($"категорию «{a.CategoryName}» нельзя переопределить на этом виде");
                    v.SetCategoryOverrides(cat, ogs);
                    return 0;

                default:
                    if (v.IsTemplate) throw new InvalidOperationException("переопределение элементов в шаблоне вида невозможно");
                    var ids = modelEls ?? new FilteredElementCollector(doc, v.Id).OfCategoryId(cat).WhereElementIsNotElementType()
                        .Where(e => Match(doc, e, a, pid)).Select(e => e.Id).ToList();
                    foreach (var id in ids) v.SetElementOverrides(id, ogs);
                    return ids.Count;
            }
        }

        /// <summary>Сколько элементов подходит: (в модели, на активном виде).</summary>
        public static (int model, int view) Count(UIDocument uidoc, HlAction a)
        {
            Document doc = uidoc.Document;
            var cat = new ElementId(a.CategoryId);
            ElementId pid = a.Cond == HlCond.Param ? ResolveParamId(doc, a) : null;
            int m = new FilteredElementCollector(doc).OfCategoryId(cat).WhereElementIsNotElementType().Count(e => Match(doc, e, a, pid));
            int v = 0;
            try { v = new FilteredElementCollector(doc, doc.ActiveView.Id).OfCategoryId(cat).WhereElementIsNotElementType().Count(e => Match(doc, e, a, pid)); }
            catch { }
            return (m, v);
        }
    }
}
