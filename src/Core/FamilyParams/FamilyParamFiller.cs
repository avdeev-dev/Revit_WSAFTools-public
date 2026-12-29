using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    public enum FpScope { Project = 0, ActiveView = 1, Selected = 2 }

    public class FpParam
    {
        public string Name;
        public bool IsType;
        public int Count;                       // у скольких элементов строки есть (по выборке)
        public string Display => IsType ? Name + " [тип]" : Name;
    }

    public class FpGroup
    {
        public string Category = "", Family = "", Type = "", System = "";
        public List<ElementId> Ids = new List<ElementId>();
        public Dictionary<string, FpParam> Params = new Dictionary<string, FpParam>();
        public string Key => $"{Category}|{Family}|{Type}|{System}";
    }

    public class FpError
    {
        public string Family, Type, Where, What, Reason;
        public long Id;
    }

    public class FpOptions
    {
        public FpScope Scope;
        public bool ByFamily, ByType, BySystem, IncludeSystemFamilies;
        public string SystemParam = InsulationData.ParamAbbrev;
    }

    public class FpJob
    {
        public FpGroup Group;
        public FpParam Param;
        public string Value;
    }

    public class FpResult
    {
        public int Set, Same, SkippedNotEmpty, NestedSet;
        public List<FpError> Errors = new List<FpError>();
    }

    /// <summary>Заполнение параметров семейств в проекте (с вложенными общими семействами).</summary>
    public static class FamilyParamFiller
    {
        // ------------------------------------------------------------ группы и параметры

        public static List<FpGroup> BuildGroups(UIDocument uidoc, FpOptions o, IProgressSink pr = null)
        {
            Document doc = uidoc.Document;
            pr = pr ?? NullProgress.Instance;
            var src = Collect(uidoc, o.Scope);

            var groups = new Dictionary<string, FpGroup>();
            foreach (Element e in src)
            {
                if (!IsTarget(e, o)) continue;
                var g = new FpGroup
                {
                    Category = e.Category.Name,
                    Family = o.ByFamily ? FamilyName(doc, e) : "",
                    Type = o.ByType ? (doc.GetElement(e.GetTypeId())?.Name ?? "") : "",
                    System = o.BySystem ? SystemName(e, o.SystemParam) : ""
                };
                if (!groups.TryGetValue(g.Key, out var ex)) groups[g.Key] = ex = g;
                ex.Ids.Add(e.Id);
            }

            // параметры, доступные для записи (по выборке до 150 элементов на строку)
            pr.Phase("Чтение параметров…", groups.Count);
            int n = 0;
            var typeSeen = new HashSet<ElementId>();
            foreach (var g in groups.Values)
            {
                pr.Report(++n);
                typeSeen.Clear();
                foreach (var id in g.Ids.Take(150))
                {
                    Element e = doc.GetElement(id);
                    foreach (Parameter p in e.Parameters) AddParam(g, p, false);
                    ElementId tid = e.GetTypeId();
                    if (tid != ElementId.InvalidElementId && typeSeen.Add(tid) && doc.GetElement(tid) is Element t)
                        foreach (Parameter p in t.Parameters) AddParam(g, p, true);
                }
            }

            return groups.Values
                .OrderBy(g => g.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Family, NaturalComparer.Instance)
                .ThenBy(g => g.Type, NaturalComparer.Instance)
                .ThenBy(g => g.System, NaturalComparer.Instance).ToList();
        }

        internal static readonly BuiltInCategory[] LoiCategories = {
            BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PipeAccessory,
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting,
            BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Sprinklers,
            BuiltInCategory.OST_GenericModel
        };
        internal static bool IsLoiCategory(Element e) => e?.Category != null &&
            LoiCategories.Any(c => (long)c == e.Category.Id.Value);
        internal static IList<Element> Collect(UIDocument uidoc, FpScope scope)
        {
            var doc = uidoc.Document;
            FilteredElementCollector collector;
            if (scope == FpScope.Selected)
            {
                var ids = uidoc.Selection.GetElementIds();
                if (ids.Count == 0) return new List<Element>();
                collector = new FilteredElementCollector(doc, ids);
            }
            else if (scope == FpScope.ActiveView)
                collector = new FilteredElementCollector(doc, doc.ActiveView.Id);
            else collector = new FilteredElementCollector(doc);
            using (collector)
                return collector.WherePasses(new ElementMulticategoryFilter(LoiCategories.ToList()))
                    .WhereElementIsNotElementType().ToElements();
        }

        static bool IsTarget(Element e, FpOptions o)
        {
            if (!IsLoiCategory(e)) return false;
            if (e is FamilyInstance fi) return fi.SuperComponent == null;   // вложенные заполняются через родителя
            return o.IncludeSystemFamilies && e.GetTypeId() != ElementId.InvalidElementId &&
                   e.Document.GetElement(e.GetTypeId()) is ElementType;
        }

        static void AddParam(FpGroup g, Parameter p, bool isType)
        {
            if (p?.Definition == null || p.IsReadOnly) return;
            if (p.StorageType == StorageType.None || p.StorageType == StorageType.ElementId) return;
            var fp = new FpParam { Name = p.Definition.Name, IsType = isType };
            if (g.Params.TryGetValue(fp.Display, out var ex)) ex.Count++;
            else { fp.Count = 1; g.Params[fp.Display] = fp; }
        }

        public static string FamilyName(Document doc, Element e) =>
            (e is FamilyInstance fi ? fi.Symbol?.FamilyName : (doc.GetElement(e.GetTypeId()) as ElementType)?.FamilyName) ?? "";

        public static string SystemName(Element e, string param)
        {
            string s = RiserModel.SystemOf(e, param);
            if (s.Length == 0 && param == InsulationData.ParamAbbrev) s = string.Join(", ", InsulationData.Abbrevs(e));
            return s;
        }

        // ------------------------------------------------------------ заполнение

        delegate void ParameterVisit(Parameter p, Element owner, string value, FpResult result, Element source,
            string family, string type, string where, string what, bool isNested);

        public static FpResult Fill(Document doc, List<FpJob> jobs, bool nested, bool onlyEmpty, string systemParam, IProgressSink pr) =>
            Fill(doc,jobs,nested,onlyEmpty,systemParam,pr,null);

        internal static FpResult Fill(Document doc,List<FpJob> jobs,bool nested,bool onlyEmpty,string systemParam,IProgressSink pr,ParameterPreview approved) =>
            Walk(doc,jobs,nested,systemParam,pr,"Заполнение параметров…",(p,owner,value,r,e,fam,typ,where,what,isNested)=>{
                // Earlier writes may expose different nested families or type targets.
                // A new type/parameter ID must never be written without preview approval.
                if(owner is ElementType&&p!=null&&(approved==null||!approved.ApprovedType(owner.Id.Value,p.Id.Value)))
                    throw new InvalidOperationException("Обнаружен параметр типа вне подтверждённого предпросмотра. Изменения отменены; повторите заполнение.");
                Apply(p,value,onlyEmpty,r,e,fam,typ,where,what,isNested);
            });

        internal static ParameterPreview Preview(Document doc,List<FpJob> jobs,bool nested,bool onlyEmpty,string systemParam,IProgressSink pr)
        {
            var preview=new ParameterPreview();
            var r=Walk(doc,jobs,nested,systemParam,pr,"Предпросмотр параметров…",(p,owner,value,report,e,fam,typ,where,what,isNested)=>
                preview.Manual(p,owner,e,value,what,onlyEmpty),preview.Consider);
            preview.Conflicts=r.Errors.Count(e=>e.Reason.StartsWith("Параметр типа получает разные значения:",StringComparison.Ordinal));
            preview.AddUnresolved(r.Errors.Where(e=>!e.Reason.StartsWith("Параметр типа получает разные значения:",StringComparison.Ordinal)));
            preview.CountTypeImpact(doc);
            return preview;
        }

        // The preview and write pass traverse precisely the same targets, including the
        // fallback to symbol parameters of shared nested families. No setter in preview.
        static FpResult Walk(Document doc,List<FpJob> jobs,bool nested,string systemParam,IProgressSink pr,string phase,ParameterVisit visit,Action<Element> consider=null)
        {
            pr = pr ?? NullProgress.Instance;
            var r = new FpResult();
            // параметр типа: какой строкой и каким значением уже заполнен (поиск конфликтов)
            var typeValues = new Dictionary<(ElementId, string), (string value, string row)>();

            int total = jobs.Sum(j => j.Group.Ids.Count), n = 0;
            pr.Phase(phase, total);
            foreach (var job in jobs)
            {
                string row = string.Join(" / ", new[] { job.Group.Category, job.Group.Family, job.Group.Type, job.Group.System }.Where(x => x.Length > 0));
                var typesDone = new HashSet<ElementId>();
                foreach (var id in job.Group.Ids)
                {
                    pr.Report(++n);
                    Element e = doc.GetElement(id);
                    if (e == null) continue;
                    consider?.Invoke(e);
                    string value = Expand(job.Value, doc, e, job.Group, systemParam);
                    string fam = FamilyName(doc, e), typ = doc.GetElement(e.GetTypeId())?.Name ?? "";

                    if (job.Param.IsType)
                    {
                        ElementId tid = e.GetTypeId();
                        Element t = doc.GetElement(tid);
                        if (t == null) { r.Errors.Add(Err(e, fam, typ, "Основное семейство", job.Param.Display, "У элемента нет типа.")); continue; }
                        if (typesDone.Add(tid))
                        {
                            var key = (tid, job.Param.Name);
                            if (typeValues.TryGetValue(key, out var prev) && prev.value != value)
                                r.Errors.Add(Err(e, fam, typ, "Основное семейство", job.Param.Display,
                                    $"Параметр типа получает разные значения: «{prev.value}» (строка «{prev.row}») и «{value}» (строка «{row}»). Записано последнее."));
                            typeValues[key] = (value, row);
                            visit(t.LookupParameter(job.Param.Name), t, value, r, e, fam, typ, "Основное семейство (тип)", job.Param.Display, false);
                        }
                    }
                    else
                    {
                        visit(e.LookupParameter(job.Param.Name), e, value, r, e, fam, typ, "Основное семейство", job.Param.Display, false);
                    }

                    if (nested && e is FamilyInstance fi)
                        FillNested(doc, fi, job.Param.Name, value, r, $"{fam} : {typ}", 0, visit);
                }
            }
            return r;
        }

        static void FillNested(Document doc, FamilyInstance parent, string name, string value,
                               FpResult r, string path, int depth, ParameterVisit visit)
        {
            if (depth > 6) return;
            ICollection<ElementId> subs;
            try { subs = parent.GetSubComponentIds(); } catch { return; }
            foreach (var id in subs)
            {
                if (!(doc.GetElement(id) is FamilyInstance sub)) continue;
                string fam = sub.Symbol?.FamilyName ?? "", typ = sub.Symbol?.Name ?? "";
                string where = $"Вложенное в «{path}»";
                if (!IsLoiCategory(sub)) { FillNested(doc, sub, name, value, r, path, depth + 1, visit); continue; }
                Parameter p = sub.LookupParameter(name);
                bool isType = false;
                if (p == null && sub.Symbol != null) { p = sub.Symbol.LookupParameter(name); isType = p != null; }
                if (p == null)
                    r.Errors.Add(Err(sub, fam, typ, where, name, "Во вложенном семействе нет такого параметра."));
                else
                    visit(p, isType?(Element)sub.Symbol:sub, value, r, sub, fam, typ, where + (isType ? " (тип)" : ""), name, true);
                FillNested(doc, sub, name, value, r, $"{path} → {fam} : {typ}", depth + 1, visit);
            }
        }

        static void Apply(Parameter p, string value, bool onlyEmpty, FpResult r, Element e, string fam, string typ,
                          string where, string what, bool isNested)
        {
            if (p == null) { r.Errors.Add(Err(e, fam, typ, where, what, "Нет такого параметра.")); return; }
            if (p.IsReadOnly)
            {
                r.Errors.Add(Err(e, fam, typ, where, what, isNested
                    ? "Параметр только для чтения — скорее всего, во вложенном семействе он связан с параметром родителя (тогда заполнится сам)."
                    : "Параметр только для чтения (формула в семействе, связь с другим параметром или системный параметр)."));
                return;
            }
            string cur = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
            if (onlyEmpty && !string.IsNullOrEmpty(cur)) { r.SkippedNotEmpty++; return; }
            if (cur == value) { r.Same++; return; }

            if (TrySet(p, value, out string reason))
            {
                if (isNested) r.NestedSet++; else r.Set++;
            }
            else r.Errors.Add(Err(e, fam, typ, where, what, reason));
        }

        public static bool TrySet(Parameter p, string value, out string reason)
        {
            reason = null;
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String:
                        if (p.Set(value ?? "")) return true;
                        break;

                    case StorageType.Integer:
                        string v = (value ?? "").Trim().ToLowerInvariant();
                        bool yesNo = false;
                        try { yesNo = p.Definition.GetDataType() == SpecTypeId.Boolean.YesNo; } catch { }
                        if (yesNo || v == "да" || v == "нет" || v == "yes" || v == "no" || v == "true" || v == "false")
                        {
                            if (v == "да" || v == "yes" || v == "true" || v == "1") return p.Set(1);
                            if (v == "нет" || v == "no" || v == "false" || v == "0") return p.Set(0);
                            reason = $"Параметр «Да/Нет»: значение «{value}» не распознано (используйте да/нет или 1/0).";
                            return false;
                        }
                        if (int.TryParse(v, out int iv) && p.Set(iv)) return true;
                        if (p.SetValueString(value)) return true;
                        break;

                    case StorageType.Double:
                        if (p.SetValueString(value)) return true;
                        if (double.TryParse((value ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double dv))
                        {
                            double internalV = dv;
                            try { internalV = UnitUtils.ConvertToInternalUnits(dv, p.GetUnitTypeId()); } catch { }
                            if (p.Set(internalV)) return true;
                        }
                        reason = $"Числовой параметр: значение «{value}» не является числом.";
                        return false;

                    default:
                        reason = "Параметр-ссылка на элемент — не поддерживается.";
                        return false;
                }
                reason = $"Revit не принял значение «{value}».";
                return false;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        static string Expand(string template, Document doc, Element e, FpGroup g, string systemParam)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf('{') < 0) return template ?? "";
            string sys = g.System.Length > 0 ? g.System : SystemName(e, systemParam);
            return template.Replace("{sys}", sys)
                           .Replace("{family}", FamilyName(doc, e))
                           .Replace("{type}", doc.GetElement(e.GetTypeId())?.Name ?? "")
                           .Replace("{cat}", e.Category?.Name ?? "");
        }

        static FpError Err(Element e, string fam, string typ, string where, string what, string reason) =>
            new FpError { Id = e.Id.Value, Family = fam, Type = typ, Where = where, What = what, Reason = reason };
    }
}
