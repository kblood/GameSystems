using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    public enum ReserveResult { Ok, Taken, Neighbour, PlayerNear, Invalid }

    /// <summary>
    /// One owner per slot, with a time to live (COVER_PLAN §3.1 reserve.js, §9.1 step 6). An owner holds at most one slot;
    /// reserving a new slot releases the old one only after the new one is held. The neighbour rule keeps two holders at
    /// least 0.9 m apart (a sloppy profile may skip it, never the one-owner rule); nobody but the player reserves within
    /// 1.2 m of the player's slot. <c>now</c> is always an input.
    /// </summary>
    public sealed class Reservations
    {
        sealed class Hold { public string Owner, SlotId; public double X, Z, Expires; public bool Player; }

        readonly CoverConfig cfg;
        readonly SortedDictionary<string, Hold> bySlot = new SortedDictionary<string, Hold>(StringComparer.Ordinal);
        readonly Dictionary<string, Hold> byOwner = new Dictionary<string, Hold>(StringComparer.Ordinal);

        public Reservations(CoverConfig config) { cfg = config; }

        public int Count => bySlot.Count;

        public string OwnerOf(string slotId) => slotId != null && bySlot.TryGetValue(slotId, out var h) ? h.Owner : null;

        public string SlotOf(string owner) => owner != null && byOwner.TryGetValue(owner, out var h) ? h.SlotId : null;

        /// <summary>Would <paramref name="owner"/> be allowed to take the slot? Does not change anything.</summary>
        public ReserveResult Check(Slot slot, string owner, bool isPlayer = false, bool ignoreNeighbours = false)
        {
            if (slot == null) return ReserveResult.Invalid;
            if (bySlot.TryGetValue(slot.Id, out var h) && h.Owner != owner) return ReserveResult.Taken;
            var r = cfg.reservation;
            foreach (var o in bySlot.Values)
            {
                if (o.Owner == owner) continue;
                double d = CoverMath.Len(o.X - slot.X, o.Z - slot.Z);
                if (o.Player && !isPlayer && d < r.playerRadius) return ReserveResult.PlayerNear;
                if (!ignoreNeighbours && !isPlayer && d < r.neighbourRadius) return ReserveResult.Neighbour;
            }
            return ReserveResult.Ok;
        }

        public ReserveResult Reserve(Slot slot, string owner, double now, bool isPlayer = false, bool ignoreNeighbours = false)
        {
            var res = Check(slot, owner, isPlayer, ignoreNeighbours);
            if (res != ReserveResult.Ok) return res;
            if (byOwner.TryGetValue(owner, out var old) && old.SlotId != slot.Id) bySlot.Remove(old.SlotId);
            var h = new Hold { Owner = owner, SlotId = slot.Id, X = slot.X, Z = slot.Z, Expires = now + cfg.reservation.ttl, Player = isPlayer };
            bySlot[slot.Id] = h;
            byOwner[owner] = h;
            return ReserveResult.Ok;
        }

        /// <summary>Extends the owner's hold by the TTL (every brain tick).</summary>
        public bool Renew(string owner, double now)
        {
            if (!byOwner.TryGetValue(owner, out var h)) return false;
            h.Expires = now + cfg.reservation.ttl;
            return true;
        }

        public void Release(string owner)
        {
            if (owner == null || !byOwner.TryGetValue(owner, out var h)) return;
            byOwner.Remove(owner);
            bySlot.Remove(h.SlotId);
        }

        /// <summary>Drops every hold whose TTL ran out; returns the owners released, sorted.</summary>
        public List<string> Sweep(double now)
        {
            var gone = new List<string>();
            foreach (var h in bySlot.Values) if (h.Expires <= now) gone.Add(h.Owner);
            gone.Sort(StringComparer.Ordinal);
            foreach (var o in gone) Release(o);
            return gone;
        }

        /// <summary>Every (slot, owner) pair, sorted by slot id.</summary>
        public IEnumerable<KeyValuePair<string, string>> All()
        {
            foreach (var kv in bySlot) yield return new KeyValuePair<string, string>(kv.Key, kv.Value.Owner);
        }
    }
}
