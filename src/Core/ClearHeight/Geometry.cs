using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Габарит в координатах текущей модели (футы).</summary>
    public struct Box
    {
        public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

        public bool ContainsXY(double x, double y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;

        /// <summary>Габарит элемента связи, пересчитанный в координаты текущей модели.</summary>
        public static Box FromBoundingBox(BoundingBoxXYZ bb, Transform toHost)
        {
            Transform t = toHost.Multiply(bb.Transform);
            var b = new Box
            {
                MinX = double.MaxValue, MinY = double.MaxValue, MinZ = double.MaxValue,
                MaxX = double.MinValue, MaxY = double.MinValue, MaxZ = double.MinValue
            };
            foreach (double x in new[] { bb.Min.X, bb.Max.X })
                foreach (double y in new[] { bb.Min.Y, bb.Max.Y })
                    foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
                    {
                        XYZ p = t.OfPoint(new XYZ(x, y, z));
                        b.MinX = Math.Min(b.MinX, p.X); b.MaxX = Math.Max(b.MaxX, p.X);
                        b.MinY = Math.Min(b.MinY, p.Y); b.MaxY = Math.Max(b.MaxY, p.Y);
                        b.MinZ = Math.Min(b.MinZ, p.Z); b.MaxZ = Math.Max(b.MaxZ, p.Z);
                    }
            return b;
        }
    }

    /// <summary>Простой пространственный индекс по XY.</summary>
    public class Grid2D<T>
    {
        readonly double _cell;
        readonly Dictionary<long, List<T>> _map = new Dictionary<long, List<T>>();
        static readonly List<T> Empty = new List<T>();

        public Grid2D(double cell) { _cell = cell; }

        static long Key(long i, long j) => (i << 32) ^ (j & 0xFFFFFFFFL);
        long Idx(double v) => (long)Math.Floor(v / _cell);

        public void Add(T item, Box b)
        {
            for (long i = Idx(b.MinX); i <= Idx(b.MaxX); i++)
                for (long j = Idx(b.MinY); j <= Idx(b.MaxY); j++)
                {
                    long k = Key(i, j);
                    if (!_map.TryGetValue(k, out var l)) _map[k] = l = new List<T>();
                    l.Add(item);
                }
        }

        public List<T> Query(double x, double y) =>
            _map.TryGetValue(Key(Idx(x), Idx(y)), out var l) ? l : Empty;
    }
}
