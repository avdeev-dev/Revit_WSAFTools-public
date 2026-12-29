"""Source integration gates for ownership/transaction flow; not a Revit simulation."""
from pathlib import Path
root = Path(__file__).resolve().parents[2] / "src/Core/AutoTag"
def read(name): return (root/name).read_text(encoding="utf-8")
def check(value, description):
    assert value, description
    print("PASS " + description)
def ordered(source,*markers):
    pos=-1
    for marker in markers:
        pos=source.find(marker,pos+1)
        if pos<0:return False
    return True
service=read("AutoTagService.cs")
form=read("AutoTagForm.cs")
owner=read("AutoTagOwnership.cs")
check("DeleteOld = true" not in service and '_cbDelete.IsChecked = false' in form and 'B("Delete"' not in form and '"Delete\\t"' not in form, "replacement never defaults on or restores saved consent")
check(ordered(service,"o.DeleteOld && !o.SelectedOnly","g.Dimension == o.DimOnly","confirm.Show() != TaskDialogResult.Yes","group.Start()","t.Start()","doc.Delete(deleteIds)","ExactDelete(deleteIds, deleted)"), "current-view current-kind replacement explicitly approved and actual delete set verified")
check("StoredIds(" not in service and "5D2B8E6A" not in service and "5D2B8E6A" not in owner, "legacy numeric ID ownership never adopted")
check(ordered(owner,"element.OwnerViewId != view.Id","element.Pinned","element.GroupId","element.IsHidden(view)","element.UniqueId"), "foreign, pinned, grouped, hidden or unknown annotations protected")
check(ordered(owner,"expected.ViewId != view.UniqueId","doc.GetElement(entry.UniqueId)","Policy.GroupMatches"), "ownership revalidated via unique IDs and actual state in original view")
check("duplicateIds.Contains(e.UniqueId)" in owner and "!Verify(doc, view, group)" in owner, "duplicate or invalid group ownership not selected")
check("obstacles.CreatedGroups.Add(new List<ElementId> { tag.Id })" in service and "obstacles.CreatedGroups.Add(ids.ToList())" in service and "obstacles.CreatedGroups.Add(new List<ElementId> { id })" in service, "new singles, full shelf groups and dimensions recorded separately")
check(ordered(service,"obstacles.SingleRejected > 0","obstacles.SingleUnresolved > 0","obstacles.SingleNoBounds > 0","obstacles.GroupFallbacks > 0","t.RollBack()"), "incomplete or unresolved replacement rolled back before commit")
check(ordered(service,"t.Commit()","VerifyIdentities()","AutoTagOwnership.CaptureGroup","AutoTagOwnershipPolicy.Covers(deletedCoverage, newCoverage)","group.RollBack()","metadata.Start()","AutoTagOwnership.Save","metadata.Commit()","VerifyIdentities()","AutoTagOwnership.Verify","group.Assimilate()","committed = true"), "coverage checked against finalized geometry; metadata and verification within reversible transaction group")
check("protectedIds.Concat(createdIdentities)" in service and "element.UniqueId != priorElement.Value" in service and "element.OwnerViewId != view.Id" in service, "retained and new annotation identities verified before assimilation")
check("return committed ? Result.Succeeded : Result.Cancelled;" in read("AutoTagCommand.cs") and "return committed ? Result.Succeeded : Result.Cancelled;" in read("AutoDimCommand.cs"), "both actual command entry points report cancellation when no confirmed model commit")
check(all(name in owner for name in ("ProjectionLinePatternId","ProjectionLineColor","ProjectionLineWeight","CutLinePatternId","CutLineColor","CutLineWeight","CutForegroundPatternId","CutForegroundPatternColor","IsCutForegroundPatternVisible","CutBackgroundPatternId","CutBackgroundPatternColor","IsCutBackgroundPatternVisible","SurfaceForegroundPatternId","SurfaceForegroundPatternColor","IsSurfaceForegroundPatternVisible","SurfaceBackgroundPatternId","SurfaceBackgroundPatternColor","IsSurfaceBackgroundPatternVisible","Transparency","DetailLevel","Halftone")), "all Revit 2024 element graphics overrides fingerprinted")
check("GetDependentElements(null).Any(dependent => !roster.Contains(dependent))" in owner, "foreign dependent protects group, internal roster dependencies allowed")
check("CategoryType.Annotation" in owner and "ExactIdentities(expected, AutoTagOwnership.ViewIdentities(doc, view))" in service, "verify exact actual full annotation roster after commits")
check(ordered(service,"confirm.Show() != TaskDialogResult.Yes","RequireContext(app, doc, viewId, viewUid, selection)","ExactIdentities(prior, AutoTagOwnership.ViewIdentities(doc, view))","group.Start()","t.Start()","RequireContext(app, doc, viewId, viewUid, selection)","ExactIdentities(prior, AutoTagOwnership.ViewIdentities(doc, view))","doc.Delete(deleteIds)"), "approval rechecks active doc/view and exact prior annotation roster before deletion")
for name in ("AutoTagCommand.cs","AutoDimCommand.cs"):
    check(ordered(read(name),"initialSelection = new HashSet","viewUniqueId = plan.UniqueId","f.ShowDialog","RequireContext(data.Application, doc, viewId, viewUniqueId","options.SelectedOnly ? initialSelection : null","AutoTagService.Run(current"), name+" revalidates original context and selected IDs after dialog")
check("!Equals(current.Document, original)" in service and "plan.UniqueId != viewUniqueId" in service and "!selection.SetEquals(current.Selection.GetElementIds())" in service, "context rejects different document/view or selection")
check("Run(UIDocument uidoc, ViewPlan view, AtOptions o) =>" in service, "old public service signature retained")
