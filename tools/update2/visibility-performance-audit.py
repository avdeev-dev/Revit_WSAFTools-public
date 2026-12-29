"""Operation-local visibility source guards (no live Revit benchmark)."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]/'src/Core'
def src(p):return (root/p).read_text(encoding='utf-8-sig')
def check(ok,msg):
    assert ok,msg
    print('PASS: '+msg)
a=src('Visibility/VisApp.cs');l=src('Links/LinkService.cs');helper=src('Visibility/VisibilityOperationIndex.cs')
check('ToLookup(i=>i.GetTypeId())' in l and 'li.Instances = instances[t.Id].ToList();' in l,'one instance grouping instead of link type × instance API identity reads')
check('var linkedViews=new LinkedViewSearch(linkedViewPattern)' in l and 'readonly VisibilityOperationMemo<Document,ILookup<ViewType,long>>' in l,'linked catalog scoped to one call and exact linked document; scalar IDs')
check('VisibilityOperationMemo<(Document doc,long host),Fact>' in l and 'live.UniqueId!=lv.UniqueId' in l and 'LinkedViewId = live.Id' in l,'linked view choice memo per host and document, live identity checked before write')
check('VisibilityOperationIndex.ChooseLinkedView(cands,hostLevel?.Name,hostLevel?.ProjectElevation' in l,'linked view level choice keeps exact-name, nearest-elevation and fallback policy')
check(a.count('var scan=new SystemHintScan(doc);')==2 and 'doc.Regenerate();' in a and a.index('doc.Regenerate();',a.index('internal void ApplyQuickSystems'))<a.index('var scan=new SystemHintScan(doc);',a.index('internal void ApplyQuickSystems')),'fresh membership reader in each scan and after filter reset/regeneration')
check('sourceNames.Get(host' in a and 'systemNames.Get(id' in a and 'typeNames.Get(id' in a and a.count('var type=doc.GetElement(id);')==1,'one host, system and type abbreviation read per unique ID/scan')
check('VisibilityOperationIndex.SharedReferences(candidates,' in a and 'other.Id!=v.Id&&other.AreGraphicsOverridesAllowed()' in a,'batch shared filter probe includes all other graphical views')
cleanup=a.split('static void RemoveOwnSystemFilters',1)[1].split('static void RequireEditableSystemFilters',1)[0]
check('shared.UnionWith(remaining)' in helper and 'if(temporary||v.IsTemporaryViewPropertiesModeEnabled())return;' in cleanup,'unknown reference retains filters and temporary mode never deletes definitions')
check(cleanup.index('v.RemoveFilter(id)')<cleanup.index('doc.Regenerate()')<cleanup.index('v.GetFilters()')<cleanup.index('SharedReferences(candidates,')<cleanup.index('doc.Delete(deletable)'),'detach and regenerate; verify current view refs before fresh shared scan and deletion')
check('entity.Get<string>("OwnerView")==v.UniqueId' in cleanup and cleanup.count('doc.Delete(')==1 and 'ExactDeletion(deletable,doc.Delete(deletable))' in cleanup,'delete only exact owner definitions in one batch; reject cascade')
check('t.GetStatus()==TransactionStatus.Started&&t.RollBack()!=TransactionStatus.RolledBack' in a and 'throw new InvalidOperationException("Удаление фильтров систем' in cleanup,'cleanup rejection rolls back enclosing InView transaction')
check('RequireEditableSystemFilters(doc,v)' in a and 'Do(expected?.Context' in a and 'doc.GetElement(id).GroupId!=ElementId.InvalidElementId' in a,'original quick systems context, scope and group protection remains')

vf=src('ViewFilters/VfFilterService.cs');guard=src('ViewFilters/VfScopeGuard.cs')
check('ToLookup(f=>f.Name,StringComparer.Ordinal)' in vf and 'all[candidate].FirstOrDefault()' in vf,'one filter-name index preserves exact legacy lookup priority and collector order')
check('Where(filters.Contains).ToArray()' in guard and 'filterNames.Get(c.RelatedId' in guard,'scope keeps only candidate filter references and resolves each conflicting definition name once')

transaction=a.split("static string InView(UIApplication app",1)[1].split("public static string ToggleCategory",1)[0]
check("ModelEditSafety.Attach(t)" in transaction and "t.RollBack()!=TransactionStatus.RolledBack" in transaction,"visibility transaction failure guard preserves warnings and explicitly checks rollback")
