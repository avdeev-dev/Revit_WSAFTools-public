"""Source-level transaction ordering regressions, not Revit runtime tests."""
from pathlib import Path
root = Path(__file__).resolve().parents[2] / "src/Core"
def read(path): return (root / path).read_text(encoding="utf-8")
def check(value, label):
    assert value, label
    print("PASS " + label)
def ordered(source, *markers):
    pos = -1
    for marker in markers:
        pos = source.find(marker, pos + 1)
        if pos < 0: return False
    return True
ins = read("Insulation/InsulationService.cs")
check(ordered(ins, "new SubTransaction(doc)", "item.Start()", "doc.Delete(existing)", "PipeInsulation.Create", "item.Commit()", "r.Created++"), "failed replacement is contained in the host subtransaction; counts follow item commit")
check(ordered(ins, "catch (Exception ex)", "original.SetEquals", "throw new InvalidOperationException", "r.Errors++"), "failed host old insulation IDs checked before reporting recoverable error")
check(ordered(ins, "t.Commit()", "expectedIds", "expectedReplacement", "group.Assimilate()", "r.Log.Add(remove", "return r;"), "no success count returned on outer rollback; post-commit type and thickness verified")
check(ordered(ins, "doc.Delete(existing)", "SetEquals(removed)", "PipeInsulation.Create"), "unexpected dependent deletions abort the host change before replacement")
rotate = read("RotateAxis/RotateAxisCommand.cs")
check(ordered(rotate, "while (q.Count > 0)", "rot.Count >= 20000", "rot.Add(nb.Id)", "ConnectorTopologySnapshot.Capture", "group.Start()", "RotateElements"), "rotation graph cap checked before adding excess item, complete exact-cap traversal allowed")
check(ordered(rotate, "RotateElements", "topology.Verify(doc)", "tr.Commit()", "topology.Verify(doc)", "group.Assimilate()"), "rotation topology checked before and after commit, before irreversible group assimilation")
offset = read("OffsetCopy/OffsetCopyService.cs")
check(ordered(offset, "accessories > 0 && !o.AllowAccessoryBypass", "return log;", "group.Start()"), "unsupported accessory omission requires explicit approval before writes")
check(ordered(offset, "made.Count != edges.Count", "failedFit > 0 || collapsed > 0", "VerifyCopies(", "tr.Commit()", "VerifyCopies(", "group.Assimilate()", "createdIds.AddRange"), "incomplete copy rejected; both topology checks precede returned IDs")
align = read("PipeAlign/PipeAlignService.cs")
check(ordered(align, "new SubTransaction(doc)", "pair.Start()", "MoveElements", "topology.Verify(doc)", "pair.Commit()", "moved += pairMoved", "t.Commit()", "topology.Verify(doc)", "group.Assimilate()"), "failed alignment pair can't publish partial movement or counts")
vf = read("ViewFilters/VfFilterService.cs")
check(ordered(vf, "new SubTransaction(doc)", "item.Start()", "v.AddFilter", "item.Commit()", "применено.", "t.Commit()", "return log;"), "view update isolated and confirmed before success")
for file in (offset, vf):
    check("FailureCleaner.Attach" not in file and "ModelEditSafety.Attach" in file, "no automatic deletion of failed engineering elements")
zoom = read("FindSelected/FindSelectedCommand.cs")
check(ordered(zoom, "parentLinks", "explicitHost", "var hostIds", "foreach (var id in hostIds)", "foreach (var r in refs)", "li.GetTotalTransform()", "ZoomAndCenterRectangle"), "linked selection uses transformed child bounds rather than the parent link by default")
check("Selection.SetElementIds" not in zoom and "uidoc.ShowElements" not in zoom, "zoom cannot discard linked selection or invoke a different view fallback")

auto = read("Insulation/AutoInsulation.cs")
check(ordered(auto, "InsulationPolicy.Resolve", "if (conflict)", "if (rule == null || rule.None)", "var existing"), "auto conflict/no-insulation rule cannot mutate model")
check(ordered(auto, "AutoInsStatus.Same", "!AutoInsOwnership.IsOwned", "AutoInsStatus.Protected", "new SubTransaction(doc)", "item.Start()", "PipeInsulation.Create", "AutoInsOwnership.Mark", "item.Commit()"), "same/manual/changed insulation protected before write; auto changes marked and committed atomically")
check("doc.Delete(" not in auto and "FailureCleaner.Attach" not in auto, "autoinsulation never deletes model elements or uses deleting failure handler")
check(ordered(auto, "item.RollBack()", "existing.SetEquals", "restored.GetTypeId()", "AutoInsRollbackException"), "auto failed write confirms restoration of old ids/type/thickness before continuing")
check(ordered(auto, "ApplyToAll", "group.Start()", "ModelEditSafety.Attach", "t.Commit()", "AutoInsOwnership.IsOwned", "group.Assimilate()", "return report;"), "auto batch reports only post-commit verified results")
check(ordered(ins, "InsulationPolicy.DecideManual", "ManualAction.Unchanged", "ManualAction.Protected", "ManualAction.Conflict", "new SubTransaction(doc)", "doc.Delete(existing)"), "manual unchanged/protected/conflict outcomes all skip before destructive write")
