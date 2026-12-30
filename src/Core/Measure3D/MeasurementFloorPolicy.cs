using System;
using System.Collections.Generic;
using System.Linq;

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
        internal readonly long FloorId;
        internal readonly MeasurementVerticalInterval Range;
        internal readonly bool SameLevel;
        internal MeasurementFloorSegment(long floorId, MeasurementVerticalInterval range, bool sameLevel)
        { FloorId = floorId; Range = range; SameLevel = sameLevel; }
    }

    internal enum MeasurementProbeStatus { Confirmed, Contact, Penetration, NoFloor, NoElement, Uncertain }
    internal sealed class MeasurementProbeDecision
    {
        internal MeasurementProbeStatus Status;
        internal double Lower, Floor;
        internal long FloorId;
        internal bool SameLevel;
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
            var floor = floors.Where(x => x.Range.Valid).OrderByDescending(x => x.Range.High).ThenBy(x => x.FloorId).ToArray();
            // Any actual volumetric intersection with an AR floor at this XY
            // defeats a positive clearance, even when the floor is on another level.
            foreach (var f in floor)
                if (body.Any(e => Math.Min(e.High, f.Range.High) - Math.Max(e.Low, f.Range.Low) > tolerance))
                    return new MeasurementProbeDecision { Status = MeasurementProbeStatus.Penetration, Lower = bottom,
                        Floor = f.Range.High, FloorId = f.FloorId, SameLevel = f.SameLevel };
            foreach (var f in floor)
            {
                if (requireLevel && !f.SameLevel) continue;
                double d = bottom - f.Range.High;
                if (d < -tolerance || d > maxSearch + tolerance) continue;
                return new MeasurementProbeDecision { Status = Math.Abs(d) <= tolerance ? MeasurementProbeStatus.Contact : MeasurementProbeStatus.Confirmed,
                    Lower = bottom, Floor = f.Range.High, FloorId = f.FloorId, SameLevel = f.SameLevel };
            }
            return new MeasurementProbeDecision { Status = MeasurementProbeStatus.NoFloor, Lower = bottom };
        }
    }
}
