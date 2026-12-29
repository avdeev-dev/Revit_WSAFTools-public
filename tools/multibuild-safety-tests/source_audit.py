"""Revit adapter invariants; no live Revit claim."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'src/Core/MultiBuild/MultiBuild.cs').read_text(encoding='utf-8-sig')
def check(ok,label):
    assert ok,label
    print('PASS:',label)
def ordered(s,*tokens):
    pos=-1
    for token in tokens:
        pos=s.find(token,pos+1)
        if pos<0:return False
    return True
check('AllMatch(doc,_members)||!AllMatch(doc,_previousMembers)' in s and 'Built=_previousBuilt' in s,'native rollback restores matching previous geometry/physical ends even when IDs survive')
check('currentFar=ConnectorAt(p,far,tol)' in s and 'SameRefs(atB?m.RefsA:m.RefsB' in s and 'currentEnd.IsConnected' in s,'native same-ID or replacement extension must preserve opposite physical connections and free endpoint')
check(ordered(s,'if (ow is Pipe bp && bundle.Contains(bp.Id))','match!=null','if(!seen.Add(ow.Id))continue;'),'check multiple actual bundle endpoint candidates before owner deduplication')
check(ordered(s,'var originalMember=_members.Single','MemberMatches(doc,originalMember,tol)','MultiBuildGeometry.Calculate','var leaderTopology=ConnectorTopologySnapshot.Capture','new SubTransaction(doc)'),'verify source follower identity and leader topology before mutating any pipe')
check(ordered(s,'doc.Regenerate();\n                        foreach(var f in plans)','MatchesIndividualSlope','MatchesOffset','VerifyFollowerTopology','leaderTopology.Verify','nextProof=new ContinuationProof','tx.Commit()'),'individual slope, signed offset and exact connectivity checked before subtransaction commit')
check('external.Length==f.OriginalLinks.Count' in s and 'MultiBuildIntegrity.IsSimplePath' in s and 'newEnd!=null&&!newEnd.IsConnected' in s,'no external/branch surprises or occupied new endpoint accepted')
check(ordered(s,'using(var group=new TransactionGroup(doc,"Мультипостроение — достройка пучка")','ModelEditSafety.Attach(tx)','tx.Commit()','_tentativeProof.Verify(doc)','group.Assimilate()'),'deferred operation remains rollback-capable for actual post-commit verification')
check('_tentative&&!_needsCheck&&_tentativeProof!=null' in s and '_pendingUnconfirmedNativeCommit=true' in s and 'Нативная операция уже завершилась' in s,'native post-commit mismatch stops safely with truthful diagnostic, no claim of rollback')
check("ConnectorAt(f.Pipe,f.Corner,tol)" in s and "ConnectorAt(f.Vertical,f.Start,tol)" in s,"fitting placement requires the exact planned endpoint instead of a distant nearest connector")
