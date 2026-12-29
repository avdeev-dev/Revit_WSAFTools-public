using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Policy = VKiPT.Utilities.AutoTagOwnershipPolicy;

namespace VKiPT.Utilities
{
    internal static class AutoTagOwnership
    {
        // Fresh schema; the old numeric-id-only view list is never read/adopted.
        static readonly Guid SchemaId = new Guid("C50813A4-6ECB-4B5F-9DF3-81EA12B880D9");
        static Schema GetSchema()
        {
            var schema = Schema.Lookup(SchemaId);
            if (schema != null) return schema;
            var builder = new SchemaBuilder(SchemaId);
            builder.SetSchemaName("VKiPT_AutoTagOwnership");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddArrayField("Groups", typeof(string));
            return builder.Finish();
        }

        internal static bool Annotation(Element e) => e is IndependentTag || e is Dimension || e is DetailCurve;

        static string N(double value) => Math.Round(value, 9).ToString("R", CultureInfo.InvariantCulture);
        static string Pt(XYZ p) => p == null ? "" : string.Join(",", N(p.X), N(p.Y), N(p.Z));
        static string CurveId(Curve c)
        {
            if (!(c is Line l)) throw new InvalidOperationException("Поддерживаются только линейные элементы оформления.");
            return l.IsBound ? Pt(l.GetEndPoint(0)) + "/" + Pt(l.GetEndPoint(1)) : Pt(l.Origin) + "/" + Pt(l.Direction);
        }
        static string Axis(XYZ p)
        {
            // Canonical unoriented vector for dimension coverage; sign and endpoint ordering do not matter.
            var v = p.Normalize();
            if (v.X < -1e-8 || Math.Abs(v.X) <= 1e-8 && (v.Y < -1e-8 || Math.Abs(v.Y) <= 1e-8 && v.Z < 0))
                v = v.Negate();
            string C(double x) => Math.Round(x, 6).ToString("0.######", CultureInfo.InvariantCulture);
            return C(v.X) + "," + C(v.Y) + "," + C(v.Z);
        }

        static string ReferenceKey(Document doc, Reference r)
        {
            if (r == null) throw new InvalidOperationException("Недоступна ссылка оформления.");
            var value = r.ConvertToStableRepresentation(doc);
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("Пустая ссылка оформления.");
            return value;
        }

        static string ParameterValue(Parameter p)
        {
            switch (p.StorageType)
            {
                case StorageType.String: return p.AsString() ?? "";
                case StorageType.Integer: return p.AsInteger().ToString(CultureInfo.InvariantCulture);
                case StorageType.Double: return N(p.AsDouble());
                case StorageType.ElementId: return p.AsElementId()?.Value.ToString(CultureInfo.InvariantCulture) ?? "";
                default: return "";
            }
        }

