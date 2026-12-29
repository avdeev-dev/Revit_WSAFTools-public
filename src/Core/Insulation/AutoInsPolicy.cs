using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    /// <summary>Ordered rule: model abbreviations separated with ';' or ',', pipe type and nominal diameter.</summary>
    public sealed class AutoInsRule
    {
        public string System = "", PipeType = "", Insulation = "";
        public double DMin, DMax = 10000, ThickMm;
        public bool None => string.IsNullOrWhiteSpace(Insulation);
        internal bool Valid => InsulationPolicy.Finite(DMin) && InsulationPolicy.Finite(DMax) &&
            DMin >= 0 && DMax >= DMin && (None || InsulationPolicy.Finite(ThickMm) && ThickMm > 0);

        public bool Matches(string sys, string ptype, double dmm)
        {
            if (!Valid || !InsulationPolicy.Finite(dmm) || dmm <= 0) return false;
            if (!string.IsNullOrWhiteSpace(System) &&
                !InsulationPolicy.Systems(System).Any(x => InsulationPolicy.Names.Equals(x, (sys ?? "").Trim()))) return false;
            if (!string.IsNullOrWhiteSpace(PipeType) &&
                !InsulationPolicy.Names.Equals(PipeType.Trim(), (ptype ?? "").Trim())) return false;
            return dmm >= DMin - 0.01 && dmm <= DMax + 0.01;
        }
    }

    // Revit-independent policy, shared by manual/automatic operations and autonomous tests.
    internal static class InsulationPolicy
    {
        internal const double ToleranceMm = 0.01;
        internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        internal static bool SameThickness(double a, double b) =>
            Finite(a) && Finite(b) && Math.Abs(a - b) <= ToleranceMm;
        internal static IEnumerable<string> Systems(string value) =>
            (value ?? "").Split(new[] {';', ','}, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(Names);
        internal static bool Same(AutoInsRule a, AutoInsRule b) =>
            a == null || b == null ? a == b : a.None && b.None || !a.None && !b.None &&
            Names.Equals(a.Insulation.Trim(), b.Insulation.Trim()) && SameThickness(a.ThickMm, b.ThickMm);

        // First matching row remains the explicit priority *within one context*.
        // For a fitting with multiple physically connected systems/types, all independently
        // selected outcomes must agree. Missing a rule for one context is not consent.
        internal static AutoInsRule Resolve(IList<AutoInsRule> rules,
            IEnumerable<(string system, string pipeType)> contexts, double diameter, out bool conflict)
        {
            conflict = false;
            if (rules.Any(r => !r.Valid) || !Finite(diameter) || diameter <= 0) return null;
            var selected = contexts.Select(c => rules.FirstOrDefault(r => r.Matches(c.system, c.pipeType, diameter))).ToList();
            var first = selected.FirstOrDefault();
            conflict = selected.Any(r => !Same(first, r));
            return conflict ? null : first;
        }

        // Report overlapping rows with distinct desired outcomes at the actual inclusive
        // diameter tolerance. Row order is meaningful; identical overlaps are harmless.
        internal static List<(int first, int later)> Overlaps(IList<AutoInsRule> rules, int max = 20)
        {
            var result = new List<(int,int)>();
            for (int i = 0; i < rules.Count; i++)
                for (int j = i + 1; j < rules.Count; j++)
                {
                    var a = rules[i]; var b = rules[j];
                    if (!a.Valid || !b.Valid || Same(a, b)) continue;
                    bool system = string.IsNullOrWhiteSpace(a.System) || string.IsNullOrWhiteSpace(b.System) ||
                        Systems(a.System).Intersect(Systems(b.System), Names).Any();
                    bool pipe = string.IsNullOrWhiteSpace(a.PipeType) || string.IsNullOrWhiteSpace(b.PipeType) ||
                        Names.Equals(a.PipeType.Trim(), b.PipeType.Trim());
                    bool size = Math.Max(a.DMin, b.DMin) <= Math.Min(a.DMax, b.DMax) + 2 * ToleranceMm;
                    if (system && pipe && size)
                    {
                        result.Add((i + 1, j + 1));
                        if (result.Count >= max) return result;
                    }
                }
            return result;
        }

        internal enum ManualAction { Unchanged, Protected, Conflict, Create, Replace, Remove }
        internal static ManualAction DecideManual(bool remove, bool replace, int existing,
            bool same, bool conflicting, bool allSystemsSelected)
        {
            if (conflicting) return ManualAction.Conflict;
            if (remove)
                return existing == 0 ? ManualAction.Unchanged : allSystemsSelected ? ManualAction.Remove : ManualAction.Conflict;
            if (existing == 0) return allSystemsSelected ? ManualAction.Create : ManualAction.Conflict;
            if (same) return ManualAction.Unchanged;
            if (!replace) return ManualAction.Protected;
            return allSystemsSelected ? ManualAction.Replace : ManualAction.Conflict;
        }

        // Never infer ownership from a type/thickness match: copied markers, changed
        // properties and pre-existing/manual insulation are explicitly protected.
        internal static bool Owned(string marker, string host, string insulation, string type, double thicknessMm)
        {
            var p = (marker ?? "").Split('\t');
            return !string.IsNullOrEmpty(host) && !string.IsNullOrEmpty(insulation) && !string.IsNullOrEmpty(type) &&
                Finite(thicknessMm) && thicknessMm > 0 && p.Length == 5 && p[0] == "v1" && p[1] == host && p[2] == insulation && p[3] == type &&
                double.TryParse(p[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var saved) &&
                SameThickness(thicknessMm, saved);
        }

        internal static string Marker(string host, string insulation, string type, double thicknessMm) =>
            string.Join("\t", "v1", host, insulation, type, thicknessMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }
}
