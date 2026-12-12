using System;

namespace GameSystems.Crowd
{
    /// <summary>
    /// Body spacing where the walkers are drawn. The crowd simulation keeps its walkers' capsules apart (<see cref="Bodies"/>), but a near
    /// rig is drawn where its own feet carried it (<see cref="GaitFollower"/>), up to <see cref="GaitFollower.MaxError"/> from
    /// the simulation's position, so two near rigs (or a rig and the player) could still meet. Each frame the game puts the
    /// drawn walkers in here (the near rigs movable, the figures round them fixed), and <see cref="Separate"/> pushes the
    /// movable ones apart until no two capsules overlap and none overlaps the player's: the rendered roots never interpenetrate.
    /// The planted feet stay on their pins (foot IK); a push only bends the legs a little, and the next stance plants where the
    /// body was pushed to. <see cref="ClipPlayer"/> cuts the player's step against the same drawn positions (it slides round
    /// them). With <see cref="Solids"/> a movable walker is also pushed out of the solids (a pole, a bin, a wall: the capsule
    /// from <see cref="Bottom"/> to <see cref="Top"/> above its feet). Positions in any flat frame (x, z in metres); the
    /// solids' frame when there are solids.
    /// </summary>
    public sealed class DrawnSpacing
    {
        /// <summary>The capsule radius of a walker and of the player (m), and the extra gap a push leaves.</summary>
        public double Radius = 0.25, PlayerRadius = 0.34, Margin = 0.01;
        public int Iterations = 10;
        /// <summary>Solids the movable walkers are kept out of (null: none), and the capsule's height range above the feet.</summary>
        public IObstacleClearance Solids;
        public double Bottom = 0.1, Top = 1.75;
        /// <summary>
        /// Ground a movable walker may not be drawn on (a carriageway), or null. A walker the simulation has there itself (its
        /// home, from <see cref="Add"/>: on a crossing) is left alone; one pushed or led onto it (a near rig a little off its
        /// simulated place, shouldered aside by the player or round a pole by the kerb) is moved back toward its home until it is
        /// off it. <see cref="HomeOff"/> tests the home (null: <see cref="Off"/>), so the drawn test may keep a body's width
        /// from the kerb while the simulation's own test is its centre.
        /// </summary>
        public Func<double, double, bool> Off, HomeOff;

        public double[] X = new double[64], Z = new double[64], Y = new double[64], DX = new double[64], DZ = new double[64];
        public double[] HX = new double[64], HZ = new double[64];
        /// <summary>This frame's steer of each walker from <see cref="Steer"/> (m), for <see cref="Carry"/>.</summary>
        public double[] SX = new double[64], SZ = new double[64];
        public bool[] Fixed = new bool[64], HasHome = new bool[64];
        /// <summary>Walkers their simulation has standing (<see cref="Add"/>): they take no steer and keep their offset (see
        /// <see cref="Carry"/>), and a walker passing one takes the pair's whole steer.</summary>
        public bool[] Still = new bool[64];
        public int Count;
        /// <summary>Walkers moved back off <see cref="Off"/> this frame and in all.</summary>
        public int FrameKeptOff;
        public long KeptOff;

        /// <summary>Pushes this frame and in all, the total and largest push (m).</summary>
        public int FramePushes;
        public long Pushes;
        public double PushSum, PushMax;

        public void Clear() => Count = 0;

        /// <summary>Adds a drawn walker (its feet at height <paramref name="y"/>); its index. A fixed one is never pushed (a
        /// figure, a walker without a rig).</summary>
        public int Add(double x, double z, bool isFixed, double y = 0) => Add(x, z, isFixed, y, double.NaN, double.NaN);

