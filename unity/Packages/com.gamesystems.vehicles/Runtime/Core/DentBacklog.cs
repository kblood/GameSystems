using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// The crush reports waiting for a car's dent work (vehicle-render dent-queue.js createDentBacklog). Reports of one crash at
    /// one spot (the crumple's 0.5 m cell) merge into one: the latest keeps its point and normal, the severity (delta-v, damage)
    /// is the largest reported, as the crumple keeps only the deepest of them anyway. A report without a crash id never merges.
    /// Reports leave in the order their spot was first reported. Engine-free: a host queues every crumple event here and runs
    /// the dents a few milliseconds per frame, or on a worker, instead of all in the frame of the crash.
    /// </summary>
    public sealed class DentBacklog
    {
        public const double CellM = 0.5;

        readonly LinkedList<(string key, DentHit hit)> order = new LinkedList<(string, DentHit)>();
        readonly Dictionary<string, LinkedListNode<(string key, DentHit hit)>> cells =
            new Dictionary<string, LinkedListNode<(string, DentHit)>>();
        long unique;

        public int Count => order.Count;

        /// <summary>dent-queue.js crushes: a delta-v above zero, or (without a finite delta-v) damage above zero.</summary>
        public static bool Crushes(DentHit hit) =>
            hit.DeltaV.HasValue && Finite(hit.DeltaV.Value) ? hit.DeltaV.Value > 0 : (hit.Damage ?? 0) > 0;

        static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        // dent-queue.js larger: a finite a against b (non-finite b counts as 0); a non-finite a yields b
        static double? Larger(double? a, double? b) =>
            a.HasValue && Finite(a.Value) ? JsMath.Max(a.Value, b.HasValue && Finite(b.Value) ? b.Value : 0) : b;

        string Key(DentHit hit)
        {
            if (!hit.Crash.HasValue) return "#" + (unique++).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Vec3 p = hit.LocalPoint;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1},{2},{3}", hit.Crash.Value,
                (long)JsMath.Round(p.X / CellM), (long)JsMath.Round(p.Y / CellM), (long)JsMath.Round(p.Z / CellM));
        }

        public void Push(DentHit hit)
        {
            if (!Crushes(hit)) return;
            string key = Key(hit);
            if (cells.TryGetValue(key, out var node))
            {
                DentHit queued = node.Value.hit;
                hit.DeltaV = Larger(queued.DeltaV, hit.DeltaV);
                hit.Damage = Larger(queued.Damage, hit.Damage);
                node.Value = (key, hit);
                return;
            }
            cells[key] = order.AddLast((key, hit));
        }

        /// <summary>The oldest waiting report; false when none is left.</summary>
        public bool TryShift(out DentHit hit)
        {
            var first = order.First;
            if (first == null) { hit = default; return false; }
            order.RemoveFirst();
            cells.Remove(first.Value.key);
            hit = first.Value.hit;
            return true;
        }

        public void Clear()
        {
            order.Clear();
            cells.Clear();
        }
    }
}
