using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>
    /// A uniform grid over integer item indices with integer cell keys (COVER_PLAN §3.1 spatial.js). Items go into every cell
    /// their bounds overlap; queries return each index once, in ascending order, so callers never depend on hash order.
    /// </summary>
    public sealed class BoxIndex
    {
        readonly double cell;
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        int[] stamp = new int[64];
        int mark;

        public BoxIndex(double cellSize) { cell = cellSize; }

        public static long Key(int ix, int iz) => ((long)ix << 32) ^ (uint)iz;

        int I(double v) => (int)Math.Floor(v / cell);

        public void Add(int item, double minX, double minZ, double maxX, double maxZ)
        {
            if (item >= stamp.Length) Array.Resize(ref stamp, Math.Max(item + 1, stamp.Length * 2));
            for (int ix = I(minX); ix <= I(maxX); ix++)
                for (int iz = I(minZ); iz <= I(maxZ); iz++)
                {
                    long k = Key(ix, iz);
                    if (!cells.TryGetValue(k, out var list)) cells[k] = list = new List<int>();
                    list.Add(item);
                }
        }

        public void Add(int item, in Obb2 box, double pad = 0) =>
            Add(item, box.Cx - box.ExtentX - pad, box.Cz - box.ExtentZ - pad, box.Cx + box.ExtentX + pad, box.Cz + box.ExtentZ + pad);

        /// <summary>
        /// Fills <paramref name="result"/> with every item whose cells overlap the rectangle, each once: ascending, or in cell
        /// order when <paramref name="sorted"/> is false (only for any-of tests whose answer cannot depend on order).
        /// </summary>
        public void Query(double minX, double minZ, double maxX, double maxZ, List<int> result, bool sorted = true)
        {
            result.Clear();
            if (++mark == int.MaxValue) { Array.Clear(stamp, 0, stamp.Length); mark = 1; }
            for (int ix = I(minX); ix <= I(maxX); ix++)
                for (int iz = I(minZ); iz <= I(maxZ); iz++)
                {
                    if (!cells.TryGetValue(Key(ix, iz), out var list)) continue;
                    foreach (int i in list)
                    {
                        if (stamp[i] == mark) continue;
                        stamp[i] = mark;
                        result.Add(i);
                    }
                }
            if (sorted) result.Sort();
        }

        public void QuerySegment(double ax, double az, double bx, double bz, double pad, List<int> result, bool sorted = true) =>
            Query(Math.Min(ax, bx) - pad, Math.Min(az, bz) - pad, Math.Max(ax, bx) + pad, Math.Max(az, bz) + pad, result, sorted);
    }
}
