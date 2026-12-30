using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    // Detached vertical-ray policy. Coordinates must already be in the same
    // host coordinate system. Ranges come only from actual solid intersections.
    internal readonly struct MeasurementVerticalInterval
    {
        internal readonly double Low, High;
        internal MeasurementVerticalInterval(double a, double b)
        {
            Low = Math.Min(a, b); High = Math.Max(a, b);
        }
        internal bool Valid => MeasurementFloorPolicy.Finite(Low) && MeasurementFloorPolicy.Finite(High) && High > Low;
    }

    internal readonly struct MeasurementFloorSegment
    {
        internal readonly long FloorId, LinkId;
        internal readonly MeasurementVerticalInterval Range;
        internal readonly bool SameLevel;
        internal MeasurementFloorSegment(long floorId, MeasurementVerticalInterval range, bool sameLevel, long linkId = 0)
        { FloorId = floorId; Range = range; SameLevel = sameLevel; LinkId = linkId; }
    }

    internal enum MeasurementProbeStatus { Confirmed, Contact, Penetration, NoFloor, NoElement, Uncertain }
    internal sealed class MeasurementProbeDecision
    {
        internal MeasurementProbeStatus Status;
        internal double Lower, Floor;
        internal long FloorId, LinkId;
        internal bool SameLevel;
        internal int IntersectedFloorCount, EligibleFloorCount, SameLevelEligibleFloorCount;
    }

    // Recognize discipline abbreviations as tokens (including digit suffixes)
    // and common long forms; do not mistake e.g. Shared/Parking/Каркас for AR.
    // An uppercase code adjacent to lower-case letters is also recognized for
    // names such as ProjectAR01. Contradictory roles require a manual choice.
    internal static class MeasurementLinkRolePolicy
    {
        static readonly Regex Architecture = new Regex(@"(?<!\p{L})(?:АР|AR)(?!\p{L})|(?<!\p{L})(?:ARCHITECTUR(?:E|AL)|ARCH|АРХИТЕКТУР\p{L}*)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Structure = new Regex(@"(?<!\p{L})(?:КР|KR)(?!\p{L})|(?<!\p{L})(?:STRUCTUR(?:E|AL)|STR|КОНСТРУКТИВ\p{L}*)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ArchitectureCode = new Regex(@"(?<!\p{Lu})(?:АР|AR)(?!\p{Lu})", RegexOptions.CultureInvariant);
        static readonly Regex StructureCode = new Regex(@"(?<!\p{Lu})(?:КР|KR)(?!\p{Lu})", RegexOptions.CultureInvariant);

        internal static bool Matches(bool structural, params string[] names)
        {
            bool ar = false, kr = false;
            foreach (var name in names ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                ar |= Architecture.IsMatch(name) || ArchitectureCode.IsMatch(name);
                kr |= Structure.IsMatch(name) || StructureCode.IsMatch(name);
            }
            return structural ? kr && !ar : ar && !kr;
        }
    }

    internal enum MeasurementReferenceRelation { UnknownElementLevel, ReferenceAboveElement, UnknownFloorLevel, ApproximateMatch, DifferentLevel }

    internal static class MeasurementFloorPolicy
    {
        internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        // The Revit reference level describes an attachment/datum, not the
        // physical floor under a pipe. Compare levels for diagnostics only.
        internal static bool SameReferenceLevel(double? elementLevel, double? floorLevel, double levelTolerance)
            => elementLevel.HasValue && floorLevel.HasValue && Finite(elementLevel.Value) && Finite(floorLevel.Value)
                && Math.Abs(elementLevel.Value - floorLevel.Value) <= levelTolerance;

        internal static MeasurementReferenceRelation ReferenceRelation(double? elementLevel, double lower, double? floorLevel,
            double levelTolerance, double contactTolerance)
        {
            if (!elementLevel.HasValue || !Finite(elementLevel.Value)) return MeasurementReferenceRelation.UnknownElementLevel;
            if (elementLevel.Value > lower + contactTolerance) return MeasurementReferenceRelation.ReferenceAboveElement;
            if (!floorLevel.HasValue || !Finite(floorLevel.Value)) return MeasurementReferenceRelation.UnknownFloorLevel;
            return SameReferenceLevel(elementLevel, floorLevel, levelTolerance)
                ? MeasurementReferenceRelation.ApproximateMatch : MeasurementReferenceRelation.DifferentLevel;
        }

        internal static MeasurementProbeDecision Resolve(IEnumerable<MeasurementVerticalInterval> element,
            IEnumerable<MeasurementFloorSegment> floors, double maxSearch, double tolerance,
            bool uncertain)
        {
            var body = element.Where(x => x.Valid).ToArray();
            if (uncertain) return new MeasurementProbeDecision { Status = MeasurementProbeStatus.Uncertain };
            if (body.Length == 0) return new MeasurementProbeDecision { Status = MeasurementProbeStatus.NoElement };
            double bottom = body.Min(x => x.Low);
            var floor = floors.Where(x => x.Range.Valid).OrderByDescending(x => x.Range.High).ThenBy(x => x.LinkId).ThenBy(x => x.FloorId).ToArray();
            // Workset filtering, bounding boxes and reference levels may not
            // substitute for a physical ray hit. Choose the highest proved
            // upper boundary below the actual underside, regardless of datum.
            // Carry evidence of a different reference level or possible
            // opening to the UI; a nominal level never creates a floor.
            var eligible = floor.Where(f => bottom - f.Range.High >= -tolerance && bottom - f.Range.High <= maxSearch + tolerance).ToArray();
            int hitCount = floor.Select(x => (x.LinkId, x.FloorId)).Distinct().Count();
            int eligibleCount = eligible.Select(x => (x.LinkId, x.FloorId)).Distinct().Count();
            int sameLevelCount = eligible.Where(x => x.SameLevel).Select(x => (x.LinkId, x.FloorId)).Distinct().Count();
            MeasurementProbeDecision Decision(MeasurementProbeStatus status, MeasurementFloorSegment f)
                => new MeasurementProbeDecision { Status = status, Lower = bottom, Floor = f.Range.High,
                    FloorId = f.FloorId, LinkId = f.LinkId, SameLevel = f.SameLevel, IntersectedFloorCount = hitCount,
                    EligibleFloorCount = eligibleCount, SameLevelEligibleFloorCount = sameLevelCount };
            // Any actual volumetric intersection with an AR/KR floor at this
            // XY defeats a positive clearance, even on another reference level.
            foreach (var f in floor)
                if (body.Any(e => Math.Min(e.High, f.Range.High) - Math.Max(e.Low, f.Range.Low) > tolerance))
                    return Decision(MeasurementProbeStatus.Penetration, f);
            if (eligible.Length > 0)
            {
                var nearest = eligible[0];
                double distance = bottom - nearest.Range.High;
                return Decision(Math.Abs(distance) <= tolerance ? MeasurementProbeStatus.Contact : MeasurementProbeStatus.Confirmed, nearest);
            }
            return new MeasurementProbeDecision { Status = MeasurementProbeStatus.NoFloor, Lower = bottom,
                IntersectedFloorCount = hitCount, EligibleFloorCount = eligibleCount, SameLevelEligibleFloorCount = sameLevelCount };
        }
    }
}