        /// <summary>Adds a drawn walker whose simulated place is (<paramref name="homeX"/>, <paramref name="homeZ"/>) (NaN: none),
        /// for <see cref="Off"/>; <paramref name="still"/>: its simulation has it standing (<see cref="Still"/>).</summary>
        public int Add(double x, double z, bool isFixed, double y, double homeX, double homeZ, bool still = false)
        {
            if (Count == X.Length)
            {
                int n = X.Length * 2;
                Array.Resize(ref X, n); Array.Resize(ref Z, n); Array.Resize(ref Y, n); Array.Resize(ref DX, n); Array.Resize(ref DZ, n);
                Array.Resize(ref HX, n); Array.Resize(ref HZ, n); Array.Resize(ref Fixed, n); Array.Resize(ref HasHome, n);
                Array.Resize(ref SX, n); Array.Resize(ref SZ, n); Array.Resize(ref Still, n);
            }
            X[Count] = x; Z[Count] = z; Y[Count] = y; DX[Count] = DZ[Count] = SX[Count] = SZ[Count] = 0; Fixed[Count] = isFixed;
            HasHome[Count] = !double.IsNaN(homeX) && !double.IsNaN(homeZ);
            HX[Count] = homeX; HZ[Count] = homeZ; Still[Count] = still;
            return Count++;
        }

        /// <summary>
        /// Soft spacing ahead of the hard one. <see cref="Separate"/> parts two capsules that meet by moving the drawn roots, and
        /// a root moved under a planted foot slides that foot before IK puts it back. Walkers that come within
        /// <see cref="SteerReach"/> of touching (each other, a figure, the player) instead aim a little apart: <see cref="Steer"/>
        /// gives each a steer of <see cref="SteerGain"/> times how far inside that reach it is, per second, and the game keeps it
        /// with <see cref="Carry"/> as an offset of the target its feet walk to. They walk round each other, and the hard push is
        /// left for the few that still meet. Off by default (reach 0).
        /// </summary>
        public double SteerReach, SteerGain = 16, SteerHold = 0.8, SteerMax = 0.4;

        /// <summary>
        /// The share (0 to 1) of this frame's hard push (<see cref="DX"/>/<see cref="DZ"/>) that <see cref="Carry"/> adds to the
        /// walker's offset: its feet then walk the line it was pushed onto, rather than walking back into the pole, the kerb or
        /// the walker it was pushed off (pushed again the next frame, a planted foot sliding each time), and a standing walker
        /// stays where it was pushed rather than settling back. Off by default (0).
        /// </summary>
        public double PushCarry;

        /// <summary>Fills <see cref="SX"/>/<see cref="SZ"/> with this frame's steer of each movable walker (see
        /// <see cref="SteerReach"/>) over <paramref name="dt"/> seconds, from where they are drawn before <see cref="Separate"/>.</summary>
        public void Steer(double dt, bool player, double px, double pz)
        {
            Array.Clear(SX, 0, Count);
            Array.Clear(SZ, 0, Count);
            if (SteerReach <= 0 || dt <= 0) return;
            double need = 2 * Radius + Margin + SteerReach, needP = Radius + PlayerRadius + Margin + SteerReach, k0 = SteerGain * dt;
            for (int i = 0; i < Count; i++)
            {
                bool fi = Fixed[i] || Still[i];
                for (int j = i + 1; j < Count; j++)
                {
                    bool fj = Fixed[j] || Still[j];
                    if (fi && fj) continue;
                    double ex = X[j] - X[i], ez = Z[j] - Z[i], d2 = ex * ex + ez * ez;
                    if (d2 >= need * need || d2 < 1e-12) continue;
                    double d = Math.Sqrt(d2), k = k0 * (need - d) / d;
                    double wi = fi ? 0 : fj ? 1 : 0.5, wj = 1 - wi;
                    SX[i] -= ex * k * wi; SZ[i] -= ez * k * wi;
                    SX[j] += ex * k * wj; SZ[j] += ez * k * wj;
                }
                if (!player || fi) continue;
                double qx = X[i] - px, qz = Z[i] - pz, q2 = qx * qx + qz * qz;
                if (q2 >= needP * needP || q2 < 1e-12) continue;
                double q = Math.Sqrt(q2), kp = k0 * (needP - q) / q;
                SX[i] += qx * kp; SZ[i] += qz * kp;
            }
        }

