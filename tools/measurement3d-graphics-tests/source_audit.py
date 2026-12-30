from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'src/Core/Measure3D/MeasurementGraphics.cs').read_text(encoding='utf-8-sig')
assert 'IDirectContext3DServer' in s and 'DrawContext.FlushBuffer' in s
assert 'SetActiveServers(current)' in s and 'GetActiveServerIds().ToList()' in s and 'if(current.Remove(ServerId))' in s
assert 'SetActiveServers(current,doc)' not in s and 'GetActiveServerIds(doc)' in s
assert 'Func<Guid,Document,long,double[],string[],bool>' in s and 'BridgeSlot' in s
assert 'lease!=sender' in s and 'if(!cleared)' in s and 'Volatile.Write(ref scene,null)' in s
assert 'ReferenceEquals(Volatile.Read(ref scene),s)' in s and 's.Matches(view)' in s and 'lock(gate)' in s
assert 'v.Id.Value==ViewId&&SameDocument(v.Document,Document)' in s
assert 'Transform.CreateTranslation(Point(origin))' in s and 'DrawContext.SetWorldTransform(Transform.Identity)' in s
assert 'UsesHandles()=>false' in s and 'Transaction(' not in s and 'DirectShape' not in s and 'TemporaryGraphicsManager' not in s and 'FilteredElementCollector' not in s
assert 'service.RemoveServer(ServerId)' in s and 'IsRegisteredServerId(ServerId)' in s
print('PASS native transient geometry, exact view/document identity, own-only app-level server lease, detached snapshot, no model operations')
