using System.Collections.Generic;

namespace GameSystems.Cover
{
    public sealed class CoverStats
    {
        public int Queries, Pending, Found, None, Reserved, Refused;
        public long CoverRays;
        public int SlotsLive;
    }

    /// <summary>
    /// The <c>ctx.cover</c> object an AI world gets (COVER_PLAN §3.1 provider.js): candidates, reserve, release, valid, a
    /// per-tick ray budget and counters. Call <see cref="BeginTick"/> once per AI tick (16 Hz), never per physics step.
    /// </summary>
    public sealed class CoverProvider
    {
        public readonly CoverStore Store;
        public readonly TierSettings Tier;
        public readonly RayBudget Rays;
        public readonly CoverStats Stats = new CoverStats();
        public ICoverRays Los;
        public ICoverNav Nav;
        readonly Dictionary<string, QueryCursor> cursors = new Dictionary<string, QueryCursor>();

        public CoverProvider(CoverStore store, string tier)
        {
            Store = store;
            Tier = store.Config.Tier(tier);
            Rays = new RayBudget(Tier.coverRaysPerTick);
        }

        public double Now { get; private set; }

        /// <summary>Starts an AI tick: resets the ray budget and expires stale reservations (returns released owners).</summary>
        public List<string> BeginTick(double now)
        {
            Now = now;
            Rays.Reset(Tier.coverRaysPerTick);
            Stats.SlotsLive = Store.SlotCount;
            return Store.Reservations.Sweep(now);
        }

        /// <summary>Runs (or resumes) an agent's search. A "pending" result keeps its cursor here for the next tick.</summary>
        public CoverQueryResult Candidates(CoverRequest q, ResolvedProfile profile)
        {
            if (q.Cursor == null && cursors.TryGetValue(q.Agent, out var c)) q.Cursor = c;
            var r = CoverQuery.Query(Store, q, profile, Tier, Rays, Los, Nav);
            q.Cursor = null;
            Stats.Queries++;
            Stats.CoverRays += r.RaysUsed;
            switch (r.Reason)
            {
                case "pending": Stats.Pending++; cursors[q.Agent] = r.Cursor; break;
                case "ok": Stats.Found++; cursors.Remove(q.Agent); break;
                default: Stats.None++; cursors.Remove(q.Agent); break;
            }
            return r;
        }

        /// <summary>Search and reserve in one step; the old slot is released only once the new one is held.</summary>
        public CoverQueryResult Choose(CoverRequest q, ResolvedProfile profile)
        {
            var r = Candidates(q, profile);
            if (r.Reason != "ok") return r;
            if (!Reserve(q.Agent, r.SlotId, q.IsPlayer, profile.reserveDiscipline < 1))
            {
                r.Reason = "none";
                r.SlotId = null;
            }
            return r;
        }

        public bool Reserve(string agent, string slotId, bool isPlayer = false, bool sloppy = false)
        {
            var res = Store.Reservations.Reserve(Store.Slot(slotId), agent, Now, isPlayer, sloppy);
            if (res == ReserveResult.Ok) { Stats.Reserved++; return true; }
            Stats.Refused++;
            return false;
        }

        public void Renew(string agent) => Store.Reservations.Renew(agent, Now);

        public void Release(string agent)
        {
            Store.Reservations.Release(agent);
            cursors.Remove(agent);
        }

        public bool Valid(string slotId) => Store.Valid(slotId);

        public bool StillGood(string slotId, V3 threat) => CoverQuery.StillGood(Store, slotId, threat);
    }
}
