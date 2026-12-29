using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    // Plain facts read in the current Revit API context; scope analysis itself is pure.
    internal sealed class VfViewScopeFact
    {
        internal long Id, TemplateId=-1, PrimaryId=-1;
        internal bool IsTemplate;
        internal string Name="";
        internal long[] FilterIds=Array.Empty<long>();
        internal long FamilyId=>PrimaryId>0?PrimaryId:Id;
    }

    internal enum VfScopeConflictKind { Template, DependentView, SharedFilter }
    internal sealed class VfScopeConflict
    {
        internal long ViewId, RelatedId;
        internal VfScopeConflictKind Kind;
    }

    internal static class VfScopePolicy
    {
        internal static List<VfScopeConflict> ExternalEffects(IEnumerable<VfViewScopeFact> facts,
            IEnumerable<long> selectedIds,IEnumerable<long> changedFilters)
        {
            var views=facts.ToArray();
            var selected=new HashSet<long>(selectedIds);
            var filters=new HashSet<long>(changedFilters);
            if(selected.Count==0||!selected.IsSubsetOf(views.Select(v=>v.Id)))
                throw new InvalidOperationException("Не удалось подтвердить выбранные виды.");
            var chosen=views.Where(v=>selected.Contains(v.Id)).ToList();
            var templates=new HashSet<long>(chosen.Where(v=>v.IsTemplate).Select(v=>v.Id));
            var families=new HashSet<long>(chosen.Where(v=>!v.IsTemplate).Select(v=>v.FamilyId));
            var conflicts=new List<VfScopeConflict>();
            foreach(var v in views.Where(v=>!selected.Contains(v.Id)).OrderBy(v=>v.Id))
            {
                // Directly editing a template can affect assigned views. A partial primary/
                // dependent family can likewise share graphics properties. Do not guess which
                // parameter is controlled: the whole family must be explicitly selected.
                if(templates.Contains(v.TemplateId))
                    conflicts.Add(new VfScopeConflict{ViewId=v.Id,RelatedId=v.TemplateId,Kind=VfScopeConflictKind.Template});
                if(!v.IsTemplate&&families.Contains(v.FamilyId))
                    conflicts.Add(new VfScopeConflict{ViewId=v.Id,RelatedId=v.FamilyId,Kind=VfScopeConflictKind.DependentView});
                // Even disabled filters are definitions shared by the document. Their rules
                // and names may not be changed when any unselected view/template uses them.
                foreach(var f in v.FilterIds.Where(filters.Contains).Distinct().OrderBy(x=>x))
                    conflicts.Add(new VfScopeConflict{ViewId=v.Id,RelatedId=f,Kind=VfScopeConflictKind.SharedFilter});
            }
            return conflicts;
        }
    }
}
