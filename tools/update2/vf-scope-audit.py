"""Static source guards, not live Revit acceptance."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]/'src/Core'
def src(p):return (root/p).read_text(encoding='utf-8-sig')
def check(ok,msg):
    assert ok,msg
    print('PASS: '+msg)
f=src('ViewFilters/VfFilterService.cs')
form=src('ViewFilters/VfForm.cs')
g=src('ViewFilters/VfScopeGuard.cs')
l=src('Links/LinkService.cs')
lf=src('Links/LinkForm.cs')
v=src('ViewFilters/VfModel.cs')
check('var plan=Preview(doc,views,sp);' in f and f.index('plan.Blocking.Count>0')<f.index('using (var t = new Transaction(doc'), 'scope rejection before first filter transaction')
check('FilterNames.Find(doc' not in f and f.index('FindExisting(')<f.index('static ParameterFilterElement Upsert'), 'read-only legacy-name resolution; no rename before scope confirmation')
check('var ids=new[]{p.Main,p.Rest}' in f and 'VfScopeGuard.Inspect(doc,views,ids)' in f,'main and inverse filter definitions in impact scan')
check('OfClass(typeof(View)).Cast<View>()' in g and 'v.GetFilters()' in g and 'v.GetPrimaryViewId()' in g and 'v.ViewTemplateId.Value' in g,'inspect actual views and templates, filter references, primary and template identity')
check('Не удалось проверить область изменений' in g and 'throw new InvalidOperationException' in g,'unreadable graphical view does not silently permit shared definition edit')
check('ConfirmScope("Область фильтра",preview.Lines,preview.Blocking)' in form and 'sp,preview.Signature' in form and 'plan.Signature!=confirmedSignature' in f,'confirm scope then revalidate before write')
check('views.Count!=_viewSel.Count' in form and 'views.Count!=_viewSel.Count' in lf,'stale explicit selection does not fall back to active view')
check('VfScopeGuard.Require(doc,new[]{v});' in v and 'VfScopeGuard.Require(doc,views);' in l,'scope guard covers graphic preset and link service entry points')
check('ResolveLinks(all,rule)' in v and 'все {li.Instances.Count} экз.' in v,'preview and execution use same instance resolution, including group fallback')
check('ModelEditSafety.Attach(t)' in v and 'ModelEditSafety.Attach(t)' in l and 't.Commit()!=TransactionStatus.Committed' in v and 't.Commit()!=TransactionStatus.Committed' in l,'checked commits with no automatic deletion for view/link scope')
