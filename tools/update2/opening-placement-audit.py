"""Static ordering checks; no native Revit model is used here."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'src/Core/Openings/OpeningService.cs').read_text(encoding='utf-8-sig')
c=(root/'src/Core/Openings/OpeningCommand.cs').read_text(encoding='utf-8-sig')
cal=(root/'src/Core/Openings/BoxCalibrate.cs').read_text(encoding='utf-8-sig')
assert 'if (p[0] == "DeleteOld") continue;' in s and 'Подтверждаю замену однозначно совпадающих боксов плагина",false)' in c and 'approval.IsChecked==true' in c
assert 'conflicts.Count==1&&conflicts[0].marked&&candidate.SameCenter' in s and 'if(conflicts.Count>0&&!canReplace)' in s
assert s.index('if(groups.Count==0)') < s.index('ExistingBoxes(doc,symbol)') < s.index('group.Start()')
assert s.index('if (!okp) throw') < s.index('Mark(fi);') < s.index('doc.Delete(replaceIds.ToList())') < s.index('tr.Commit()!=TransactionStatus.Committed') < s.index('group.Assimilate()!=TransactionStatus.Committed')
assert 'replaceIds.SetEquals(removed)' in s and 'FailureCleaner.Attach(tr)' not in s
assert 'entity.Get<string>("By")=="VKiPT"' in s and 'RegenerationFailedException' in cal and 'st.RollBack()!=TransactionStatus.RolledBack' in cal
assert 'FilterNames.Find(doc, name' not in s and 'sub.Commit()!=TransactionStatus.Committed' in s
print('PASS opening ownership, explicit replacement, idempotent collision guard, fail-closed writes and deferred deletion')
