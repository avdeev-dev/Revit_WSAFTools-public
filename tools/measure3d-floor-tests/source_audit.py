from pathlib import Path
root=Path(__file__).resolve().parents[2]
p=(root/'src/Core/Measure3D/MeasurementFloor.cs').read_text(encoding='utf-8-sig')
policy=(root/'src/Core/Measure3D/MeasurementFloorPolicy.cs').read_text(encoding='utf-8-sig')
checks={
 'actual solid/ray geometry in local coordinates': all(x in p for x in ('ToLocal.OfPoint(new XYZ(p.X, p.Y, bottom))','solid.IntersectWithCurve(line, options)','GetInstanceGeometry()','GetCurveSegment(i)','interval.Low <= bottom + Mm(0.1)')),
 'linked floor exact instance transform and workset': all(x in p for x in ('source.GetLinkDocument()','source.GetTotalTransform()','explicitLink.Document.Equals(host)','StringComparison.Ordinal','BoundingBoxIntersectsFilter','source.Id.Value, floorWorkset')),
 'auto AR/KR and explicit link scope': all(x in p for x in ('IsCandidateLink(link, structural)','MeasurementLinkRolePolicy.Matches(structural, link.Name, linked.Title, typeName)','new List<RevitLinkInstance> { explicitLink }','MaxLinkInstances = 128','sources.OrderBy(x => x.Id.Value)','budget.FloorCandidate()')),
 'traceable source and not an implied finished floor': all(x in p for x in ('x.LinkId == decision.LinkId','x.Element.Id.Value == decision.FloorId','чистый пол отдельно не подтверждён','нескольким экземплярам')),
 'actual nearest regardless of nominal level, explicit discrepancy warnings': all(x in p for x in ('ProjectElevation','SameReferenceLevel(level, floor.Level, levelTol)','ReferenceAboveElement','этаж не подтверждён','уровня привязки не найдена','Отметка фактического верха','Отметка фактического низа','Кандидатов на вертикали','ProbeEvidence')) and not any(x in (p+policy) for x in ('RequireLevel','requireLevel','if (f.SameLevel)','if (!f.SameLevel)')) and 'eligible = floor.Where(f => bottom - f.Range.High' in policy,
 'actual verified insulation': all(x in p for x in ('InsulationLiningBase.GetInsulationIds','insulation.HostElementId != owner.Id','parts.Add(CreateBody(insulation, elementToHost))')),
 'bounded geometry and explicit uncertainty': all(x in p for x in ('MaxProbes = 85','MaxFloorCandidates = 600','MaxIntersections = 16000','elapsed.ElapsedMilliseconds > 4500','MeasurementProbeStatus.Uncertain','Частичный минимум подтверждённых проб')),
 'read-only model path': not any(x in p for x in ('new Transaction(','.Set(','doc.Delete(','Document.Delete(','CreateTransformed(solid','DirectShape.CreateElement','SetCategoryHidden','HideElements','SetSectionBox','PostCommand(')),
 'pure policy only': 'Autodesk' not in (root/'src/Core/Measure3D/MeasurementFloorPolicy.cs').read_text(encoding='utf-8-sig'),
}
for label, ok in checks.items():
 assert ok, label
 print('PASS '+label)