        /// <summary>
        /// Walker <paramref name="i"/>'s steering offset (<paramref name="ox"/>, <paramref name="oz"/>), kept by the game from
        /// frame to frame: it fades with time constant <see cref="SteerHold"/> (s), takes this frame's <see cref="Steer"/>, and
        /// stays within <see cref="SteerMax"/>. An offset that would aim a walker with a home onto <see cref="Off"/> ground (its
        /// home off it) is halved instead, so the steer never leads a walker onto the carriageway to be put back. A
        /// <see cref="Still"/> walker keeps its offset: it stands where it stopped rather than stepping back to its place (and
        /// fading as it walks on). With <see cref="PushCarry"/> the frame's hard push is added first.
        /// </summary>
        public void Carry(int i, ref double ox, ref double oz, double dt)
        {
            if (PushCarry > 0 && (DX[i] != 0 || DZ[i] != 0))
            {
                // The push leads the offset (a standing walker's too); the road rule below still holds for the steer.
                ox += DX[i] * PushCarry; oz += DZ[i] * PushCarry;
                double c = Math.Sqrt(ox * ox + oz * oz);
                if (c > SteerMax) { ox *= SteerMax / c; oz *= SteerMax / c; }
            }
            if (Still[i]) return;
            double fade = SteerHold > 0 ? Math.Exp(-dt / SteerHold) : 0;
            double nx = ox * fade + SX[i], nz = oz * fade + SZ[i], m = Math.Sqrt(nx * nx + nz * nz);
            if (m > SteerMax) { nx *= SteerMax / m; nz *= SteerMax / m; }
            if (Off != null && HasHome[i] && Off(HX[i] + nx, HZ[i] + nz) && !(HomeOff ?? Off)(HX[i], HZ[i])) { nx = ox * 0.5; nz = oz * 0.5; }
            ox = nx; oz = nz;
        }

