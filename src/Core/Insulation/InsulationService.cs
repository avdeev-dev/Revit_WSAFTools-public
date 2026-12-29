using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    public enum InsScope { Project = 0, ActiveView = 1, Selected = 2 }

    /// <summary>Правило для строки «система (+ размер)»: тип и толщина изоляции.</summary>
    public class InsRule
    {
        public PipeInsulationType Type;   // null — только для режима удаления
        public double ThicknessMm;
    }

    public class InsRunResult
    {
        public int Created, Replaced, Removed, Skipped, Errors;
        public List<string> Log = new List<string>();
    }

    /// <summary>Чтение данных из модели (системы, размеры, типы изоляции).</summary>
    public static class InsulationData
    {
        public const string ParamAbbrev = "Сокращение для системы";
        public const string ParamSize = "Размер";

        public static readonly BuiltInCategory[] Cats =
        {
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory
        };
        public static readonly string[] GroupNames = { "Трубопроводы", "Соединительные детали", "Арматура" };

        public static int GroupOf(Element e)
        {
            if (e?.Category == null) return -1;
            for (int i = 0; i < Cats.Length; i++)
                if (e.Category.Id == new ElementId(Cats[i])) return i;
            return -1;
        }

        public static string ReadText(Element e, string name, BuiltInParameter bip)
        {
            string Get(Parameter p)
            {
                if (p == null || !p.HasValue) return null;
                string v = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            }
            try { return Get(e.LookupParameter(name)) ?? Get(e.get_Parameter(bip)); }
            catch { return null; }
        }

        /// <summary>Сокращения систем элемента; если параметр пуст — через системы коннекторов.</summary>
        public static List<string> Abbrevs(Element e)
        {
            var set = new HashSet<string>();
            string own = ReadText(e, ParamAbbrev, BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM);
            if (own != null) set.Add(own);

            if (set.Count == 0 && e is FamilyInstance fi)
            {
                try
                {
                    ConnectorManager cm = fi.MEPModel?.ConnectorManager;
                    if (cm != null)
                        foreach (Connector c in cm.Connectors)
                        {
                            MEPSystem sys = null;
                            try { sys = c.MEPSystem; } catch { }
                            if (sys == null) continue;
                            string a = ReadText(sys, ParamAbbrev, BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM);
                            if (a != null) set.Add(a);
                        }
                }
                catch { }
            }
            return set.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        public static string Size(Element e) => ReadText(e, ParamSize, BuiltInParameter.RBS_CALCULATED_SIZE);

        /// <summary>Пары «система, размер» по категории (без группировки размер = null).</summary>
        public static List<(string Abbrev, string Size)> SystemSizeList(Document doc, int group, bool bySize)
        {
            var map = new Dictionary<string, HashSet<string>>();
            foreach (Element e in new FilteredElementCollector(doc).OfCategory(Cats[group]).WhereElementIsNotElementType())
            {
                string sz = bySize ? Size(e) : null;
                foreach (string a in Abbrevs(e))
                {
                    if (!map.TryGetValue(a, out var sizes)) map[a] = sizes = new HashSet<string>();
                    if (sz != null) sizes.Add(sz);
                }
            }

            var result = new List<(string, string)>();
            foreach (string a in map.Keys.OrderBy(x => x, NaturalComparer.Instance))
            {
                var sizes = map[a];
                if (!bySize || sizes.Count == 0) result.Add((a, null));
                else foreach (string sz in sizes.OrderBy(x => x, NaturalComparer.Instance)) result.Add((a, sz));
            }
            return result;
        }

        public static List<PipeInsulationType> InsulationTypes(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(PipeInsulationType)).Cast<PipeInsulationType>()
                .OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
    }

    /// <summary>Сортировка «по-человечески»: 15, 20, 100 (а не 100, 15, 20).</summary>
    public class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new NaturalComparer();
        static readonly Regex Chunks = new Regex(@"\d+|\D+");

        public int Compare(string x, string y)
        {
            if (x == y) return 0;
            if (x == null) return -1;
            if (y == null) return 1;
            var a = Chunks.Matches(x); var b = Chunks.Matches(y);
            for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            {
                string p = a[i].Value, q = b[i].Value;
                int c = char.IsDigit(p[0]) && char.IsDigit(q[0]) && p.Length < 10 && q.Length < 10
                    ? long.Parse(p).CompareTo(long.Parse(q))
                    : string.Compare(p, q, StringComparison.CurrentCultureIgnoreCase);
                if (c != 0) return c;
            }
            return a.Count.CompareTo(b.Count);
        }
    }

    /// <summary>Добавление, замена и удаление изоляции.</summary>
    public static class InsulationService
    {
        /// <param name="maps">для каждой группы: (система, размер|null) → правило</param>
        public static InsRunResult Run(UIDocument uidoc, bool remove, bool bySize,
                                       Dictionary<(string, string), InsRule>[] maps, InsScope scope, IProgressSink pr)
        {
            Document doc = uidoc.Document;
            pr = pr ?? NullProgress.Instance;
            var r = new InsRunResult();

            var cats = Enumerable.Range(0, 3).Where(g => maps[g].Count > 0).Select(g => InsulationData.Cats[g]).ToList();
            if (cats.Count == 0) { r.Log.Add("Ошибка: не отмечена ни одна строка."); return r; }

            List<Element> elements = Collect(uidoc, cats, scope);
            if (elements.Count == 0) { r.Log.Add("В выбранной области нет элементов отмеченных категорий."); return r; }

            var expectedIds = new Dictionary<ElementId, HashSet<ElementId>>();
            var expectedReplacement = new Dictionary<ElementId, (ElementId type, double thickness)>();
            using (var group = new TransactionGroup(doc, "Изоляция систем"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Не удалось начать изменение изоляции.");
                using (var t = new Transaction(doc, remove ? "Изоляция систем: удаление" : "Изоляция систем: добавление"))
                {
                    if (t.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Не удалось начать изменение изоляции.");
                    var guard = ModelEditSafety.Attach(t);

                    pr.Phase(remove ? "Удаление изоляции…" : "Добавление изоляции…", elements.Count);
                    int n = 0;
                    foreach (Element el in elements)
                    {
                        pr.Report(++n);
                        try
                        {
                            int g = InsulationData.GroupOf(el);
                            if (g < 0 || maps[g].Count == 0) { r.Skipped++; continue; }

                            string size = bySize ? InsulationData.Size(el) : null;
                            var key = InsulationData.Abbrevs(el)
                                .Select(a => (a, size))
                                .Where(k => maps[g].ContainsKey(k))
                                .Select(k => ((string, string)?)k)
                                .FirstOrDefault();
                            if (key == null) { r.Skipped++; continue; }

                            ICollection<ElementId> existing = InsulationLiningBase.GetInsulationIds(doc, el.Id);
                            expectedIds[el.Id] = new HashSet<ElementId>(existing);

                            if (remove && existing.Count == 0) continue;
                            InsRule rule = remove ? null : maps[g][key.Value];
                            if (!remove && rule.Type == null) { r.Skipped++; continue; }

                            // Удаление прежней и создание новой изоляции — единая операция для этого элемента.
                            // Если Create/Regenerate не удалось, Dispose откатывает незавершённую под-транзакцию.
                            ElementId replacementId = null;
                            using (var item = new SubTransaction(doc))
                            {
                                if (item.Start() != TransactionStatus.Started)
                                    throw new InvalidOperationException("Не удалось начать изменение элемента.");
                                if (existing.Count > 0)
                                {
                                    var removed = doc.Delete(existing);
                                    if (!new HashSet<ElementId>(existing).SetEquals(removed))
                                        throw new InvalidOperationException("Удаление затрагивает другие элементы (например, марки); прежняя изоляция сохранена.");
                                }
                                if (!remove)
                                {
                                    PipeInsulation replacement = PipeInsulation.Create(doc, el.Id, rule.Type.Id, U.Mm(rule.ThicknessMm));
                                    if (replacement == null)
                                        throw new InvalidOperationException("Revit не создал новую изоляцию.");
                                    replacementId = replacement.Id;
                                }
                                doc.Regenerate();
                                var requested = remove ? new HashSet<ElementId>() : new HashSet<ElementId> { replacementId };
                                if (!requested.SetEquals(InsulationLiningBase.GetInsulationIds(doc, el.Id)))
                                    throw new InvalidOperationException("Не подтверждён состав изоляции элемента.");
                                if (item.Commit() != TransactionStatus.Committed)
                                    throw new InvalidOperationException("Revit не подтвердил изменение изоляции.");
                            }
                            // Считаем только полностью принятые изменения. До фиксации общей
                            // транзакции эти результаты не возвращаются пользователю.
                            expectedIds[el.Id] = remove ? new HashSet<ElementId>() : new HashSet<ElementId> { replacementId };
                            if (remove) r.Removed += existing.Count;
                            else
                            {
                                expectedReplacement[replacementId] = (rule.Type.Id, U.Mm(rule.ThicknessMm));
                                r.Created++;
                                if (existing.Count > 0) r.Replaced++;
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            if (expectedIds.TryGetValue(el.Id, out var original) &&
                                !original.SetEquals(InsulationLiningBase.GetInsulationIds(doc, el.Id)))
                                throw new InvalidOperationException("Не удалось подтвердить восстановление исходной изоляции. Операция отменена.", ex);
                            r.Errors++;
                            if (r.Errors <= 30) r.Log.Add($"Ошибка на элементе {el.Id.Value}: {ex.Message}");
                        }
                    }
                    if (t.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit отменил изменение изоляции; результат не сохранён. " + guard.Reason);
                }
                foreach (var item in expectedIds)
                    if (!item.Value.SetEquals(InsulationLiningBase.GetInsulationIds(doc, item.Key)))
                        throw new InvalidOperationException("Не подтверждён окончательный состав изоляции. Операция отменена.");
                foreach (var item in expectedReplacement)
                    if (!(doc.GetElement(item.Key) is PipeInsulation ins) || ins.GetTypeId() != item.Value.type ||
                        Math.Abs(ins.Thickness - item.Value.thickness) > U.Mm(0.01))
                        throw new InvalidOperationException("Не подтверждены тип или толщина новой изоляции. Операция отменена.");
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit не подтвердил изменение изоляции.");
            }

            if (r.Errors > 30) r.Log.Add($"… и ещё ошибок: {r.Errors - 30}");
            r.Log.Add(remove
                ? $"Готово (удаление): удалено {r.Removed}, пропущено {r.Skipped}, ошибок {r.Errors}."
                : $"Готово: создано {r.Created} (замен {r.Replaced}), пропущено {r.Skipped}, ошибок {r.Errors}.");
            return r;
        }

        static List<Element> Collect(UIDocument uidoc, List<BuiltInCategory> cats, InsScope scope)
        {
            Document doc = uidoc.Document;
            var filter = new ElementMulticategoryFilter(cats);
            switch (scope)
            {
                case InsScope.Selected:
                    var ids = uidoc.Selection.GetElementIds();
                    if (ids.Count == 0) return new List<Element>();
                    return new FilteredElementCollector(doc, ids).WherePasses(filter).WhereElementIsNotElementType().ToList();
                case InsScope.ActiveView:
                    return new FilteredElementCollector(doc, doc.ActiveView.Id).WherePasses(filter).WhereElementIsNotElementType().ToList();
                default:
                    return new FilteredElementCollector(doc).WherePasses(filter).WhereElementIsNotElementType().ToList();
            }
        }
    }
}
