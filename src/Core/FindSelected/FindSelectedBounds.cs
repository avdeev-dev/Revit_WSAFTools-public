using System;

namespace VKiPT.Utilities
{
    // Coordinates already transformed to the host and projected onto the view basis.
    internal sealed class FindSelectedBounds
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;

        internal bool Add(double x, double y, double z)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z)) return false;
            minX = Math.Min(minX, x); minY = Math.Min(minY, y); minZ = Math.Min(minZ, z);
            maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); maxZ = Math.Max(maxZ, z);
            return true;
        }

        internal bool TryGet(double minimumPadding, bool planar, out (double x, double y, double z) first,
            out (double x, double y, double z) second)
        {
            first = second = default;
            if (!Finite(minX) || !Finite(minimumPadding) || minimumPadding <= 0) return false;
            double depth = maxZ - minZ;
            double span = Math.Max(maxX - minX, maxY - minY);
            // In an orthographic view, depth does not affect screen bounds. In perspective
            // retain the established world-coordinate bounding rectangle.
            if (!planar) span = Math.Max(span, depth);
            double pad = Math.Max(minimumPadding, 0.25 * span);
            double z = minZ + depth / 2;
            first = (minX - pad, minY - pad, planar ? z : minZ - pad);
            second = (maxX + pad, maxY + pad, planar ? z : maxZ + pad);
            return Finite(first.x) && Finite(first.y) && Finite(first.z) &&
                   Finite(second.x) && Finite(second.y) && Finite(second.z);
        }

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
