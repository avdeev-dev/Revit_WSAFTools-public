"""Source safety audit. This does not claim that Revit exposes the dependency at runtime."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
section=(root/'src/Core/SectionReturn/SectionReturn.cs').read_text(encoding='utf-8-sig')
policy=(root/'src/Core/SectionReturn/SectionReturnPolicy.cs').read_text(encoding='utf-8-sig')
create=(root/'src/Core/Section/SectionService.cs').read_text(encoding='utf-8-sig')
host=(root/'src/Core/Tasks/TasksHost.cs').read_text(encoding='utf-8-sig')
def check(ok,label):
    assert ok,label
    print('PASS:',label)
def ordered(s,*m):
    pos=-1
    for token in m:
        pos=s.find(token,pos+1)
        if pos<0:return False
    return True
marker=section[section.index('static Element Marker('):section.index('static XYZ LineMid(')]
check('GetDependentElements(null)' in marker and 'containsTarget&&related.Length==1' in marker and 'ResolveMarker(evidence)' in marker and 'Value - 1' not in marker and 'FirstOrDefault' not in marker,'marker requires dependency, not name or adjacent element-id guessing')
check('doc.GetElement(binding.UniqueId)' in section and 'doc.GetElement(binding.Name)' not in section,'section uses stable UniqueId only')
check('doc.IsDetached' in section and 'doc.IsLinked' in section and 'GetModelGUID()' in section and 'GetWorksharingCentralModelPath()' in section and 'doc.Title' not in section,'project identity separates cloud, central, local and detached')
check('ReadLegacy' in section and 'c.Unresolved' in section and 'File.Replace(temp,path,null)' in section,'legacy settings confirmed explicitly and scoped persistence is atomic')
check(ordered(section,'uidoc.Selection.PickPoint','ModelKey(doc)!=o.Key','marker.UniqueId!=markerUid','group.Start()', 'ModelEditSafety.Attach(tr)','MoveElement(doc,marker.Id,delta)','VerifyMoved(doc,binding.UniqueId,expected)','tr.Commit()', 'VerifyMoved(doc,binding.UniqueId,expected)','group.Assimilate()'),'revalidate picked context/marker; verify target geometry pre/post commit and assimilate only on success')
check('SectionReturnService.RefreshRibbonForActiveDocument(app);' in host and 'nextRibbonCheck' in section,'reuse bounded existing Idling pump for model captions')
check('doc.ActiveView?.Id!=plan.Id' in create and 'ModelEditSafety.Attach(tr)' in create and 'tr.Commit()!=TransactionStatus.Committed' in create,'creation checks active plan, failure handling and commit')
