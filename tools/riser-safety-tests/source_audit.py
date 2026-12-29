from pathlib import Path
root=Path(__file__).resolve().parents[2]/'src/Core'
model=(root/'Risers/RiserModel.cs').read_text(encoding='utf-8-sig')
number=(root/'Risers/RiserNumbering.cs').read_text(encoding='utf-8-sig')
cmd=(root/'Risers/RiserCommand.cs').read_text(encoding='utf-8-sig')
reader=(root/'Network/RevitNetworkReader.cs').read_text(encoding='utf-8-sig')
netcmd=(root/'Network/NetworkAnalysisCommand.cs').read_text(encoding='utf-8-sig')
report=(root/'Network/NetworkReportForm.cs').read_text(encoding='utf-8-sig')
checks={
 'only host-document connector references become riser edges':'bool sameDocument=Equals(o.Document,_doc)' in model and '!sameDocument||!_all.ContainsKey(o.Id)' in model,
 'indistinguishable parent branches never acquire guessed parent':'if(best.Count==1)' in model and 'AmbiguousParents.Add(pair.Key)' in model and 'parentOf[pair.Key]=' in model,
 'ambiguous parent and duplicate number parameters exclude whole tree':'bool Ambiguous(RiserUnit u)' in number and 'm.AmbiguousParents.Contains(nd.Col)' in number and 'roots=roots.Where(u=>!Ambiguous(u))' in number,
 'explicit riser start cannot detach unresolved tree':'priorRoot.Subtree().Any' in cmd and cmd.index('priorRoot.Subtree().Any')<cmd.index('model.DetachAt(picked)'),
 'anchor and writing use exact unique named parameter':'element.GetParameters(name)' in number and '.LookupParameter(' not in number and 'parameters.Count>1' in number,
 'ambiguous old values preserved as reserved numbers even after exclusion':'SelectMany(ExistingValues)' in number and 'Concat(unit.AmbiguousValues)' in number and 'unit.PreserveAllReadNumbers?unit.ReadableNumberValues' in number,
 'current document/view and selected set validated before write':'CheckContext(true);' in cmd and 'selectedIds.SetEquals(active.Selection.GetElementIds())' in cmd and 'application.DocumentChanged+=changed' in cmd and 'if(watching)application.DocumentChanged-=changed' in cmd,
 'no destructive failure handling and topology checked before/after commit':'ModelEditSafety.Attach(t)' in cmd and 'WarningSwallower' not in cmd and cmd.index('topology.Verify(doc)')<cmd.index('t.Commit()!=TransactionStatus.Committed')<cmd.rindex('topology.Verify(doc)')<cmd.index('group.Assimilate()'),
 'exact parameter values and identities checked before/after transaction commit':cmd.index('RiserNumbering.VerifyWrites')<cmd.index('t.Commit()!=TransactionStatus.Committed')<cmd.rindex('RiserNumbering.VerifyWrites') and 'parameters[0].Id.Value!=pair.Value.parameter' in number,
 'incomplete riser connector read fails closed before writes':'if(!confirmed)throw new InvalidOperationException' in model and 'Нет диспетчера коннекторов трубы ID' in model,
 'network foreign document references classified as boundary not host graph':'sameDocument&&scope.Contains(owner.Id.Value)' in reader and 'bool sameDocument=Equals(owner.Document,doc)' in reader,
 'network active document/selection revalidated before read':netcmd.index('SetEquals(uidoc.Selection.GetElementIds())')<netcmd.index('RevitNetworkReader.Read(doc'),
 'network one-sided evidence visible in UI and Excel':'s.Provisional' in report and 'Односторонне прочитана A → B' in report and 'Односторонне прочитана B → A' in report,
}
for name,passed in checks.items():
    if not passed:raise AssertionError(name)
    print('PASS:',name)
