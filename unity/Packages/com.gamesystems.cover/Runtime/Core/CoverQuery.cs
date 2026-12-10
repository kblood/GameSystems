using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>The game's line-of-sight test (losBlocked: the city ray or any car). Every call costs one cover ray.</summary>
    public interface ICoverRays
    {
        bool Blocked(double ax, double ay, double az, double bx, double by, double bz);
    }

    /// <summary>Reachability for a cover goal (box-nav in K2). Returns false when unreachable; length is the path length.</summary>
    public interface ICoverNav
    {
        bool Reachable(double fromX, double fromZ, double toX, double toZ, out double length);
    }

    /// <summary>A per-tick cover-ray budget (COVER_PLAN §3.2 world.js): a search that runs out pauses and resumes next tick.</summary>
    public sealed class RayBudget
    {
        public int Remaining, Used;
        public RayBudget(int perTick) { Remaining = perTick; }
        public void Reset(int perTick) { Remaining = perTick; }
        public bool TryTake(int n)
        {
            if (n > Remaining) return false;
            Remaining -= n; Used += n;
            return true;
        }
    }

    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    /// <summary>What an agent asks for (COVER_PLAN §9.1).</summary>
    public sealed class CoverRequest
    {
        public string Agent;
        /// <summary>The agent's floor position.</summary>
        public double X, Y, Z;
        /// <summary>The main threat's eye.</summary>
        public V3 Threat;
        public List<V3> SecondaryThreats;
        public bool Retreating, IsPlayer;
        public string CurrentSlot, OwnCarId;
        /// <summary>Allies' positions (crowding) and lines of fire (start, end) the slot must keep clear of.</summary>
        public List<V3> Allies;
        public List<(V3 from, V3 to)> AllyLines;
        /// <summary>Optional frontline: slots past the plane (point, normal pointing toward the threat) are refused.</summary>
        public bool HasFront;
        public double FrontX, FrontZ, FrontNx, FrontNz;
        /// <summary>Optional facing for the player profile's angle term.</summary>
        public double HeadingX, HeadingZ;
        /// <summary>Seed for the sloppy-reservation roll (deterministic per call).</summary>
        public uint Seed;
        public QueryCursor Cursor;
    }

    /// <summary>A paused search: the ranked candidates and the next one to validate.</summary>
    public sealed class QueryCursor
    {
        public string Agent;
        public string[] Candidates;
        public double[] Scores;
        public int Next;
        public bool Sloppy;
    }

    public sealed class CoverQueryResult
    {
        public string SlotId;
        /// <summary>"ok", "none" or "pending" (out of rays: pass Cursor back next tick).</summary>
        public string Reason;
        public double Score;
        public SortedDictionary<string, double> Terms;
        public int RaysUsed;
        public QueryCursor Cursor;
        public int Gathered, Filtered, Ranked;
    }

    /// <summary>
    /// The cheapest-first cover search (COVER_PLAN §9.1): gather, hard filters, mask filter, score, then expensive checks on
    /// the top K (exact lip test, reachability, validation rays from a budget). Rays are spent only in the last step.
    /// </summary>
    public static class CoverQuery
    {
        public static CoverQueryResult Query(CoverStore store, CoverRequest q, ResolvedProfile profile, TierSettings tier, RayBudget rays,
            ICoverRays los = null, ICoverNav nav = null)
        {
            var cfg = store.Config;
            var res = new CoverQueryResult();
            QueryCursor cur = q.Cursor != null && q.Cursor.Agent == q.Agent ? q.Cursor : null;
            if (cur == null)
            {
                cur = Rank(store, q, profile, tier, res);
                if (cur.Candidates.Length == 0) { res.Reason = "none"; return res; }
            }
            int startUsed = rays?.Used ?? 0;
            int need = (los == null ? 0 : tier.validateRays + tier.peekRays);
            for (int i = cur.Next; i < cur.Candidates.Length; i++)
            {
                var s = store.Slot(cur.Candidates[i]);
                if (s == null || !store.Valid(s.Id) || store.Reservations.Check(s, q.Agent, q.IsPlayer, cur.Sloppy) != ReserveResult.Ok) continue;
                if (need > 0 && (rays == null || !rays.TryTake(need)))
                {
                    cur.Next = i;
                    res.Reason = "pending";
                    res.Cursor = cur;
                    res.RaysUsed = (rays?.Used ?? 0) - startUsed;
                    return res;
                }
                if (!Expensive(store, s, q, profile, tier, los, nav)) continue;
                res.SlotId = s.Id;
                res.Score = cur.Scores[i];
                res.Terms = Terms(store, s, q, profile, tier);
                res.Reason = "ok";
                res.RaysUsed = (rays?.Used ?? 0) - startUsed;
                return res;
            }
            res.Reason = "none";
            res.RaysUsed = (rays?.Used ?? 0) - startUsed;
            return res;
        }

        static QueryCursor Rank(CoverStore store, CoverRequest q, ResolvedProfile profile, TierSettings tier, CoverQueryResult res)
        {
            var cfg = store.Config;
            var n = cfg.npc;
            double radius = q.Retreating ? n.retreatRadius : n.maxRadius;
            var near = new List<Slot>();
            store.SlotsNear(q.X, q.Z, radius, near);
            bool sloppy = profile.reserveDiscipline < 1 && CoverMath.Rank(q.Agent + "#" + q.Seed) >= profile.reserveDiscipline;
            var scored = new List<(double score, Slot s)>();
            int gathered = 0;
            var w = new double[TermNames.Length];
            for (int i = 0; i < w.Length; i++) w[i] = profile.W(TermNames[i]);
            var v = new double[TermNames.Length];
            foreach (var s in near)
            {
                if (tier != null && !s.Kept(tier.keepFraction)) continue;
                if (gathered >= n.gatherMax) break;
                gathered++;
                if (!Passes(store, s, q, profile, sloppy)) continue;
                TermValues(store, s, q, profile, tier, v);
                double score = 0;
                for (int i = 0; i < v.Length; i++) score += w[i] * v[i];
                if (s.Flags.EngineBlock) score += cfg.sources.vehicle.engineBlockBonus;
                if (s.Id == q.CurrentSlot) score += n.hysteresis;
                scored.Add((score, s));
            }
            res.Gathered = gathered;
            res.Filtered = scored.Count;
            scored.Sort((a, b) => a.score != b.score ? b.score.CompareTo(a.score) : string.CompareOrdinal(a.s.Id, b.s.Id));
            int k = Math.Min(tier?.k ?? 8, scored.Count);
            res.Ranked = k;
            var cur = new QueryCursor { Agent = q.Agent, Candidates = new string[k], Scores = new double[k], Sloppy = sloppy };
            for (int i = 0; i < k; i++) { cur.Candidates[i] = scored[i].s.Id; cur.Scores[i] = scored[i].score; }
            return cur;
        }

        /// <summary>The hard filters and the mask filter (COVER_PLAN §9.1 steps 2-3), 0 rays.</summary>
        public static bool Passes(CoverStore store, Slot s, CoverRequest q, ResolvedProfile profile, bool sloppy)
        {
            var cfg = store.Config;
            var n = cfg.npc;
            if (!store.Valid(s.Id)) return false;
            if (s.Cls == RailClass.Conceal) return false;
            if (store.Reservations.Check(s, q.Agent, q.IsPlayer, sloppy) != ReserveResult.Ok) return false;
            if (s.Cls == RailClass.Low && !profile.allowLow) return false;
            if (s.Cls == RailClass.High && !profile.allowHigh) return false;
            double tx = q.Threat.X - s.X, tz = q.Threat.Z - s.Z, td = CoverMath.Len(tx, tz);
            if (td > 0 && (s.Nx * tx + s.Nz * tz) / td >= n.coverSideDot) return false;
            if (td < profile.minThreatDistance) return false;
            if (q.Retreating && td < CoverMath.Len(q.Threat.X - q.X, q.Threat.Z - q.Z) + n.retreatExtra) return false;
            if (q.HasFront && (s.X - q.FrontX) * q.FrontNx + (s.Z - q.FrontZ) * q.FrontNz > 0) return false;
            if (!sloppy && q.AllyLines != null)
                foreach (var (a, b) in q.AllyLines)
                    if (SegmentDistance(s.X, s.Z, a.X, a.Z, b.X, b.Z) < n.allyLineClear) return false;
            if (s.Flags.OnRoad && !(store.RoadClosed?.Invoke(s.X, s.Z) ?? false)) return false;
            if (!profile.noProtectFilter)
            {
                int sec = CoverMath.Sector(tx, tz);
                bool elevated = q.Threat.Y - (s.Y + cfg.generation.maskLevel.eye) > cfg.generation.exactRise;
                ushort mask = elevated ? s.ProtectElevated : s.ProtectLevel;
                if ((mask & (1 << sec)) == 0) return false;
            }
            return true;
        }

        /// <summary>The scoring term names in ordinal order: scores are summed in this order.</summary>
        public static readonly string[] TermNames =
            { "angle", "civilianCar", "crowd", "fire", "onRoad", "ownCar", "protect", "proximity", "range", "roadblock", "secondary", "stay" };

        const int TAngle = 0, TCivilianCar = 1, TCrowd = 2, TFire = 3, TOnRoad = 4, TOwnCar = 5, TProtect = 6, TProximity = 7,
            TRange = 8, TRoadblock = 9, TSecondary = 10, TStay = 11;

        /// <summary>The scoring terms, each 0..1 (COVER_PLAN §4.2), keyed by name.</summary>
        public static SortedDictionary<string, double> Terms(CoverStore store, Slot s, CoverRequest q, ResolvedProfile profile, TierSettings tier)
        {
            var v = new double[TermNames.Length];
            TermValues(store, s, q, profile, tier, v);
            var t = new SortedDictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < v.Length; i++) t[TermNames[i]] = v[i];
            return t;
        }

        /// <summary>The scoring terms into <paramref name="t"/>, indexed like <see cref="TermNames"/> (no allocation).</summary>
        public static void TermValues(CoverStore store, Slot s, CoverRequest q, ResolvedProfile profile, TierSettings tier, double[] t)
        {
            var cfg = store.Config;
            double radius = q.Retreating ? cfg.npc.retreatRadius : cfg.npc.maxRadius;
            double d = CoverMath.Len(s.X - q.X, s.Z - q.Z);
            t[TProximity] = Clamp01(1 - d / radius);
            double tx = q.Threat.X - s.X, tz = q.Threat.Z - s.Z, td = CoverMath.Len(tx, tz);
            int sec = CoverMath.Sector(tx, tz);
            t[TFire] = (s.Shoot & (1 << sec)) != 0 ? 1 : 0;
            t[TProtect] = (((s.ProtectLevel >> sec) & 1) + ((s.ProtectElevated >> sec) & 1)) / 2.0;
            double lo = profile.preferredRange[0], hi = profile.preferredRange[1];
            t[TRange] = td < lo ? Clamp01(td / lo) : td > hi ? Clamp01(1 - (td - hi) / hi) : 1;
            t[TStay] = s.Id == q.CurrentSlot ? 1 : 0;
            string carOwner = null, carKind = null;
            if (s.Kind == SourceKind.Vehicle && s.SourceId.StartsWith("car:"))
            {
                var car = store.Car(s.SourceId.Substring(4));
                carOwner = car?.Id;
                carKind = car?.Kind;
            }
            t[TOwnCar] = carOwner != null && carOwner == q.OwnCarId ? 1 : 0;
            t[TRoadblock] = carKind == "roadblock" ? 1 : 0;
            t[TCivilianCar] = carOwner != null && carOwner != q.OwnCarId && carKind != "roadblock" && carKind != "cruiser" ? 1 : 0;
            t[TOnRoad] = s.Flags.OnRoad ? 1 : 0;
            int crowd = 0;
            if (q.Allies != null) foreach (var a in q.Allies) if (CoverMath.Len(a.X - s.X, a.Z - s.Z) < 3) crowd++;
            t[TCrowd] = Clamp01(crowd / 3.0);
            double sec2 = 0;
            if (tier != null && tier.secondaryThreats && q.SecondaryThreats != null && q.SecondaryThreats.Count > 0)
            {
                int ok = 0;
                foreach (var th in q.SecondaryThreats)
                    if ((s.ProtectLevel & (1 << CoverMath.Sector(th.X - s.X, th.Z - s.Z))) != 0) ok++;
                sec2 = (double)ok / q.SecondaryThreats.Count;
            }
            t[TSecondary] = sec2;
            double hl = CoverMath.Len(q.HeadingX, q.HeadingZ);
            t[TAngle] = hl > 0 && d > 0 ? Clamp01(0.5 + 0.5 * ((s.X - q.X) * q.HeadingX + (s.Z - q.Z) * q.HeadingZ) / (hl * d)) : 0;
        }

        static bool Expensive(CoverStore store, Slot s, CoverRequest q, ResolvedProfile profile, TierSettings tier, ICoverRays los, ICoverNav nav)
        {
            var cfg = store.Config;
            if (!profile.noProtectFilter && !CoverMasks.Protects(s, q.Threat.X, q.Threat.Y, q.Threat.Z, null, store, cfg)) return false;
            double straight = CoverMath.Len(s.X - q.X, s.Z - q.Z);
            if (nav != null)
            {
                if (!nav.Reachable(q.X, q.Z, s.X, s.Z, out double len)) return false;
                if (len > cfg.npc.maxPathRatio * straight + cfg.npc.pathSlack) return false;
            }
            if (SegmentDistance(q.Threat.X, q.Threat.Z, q.X, q.Z, s.X, s.Z) < cfg.npc.pathThreatClear) return false;
            if (los == null || tier == null) return true;
            var p = cfg.Posture(s.HidePosture);
            double tx = -s.Nz, tz = s.Nx;
            for (int i = 0; i < tier.validateRays; i++)
            {
                double ox = 0, oz = 0, y = s.Y + p.head;
                switch (i)
                {
                    case 1: y = s.Y + p.chest; break;
                    case 2: ox = tx * 0.3; oz = tz * 0.3; break;
                    case 3: ox = -tx * 0.3; oz = -tz * 0.3; break;
                }
                if (!los.Blocked(q.Threat.X, q.Threat.Y, q.Threat.Z, s.X + ox, y, s.Z + oz)) return false;
            }
            if (tier.peekRays > 0)
            {
                double chest = q.Threat.Y - cfg.Posture("stand").eye + cfg.Posture("stand").chest;
                bool clear = false;
                if (s.PeekOver) clear = !los.Blocked(s.X, s.Y + cfg.Posture("pop").eye, s.Z, q.Threat.X, chest, q.Threat.Z);
                else if (s.HasPeekA) clear = !los.Blocked(s.PeekAxMm / 1000.0, s.Y + cfg.Posture("lean").eye, s.PeekAzMm / 1000.0, q.Threat.X, chest, q.Threat.Z);
                else if (s.HasPeekB) clear = !los.Blocked(s.PeekBxMm / 1000.0, s.Y + cfg.Posture("lean").eye, s.PeekBzMm / 1000.0, q.Threat.X, chest, q.Threat.Z);
                if (!clear) return false;
            }
            return true;
        }

        /// <summary>
        /// The 0-ray hold check (every 0.5 s): the slot is still loaded and valid, the threat is still on the cover side, and
        /// the mask bit for the threat's sector is still set.
        /// </summary>
        public static bool StillGood(CoverStore store, string slotId, V3 threat)
        {
            var s = store.Slot(slotId);
            if (s == null || !store.Valid(slotId)) return false;
            var cfg = store.Config;
            double tx = threat.X - s.X, tz = threat.Z - s.Z, td = CoverMath.Len(tx, tz);
            if (td > 0 && (s.Nx * tx + s.Nz * tz) / td >= cfg.npc.coverSideDot) return false;
            bool elevated = threat.Y - (s.Y + cfg.generation.maskLevel.eye) > cfg.generation.exactRise;
            ushort mask = elevated ? s.ProtectElevated : s.ProtectLevel;
            return (mask & (1 << CoverMath.Sector(tx, tz))) != 0;
        }

        public static double SegmentDistance(double px, double pz, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 > 0 ? ((px - ax) * dx + (pz - az) * dz) / l2 : 0;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return CoverMath.Len(px - (ax + dx * t), pz - (az + dz * t));
        }

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