        static Policy.Entry Capture(Document doc, View view, Element element)
        {
            if (!Annotation(element) || element.OwnerViewId != view.Id || !element.IsValidObject ||
                element.Pinned || element.GroupId != ElementId.InvalidElementId || element.IsHidden(view)) return null;
            var type = doc.GetElement(element.GetTypeId());
            // Detail curves can have InvalidElementId as GetTypeId; the line style is their actual type identity.
            string typeId = element is DetailCurve dc ? dc.LineStyle?.UniqueId : type?.UniqueId;
            if (string.IsNullOrEmpty(typeId)) return null;
            var fields = new List<string> { element.GetType().FullName, typeId };
            var coverage = "";
            foreach (Parameter p in element.Parameters.Cast<Parameter>().Where(p => p != null && !p.IsReadOnly && p.HasValue)
                .OrderBy(p => p.Id.Value))
            {
                fields.Add(p.Id.Value.ToString(CultureInfo.InvariantCulture));
                fields.Add(p.StorageType.ToString());
                fields.Add(ParameterValue(p));
            }
            // Capture every element-level Revit 2024 graphics override, not merely line style.
            string ColorKey(Autodesk.Revit.DB.Color c) => c == null || !c.IsValid ? "-" : $"{c.Red},{c.Green},{c.Blue}";
            string IdKey(ElementId id) => id == null ? "-" : id.Value.ToString(CultureInfo.InvariantCulture);
            using (var ogs = view.GetElementOverrides(element.Id))
            {
                if (ogs == null) return null;
                fields.AddRange(new[] {
                    IdKey(ogs.ProjectionLinePatternId), ColorKey(ogs.ProjectionLineColor), ogs.ProjectionLineWeight.ToString(CultureInfo.InvariantCulture),
                    IdKey(ogs.CutLinePatternId), ColorKey(ogs.CutLineColor), ogs.CutLineWeight.ToString(CultureInfo.InvariantCulture),
                    IdKey(ogs.CutForegroundPatternId), ColorKey(ogs.CutForegroundPatternColor), ogs.IsCutForegroundPatternVisible.ToString(),
                    IdKey(ogs.CutBackgroundPatternId), ColorKey(ogs.CutBackgroundPatternColor), ogs.IsCutBackgroundPatternVisible.ToString(),
                    IdKey(ogs.SurfaceForegroundPatternId), ColorKey(ogs.SurfaceForegroundPatternColor), ogs.IsSurfaceForegroundPatternVisible.ToString(),
                    IdKey(ogs.SurfaceBackgroundPatternId), ColorKey(ogs.SurfaceBackgroundPatternColor), ogs.IsSurfaceBackgroundPatternVisible.ToString(),
                    ogs.Transparency.ToString(CultureInfo.InvariantCulture), ogs.DetailLevel.ToString(), ogs.Halftone.ToString()
                });
            }

            if (element is IndependentTag tag)
            {
                if (tag.IsOrphaned) return null;
                var refs = tag.GetTaggedReferences().Select(r => (reference:r, key:ReferenceKey(doc,r))).OrderBy(r => r.key, StringComparer.Ordinal).ToList();
                if (refs.Count == 0) return null;
                coverage = "T:" + Policy.Digest(refs.Select(r => r.key));
                fields.Add(Pt(tag.TagHeadPosition)); fields.Add(tag.TagOrientation.ToString());
                fields.Add(N(tag.RotationAngle)); fields.Add(tag.TagText ?? "");
                fields.Add(tag.HasLeader.ToString());
                if (tag.HasLeader)
                {
                    fields.Add(tag.LeaderEndCondition.ToString());
                    foreach (var r in refs)
                    {
                        fields.Add(tag.IsLeaderVisible(r.reference).ToString());
                        fields.Add(tag.HasLeaderElbow(r.reference) ? Pt(tag.GetLeaderElbow(r.reference)) : "");
                        if (tag.LeaderEndCondition == LeaderEndCondition.Free) fields.Add(Pt(tag.GetLeaderEnd(r.reference)));
                    }
                }
            }
            else if (element is Dimension dim)
            {
                if (!dim.AreReferencesAvailable || !(dim.Curve is Line l)) return null;
                var keys = dim.References.Cast<Reference>().Select(r => ReferenceKey(doc,r)).OrderBy(x=>x,StringComparer.Ordinal).ToList();
                if (keys.Count < 2) return null;
                coverage = "D:" + Policy.Digest(new [] { Axis(l.Direction) }.Concat(keys));
                fields.Add(CurveId(l));
                fields.Add(dim.NumberOfSegments.ToString(CultureInfo.InvariantCulture));
                fields.Add(dim.HasLeader.ToString());
                if (dim.NumberOfSegments <= 1)
                {
                    if (dim.IsLocked) return null;
                    fields.Add(dim.ValueOverride ?? ""); fields.Add(dim.Prefix ?? ""); fields.Add(dim.Suffix ?? "");
                    fields.Add(dim.Above ?? ""); fields.Add(dim.Below ?? "");
                    if (dim.IsTextPositionAdjustable())
                    {
                        fields.Add(Pt(dim.TextPosition));
                        if (dim.HasLeader) fields.Add(Pt(dim.LeaderEndPosition));
                    }
                }
                else
                {
                    if (dim.AreSegmentsEqual) return null;
                    foreach (DimensionSegment segment in dim.Segments)
                    {
                        if (segment.IsLocked) return null;
                        fields.Add(segment.ValueOverride ?? ""); fields.Add(segment.Prefix ?? ""); fields.Add(segment.Suffix ?? "");
                        fields.Add(segment.Above ?? ""); fields.Add(segment.Below ?? "");
                        if (segment.IsTextPositionAdjustable())
                        {
                            fields.Add(Pt(segment.TextPosition));
                            if (dim.HasLeader) fields.Add(Pt(segment.LeaderEndPosition));
                        }
                    }
                }
            }
            else if (element is DetailCurve detail)
                fields.Add(CurveId(detail.GeometryCurve));
            fields.Add(coverage);
            return new Policy.Entry { UniqueId = element.UniqueId, TypeId = typeId, Fingerprint = Policy.Digest(fields), Coverage = coverage };
        }

