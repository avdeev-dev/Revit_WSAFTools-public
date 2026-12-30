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

    internal static class MeasurementFloorPolicy
    {
        internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        internal static bool RequireLevel(double? level, double lower, double tolerance, double maxSearch)
            => level.HasValue && Finite(level.Value) && lower >= level.Value - tolerance && lower <= level.Value + maxSearch + tolerance;

        internal static MeasurementProbeDecision Resolve(IEnumerable<MeasurementVerticalInterval> element,
            IEnumerable<MeasurementFloorSegment> floors, bool requireLevel, double maxSearch, double tolerance,
            bool uncertain)
        {
            var body = element.Where(x => x.Valid).ToArray();
            if (uncertain) return new MeasurementProbeDecision { Status = MeasurementProbeStatus.Uncertain };
            if (body.Length == 0) return new MeasurementProbeDecision { Status = MeasurementProbeStatus.NoElement };
            double bottom = body.Min(x => x.Low);
            var floor = floors.Where(x => x.Range.Valid).OrderByDescending(x => x.Range.High).ThenBy(x => x.LinkId).ThenBy(x => x.FloorId).ToArray();
            // Any actual volumetric intersection with an AR floor at this XY
            // defeats a positive clearance, even when the floor is on another level.
            foreach (var f in floor)
                if (body.Any(e => Math.Min(e.High, f.Range.High) - Math.Max(e.Low, f.Range.Low) > tolerance))
                    return new MeasurementProbeDecision { Status = MeasurementProbeStatus.Penetration, Lower = bottom,
                        Floor = f.Range.High, FloorId = f.FloorId, LinkId = f.LinkId, SameLevel = f.SameLevel };
            foreach (var f in floor)
            {
                if (requireLevel && !f.SameLevel) continue;
                double d = bottom - f.Range.High;
                if (d < -tolerance || d > maxSearch + tolerance) continue;
                return new MeasurementProbeDecision { Status = Math.Abs(d) <= tolerance ? MeasurementProbeStatus.Contact : MeasurementProbeStatus.Confirmed,
                    Lower = bottom, Floor = f.Range.High, FloorId = f.FloorId, LinkId = f.LinkId, SameLevel = f.SameLevel };
            }
            return new MeasurementProbeDecision { Status = MeasurementProbeStatus.NoFloor, Lower = bottom };
        }
    }
}
