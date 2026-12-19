using System;
using System.Collections.Generic;

namespace GameSystems.Parking
{
    /// <summary>One place a car may stand. JS frame (x east, z south, yaw = atan2(dx, dz), the car's heading).</summary>
    public readonly struct Slot
    {
        public readonly string Id, District;
        public readonly double X, Z, Yaw;
        public readonly SlotKind Kind;

        public Slot(string id, double x, double z, double yaw, SlotKind kind, string district)
        {
            Id = id; X = x; Z = z; Yaw = yaw; Kind = kind; District = district;
        }
    }

    /// <summary>A uniform grid over the city's slots, so finding the ones round the player is a few cells, not the whole city.</summary>
    public sealed class SlotGrid
    {
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        public readonly IReadOnlyList<Slot> Slots;
        public readonly double Cell;

        public SlotGrid(IReadOnlyList<Slot> slots, double cell = 32)
        {
            Slots = slots ?? throw new ArgumentNullException(nameof(slots));
            Cell = cell > 0 ? cell : throw new ArgumentOutOfRangeException(nameof(cell));
            for (int i = 0; i < slots.Count; i++)
            {
                long key = Key(Index(slots[i].X), Index(slots[i].Z));
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                list.Add(i);
            }
        }

        int Index(double v) => (int)Math.Floor(v / Cell);
        static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        /// <summary>Adds the indices of every slot within <paramref name="radius"/> of (x, z) to <paramref name="into"/> (cleared first).</summary>
        public void Within(double x, double z, double radius, List<int> into)
        {
            into.Clear();
            double r2 = radius * radius;
            int i0 = Index(x - radius), i1 = Index(x + radius), j0 = Index(z - radius), j1 = Index(z + radius);
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                {
                    if (!cells.TryGetValue(Key(i, j), out var list)) continue;
                    foreach (int s in list)
                    {
                        double dx = Slots[s].X - x, dz = Slots[s].Z - z;
                        if (dx * dx + dz * dz <= r2) into.Add(s);
                    }
                }
        }
    }
}