        /// <summary>
        /// Pushes the movable walkers apart (each pair by half the overlap, a movable one off a fixed one and off the player by
        /// all of it) until every pair is at least two radii plus the margin apart. Each pass parts the pairs first and then
        /// the player and the solids, so those two win where the rules disagree. <see cref="DX"/>/<see cref="DZ"/> say how far
        /// each moved.
        /// </summary>
        public void Separate(bool player, double px, double pz)
        {
            double need = 2 * Radius + Margin, need2 = need * need, needP = Radius + PlayerRadius + Margin;
            FramePushes = FrameKeptOff = 0;
            var keptOff = Off != null ? new bool[Count] : null;
            for (int iter = 0; iter < Iterations; iter++)
            {
                bool moved = false;
                for (int i = 0; i < Count; i++)
                {
                    bool fi = Fixed[i];
                    for (int j = i + 1; j < Count; j++)
                    {
                        if (fi && Fixed[j]) continue;
                        double ex = X[j] - X[i], ez = Z[j] - Z[i], d2 = ex * ex + ez * ez;
                        if (d2 >= need2) continue;
                        double d = Math.Sqrt(d2);
                        double ux = d < 1e-6 ? 1 : ex / d, uz = d < 1e-6 ? 0 : ez / d, gap = need - d; // on top of each other: apart along x
                        double wi = fi ? 0 : Fixed[j] ? 1 : 0.5, wj = 1 - wi;
                        Move(i, -ux * gap * wi, -uz * gap * wi);
                        Move(j, ux * gap * wj, uz * gap * wj);
                        moved = true;
                    }
                }
                if (player && OffPlayer(px, pz, needP)) moved = true;
                // Off the carriageway before the solids: back toward the simulation's place, which is off it and clear of them.
                if (Off != null)
                    for (int i = 0; i < Count; i++)
                        if (!Fixed[i] && HasHome[i] && KeepOff(i)) { keptOff[i] = true; moved = true; }
                // Out of the solids last, so a push never leaves a capsule in a pole (a walker pressed between the two keeps the
                // solid's side: the next pass parts the pair again along it).
                if (Solids != null)
                    for (int i = 0; i < Count; i++)
                    {
                        if (Fixed[i]) continue;
                        double need1 = Radius + Margin;
                        double c = Solids.Clearance(X[i], Z[i], Y[i] + Bottom, Y[i] + Top, need1 + 0.05, out double gx, out double gz);
                        if (c >= need1 || gx == 0 && gz == 0) continue;
                        Move(i, gx * (need1 - c), gz * (need1 - c));
                        moved = true;
                    }
                if (!moved) break;
            }
            // A last word for the ground (a pass that ran out of iterations may have left a walker on it), and then for the
            // player: a walker pressed between the player and the kerb stands a little on the road rather than in the player.
            if (Off != null)
                for (int i = 0; i < Count; i++)
                    if (!Fixed[i] && HasHome[i] && KeepOff(i)) keptOff[i] = true;
            if (player && Off != null) OffPlayer(px, pz, needP);
            if (keptOff != null)
                foreach (bool k in keptOff)
                    if (k) { FrameKeptOff++; KeptOff++; }
            for (int i = 0; i < Count; i++)
            {
                double m = Math.Sqrt(DX[i] * DX[i] + DZ[i] * DZ[i]);
                if (m < 1e-9) continue;
                FramePushes++;
                Pushes++;
                PushSum += m;
                PushMax = Math.Max(PushMax, m);
            }
        }

        /// <summary>Pushes every movable walker out of the player's capsule; whether any moved.</summary>
        private bool OffPlayer(double px, double pz, double needP)
        {
            bool moved = false;
            for (int i = 0; i < Count; i++)
            {
                if (Fixed[i]) continue;
                double ex = X[i] - px, ez = Z[i] - pz, d2 = ex * ex + ez * ez;
                if (d2 >= needP * needP) continue;
                double d = Math.Sqrt(d2), gap = needP - d;
                if (d < 1e-6) Move(i, gap, 0);
                else Move(i, ex / d * gap, ez / d * gap);
                moved = true;
            }
            return moved;
        }

        /// <summary>Walker <paramref name="i"/> on <see cref="Off"/> ground its home is not on: moved toward the home to the first
        /// point off it (by halving, to 1 cm), or to the home. Whether it moved.</summary>
        private bool KeepOff(int i)
        {
            if (!Off(X[i], Z[i])) return false;
            double hx = HX[i], hz = HZ[i];
            if ((HomeOff ?? Off)(hx, hz)) return false; // the simulation has it there (a crossing)
            double ex = hx - X[i], ez = hz - Z[i], len = Math.Sqrt(ex * ex + ez * ez);
            double t = 1;
            if (!Off(hx, hz) && len > 0.01)
            {
                double lo = 0, hi = 1; // Off at lo, not at hi
                while ((hi - lo) * len > 0.01)
                {
                    double mid = (lo + hi) * 0.5;
                    if (Off(X[i] + ex * mid, Z[i] + ez * mid)) lo = mid; else hi = mid;
                }
                t = hi;
            }
            Move(i, ex * t, ez * t);
            return true;
        }

        private void Move(int i, double dx, double dz)
        {
            if (dx == 0 && dz == 0) return;
            X[i] += dx; Z[i] += dz; DX[i] += dx; DZ[i] += dz;
        }