        internal static Policy.Group CaptureGroup(Document doc, View view, IEnumerable<ElementId> ids, bool dimension)
        {
            try
            {
                var group = new Policy.Group { ViewId = view.UniqueId, Dimension = dimension };
                var roster = new HashSet<ElementId>(ids);
                foreach (var id in roster)
                {
                    var element = doc.GetElement(id);
                    if (dimension ? !(element is Dimension) : !(element is IndependentTag || element is DetailCurve)) return null;
                    // Relationships within the proven roster are permitted. A foreign dependent
                    // (including manually associated annotation) protects the entire group.
                    if (element.GetDependentElements(null).Any(dependent => !roster.Contains(dependent))) return null;
                    var entry = Capture(doc, view, element);
                    if (entry == null) return null;
                    group.Entries.Add(entry);
                }
                return group.Valid ? group : null;
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("AutoTag ownership protected: " + ex.Message); return null; }
        }

        internal static bool Verify(Document doc, View view, Policy.Group expected)
        {
            if (expected == null || expected.ViewId != view.UniqueId) return false;
            var ids = new List<ElementId>();
            foreach (var entry in expected.Entries)
            {
                var element = doc.GetElement(entry.UniqueId);
                if (element == null) return false;
                ids.Add(element.Id);
            }
            return Policy.GroupMatches(expected, CaptureGroup(doc, view, ids, expected.Dimension));
        }

        internal sealed class ReadResult
        {
            internal readonly List<Policy.Group> Owned = new List<Policy.Group>();
            internal int ProtectedGroups;
        }

        internal static ReadResult Read(Document doc, View view)
        {
            var result = new ReadResult();
            var schema = Schema.Lookup(SchemaId);
            if (schema == null) return result;
            var entity = view.GetEntity(schema);
            if (!entity.IsValid()) return result;
            var parsed = entity.Get<IList<string>>("Groups").Select(Policy.Parse).ToList();
            var duplicateIds = new HashSet<string>(parsed.Where(g => g != null).SelectMany(g => g.Entries.Select(e => e.UniqueId))
                .GroupBy(id => id, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
            foreach (var group in parsed)
            {
                if (group == null || group.Entries.Any(e => duplicateIds.Contains(e.UniqueId)) || !Verify(doc, view, group))
                    result.ProtectedGroups++;
                else result.Owned.Add(group);
            }
            return result;
        }

        internal static void Save(View view, IEnumerable<Policy.Group> groups)
        {
            var entity = new Entity(GetSchema());
            entity.Set<IList<string>>("Groups", groups.Select(Policy.Serialize).ToList());
            view.SetEntity(entity);
        }

        internal static Dictionary<ElementId,string> ViewIdentities(Document doc, View view)
            => new FilteredElementCollector(doc).OwnedByView(view.Id).WhereElementIsNotElementType()
                .Where(e => Annotation(e) || e.Category?.CategoryType == CategoryType.Annotation)
                .ToDictionary(e => e.Id, e => e.UniqueId);
    }
}
