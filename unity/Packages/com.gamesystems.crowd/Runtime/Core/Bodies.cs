using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// Walkers with bodies (not in the browser, which steers points): each walker is an upright capsule that no other walker, the
    /// player or a solid may enter. Off (null <see cref="CrowdOptions.Bodies"/>) the crowd is the browser port, bit for bit.
    /// <para>On, a walker steers to keep personal space and sidesteps whoever it would meet (the player too); every step is then
    /// made legal (slid round a body or a solid, kept on the walk strip) or not taken; walkers waiting for a crossing stand in
    /// rows beside the crossing's mouth instead of on its node; one arriving at its destination steps aside off the line; the
    /// player shoulders standing walkers aside; and a crossing is walked at a brisk walk, not the browser's 2.2 m/s trot.</para>
    /// </summary>
    public sealed class BodyOptions
    {
        /// <summary>Capsule radius: half a shoulder width with a little arm swing.</summary>
        public double Radius = 0.25;
        /// <summary>The least centre distance two walkers keep (shoulders never brush below 2 x 0.23 m).</summary>
        public double Gap = 0.6;
        /// <summary>The gap a walker held up for <see cref="SqueezeAfter"/> s squeezes past with (shoulders brush, bodies never meet).</summary>
        public double Squeeze = 0.5, SqueezeAfter = 1.5;
        /// <summary>On a crossing a walker keeps this far to the right of its line (two files, one each way), easing back at the kerb.</summary>
        public double CrossKeepRight = 0.45;
        /// <summary>Personal space: separation pushes apart walkers closer than this.</summary>
        public double Space = 1.0;
        public double SpaceGain = 1.6;
        /// <summary>How far ahead a walker looks for someone to sidestep, and how soon a meeting must be (seconds) to matter.</summary>
        public double Lookahead = 2.4, Horizon = 2.2, AvoidGain = 0.9;
        /// <summary>
        /// Seconds the steering offset (separation, sidesteps, veering round solids) eases over: a swerve builds and fades, it never
        /// flips from one tick to the next. 0: none (the offset of each tick as it is).
        /// </summary>
        public double SteerEase = 0.3;
        /// <summary>Seconds a walker keeps the side it chose to pass someone on (a sidestep, a slide round a body).</summary>
        public double SideHold = 1.2;
        /// <summary>A walker moving slower than this (m/s: shoved, nudged, shuffling into a spot) keeps the way it faces.</summary>
        public double TurnSpeed = 0.25;
        /// <summary>
        /// Held up this long (s), a walker yields: it may back off, slide round whoever is in the way on either side and forgets
        /// the side it meant to pass on (a jam of people meeting head on clears; otherwise a walker never steps back).
        /// </summary>
        public double YieldAfter = 1.0;
        public double PlayerRadius = 0.34;
        /// <summary>Walkers steer to pass the player no closer than this (centre to centre).</summary>
        public double PlayerSpace = 1.3;
        /// <summary>
        /// A walker in the walking player's path (within this far ahead, m, and reached within <see cref="YieldHorizon"/> s)
        /// steps aside, square to the player's way, at up to <see cref="YieldSpeed"/> m/s, onto its strip or walkable ground
        /// beside it. 0 speed: off (before 0.3.11 a walker only got out of the way once the player pressed on it, a centimetre a
        /// tick, so at a low tick rate the player stood held behind it for seconds).
        /// </summary>
        public double YieldAhead = 1.8, YieldHorizon = 1.2, YieldSpeed = 1.6;
        /// <summary>A walker within this of its corner has arrived (the browser: 4 cm, which every walker must pass through).</summary>
        public double Reach = 0.3;
        /// <summary>
        /// A walker reaching a corner whose next line (not a crossing) is shorter than this many metres goes straight on to the
        /// line after it, without first walking onto the short one (a run of short lines, while they add up to less than this), when its route goes on at once (along a line, or over a
        /// crossing that lets it). A short line's strip narrows to <see cref="Portal"/> at both
        /// ends, so it is a gate a body wide; at a busy corner the walkers waiting to get onto it from both sides, and those
        /// waiting for the crossing beside it, held one another there for minutes. 0: off (every line is walked, as before 0.3.15).
        /// </summary>
        public double PassShort;
        /// <summary>The walk strip's half width at a corner (the browser narrows it to nothing).</summary>
        public double Portal = 0.35;
        /// <summary>Crossing speed as a multiple of the walker's pace (the browser crosses at 2.2 m/s, a trot).</summary>
        public double CrossPace = 1.25;
        /// <summary>Wait spots at a crossing: rows along its mouth and the lateral offsets of each row.</summary>
        public double[] WaitRows = { 1.05, 0.4, 1.7 };
        /// <summary>Lateral offsets (+: right of the way across) of the wait spots; the left is kept for people coming off it.</summary>
        public double[] WaitLanes = { 0.55 };
        /// <summary>Where a walker may stand (wait spots, aside spots, a shove): off the carriageway, clear of solids. Null: anywhere.</summary>
        public Func<double, double, double, bool> Standable;
        /// <summary>
        /// Where a walker off its walk strip may step (walking to a spot, onto a line): off the carriageway. A walker that stands
        /// there never steps off it. Null: <see cref="Standable"/>.
        /// </summary>
        public Func<double, double, double, bool> Walkable;
        /// <summary>
        /// The ground height under (x, z), given the walk line's height there, or null to keep the walk line's (the browser drops to
        /// the road 0.48 m into a crossing, metres before the kerb).
        /// </summary>
        public Func<double, double, double, double> GroundAt;
        /// <summary>The capsule's height range above the feet, for solids.</summary>
        public double Bottom = 0.1, Top = 1.75;
    }

    /// <summary>What a capsule audit found (<see cref="Bodies.Audit"/>).</summary>
    public struct BodyAudit
    {
        public int Walkers, Pairs, WalkerOverlaps, WalkerBrushes, PlayerOverlaps, SolidOverlaps;
        public double MinWalkerGap, MinPlayerGap, MinSolidClearance;

        public void Add(BodyAudit o)
        {
            if (Walkers == 0) { this = o; return; }
            Walkers += o.Walkers; Pairs += o.Pairs; WalkerOverlaps += o.WalkerOverlaps; WalkerBrushes += o.WalkerBrushes;
            PlayerOverlaps += o.PlayerOverlaps; SolidOverlaps += o.SolidOverlaps;
            MinWalkerGap = Math.Min(MinWalkerGap, o.MinWalkerGap); MinPlayerGap = Math.Min(MinPlayerGap, o.MinPlayerGap);
            MinSolidClearance = Math.Min(MinSolidClearance, o.MinSolidClearance);
        }

        public override string ToString() =>
            $"{Walkers} walkers, {Pairs} pairs: walker overlaps {WalkerOverlaps} (closest {MinWalkerGap:F2} m), brushes {WalkerBrushes}, " +
            $"player overlaps {PlayerOverlaps} (closest {MinPlayerGap:F2} m), solid overlaps {SolidOverlaps} (least clearance {MinSolidClearance:F2} m)";
    }

    /// <summary>The body rules of one sim (<see cref="CrowdOptions.Bodies"/>).</summary>
    public sealed class Bodies
    {
        public readonly BodyOptions Options;
        private readonly CrowdSim sim;
        private readonly IObstacleClearance solids;
        private readonly List<CrowdActor> near = new List<CrowdActor>(64);
        private readonly Dictionary<WalkLink, List<Spot>> waitSpots = new Dictionary<WalkLink, List<Spot>>();
        private readonly Dictionary<WalkNode, List<Spot>> asideSpots = new Dictionary<WalkNode, List<Spot>>();
        private readonly List<CrowdActor> spotQuery = new List<CrowdActor>(16);
        /// <summary>Free lanes of the walk strips: per edge and 0.5 m of it, a bit per 0.1 m of lateral offset a capsule fits in.</summary>
        private readonly Dictionary<long, ulong> lanes = new Dictionary<long, ulong>();
        private const double LaneBin = 0.5, LaneSlot = 0.1;

        public bool PlayerActive;
        public double PlayerX, PlayerZ, PlayerVX, PlayerVZ;
        /// <summary>The tick being stepped and its length (the sim sets them per walker step).</summary>
        internal double Now, Dt;

        public const int WaitSpot = 1, AsideSpot = 2, QueueSpot = 3;

        private struct Spot
        {
            public double X, Z, Yaw, Along, Lateral;
            /// <summary>For a spot on a line leading to a crossing (a queue behind its mouth): that line, away from the corner.</summary>
            public WalkLink Line;
        }

        internal Bodies(CrowdSim sim, BodyOptions options)
        {
            this.sim = sim;
            Options = options;
            solids = sim.Options.Obstacles as IObstacleClearance;
        }

        private double PlayerGap => Options.PlayerRadius + Options.Radius + 0.04;
        // Constrain's walker: its ground when it walks off its strip on walkable ground (NaN: on its strip, or not on walkable
        // ground), the strip it walks onto (it may step anywhere on that), and the gap it keeps.
        private double ground = double.NaN, gap, queried;
        private readonly List<CrowdActor> legalQuery = new List<CrowdActor>(16), untangleQuery = new List<CrowdActor>(16);
        private WalkLink corridor;

        // ---- steering ------------------------------------------------------------------------------------------------------------

        /// <summary>pushToward with bodies: separation over personal space, a sidestep of whoever (the player too) would be met.</summary>
        internal void PushToward(CrowdActor agent, double tx, double tz, double speed, WalkLink strip = null)
        {
            double dx = tx - agent.X, dz = tz - agent.Z, d = JsMath.Hypot(dx, dz);
            if (d < 1e-4) { Steering.Stand(agent); return; }
            Finish(agent, dx / d * speed, dz / d * speed, speed, strip);
        }

        internal void Finish(CrowdActor agent, double vx, double vz, double maxSpeed, WalkLink strip)
        {
            var o = Options;
            near.Clear();
            sim.Neighbours.Query(agent.X, agent.Z, o.Lookahead, near);
            double sx = 0, sz = 0, sp = JsMath.Hypot(vx, vz);
            for (int i = 0; i < near.Count; i++)
            {
                var other = near[i];
                if (other == agent || other.Dead) continue;
                Repel(agent, other.X, other.Z, other.VelX, other.VelZ, o.Space, o.Gap, vx, vz, sp, agent.Index < other.Index, strip, ref sx, ref sz);
            }
            if (PlayerActive && WalkGraph.Flat(agent.X, agent.Z, PlayerX, PlayerZ) < o.Lookahead + 1)
                Repel(agent, PlayerX, PlayerZ, PlayerVX, PlayerVZ, o.PlayerSpace, PlayerGap, vx, vz, sp, true, strip, ref sx, ref sz);
            if (strip != null && solids != null && sp > 0.05) KeepLane(agent, strip, maxSpeed, ref sx, ref sz);
            if (solids != null && sp > 0.05)
            {
                // A solid just ahead (a pole, a tree, a bench end): veer round it, the way its face points.
                double hx = vx / sp, hz = vz / sp, want = o.Radius + 0.3;
                double c = Clearance(agent.X + hx * 0.9, agent.Y, agent.Z + hz * 0.9, out double gx, out double gz);
                if (c < want)
                {
                    double lateral = gx * -hz + gz * hx;
                    double side = Math.Abs(lateral) > 0.1 ? Math.Sign(lateral) : 1;
                    // The side with room on the strip (a hydrant at the kerb is passed on the inside).
                    double qx = agent.X + hx * 0.9 - gx * c, qz = agent.Z + hz * 0.9 - gz * c;
                    int room = RoomSide(strip, qx, qz, o.Radius + 0.05);
                    if (room != 0) side = room * RightOfLateral(strip, hx, hz);
                    double urgency = 1 - Math.Max(0, c) / want;
                    sx += -hz * side * o.AvoidGain * urgency;
                    sz += hx * side * o.AvoidGain * urgency;
                }
            }
            // Eased: a swerve builds and fades over SteerEase (two walkers abreast, a sidestep's side, a solid's face no longer
            // flip it from one tick to the next).
            if (o.SteerEase > 0 && Dt > 0)
            {
                double ease = 1 - Math.Exp(-Dt / o.SteerEase);
                agent.SteerX += (sx - agent.SteerX) * ease; agent.SteerZ += (sz - agent.SteerZ) * ease;
                sx = agent.SteerX; sz = agent.SteerZ;
            }
            double wx = vx, wz = vz;
            vx += sx * JsMath.Max(0.3, maxSpeed);
            vz += sz * JsMath.Max(0.3, maxSpeed);
            if (sp > 1e-6)
            {
                // Never backwards: someone close ahead slows a walker to a stand while the sidestep takes it round; people do not
                // back away from a stranger's shoulder.
                double along = (vx * wx + vz * wz) / sp;
                if (along < 0 && !Yielding(agent)) { vx -= along * wx / sp; vz -= along * wz / sp; }
            }
            double speed = JsMath.Hypot(vx, vz), cap = maxSpeed * 1.15;
            if (speed > cap) { vx *= cap / speed; vz *= cap / speed; }
            agent.VelX = vx; agent.VelZ = vz;
            agent.IntentSpeed = JsMath.Hypot(vx, vz);
            agent.IntentMoving = agent.IntentSpeed > 0.02;
        }

        private void Repel(CrowdActor agent, double ox, double oz, double ovx, double ovz, double space, double gap, double vx, double vz, double sp,
            bool first, WalkLink strip, ref double sx, ref double sz)
        {
            var o = Options;
            double ax = agent.X - ox, az = agent.Z - oz, d = JsMath.Hypot(ax, az);
            if (d <= 1e-4) { sx += first ? 0.5 : -0.5; return; }
            if (d < space) { double k = (space - d) / space * o.SpaceGain; sx += ax / d * k; sz += az / d * k; }
            if (sp < 0.05 || d > o.Lookahead) return;
            double hx = vx / sp, hz = vz / sp;
            // Only someone ahead is sidestepped.
            if (-ax * hx - az * hz <= 0) return;
            double rvx = vx - ovx, rvz = vz - ovz, rv2 = rvx * rvx + rvz * rvz;
            if (rv2 < 1e-6) return;
            double t = (-ax * rvx - az * rvz) / rv2;
            if (t <= 0 || t > o.Horizon) return;
            double cx = -ax - rvx * t, cz = -az - rvz * t, miss = JsMath.Hypot(cx, cz);
            double want = gap + 0.25;
            if (miss >= want) return;
            // The side the other passes on: away from it; dead ahead, keep right (the other, met head on, keeps right too).
            double lateral = -ax * hz + az * hx;
            double side = Math.Abs(lateral) > 0.05 ? -Math.Sign(lateral) : -1;
            int room = RoomSide(strip, ox, oz, gap);
            if (room != 0) side = -room * RightOfLateral(strip, hx, hz);
            // The side already chosen (this one or someone just before): kept, or the sidestep flips as the lateral offset does.
            else if (agent.PassUntil > Now && agent.PassSide != 0 && !Yielding(agent)) side = agent.PassSide;
            agent.PassSide = (int)side; agent.PassUntil = Now + o.SideHold;
            double urgency = (1 - t / o.Horizon) * (1 - miss / want);
            sx += hz * side * o.AvoidGain * urgency * 2;
            sz += -hx * side * o.AvoidGain * urgency * 2;
        }

        // ---- lanes round the street's solids -------------------------------------------------------------------------------------

        /// <summary>
        /// The lateral slots of edge bin <paramref name="bin"/> (the edge's own direction, its - lateral side first) a capsule fits
        /// in, clear of solids: bit k for an offset of -Width + 0.1 k.
        /// </summary>
        private ulong Lanes(WalkLink link, int bin)
        {
            var forward = link.Reverse ? link.Twin : link;
            long key = (long)forward.Edge << 20 | (uint)bin;
            if (lanes.TryGetValue(key, out ulong mask)) return mask;
            WalkNode from = forward.From;
            double length = forward.Length, ux = (forward.To.X - from.X) / length, uz = (forward.To.Z - from.Z) / length;
            double along = JsMath.Clamp((bin + 0.5) * LaneBin, 0, length), width = forward.Width;
            int slots = Math.Min(63, (int)Math.Floor(2 * width / LaneSlot + 1e-9) + 1);
            for (int k = 0; k < slots; k++)
            {
                double lateral = -width + k * LaneSlot;
                double x = from.X + along * ux - lateral * uz, z = from.Z + along * uz + lateral * ux;
                if (Clearance(x, from.Y, z, out _, out _) >= Options.Radius + 0.12) mask |= 1UL << k;
            }
            lanes[key] = mask;
            return mask;
        }

        /// <summary>
        /// Steer toward a lane clear of the solids ahead (a bench on the line, a hydrant at the kerb with a bin beside it): when the
        /// walker's lateral offset is blocked 0.6 or 1.4 m on, the nearest offset free at both (or at the nearer) pulls it over.
        /// </summary>
        private void KeepLane(CrowdActor agent, WalkLink strip, double speed, ref double sx, ref double sz)
        {
            var forward = strip.Reverse ? strip.Twin : strip;
            double length = forward.Length, ux = (forward.To.X - forward.From.X) / length, uz = (forward.To.Z - forward.From.Z) / length;
            double rx = agent.X - forward.From.X, rz = agent.Z - forward.From.Z;
            double along = rx * ux + rz * uz, lateral = rz * ux - rx * uz;
            double dir = strip.Reverse ? -1 : 1, width = forward.Width;
            int slots = Math.Min(63, (int)Math.Floor(2 * width / LaneSlot + 1e-9) + 1);
            int mine = (int)Math.Round((lateral + width) / LaneSlot);
            if (mine < 0 || mine >= slots) return;
            ulong first = ~0UL, two = ~0UL, all = ~0UL;
            for (int k = 0; k < 3; k++)
            {
                double at = along + dir * (k == 0 ? 0.6 : k == 1 ? 1.4 : 2.4);
                if (at < 0 || at > length) continue;
                ulong m = Lanes(forward, (int)Math.Floor(at / LaneBin));
                if (k == 0) first = m;
                if (k < 2) two &= m;
                all &= m;
            }
            if (all == ~0UL) return;
            ulong use = all != 0 ? all : two != 0 ? two : first;
            if (use == 0 || (use >> mine & 1) != 0) return;
            int best = -1;
            for (int d = 1; d < slots && best < 0; d++)
            {
                if (mine - d >= 0 && (use >> (mine - d) & 1) != 0) best = mine - d;
                else if (mine + d < slots && (use >> (mine + d) & 1) != 0) best = mine + d;
            }
            if (best < 0) return;
            double target = -width + best * LaneSlot, pull = JsMath.Clamp((target - lateral) * 2.5, -1.2, 1.2);
            // The forward edge's + lateral unit is (-uz, ux).
            sx += -uz * pull;
            sz += ux * pull;
        }

        // ---- yielding ----------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Someone standing in a held-up walker's way (a talker, a phone call, a queue) steps a little aside, as people make way.
        /// </summary>
        internal void MakeWay(CrowdActor a)
        {
            double sp = JsMath.Hypot(a.VelX, a.VelZ);
            if (sp < 0.05) return;
            double hx = a.VelX / sp, hz = a.VelZ / sp;
            near.Clear();
            sim.Neighbours.Query(a.X, a.Z, Options.Gap + 0.3, near);
            CrowdActor block = null;
            double bestAhead = double.PositiveInfinity;
            foreach (var b in near)
            {
                if (b == a || b.Dead || b.Fixture != null || b.IntentSpeed > 0.15) continue;
                double ahead = (b.X - a.X) * hx + (b.Z - a.Z) * hz;
                if (ahead <= 0 || ahead >= bestAhead) continue;
                bestAhead = ahead;
                block = b;
            }
            if (block == null) return;
            double lateral = (block.X - a.X) * -hz + (block.Z - a.Z) * hx;
            double side = Math.Abs(lateral) > 0.05 ? Math.Sign(lateral) : -1;
            for (int attempt = 0; attempt < 2; attempt++, side = -side)
            {
                double nx = block.X + -hz * side * 0.2, nz = block.Z + hx * side * 0.2;
                if (!OnOwnStrip(block, ref nx, ref nz) || WalkGraph.Flat(nx, nz, block.X, block.Z) < 0.05) continue;
                if (Options.Standable != null && !Options.Standable(nx, block.Y, nz)) continue;
                double c0 = Clearance(block.X, block.Y, block.Z, out _, out _);
                if (Clearance(nx, block.Y, nz, out _, out _) < Math.Min(Options.Radius, c0) - 1e-6) continue;
                if (PlayerActive && Violates(block.X, block.Z, nx, nz, PlayerX, PlayerZ, PlayerGap)) continue;
                spotQuery.Clear();
                sim.Neighbours.Query(nx, nz, Options.Gap + 0.05, spotQuery);
                bool clear = true;
                foreach (var o in spotQuery)
                    if (o != block && !o.Dead && Violates(block.X, block.Z, nx, nz, o.X, o.Z, Options.Gap)) { clear = false; break; }
                if (!clear) continue;
                block.X = nx; block.Z = nz;
                if (Options.GroundAt != null) block.Y = Options.GroundAt(nx, block.Y, nz);
                if (block.HasSpot) { block.SpotX = nx; block.SpotZ = nz; }
                sim.Neighbours.Moved(block);
                return;
            }
        }

        // ---- legal steps ---------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Makes the step from the walker's position to (nx, nz) legal: no closer to another walker than the gap (or than now, if
        /// already closer), nor to the player, nor deeper into a solid, and on <paramref name="strip"/> (null: anywhere). A step
        /// that cannot be made legal is not taken. Returns whether the walker moves.
        /// </summary>
        internal bool Constrain(CrowdActor a, WalkLink strip, ref double nx, ref double ny, ref double nz, WalkLink corridor = null)
        {
            double cx = a.X, cz = a.Z;
            double step = WalkGraph.Flat(cx, cz, nx, nz);
            if (step < 1e-9) return false;
            double hx = (nx - cx) / step, hz = (nz - cz) / step;
            near.Clear();
            queried = Options.Gap + step + 0.05;
            sim.Neighbours.Query(cx, cz, queried, near);
            double c0 = solids == null ? double.PositiveInfinity : Clearance(cx, a.Y, cz, out _, out _);
            // Off the strip, a walker on walkable ground keeps to it (no short cut over the carriageway to a spot or a line).
            ground = strip == null && Walkable(cx, a.Y, cz) ? a.Y : double.NaN;
            this.corridor = corridor;
            gap = a.BodyBlocked > Options.SqueezeAfter ? Math.Min(Options.Gap, Options.Squeeze) : Options.Gap;
            bool slid = false, yielding = Yielding(a);
            for (int iter = 0; iter < 4; iter++)
            {
                bool moved = false;
                for (int i = 0; i < near.Count; i++)
                {
                    var other = near[i];
                    if (other == a || other.Dead) continue;
                    double d1 = WalkGraph.Flat(nx, nz, other.X, other.Z);
                    if (d1 >= gap) continue;
                    double d0 = WalkGraph.Flat(cx, cz, other.X, other.Z);
                    if (d0 < 1e-6) continue;
                    double ux = (cx - other.X) / d0, uz = (cz - other.Z) / d0;
                    if (iter == 0 && Following(other, ux, uz, hx, hz))
                    {
                        // Someone just ahead walking the same way: follow (the step is cut short), do not weave round them.
                        moved |= Cut(cx, cz, ref nx, ref nz, other.X, other.Z, Math.Min(gap, d0));
                        continue;
                    }
                    moved |= Slide(cx, cz, ref nx, ref nz, ux, uz, d1, Math.Min(gap, d0), hx, hz, step, other.X, other.Z,
                        Prefer(a, strip, other.X, other.Z, gap, ux, uz, hx, hz), !yielding);
                    slid = true;
                }
                if (PlayerActive)
                {
                    double d1 = WalkGraph.Flat(nx, nz, PlayerX, PlayerZ), d0 = WalkGraph.Flat(cx, cz, PlayerX, PlayerZ);
                    if (d1 < PlayerGap && d0 > 1e-6)
                    {
                        double ux = (cx - PlayerX) / d0, uz = (cz - PlayerZ) / d0;
                        moved |= Slide(cx, cz, ref nx, ref nz, ux, uz, d1, Math.Min(PlayerGap, d0), hx, hz, step, PlayerX, PlayerZ,
                            Prefer(a, strip, PlayerX, PlayerZ, PlayerGap, ux, uz, hx, hz), !yielding);
                        slid = true;
                    }
                }
                if (solids != null)
                {
                    double c1 = Clearance(nx, a.Y, nz, out double gx, out double gz);
                    double need = Math.Min(Options.Radius, c0);
                    if (c1 < need - 1e-9)
                    {
                        // Slide along the solid's face, then out to the clearance.
                        double mx = nx - cx, mz = nz - cz, inward = -(mx * gx + mz * gz);
                        if (inward > 0) { mx += inward * gx; mz += inward * gz; }
                        double tx = -gz, tz = gx, along = mx * tx + mz * tz;
                        int prefer = Prefer(strip, nx - gx * c1, nz - gz * c1, Options.Radius + 0.05, gx, gz);
                        if (Math.Abs(along) < 0.5 * step || prefer != 0 && Math.Sign(along) != prefer)
                        {
                            double side = prefer != 0 ? prefer : Math.Abs(along) > 0.1 * step ? Math.Sign(along) : tx * -hz + tz * hx >= 0 ? 1 : -1;
                            // Never back the way the walker came (see Slide): round the other side.
                            if (!yielding && (tx * hx + tz * hz) * side < -0.2) side = -side;
                            mx = tx * side * step * 0.8; mz = tz * side * step * 0.8;
                        }
                        nx = cx + mx; nz = cz + mz;
                        c1 = Clearance(nx, a.Y, nz, out gx, out gz);
                        if (c1 < need - 1e-9) { nx += gx * (need - c1 + 1e-4); nz += gz * (need - c1 + 1e-4); }
                        moved = true;
                    }
                }
                if (strip != null) moved |= ClampStrip(strip, ref nx, ref ny, ref nz);
                if (!moved) break;
            }
            if (!Legal(a, cx, cz, c0, nx, nz))
            {
                // Half the step, straight: often legal where the slide was not.
                double bx = cx + hx * step * 0.5, bz = cz + hz * step * 0.5;
                if ((strip == null || !ClampStrip(strip, ref bx, ref ny, ref bz)) && Legal(a, cx, cz, c0, bx, bz)) { nx = bx; nz = bz; }
                else { nx = cx; nz = cz; }
            }
            // A slide never runs further than the step it replaces.
            double got = WalkGraph.Flat(cx, cz, nx, nz);
            if (got > step * 1.05)
            {
                double bx = cx + (nx - cx) * step / got, bz = cz + (nz - cz) * step / got;
                if ((strip == null || !ClampStrip(strip, ref bx, ref ny, ref bz)) && Legal(a, cx, cz, c0, bx, bz)) { nx = bx; nz = bz; }
            }
            if (WalkGraph.Flat(cx, cz, nx, nz) < 1e-9) { nx = cx; nz = cz; ny = a.Y; return false; }
            if (slid)
            {
                // The side the slide took the walker round on: kept (the next tick's slide, a sidestep) for SideHold.
                double lateral = (nx - cx) * hz - (nz - cz) * hx;
                if (Math.Abs(lateral) > 0.2 * step) { a.PassSide = Math.Sign(lateral); a.PassUntil = Now + Options.SideHold; }
            }
            if (strip == null) ny = a.Y;
            if (Options.GroundAt != null) ny = Options.GroundAt(nx, ny, nz);
            return true;
        }

        /// <summary>
        /// Slides a step that would bring the walker within <paramref name="need"/> of something at (ox, oz) round it: the part
        /// of the step toward it is dropped; met head on, the walker goes round it on its own right (whoever it meets does too).
        /// (ux, uz): from the thing to the walker.
        /// </summary>
        private static bool Slide(double cx, double cz, ref double nx, ref double nz, double ux, double uz, double d1, double need,
            double hx, double hz, double step, double ox, double oz, int prefer, bool onward = true)
        {
            if (d1 >= need - 1e-9) return false;
            double mx = nx - cx, mz = nz - cz, inward = -(mx * ux + mz * uz);
            if (inward > 0) { mx += inward * ux; mz += inward * uz; }
            double tx = -uz, tz = ux, along = mx * tx + mz * tz;
            if (Math.Abs(along) < 0.5 * step || prefer != 0 && Math.Sign(along) != prefer)
            {
                double side = prefer != 0 ? prefer : Math.Abs(along) > 0.1 * step ? Math.Sign(along) : tx * -hz + tz * hx >= 0 ? 1 : -1;
                // Round it, but never back the way the walker came (a body beside it, passed on the far side): round the
                // other side then.
                if (onward && (tx * hx + tz * hz) * side < -0.2) side = -side;
                mx = tx * side * step * 0.8; mz = tz * side * step * 0.8;
            }
            nx = cx + mx; nz = cz + mz;
            double dx = nx - ox, dz = nz - oz, d = Math.Sqrt(dx * dx + dz * dz);
            if (d < need && d > 1e-6) { nx = ox + dx / d * need; nz = oz + dz / d * need; }
            return true;
        }

        /// <summary>Held up for <see cref="BodyOptions.YieldAfter"/>: the walker may back off and pass on either side.</summary>
        private bool Yielding(CrowdActor a) => a.BodyBlocked > Options.YieldAfter;

        /// <summary>Whether <paramref name="other"/> (at -(ux, uz) from the walker) is ahead of it, walking its way (heading (hx, hz)).</summary>
        private static bool Following(CrowdActor other, double ux, double uz, double hx, double hz)
        {
            if (ux * hx + uz * hz > -0.5) return false;
            double v = JsMath.Hypot(other.VelX, other.VelZ);
            return v > 0.25 && other.VelX * hx + other.VelZ * hz > 0.7 * v;
        }

        /// <summary>Cuts the step from (cx, cz) to (nx, nz) short where it would come within <paramref name="need"/> of (ox, oz).</summary>
        private static bool Cut(double cx, double cz, ref double nx, ref double nz, double ox, double oz, double need)
        {
            double px = cx - ox, pz = cz - oz, mx = nx - cx, mz = nz - cz;
            double a = mx * mx + mz * mz, b = 2 * (px * mx + pz * mz), c = px * px + pz * pz - need * need;
            if (a < 1e-12) return false;
            double disc = b * b - 4 * a * c;
            double t = disc <= 0 ? 0 : (-b - Math.Sqrt(disc)) / (2 * a);
            t = JsMath.Clamp(t - 1e-6, 0, 1);
            nx = cx + mx * t; nz = cz + mz * t;
            return true;
        }

        /// <summary>
        /// <see cref="Prefer(WalkLink, double, double, double, double, double)"/>, else the side the walker <paramref name="a"/>
        /// (heading (hx, hz)) already passes on (<see cref="CrowdActor.PassSide"/>), as a tangent sign round the thing.
        /// </summary>
        private int Prefer(CrowdActor a, WalkLink strip, double ox, double oz, double need, double ux, double uz, double hx, double hz)
        {
            int prefer = Prefer(strip, ox, oz, need, ux, uz);
            if (prefer != 0 || a.PassSide == 0 || a.PassUntil <= Now || Yielding(a)) return prefer;
            // The tangent (-uz, ux) against the side (hz, -hx) x PassSide.
            double t = -(ux * hx + uz * hz) * a.PassSide;
            return Math.Abs(t) < 0.2 ? 0 : t > 0 ? 1 : -1;
        }

        /// <summary>
        /// Which way to pass something at (ox, oz) the walker keeps <paramref name="need"/> from, on <paramref name="strip"/>:
        /// +1 / -1 toward + / - lateral when only that side has the room, 0 when both (or neither) do.
        /// </summary>
        private int RoomSide(WalkLink strip, double ox, double oz, double need)
        {
            if (strip == null) return 0;
            StripAt(strip, ox, oz, out double lateral, out double half);
            bool plus = lateral + need <= half, minus = lateral - need >= -half;
            return plus == minus ? 0 : plus ? 1 : -1;
        }

        /// <summary>The tangent sign (round something, (ux, uz) from it to the walker) that passes it on the side with room, or 0.</summary>
        private int Prefer(WalkLink strip, double ox, double oz, double need, double ux, double uz)
        {
            int room = RoomSide(strip, ox, oz, need);
            if (room == 0) return 0;
            double lx = -(strip.To.Z - strip.From.Z) / strip.Length, lz = (strip.To.X - strip.From.X) / strip.Length;
            double t = -uz * lx + ux * lz;
            return Math.Abs(t) < 1e-6 ? 0 : t > 0 ? room : -room;
        }

        /// <summary>+1 when the strip's + lateral side is the walker's right (heading (hx, hz)), else -1.</summary>
        private static int RightOfLateral(WalkLink strip, double hx, double hz)
        {
            double lx = -(strip.To.Z - strip.From.Z) / strip.Length, lz = (strip.To.X - strip.From.X) / strip.Length;
            return lx * -hz + lz * hx >= 0 ? 1 : -1;
        }

        /// <summary>The lateral offset of (x, z) from the strip's line and the strip's half width there.</summary>
        private void StripAt(WalkLink edge, double x, double z, out double lateral, out double half)
        {
            WalkNode from = edge.From;
            double length = edge.Length, ux = (edge.To.X - from.X) / length, uz = (edge.To.Z - from.Z) / length;
            double rx = x - from.X, rz = z - from.Z;
            double along = rx * ux + rz * uz;
            lateral = rz * ux - rx * uz;
            double inside = JsMath.Clamp(along, 0, length), portal = Options.Portal;
            half = JsMath.Min(edge.Width, portal + JsMath.Min(inside, length - inside));
            if (along < 0 || along > length)
            {
                double past = along < 0 ? -along : along - length;
                half = Math.Sqrt(Math.Max(0, portal * portal - past * past));
            }
        }

        private bool Legal(CrowdActor a, double cx, double cz, double c0, double nx, double nz)
        {
            for (int i = 0; i < near.Count; i++)
            {
                var other = near[i];
                if (other == a || other.Dead) continue;
                if (Violates(cx, cz, nx, nz, other.X, other.Z, gap)) return false;
            }
            // A slide pushed out of a solid can end further off than the step: whoever is near there was not in the list.
            if (WalkGraph.Flat(cx, cz, nx, nz) + gap > queried - 1e-6)
            {
                legalQuery.Clear();
                sim.Neighbours.Query(nx, nz, gap + 0.05, legalQuery);
                foreach (var other in legalQuery)
                    if (other != a && !other.Dead && Violates(cx, cz, nx, nz, other.X, other.Z, gap)) return false;
            }
            if (PlayerActive && Violates(cx, cz, nx, nz, PlayerX, PlayerZ, PlayerGap)) return false;
            if (solids != null && Clearance(nx, a.Y, nz, out _, out _) < Math.Min(Options.Radius, c0) - 1e-6) return false;
            if (sim.Options.Obstacles != null && sim.Options.Obstacles.Blocked(cx, a.Y + 0.65, cz, nx, a.Y + 0.65, nz) && c0 >= Options.Radius) return false;
            if (!double.IsNaN(ground) && !Walkable(nx, ground, nz) && !InStrip(corridor, nx, nz)) return false;
            return true;
        }

        /// <summary>Whether (x, z) lies on <paramref name="edge"/>'s strip (false for no edge).</summary>
        internal bool InStrip(WalkLink edge, double x, double z)
        {
            if (edge == null) return false;
            double cx = x, cy = 0, cz = z;
            ClampStrip(edge, ref cx, ref cy, ref cz);
            return WalkGraph.Flat(cx, cz, x, z) < 1e-6;
        }

        /// <summary>Whether a walker off its strip may step to (x, z) (<see cref="BodyOptions.Walkable"/>, else <see cref="BodyOptions.Standable"/>).</summary>
        internal bool Walkable(double x, double y, double z)
        {
            var walkable = Options.Walkable ?? Options.Standable;
            return walkable == null || walkable(x, y, z);
        }

        private static bool Violates(double cx, double cz, double nx, double nz, double ox, double oz, double gap)
        {
            double d1 = WalkGraph.Flat(nx, nz, ox, oz);
            if (d1 >= gap - 1e-6) return false;
            return d1 < WalkGraph.Flat(cx, cz, ox, oz) - 1e-6;
        }

        /// <summary>The walk strip with bodies: the browser's, but a portal of <see cref="BodyOptions.Portal"/> wide at each end, which
        /// reaches that far past the corner too.</summary>
        internal bool ClampStrip(WalkLink edge, ref double nx, ref double ny, ref double nz)
        {
            WalkNode from = edge.From, to = edge.To;
            double length = edge.Length, ux = (to.X - from.X) / length, uz = (to.Z - from.Z) / length;
            double x = nx - from.X, z = nz - from.Z;
            double rawAlong = x * ux + z * uz, rawLateral = z * ux - x * uz;
            double portal = Options.Portal;
            double along = JsMath.Clamp(rawAlong, -portal, length + portal);
            double inside = JsMath.Clamp(along, 0, length);
            double halfWidth = JsMath.Min(edge.Width, portal + JsMath.Min(inside, length - inside));
            if (along < 0 || along > length)
            {
                // Past a corner: a half disc of the portal's radius.
                double past = along < 0 ? -along : along - length;
                halfWidth = Math.Sqrt(Math.Max(0, portal * portal - past * past));
            }
            double lateral = JsMath.Clamp(rawLateral, -halfWidth, halfWidth);
            ny = edge.IsCrossing
                ? from.Y * JsMath.Max(0, 1 - inside / 0.48) + to.Y * JsMath.Max(0, 1 - (length - inside) / 0.48)
                : to.Y;
            bool changed = Math.Abs(along - rawAlong) > 1e-9 || Math.Abs(lateral - rawLateral) > 1e-9;
            nx = from.X + along * ux - lateral * uz;
            nz = from.Z + along * uz + lateral * ux;
            return changed;
        }

        /// <summary>Clearance from the walker's capsule axis at (x, y, z) to the nearest solid, with the way out of it.</summary>
        public double Clearance(double x, double y, double z, out double gx, out double gz)
        {
            gx = 0; gz = 0;
            if (solids == null) return double.PositiveInfinity;
            return solids.Clearance(x, z, y + Options.Bottom, y + Options.Top, Options.Radius + 1, out gx, out gz);
        }

        // ---- the player ----------------------------------------------------------------------------------------------------------

        /// <summary>Turns (radians) off straight away from the player that a shoved walker tries, in order, each to both sides.</summary>
        private static readonly double[] ShoveTurns = { 0, Math.PI / 6, Math.PI / 3, Math.PI / 2 };

        /// <summary>
        /// The player shoulders a walker standing in the way aside (a walker never steps into the player itself): straight away
        /// from the player, or, hemmed in that way (the kerb, the people beside it in a crossing's queue), to one side, the side
        /// out of the player's way first, as far round as square to the player; and if its neighbours leave no room at their
        /// personal gap, squeezing past them (<see cref="BodyOptions.Squeeze"/>: shoulders brush, bodies never meet). Before
        /// 0.3.8 only the first was tried, and a player walking into a queue at a crossing stood held until the lights changed.
        /// </summary>
        internal void Shove(CrowdActor a)
        {
            if (!PlayerActive || a.Fixture != null) return;
            double dx = a.X - PlayerX, dz = a.Z - PlayerZ, d = JsMath.Hypot(dx, dz), gap = PlayerGap;
            if (d >= gap) return;
            // Pressed by a walking player: pushed as far as the player comes on in a tick (at most 0.25 m), not only to its
            // gap, so it is not in the way again by the time it next moves.
            double pv = JsMath.Hypot(PlayerVX, PlayerVZ);
            if (pv > 0.3 && d > 1e-4 && Dt > 0)
            {
                double toward = (dx * PlayerVX + dz * PlayerVZ) / (d * pv);
                if (toward > 0) gap += Math.Min(0.25, toward * pv * Dt);
            }
            if (d < 1e-4) { dx = Math.Sin(a.Yaw); dz = Math.Cos(a.Yaw); d = 1; }
            double ux = dx / d, uz = dz / d, rx = a.X - PlayerX, rz = a.Z - PlayerZ;
            double c0 = Clearance(a.X, a.Y, a.Z, out _, out _);
            double squeeze = Math.Min(Options.Gap, Options.Squeeze);
            for (int pass = 0; pass < 2; pass++)
            {
                double personal = pass == 0 ? Options.Gap : squeeze;
                foreach (double turn in ShoveTurns)
                {
                    for (int side = 0; side < (turn > 0 ? 2 : 1); side++)
                    {
                        double c = Math.Cos(turn), s = Math.Sin(turn);
                        double vx = ux * c - uz * s, vz = ux * s + uz * c, wx = ux * c + uz * s, wz = -ux * s + uz * c;
                        // The side the player is not walking toward first.
                        bool swap = vx * PlayerVX + vz * PlayerVZ > wx * PlayerVX + wz * PlayerVZ;
                        if (side == 1 ^ swap) { vx = wx; vz = wz; }
                        // Along (vx, vz) to the player's gap: |r + v t| = gap.
                        double rv = rx * vx + rz * vz, t = -rv + Math.Sqrt(Math.Max(0, rv * rv - d * d + gap * gap));
                        double nx = a.X + vx * t, nz = a.Z + vz * t;
                        if (TryShove(a, nx, nz, d, c0, personal)) return;
                    }
                }
                if (Options.Squeeze >= Options.Gap) break;
            }
        }

        /// <summary>
        /// A walker in the walking player's path (<see cref="BodyOptions.YieldAhead"/>, <see cref="BodyOptions.YieldHorizon"/>)
        /// steps aside, square to the player's way, toward the side it already stands on (by its index when dead ahead), the
        /// other side when that is taken: on its strip, or onto walkable ground beside it, never closer to anyone than the
        /// squeeze gap, nor into a solid. Whether it stepped. <paramref name="dt"/>: the time since its last move.
        /// </summary>
        internal bool YieldToPlayer(CrowdActor a, double dt)
        {
            if (!PlayerActive || a.Fixture != null || dt <= 0 || Options.YieldSpeed <= 0) return false;
            double pv = JsMath.Hypot(PlayerVX, PlayerVZ);
            if (pv < 0.3) return false;
            double hx = PlayerVX / pv, hz = PlayerVZ / pv, sx = -hz, sz = hx;
            double rx = a.X - PlayerX, rz = a.Z - PlayerZ;
            double ahead = rx * hx + rz * hz, lateral = rx * sx + rz * sz, clear = PlayerGap + 0.1;
            if (ahead < 0 || ahead > Options.YieldAhead || Math.Abs(lateral) >= clear) return false;
            double closing = pv - (a.VelX * hx + a.VelZ * hz);
            if (closing < 0.2 || ahead / closing > Options.YieldHorizon) return false;
            double side = Math.Abs(lateral) > 0.03 ? Math.Sign(lateral) : (a.Index & 1) == 0 ? 1 : -1;
            double c0 = Clearance(a.X, a.Y, a.Z, out _, out _), most = Options.YieldSpeed * dt;
            for (int attempt = 0; attempt < 2; attempt++, side = -side)
            {
                double move = JsMath.Clamp(side * clear - lateral, -most, most);
                if (Math.Abs(move) < 1e-3) return false;
                if (StepAside(a, a.X + sx * move, a.Z + sz * move, c0) || StepAside(a, a.X + sx * move * 0.5, a.Z + sz * move * 0.5, c0)) return true;
            }
            return false;
        }

        /// <summary>Moves <paramref name="a"/> to (nx, nz) beside its way: on walkable ground there, else as far as its strip
        /// allows; never closer to anyone than the squeeze gap, nor to the player, nor into a solid. Whether it moved.</summary>
        private bool StepAside(CrowdActor a, double nx, double nz, double c0)
        {
            if (!Walkable(nx, a.Y, nz))
            {
                if (a.HasSpot || a.HasEntry || a.Edge == null) return false;
                double y = a.Y;
                ClampStrip(a.Edge, ref nx, ref y, ref nz);
            }
            if (WalkGraph.Flat(nx, nz, a.X, a.Z) < 1e-3) return false;
            if (Clearance(nx, a.Y, nz, out _, out _) < Math.Min(Options.Radius, c0) - 1e-6) return false;
            if (sim.Options.Obstacles != null && c0 >= Options.Radius && sim.Options.Obstacles.Blocked(a.X, a.Y + 0.65, a.Z, nx, a.Y + 0.65, nz)) return false;
            if (Violates(a.X, a.Z, nx, nz, PlayerX, PlayerZ, PlayerGap)) return false;
            double squeeze = Math.Min(Options.Gap, Options.Squeeze);
            spotQuery.Clear();
            sim.Neighbours.Query(nx, nz, Options.Gap + 0.05, spotQuery);
            foreach (var o in spotQuery)
                if (o != a && !o.Dead && Violates(a.X, a.Z, nx, nz, o.X, o.Z, squeeze)) return false;
            a.X = nx; a.Z = nz;
            if (Options.GroundAt != null) a.Y = Options.GroundAt(nx, a.Y, nz);
            if (a.HasSpot) { a.SpotX = nx; a.SpotZ = nz; }
            sim.Neighbours.Moved(a);
            return true;
        }

        /// <summary>
        /// After a tick: walker pairs within <paramref name="within"/> m of the observer (nearest first) closer than two capsule radii are parted to just over that, each moving half (the whole when
        /// the other cannot), where the move is legal (walkable, clear of solids and the player, no nearer anyone else). Every
        /// step is made legal as it is taken, so this finds nothing in a sound tick; it is the guarantee the capsule audit
        /// checks (a 3080 Ti run once had a wanderer and a crosser 0.43 m apart for 0.4 s). Returns the pairs parted.
        /// </summary>
        internal int Untangle(List<CrowdActor> walkers, double within)
        {
            int parted = 0;
            // Found under two radii (a squeeze past is exactly that, and legal); parted to a hair over.
            double min = Options.Radius * 2 - 1e-3, to = Options.Radius * 2 + 2e-3;
            for (int i = 0; i < walkers.Count; i++)
            {
                var a = walkers[i];
                if (a.Distance > within) break; // nearest first: the rest are further out
                if (a.Dead || a.Expired) continue;
                untangleQuery.Clear();
                sim.Neighbours.Query(a.X, a.Z, min, untangleQuery);
                foreach (var b in untangleQuery)
                {
                    if (b == a || b.Index <= a.Index || b.Dead || b.Expired) continue;
                    double ex = a.X - b.X, ez = a.Z - b.Z, d = JsMath.Hypot(ex, ez);
                    if (d >= min) continue;
                    double ux = d > 1e-6 ? ex / d : 1, uz = d > 1e-6 ? ez / d : 0, half = (to - d) * 0.5;
                    bool ma = a.Fixture == null && Part(a, a.X + ux * half, a.Z + uz * half, b);
                    bool mb = b.Fixture == null && Part(b, b.X - ux * half, b.Z - uz * half, a);
                    if (!ma && a.Fixture == null && !mb) ma = Part(a, a.X + ux * half * 2, a.Z + uz * half * 2, b);
                    if (!ma && !mb && b.Fixture == null) mb = Part(b, b.X - ux * half * 2, b.Z - uz * half * 2, a);
                    if (ma || mb) parted++;
                }
            }
            return parted;
        }

        private bool Part(CrowdActor a, double nx, double nz, CrowdActor from)
        {
            if (!Walkable(nx, a.Y, nz) && Walkable(a.X, a.Y, a.Z)) return false;
            double c0 = Clearance(a.X, a.Y, a.Z, out _, out _);
            if (Clearance(nx, a.Y, nz, out _, out _) < Math.Min(Options.Radius, c0) - 1e-6) return false;
            if (PlayerActive && Violates(a.X, a.Z, nx, nz, PlayerX, PlayerZ, PlayerGap)) return false;
            spotQuery.Clear();
            sim.Neighbours.Query(nx, nz, Options.Radius * 2 + 0.05, spotQuery);
            foreach (var o in spotQuery)
                if (o != a && o != from && !o.Dead && Violates(a.X, a.Z, nx, nz, o.X, o.Z, Options.Radius * 2)) return false;
            a.X = nx; a.Z = nz;
            if (Options.GroundAt != null) a.Y = Options.GroundAt(nx, a.Y, nz);
            if (a.HasSpot) { a.SpotX = nx; a.SpotZ = nz; }
            sim.Neighbours.Moved(a);
            return true;
        }

        private bool TryShove(CrowdActor a, double nx, double nz, double d, double c0, double personal)
        {
            if (!OnOwnStrip(a, ref nx, ref nz) || WalkGraph.Flat(nx, nz, PlayerX, PlayerZ) <= d + 1e-6) return false;
            if (Options.Standable != null && !Options.Standable(nx, a.Y, nz)) return false;
            if (Clearance(nx, a.Y, nz, out _, out _) < Math.Min(Options.Radius, c0) - 1e-6) return false;
            near.Clear();
            sim.Neighbours.Query(nx, nz, Options.Gap + 0.05, near);
            for (int i = 0; i < near.Count; i++)
                if (near[i] != a && !near[i].Dead && Violates(a.X, a.Z, nx, nz, near[i].X, near[i].Z, personal)) return false;
            a.X = nx; a.Z = nz;
            if (Options.GroundAt != null) a.Y = Options.GroundAt(nx, a.Y, nz);
            if (a.HasSpot) { a.SpotX = nx; a.SpotZ = nz; }
            sim.Neighbours.Moved(a);
            return true;
        }

        /// <summary>
        /// Moves a walker a hair (onto its strip) when that brings it no closer to anyone than the squeeze gap, nor to the player
        /// than the player's; false when it would.
        /// </summary>
        internal bool Nudge(CrowdActor a, double nx, double nz)
        {
            double g = Math.Min(Options.Gap, Options.Squeeze);
            spotQuery.Clear();
            sim.Neighbours.Query(nx, nz, Options.Gap + 0.05, spotQuery);
            foreach (var other in spotQuery)
                if (other != a && !other.Dead && Violates(a.X, a.Z, nx, nz, other.X, other.Z, g)) return false;
            if (PlayerActive && Violates(a.X, a.Z, nx, nz, PlayerX, PlayerZ, PlayerGap)) return false;
            a.X = nx; a.Z = nz;
            if (Options.GroundAt != null) a.Y = Options.GroundAt(nx, a.Y, nz);
            sim.Neighbours.Moved(a);
            return true;
        }

        /// <summary>
        /// The player's step (dx, dz) from (x, z) cut so that its body never runs into a walker's: it slides round them, and a step
        /// it cannot slide is not taken (the walkers it presses on are shouldered aside on their next step). A walker already that
        /// close (the step began inside) only stops the player coming closer.
        /// </summary>
        public void ClipPlayer(double x, double z, ref double dx, ref double dz)
        {
            double step = JsMath.Hypot(dx, dz);
            if (step < 1e-9) return;
            double need = Options.PlayerRadius + Options.Radius;
            spotQuery.Clear();
            sim.Neighbours.Query(x, z, need + step + 0.05, spotQuery);
            double nx = x + dx, nz = z + dz;
            for (int iter = 0; iter < 3; iter++)
            {
                bool moved = false;
                foreach (var w in spotQuery)
                {
                    if (w.Dead) continue;
                    double d1 = WalkGraph.Flat(nx, nz, w.X, w.Z), d0 = WalkGraph.Flat(x, z, w.X, w.Z);
                    if (d1 >= need || d0 < 1e-6) continue;
                    double ux = (x - w.X) / d0, uz = (z - w.Z) / d0, mx = nx - x, mz = nz - z, inward = -(mx * ux + mz * uz);
                    if (inward > 0) { mx += inward * ux; mz += inward * uz; }
                    nx = x + mx; nz = z + mz;
                    double ex = nx - w.X, ez = nz - w.Z, d = JsMath.Hypot(ex, ez), keep = Math.Min(need, d0);
                    if (d < keep && d > 1e-6) { nx = w.X + ex / d * keep; nz = w.Z + ez / d * keep; }
                    moved = true;
                }
                if (!moved) break;
            }
            foreach (var w in spotQuery)
                if (!w.Dead && Violates(x, z, nx, nz, w.X, w.Z, need)) { dx = 0; dz = 0; return; }
            double got = JsMath.Hypot(nx - x, nz - z);
            if (got > step) { nx = x + (nx - x) * step / got; nz = z + (nz - z) * step / got; }
            dx = nx - x; dz = nz - z;
        }

        /// <summary>
        /// Keeps a nudged walker (shouldered by the player, making way) on its walk strip, so it walks on from there without a
        /// jump; one in a spot or walking onto a line may stand anywhere standable. False when nothing of the nudge is left.
        /// </summary>
        private bool OnOwnStrip(CrowdActor a, ref double nx, ref double nz)
        {
            if (a.HasSpot || a.HasEntry || a.Edge == null) return true;
            double y = a.Y;
            ClampStrip(a.Edge, ref nx, ref y, ref nz);
            return WalkGraph.Flat(nx, nz, a.X, a.Z) > 1e-4;
        }

        // ---- standing spots ------------------------------------------------------------------------------------------------------

        /// <summary>A free spot to wait for <paramref name="crossing"/> in, beside its mouth: rows across the crossing's strip with
        /// the middle left for people coming off it.</summary>
        internal bool TakeWaitSpot(CrowdActor a, WalkLink crossing)
        {
            if (!waitSpots.TryGetValue(crossing, out var spots))
            {
                spots = new List<Spot>();
                WalkNode from = crossing.From;
                double ux = (crossing.To.X - from.X) / crossing.Length, uz = (crossing.To.Z - from.Z) / crossing.Length;
                double yaw = Math.Atan2(ux, uz);
                foreach (double along in Options.WaitRows)
                {
                    if (along > crossing.Length * 0.4) continue;
                    foreach (double lateral in Options.WaitLanes)
                    {
                        if (Math.Abs(lateral) > JsMath.Min(crossing.Width, Options.Portal + along) - 0.02) continue;
                        double x = from.X + along * ux - lateral * uz, z = from.Z + along * uz + lateral * ux;
                        if (!Clear(x, from.Y, z)) continue;
                        spots.Add(new Spot { X = x, Z = z, Yaw = yaw, Along = along, Lateral = lateral });
                    }
                }
                // Then a queue back along the lines that lead to the corner, either side of the line (its middle left to walk).
                foreach (var line in from.Links)
                {
                    if (line.IsCrossing) continue;
                    double lx = (line.To.X - from.X) / line.Length, lz = (line.To.Z - from.Z) / line.Length;
                    foreach (double along in new[] { 1.3, 1.9 })
                    {
                        if (along > line.Length - 0.3) continue;
                        foreach (double lateral in Options.WaitLanes)
                        {
                            if (Math.Abs(lateral) > JsMath.Min(line.Width, Options.Portal + along) - 0.02) continue;
                            double x = from.X + along * lx - lateral * lz, z = from.Z + along * lz + lateral * lx;
                            if (!Clear(x, from.Y, z)) continue;
                            spots.Add(new Spot { X = x, Z = z, Yaw = yaw, Along = along, Lateral = lateral, Line = line });
                        }
                    }
                }
                waitSpots[crossing] = spots;
            }
            // The crossing's mouth first, then the queue on the walker's own line, then the others.
            if (Take(a, spots, WaitSpot, null, false)) return true;
            var own = a.Edge?.Twin;
            if (own != null && Take(a, spots, WaitSpot, own, false)) return true;
            return Take(a, spots, WaitSpot, own, true);
        }

        /// <summary>A free spot beside the line near corner <paramref name="node"/> to stand at (a destination's phone call, a hail).</summary>
        internal bool TakeAsideSpot(CrowdActor a, WalkNode node)
        {
            if (!asideSpots.TryGetValue(node, out var spots))
            {
                spots = new List<Spot>();
                foreach (var link in node.Links)
                {
                    if (link.IsCrossing) continue;
                    double ux = (link.To.X - node.X) / link.Length, uz = (link.To.Z - node.Z) / link.Length;
                    foreach (double along in new[] { 1.0, 1.7 })
                    {
                        if (along > link.Length - 0.5) continue;
                        double lateralMax = JsMath.Min(link.Width, Options.Portal + along) - 0.1;
                        if (lateralMax < 0.75) continue;
                        foreach (double sign in new[] { 1.0, -1.0 })
                        {
                            double lateral = sign * JsMath.Min(lateralMax, 1.0);
                            double x = node.X + along * ux - lateral * uz, z = node.Z + along * uz + lateral * ux;
                            if (!Clear(x, node.Y, z)) continue;
                            // Face the line.
                            spots.Add(new Spot { X = x, Z = z, Yaw = Math.Atan2(lateral * uz, -lateral * ux), Along = along, Lateral = lateral });
                        }
                    }
                }
                asideSpots[node] = spots;
            }
            return Take(a, spots, AsideSpot, null, false);
        }

        /// <summary>Stand where the walker is (no spot was free: a queue behind the ones who have one).</summary>
        internal bool Queue(CrowdActor a, double yaw)
        {
            if (Options.Standable != null && !Options.Standable(a.X, a.Y, a.Z)) return false;
            a.HasSpot = true; a.SpotKind = QueueSpot; a.SpotX = a.X; a.SpotZ = a.Z; a.SpotYaw = yaw;
            return true;
        }

        private bool Clear(double x, double y, double z)
        {
            if (Options.Standable != null && !Options.Standable(x, y, z)) return false;
            return Clearance(x, y, z, out _, out _) >= Options.Radius + 0.05;
        }

        /// <summary>The first free spot of <paramref name="spots"/> on <paramref name="line"/> (or, with <paramref name="others"/>, on any line but it).</summary>
        private bool Take(CrowdActor a, List<Spot> spots, int kind, WalkLink line, bool others)
        {
            int count = spots.Count;
            if (count == 0) return false;
            int start = kind == AsideSpot ? a.Index % count : 0;
            for (int k = 0; k < count; k++)
            {
                var s = spots[(start + k) % count];
                if (kind == WaitSpot && (others ? s.Line == null || s.Line == line : s.Line != line)) continue;
                // Not round the player's feet: people do not gather at a stranger's elbow.
                if (PlayerActive && WalkGraph.Flat(s.X, s.Z, PlayerX, PlayerZ) < Options.PlayerSpace + 0.7) continue;
                spotQuery.Clear();
                sim.Neighbours.Query(s.X, s.Z, Options.Gap + 0.1, spotQuery);
                bool taken = false;
                foreach (var other in spotQuery)
                {
                    if (other == a || other.Dead) continue;
                    // Someone standing there, or someone who has it.
                    if (other.HasSpot && WalkGraph.Flat(other.SpotX, other.SpotZ, s.X, s.Z) < 0.3 || other.IntentSpeed < 0.2) { taken = true; break; }
                }
                if (!taken)
                {
                    // Someone walking to it from elsewhere also has it.
                    spotQuery.Clear();
                    sim.Neighbours.Query(s.X, s.Z, 4, spotQuery);
                    foreach (var other in spotQuery)
                        if (other != a && other.HasSpot && WalkGraph.Flat(other.SpotX, other.SpotZ, s.X, s.Z) < 0.3) { taken = true; break; }
                }
                if (taken) continue;
                a.HasSpot = true; a.SpotKind = kind; a.SpotX = s.X; a.SpotZ = s.Z; a.SpotYaw = s.Yaw;
                return true;
            }
            return false;
        }

        /// <summary>Walk to the spot (true while on the way); there, stand facing its way.</summary>
        internal bool GoToSpot(CrowdActor a, double dt, double pace)
        {
            if (!a.HasSpot) { Steering.Stand(a); return false; }
            double d = WalkGraph.Flat(a.X, a.Z, a.SpotX, a.SpotZ);
            // There, or held up a step short of it by the ones standing round it: stand where it is (no shuffling at a spot
            // someone's shoulder keeps it from).
            if (d < 0.05 || a.BodyBlocked > 0.4 && d < 0.45)
            {
                Steering.Stand(a);
                if (d >= 0.05) { a.SpotX = a.X; a.SpotZ = a.Z; }
                a.BodyBlocked = 0;
                a.Yaw = a.Face = a.SpotYaw;
                return false;
            }
            double speed = JsMath.Min(pace, 0.4 + d * 1.6);
            PushToward(a, a.SpotX, a.SpotZ, speed);
            double step = JsMath.Min(dt, d / JsMath.Max(0.01, a.IntentSpeed));
            double nx = a.X + a.VelX * step, ny = a.Y, nz = a.Z + a.VelZ * step;
            double wanted = WalkGraph.Flat(a.X, a.Z, nx, nz), got = 0;
            if (Constrain(a, null, ref nx, ref ny, ref nz)) { got = WalkGraph.Flat(a.X, a.Z, nx, nz); a.X = nx; a.Y = ny; a.Z = nz; }
            a.BodyBlocked = wanted > 1e-3 && got < wanted * 0.3 ? a.BodyBlocked + dt : 0;
            return true;
        }

        internal static void Leave(CrowdActor a)
        {
            a.HasSpot = false; a.SpotKind = 0;
        }

        // ---- the audit -----------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Capsule audit of <paramref name="walkers"/>: pairs closer than two <paramref name="radius"/> (overlap) or than
        /// <paramref name="brush"/>, walkers within the player's radius plus theirs, and capsules reaching into a solid.
        /// </summary>
        public static BodyAudit Audit(IReadOnlyList<CrowdActor> walkers, NeighbourGrid grid, IObstacleClearance solids, double radius, double brush,
            bool player, double px, double pz, double playerRadius, List<string> failures = null, int maxFailures = 20)
        {
            var audit = new BodyAudit { MinWalkerGap = double.PositiveInfinity, MinPlayerGap = double.PositiveInfinity, MinSolidClearance = double.PositiveInfinity };
            var around = new List<CrowdActor>(16);
            for (int i = 0; i < walkers.Count; i++)
            {
                var a = walkers[i];
                if (a.Expired || a.Dead) continue;
                audit.Walkers++;
                around.Clear();
                grid.Query(a.X, a.Z, brush, around);
                foreach (var b in around)
                {
                    if (b.Index <= a.Index || b.Expired || b.Dead) continue;
                    double d = WalkGraph.Flat(a.X, a.Z, b.X, b.Z);
                    audit.Pairs++;
                    audit.MinWalkerGap = Math.Min(audit.MinWalkerGap, d);
                    if (d < radius * 2)
                    {
                        audit.WalkerOverlaps++;
                        if (failures != null && failures.Count < maxFailures) failures.Add($"{a} and {b} {d:F2} m apart");
                    }
                    else if (d < brush) audit.WalkerBrushes++;
                }
                if (player)
                {
                    double d = WalkGraph.Flat(a.X, a.Z, px, pz);
                    audit.MinPlayerGap = Math.Min(audit.MinPlayerGap, d);
                    if (d < radius + playerRadius)
                    {
                        audit.PlayerOverlaps++;
                        if (failures != null && failures.Count < maxFailures) failures.Add($"{a} {d:F2} m from the player");
                    }
                }
                if (solids != null && a.Fixture == null)
                {
                    double c = solids.Clearance(a.X, a.Z, a.Y + 0.1, a.Y + 1.75, radius + 1, out _, out _);
                    audit.MinSolidClearance = Math.Min(audit.MinSolidClearance, c);
                    if (c < radius)
                    {
                        audit.SolidOverlaps++;
                        if (failures != null && failures.Count < maxFailures) failures.Add($"{a} capsule {c:F2} m from a solid");
                    }
                }
            }
            return audit;
        }
    }
}
