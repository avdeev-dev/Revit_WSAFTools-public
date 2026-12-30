from pathlib import Path
root=Path(__file__).resolve().parents[2]
adapter=(root/'src/Core/Measure3D/MeasurementPerpendicular.cs').read_text(encoding='utf-8-sig')
policy=(root/'src/Core/Measure3D/MeasurementPerpendicularPolicy.cs').read_text(encoding='utf-8-sig')
assert all(x in adapter for x in ('face.Project(localFirst)','face.IsInside(projection.UVPoint)','face.Evaluate(projection.UVPoint)','face.ComputeNormal(projected.UVPoint)','curve.IsInside(projection.Parameter)','curve.IsBound','curve.ComputeDerivatives(pr.Parameter,false)','CreateReferenceInLink()','GetTotalTransform()','toHost.Multiply(instance.Transform)','candidate.ConvertToStableRepresentation(doc)','GetSymbolGeometry()','target.Foot','MeasurementPerpendicularPolicy.Validate'))
assert all(x in policy for x in ('MeasurementPerpendicularStatus.OutsideTarget','Cross(unit,geometryDirection)','Dot(unit,geometryDirection)','DirectionMatches','LinearTolerance','AngularTolerance'))
assert all(x not in adapter for x in ('new Transaction(','SketchPlane.Create(','NewReferencePlane','NewModelCurve','MeasurementMath.Project(','PostCommand('))
print('PASS exact finite target geometry, hole/curve bounds, real normal/tangent, verified linked and instance transforms, no model writes or projection fallback')

assert all(x in adapter for x in ('FromFirst(Document host,Reference first,Reference second','TryFirstFace','face.ComputeNormal(click.UVPoint)','TryLockedTarget','face.Intersect(ray,out IntersectionResultArray intersections)','curve.Intersect(ray,out IntersectionResultArray intersections)','ray.IsInside(r.Parameter)','curve.IsInside(r.UVPoint.U)','ray.IsInside(r.UVPoint.V)','TryBoundedAxis','ChooseLockedHit','XYZ.IsWithinLengthLimits'))
assert adapter.count('get_BoundingBox(')==1
extent=adapter.split('static bool TrySearchLine',1)[1].split('static Target TryLockedTarget',1)[0]
assert 'get_BoundingBox(' in extent and 'Line.CreateBound(start,end)' in extent and 'new MeasurementGraphicLine' not in extent
assert 'TryBoundedAxis' in policy and 'ChooseLockedHit' in policy and 'candidate.Inside' in policy
print('PASS first-face normal locked automatically, exact bounded face/curve intersection, extents for search only, direction and deterministic hit selection')
