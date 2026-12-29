using System;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    // Sheet coordinates in internal feet. A detail line may have zero width
    // or height, but still intrude into the table. Reject non-finite bounds.
    internal static class LegendPlacementGuard
    {
        internal static bool IsReadable(SheetRect r) => Finite(r.L) && Finite(r.B) &&
            Finite(r.R) && Finite(r.T) && r.R >= r.L && r.T >= r.B;

        internal static bool Intrudes(SheetRect table, SheetRect existing, double tolerance)
        {
            if (!table.Valid || !IsReadable(existing) || !Finite(tolerance) || tolerance < 0)
                throw new ArgumentException("Не определены корректные границы для проверки размещения.");
            return table.Hits(existing, 0, tolerance);
        }

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