        /// <summary>
        /// The player's step (<paramref name="dx"/>, <paramref name="dz"/>) from (<paramref name="x"/>, <paramref name="z"/>) cut
        /// so its capsule never runs into a drawn walker's: it slides round them (as the crowd's Bodies.ClipPlayer does against
        /// the simulation's walkers), and a step it cannot slide is not taken. A walker already that close only stops the
        /// player coming closer. <paramref name="extra"/>: how far a walker may move before the next frame's check (m).
        /// </summary>
        public void ClipPlayer(double x, double z, ref double dx, ref double dz, double extra = 0.02)
        {
            double step = Math.Sqrt(dx * dx + dz * dz);
            if (step < 1e-9 || Count == 0) return;
            double need = PlayerRadius + Radius + extra, reach = need + step + 0.05;
            double nx = x + dx, nz = z + dz;
            for (int iter = 0; iter < 3; iter++)
            {
                bool moved = false;
                for (int k = 0; k < Count; k++)
                {
                    double wx = X[k], wz = Z[k];
                    if (Math.Abs(wx - x) > reach || Math.Abs(wz - z) > reach) continue;
                    double d1 = Flat(nx, nz, wx, wz), d0 = Flat(x, z, wx, wz);
                    if (d1 >= need || d0 < 1e-6) continue;
                    double ux = (x - wx) / d0, uz = (z - wz) / d0, mx = nx - x, mz = nz - z, inward = -(mx * ux + mz * uz);
                    if (inward > 0) { mx += inward * ux; mz += inward * uz; }
                    nx = x + mx; nz = z + mz;
                    double ex = nx - wx, ez = nz - wz, d = Math.Sqrt(ex * ex + ez * ez), keep = Math.Min(need, d0);
                    if (d < keep && d > 1e-6) { nx = wx + ex / d * keep; nz = wz + ez / d * keep; }
                    moved = true;
                }
                if (!moved) break;
            }
            for (int k = 0; k < Count; k++)
            {
                double d1 = Flat(nx, nz, X[k], Z[k]);
                if (d1 < need - 1e-6 && d1 < Flat(x, z, X[k], Z[k]) - 1e-6) { dx = 0; dz = 0; return; }
            }
            double got = Flat(nx, nz, x, z);
            if (got > step) { nx = x + (nx - x) * step / got; nz = z + (nz - z) * step / got; }
            dx = nx - x; dz = nz - z;
        }

        /// <summary>
        /// The capsule audit of the drawn walkers: pairs closer than two <paramref name="radius"/> (overlaps) and closer than
        /// <paramref name="brush"/>, walkers within <paramref name="radius"/> plus the player's radius of the player, and the
        /// smallest gaps. Only pairs with a movable (rig) walker in them count when <paramref name="rigsOnly"/>.
        /// </summary>
        public void Audit(double radius, double brush, bool player, double px, double pz, bool rigsOnly,
            ref int overlaps, ref int brushes, ref int playerOverlaps, ref double minGap, ref double minPlayerGap)
        {
            double o2 = 4 * radius * radius, b2 = brush * brush, p = radius + PlayerRadius;
            for (int i = 0; i < Count; i++)
            {
                for (int j = i + 1; j < Count; j++)
                {
                    if (rigsOnly && Fixed[i] && Fixed[j]) continue;
                    double ex = X[j] - X[i], ez = Z[j] - Z[i], d2 = ex * ex + ez * ez;
                    if (d2 >= b2) continue;
                    double d = Math.Sqrt(d2);
                    minGap = Math.Min(minGap, d);
                    if (d2 < o2) overlaps++; else brushes++;
                }
                if (player && !(rigsOnly && Fixed[i]))
                {
                    double d = Flat(X[i], Z[i], px, pz);
                    minPlayerGap = Math.Min(minPlayerGap, d);
                    if (d < p) playerOverlaps++;
                }
            }
        }

        private static double Flat(double ax, double az, double bx, double bz)
        {
            double ex = ax - bx, ez = az - bz;
            return Math.Sqrt(ex * ex + ez * ez);
        }
    }
}
