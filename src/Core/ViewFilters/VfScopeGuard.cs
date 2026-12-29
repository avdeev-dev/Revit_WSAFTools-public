using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    internal static class VfScopeGuard
    {
        internal static void ValidateTargets(Document doc,IList<View> selected)
        {
            if(doc==null||!doc.IsValidObject||doc.IsReadOnly)
                throw new InvalidOperationException("Документ недоступен для изменения.");
            if(selected==null||selected.Count==0||selected.Any(v=>v==null||!v.IsValidObject||v.Document!=doc||!v.AreGraphicsOverridesAllowed()))
                throw new InvalidOperationException("Выберите доступные графические виды текущего проекта.");
            if(selected.Select(v=>v.Id.Value).Distinct().Count()!=selected.Count)throw new InvalidOperationException("Выбранные виды повторяются.");
        }

        internal static List<string> Inspect(Document doc,IList<View> selected,IEnumerable<ElementId> changedFilters=null)
        {
            ValidateTargets(doc,selected);
            var ids=new HashSet<long>(selected.Select(v=>v.Id.Value));
            var filters=new HashSet<long>((changedFilters??Enumerable.Empty<ElementId>()).Select(id=>id.Value));
            var facts=new List<VfViewScopeFact>();
            // Collect all views including templates, not only the view picker list. Never
            // swallow an unreadable graphical view's filter list: scope is then unknown.
            foreach(var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                try
                {
                    var graphics=v.AreGraphicsOverridesAllowed();
                    facts.Add(new VfViewScopeFact{Id=v.Id.Value,Name=v.Name,IsTemplate=v.IsTemplate,
                        TemplateId=v.ViewTemplateId.Value,PrimaryId=graphics&&!v.IsTemplate?v.GetPrimaryViewId().Value:-1,
                        FilterIds=graphics&&filters.Count>0?v.GetFilters().Select(id=>id.Value).Where(filters.Contains).ToArray():Array.Empty<long>()});
                }
                catch(Exception ex)
                {
                    throw new InvalidOperationException($"Не удалось проверить область изменений для вида {v.Id.Value}. Ничего не изменено.",ex);
                }
            }
            var conflicts=VfScopePolicy.ExternalEffects(facts,ids,filters);
            var names=facts.ToDictionary(v=>v.Id,v=>(v.IsTemplate?"шаблон ":"вид ")+"«"+v.Name+"» (ID "+v.Id+")");
            var result=new List<string>();
            var filterNames=new VisibilityOperationMemo<long,string>();
            foreach(var c in conflicts)
            {
                string outside=names[c.ViewId];
                switch(c.Kind)
                {
                    case VfScopeConflictKind.Template:
                        result.Add($"{outside}: назначен выбранный шаблон; изменения затронут невыбранный вид.");break;
                    case VfScopeConflictKind.DependentView:
                        result.Add($"{outside}: связан с выбранным основным/зависимым видом; выберите всю группу видов.");break;
                    case VfScopeConflictKind.SharedFilter:
                        var name=filterNames.Get(c.RelatedId,()=>doc.GetElement(new ElementId(c.RelatedId))?.Name??c.RelatedId.ToString());
                        result.Add($"{outside}: используется общий фильтр «{name}»; его правила и имя сохранены.");break;
                }
            }
            return result;
        }

        internal static void Require(Document doc,IList<View> selected,IEnumerable<ElementId> changedFilters=null)
        {
            var conflicts=Inspect(doc,selected,changedFilters);
            if(conflicts.Count>0)
                throw new InvalidOperationException("Изменения затронули бы невыбранные виды. Ничего не изменено.\n"+Excerpt(conflicts));
        }

        internal static string Excerpt(IEnumerable<string> lines,int limit=12)
        {
            var all=lines.ToList();
            return string.Join("\n",all.Take(limit))+(all.Count>limit?$"\n… и ещё: {all.Count-limit}.":"");
        }
    }
}
