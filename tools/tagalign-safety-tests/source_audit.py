from pathlib import Path
p=Path(__file__).resolve().parents[2]/"src/Core/TagAlign/TagAlignService.cs"
s=p.read_text(encoding="utf-8")
checks={
    "legacy records not accepted": 'p.Length!=15||p[0]!="v4"' in s and 'if(!expected.Proven)' in s,
    "full ordered roster + references": 'ExactOrder(expected.Members,actual)' in s and 'x.Data.Reference==TagReference(x.Tag)' in s,
    "owner-view collector not visibility limited": 'ElementOwnerViewFilter(view.Id)' in s,
    "exact owned line required before delete": 'g.LineUids.Select(uid=>RequireLine(doc,view,g,uid).Id)' in s and 'TagAlignOwnershipPolicy.OwnLine' in s,
    "no cascade": 'var actual=doc.Delete(ids)' in s and 'actual.Select(x=>x.Value.ToString' in s,
    "manual edits guarded": 'dc.GetDependentElements(null)' in s and 'dc.IsHidden(view)' in s and 'GetElementOverrides(dc.Id)' in s,
    "rollback guard and postcommit verify": 'ModelEditSafety.Attach(tr)' in s and s.count('verify();')>=4 and s.count('tg.Assimilate()')>=3,
    "actual head and line plan verification": 'TagHeadPosition.DistanceTo(x.Head)' in s and 'VerifyLines();' in s and 'expectedLeaders[x.Tag.Id].Verify(x.Tag)' in s,
    "direct partial selection refused; update expands to full roster": 'FullSelection(actual,selectedUids)' in s and 'sel.Contains(x.Key.Id)' in s and 'ValidateTags(doc,view,order,true)' in s and 'skipped.Add(ex.Message);continue' in s and 'FullSelection(order.Select' not in s,
    "individual alignment protects group lines and sample": "if(sample||!changesRequested)continue" in s and "CanAlignIndividually" in s and "CheckedGroups(doc,view,roster,readIndex)" in s,
    "fresh group exact identifiers": 'memberUids=infos.Select(x=>x.Tag.UniqueId)' in s and 'lineUids=created.Select(id=>doc.GetElement(id).UniqueId)' in s,
}
for name,ok in checks.items():
    print(("PASS " if ok else "FAIL ")+name)
assert all(checks.values())
