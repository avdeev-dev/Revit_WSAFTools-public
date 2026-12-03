using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace VKiPT.Utilities
{
    /// <summary>Элемент связи, скрытый плагином на виде.</summary>
    public class HiddenRec
    {
        public long InstId;          // экземпляр связи в основной модели
        public string UniqueId;      // элемент внутри связанной модели
        public string Category, Link;

        public string Serialize() => $"{InstId}|{UniqueId}|{Category}|{Link}";
        public static HiddenRec Parse(string s)
        {
            var p = s.Split('|');
            return p.Length >= 4 && long.TryParse(p[0], out long id)
                ? new HiddenRec { InstId = id, UniqueId = p[1], Category = p[2], Link = p[3] } : null;
        }
        public string Key => InstId + "|" + UniqueId;
    }

    /// <summary>
    /// Список скрытых плагином элементов связей — хранится в самом виде (расширенное хранилище),
    /// поэтому переживает сохранение и синхронизацию. Revit API не умеет сам определить,
    /// какие элементы связи скрыты на виде, поэтому без этого списка вернуть их нельзя.
    /// </summary>
    public static class LinkHiddenStore
    {
        static readonly Guid SchemaGuid = new Guid("AAF54879-CAE1-4C25-BE51-E6ACC40B47BD");

        static Schema GetSchema()
        {
            Schema s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("VKiPT_HiddenLinkedElements");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddArrayField("Items", typeof(string));
            return b.Finish();
        }

        public static List<HiddenRec> Load(View v)
        {
            try
            {
                Schema s = Schema.Lookup(SchemaGuid);
                if (s == null) return new List<HiddenRec>();
                Entity e = v.GetEntity(s);
                if (!e.IsValid()) return new List<HiddenRec>();
                return e.Get<IList<string>>("Items").Select(HiddenRec.Parse).Where(r => r != null).ToList();
            }
            catch { return new List<HiddenRec>(); }
        }

        /// <summary>Записать список (внутри транзакции).</summary>
        public static void Save(View v, IEnumerable<HiddenRec> recs)
        {
            var list = recs.GroupBy(r => r.Key).Select(g => g.First().Serialize()).ToList();
            Schema s = GetSchema();
            if (list.Count == 0) { try { v.DeleteEntity(s); } catch { } return; }
            var e = new Entity(s);
            e.Set<IList<string>>("Items", list);
            v.SetEntity(e);
        }
    }

    public static class LinkElements
    {
        /// <summary>
        /// Элементы отмеченных категорий в связях, видимые на виде. В Revit 2024+ есть сборщик
        /// «элементы связи, видимые на виде основной модели» — вызываем через отражение, чтобы
        /// сборка не зависела от версии; если его нет — берём все элементы категории в связи.
        /// </summary>
        public static List<(Reference r, HiddenRec rec)> Collect(Document doc, View v, List<LinkInfo> links,
                                                                  List<LinkCategory> cats, List<string> log)
        {
            var res = new List<(Reference, HiddenRec)>();
            ConstructorInfo ctorInView = typeof(FilteredElementCollector)
                .GetConstructor(new[] { typeof(Document), typeof(ElementId), typeof(ElementId) });

            foreach (var li in links)
                foreach (var inst in li.Instances)
                {
                    Document ld = inst.GetLinkDocument();
                    if (ld == null) { log.Add($"«{li.TypeName}»: связь выгружена — пропущена."); continue; }
                    bool hidden = false;
                    try { hidden = inst.IsHidden(v); } catch { }
                    if (hidden) { log.Add($"«{li.TypeName}»: связь скрыта на виде — пропущена."); continue; }

                    foreach (var c in cats)
                    {
                        IList<Element> els;
                        try
                        {
                            var coll = ctorInView != null
                                ? (FilteredElementCollector)ctorInView.Invoke(new object[] { doc, v.Id, inst.Id })
                                : new FilteredElementCollector(ld);
                            els = coll.OfCategoryId(c.Id).WhereElementIsNotElementType().ToElements();
                        }
                        catch
                        {
                            els = new FilteredElementCollector(ld).OfCategoryId(c.Id).WhereElementIsNotElementType().ToElements();
                        }

                        int n = 0;
                        foreach (Element e in els)
                        {
                            try
                            {
                                var r = new Reference(e).CreateLinkReference(inst);
                                res.Add((r, new HiddenRec { InstId = inst.Id.Value, UniqueId = e.UniqueId, Category = c.Name, Link = li.TypeName }));
                                n++;
                            }
                            catch { /* элемент не поддерживает ссылку — пропускаем */ }
                        }
                        if (n > 0) log.Add($"«{li.TypeName}» / {c.Name}: {n}");
                    }
                }
            return res;
        }

        /// <summary>Ссылки на ранее скрытые элементы (по записанным ID).</summary>
        public static List<Reference> Rebuild(Document doc, IEnumerable<HiddenRec> recs, List<string> log)
        {
            var res = new List<Reference>();
            int lost = 0;
            foreach (var r in recs)
            {
                try
                {
                    var inst = doc.GetElement(new ElementId(r.InstId)) as RevitLinkInstance;
                    Element e = inst?.GetLinkDocument()?.GetElement(r.UniqueId);
                    if (e == null) { lost++; continue; }
                    res.Add(new Reference(e).CreateLinkReference(inst));
                }
                catch { lost++; }
            }
            if (lost > 0) log.Add($"Не найдено элементов из списка: {lost} (связь выгружена/удалена или элемент удалён в связи).");
            return res;
        }
    }
}
