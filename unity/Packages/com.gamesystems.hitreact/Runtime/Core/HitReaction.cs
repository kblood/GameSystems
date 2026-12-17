using System;

namespace GameSystems.HitReact
{
    /// <summary>A person's physical state (the browser's hitreact PHYSICAL_STATES): standing, staggered (destabilized), down,
    /// getting up (recovering), dead (inert).</summary>
    public enum BodyState { Standing, Staggered, Down, Recovering, Dead }

    /// <summary>The tunables of <see cref="HitReaction"/> (OpenCity src/vendor/extensions/hitreact/config.js defaults).</summary>
    public sealed class HitReactConfig
    {
        /// <summary>A hit's impulse (N s) to a dimensionless kick (pistol 3.8 N s: 1.4).</summary>
        public double ImpulseScale = 0.37;
        /// <summary>Angular velocity (rad/s) a kick gives the hit chain, the share each joint up the chain keeps, the offset clamp
        /// (rad), and the springs' natural frequency (Hz) and damping ratio.</summary>
        public double ChainKick = 7, ChainFalloff = 0.55, ChainMaxAngle = 0.55, ChainFrequency = 2.6, ChainDamping = 0.42;
        /// <summary>Instability that staggers, that knocks down; hits inside the window that also knock down; decay a second;
        /// the shortest stagger (s).</summary>
        public double DestabilizedAt = 0.6, DownAt = 3.2, HitWindow = 3, Decay = 0.9, MinStagger = 0.3;
        public int DownHits = 7;
        /// <summary>Instability per kick by region (head, chest, arm, leg).</summary>
        public double HeadScale = 0.8, ChestScale = 1, ArmScale = 0.55, LegScale = 1.3;
        /// <summary>The fall (s), the time on the ground (s) and getting up (s) of a knock-down.</summary>
        public double FallSeconds = 0.7, DownSeconds = 1.8, RecoverSeconds = 0.9;

        public static readonly HitReactConfig Default = new HitReactConfig();

        public double RegionScale(Region r) => r switch
        {
            Region.Head => HeadScale,
            Region.Arm => ArmScale,
            Region.Leg => LegScale,
            _ => ChestScale,
        };
    }

    /// <summary>
    /// The browser's hit reaction state (src/vendor/extensions/hitreact/reaction.js) without the skeleton: each hit adds
    /// instability by region; past <see cref="HitReactConfig.DestabilizedAt"/> the person staggers, past
    /// <see cref="HitReactConfig.DownAt"/> (or after <see cref="HitReactConfig.DownHits"/> hits in the window) goes down, lies
    /// there, gets up; instability decays. <see cref="Kill"/> is terminal. The host lays the flinch (<see cref="Spring3"/>) and
    /// the fall over the animation; time is whatever clock the host steps it with.
    /// </summary>
    public sealed class HitReaction
    {
        readonly HitReactConfig cfg;
        readonly double[] hitTimes;
        int hitCount, hitNext;
        double clock;

        public HitReaction(HitReactConfig config = null)
        {
            cfg = config ?? HitReactConfig.Default;
            hitTimes = new double[Math.Max(1, cfg.DownHits)];
        }

        public HitReactConfig Config => cfg;
        public BodyState State { get; private set; } = BodyState.Standing;
        /// <summary>Seconds in the current state.</summary>
        public double StateTime { get; private set; }
        public double Instability { get; private set; }
        /// <summary>How long this knock-down keeps the person on the ground (s; set by <see cref="KnockDown"/>).</summary>
        public double DownFor { get; private set; }
        /// <summary>Knock-downs so far.</summary>
        public int Downs { get; private set; }
        /// <summary>The state changed at the last <see cref="Hit"/> or <see cref="Update"/>.</summary>
        public bool Changed { get; private set; }

        /// <summary>The kick of a hit: impulse x scale (dimensionless, the chain's angular kick is <see cref="HitReactConfig.ChainKick"/> x this).</summary>
        public double Kick(double impulse) => Math.Max(0, impulse) * cfg.ImpulseScale;

        /// <summary>A hit of <paramref name="impulse"/> N s at <paramref name="region"/>; returns the state after it.</summary>
        public BodyState Hit(Region region, double impulse)
        {
            Changed = false;
            if (State == BodyState.Dead) return State;
            Instability += Kick(impulse) * cfg.RegionScale(region);
            hitTimes[hitNext] = clock;
            hitNext = (hitNext + 1) % hitTimes.Length;
            hitCount = Math.Min(hitCount + 1, hitTimes.Length);
            int recent = 0;
            for (int i = 0; i < hitCount; i++) if (clock - hitTimes[i] <= cfg.HitWindow) recent++;
            if (State == BodyState.Down || State == BodyState.Recovering) return State;
            if (Instability >= cfg.DownAt || recent >= cfg.DownHits) KnockDown(cfg.DownSeconds);
            else if (Instability >= cfg.DestabilizedAt && State == BodyState.Standing) Set(BodyState.Staggered);
            else if (State == BodyState.Staggered) StateTime = 0; // a further hit keeps the stagger going
            return State;
        }

        /// <summary>Knocks the person down for <paramref name="seconds"/> on the ground (a car, a blast); nothing when dead.</summary>
        public void KnockDown(double seconds)
        {
            if (State == BodyState.Dead) return;
            DownFor = Math.Max(0, seconds);
            Downs++;
            Set(BodyState.Down);
        }

        /// <summary>Dead: terminal until <see cref="Reset"/>.</summary>
        public void Kill()
        {
            if (State != BodyState.Dead) Set(BodyState.Dead);
        }

        public void Reset()
        {
            State = BodyState.Standing;
            StateTime = Instability = DownFor = 0;
            hitCount = hitNext = Downs = 0;
            Changed = false;
        }

        /// <summary>Advances <paramref name="dt"/> seconds: decay, the stagger's end, the fall, the time down and getting up.</summary>
        public BodyState Update(double dt)
        {
            Changed = false;
            if (!(dt > 0)) return State;
            clock += dt;
            StateTime += dt;
            Instability = Math.Max(0, Instability - cfg.Decay * dt);
            switch (State)
            {
                case BodyState.Staggered:
                    if (StateTime >= cfg.MinStagger && Instability < cfg.DestabilizedAt) Set(BodyState.Standing);
                    break;
                case BodyState.Down:
                    if (StateTime >= cfg.FallSeconds + DownFor) Set(BodyState.Recovering);
                    break;
                case BodyState.Recovering:
                    if (StateTime >= cfg.RecoverSeconds) { Instability = 0; Set(BodyState.Standing); }
                    break;
            }
            return State;
        }

        /// <summary>The fall's progress 0..1 (Down only), getting up's 0..1 (Recovering only).</summary>
        public double Fall => State == BodyState.Down ? Math.Min(1, StateTime / Math.Max(1e-6, cfg.FallSeconds)) : State == BodyState.Recovering || State == BodyState.Standing ? 0 : 1;
        public double GetUp => State == BodyState.Recovering ? Math.Min(1, StateTime / Math.Max(1e-6, cfg.RecoverSeconds)) : 0;

        void Set(BodyState s)
        {
            State = s;
            StateTime = 0;
            Changed = true;
        }
    }

    /// <summary>
    /// A damped spring on a 3-vector (rotation offsets in radians, or a position): the browser's springStep, one implicit Euler
    /// step of x'' = -w^2 x - 2 z w x' (w = 2 pi f), unconditionally stable; the offset is clamped to a length.
    /// </summary>
    public sealed class Spring3
    {
        public double X, Y, Z, VX, VY, VZ;

        /// <summary>Adds angular (or linear) velocity.</summary>
        public void Kick(double vx, double vy, double vz) { VX += vx; VY += vy; VZ += vz; }

        public void Clear() { X = Y = Z = VX = VY = VZ = 0; }

        /// <summary>The offset's length.</summary>
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        /// <summary>At rest within <paramref name="eps"/> (offset and speed).</summary>
        public bool Resting(double eps = 1e-4) => Length < eps && Math.Sqrt(VX * VX + VY * VY + VZ * VZ) < eps * 10;

        public void Step(double dt, double frequency, double damping, double maxLength)
        {
            if (!(dt > 0)) return;
            double w = 2 * Math.PI * frequency, k = w * w, c = 2 * damping * w, den = 1 + dt * c + dt * dt * k;
            VX = (VX - dt * k * X) / den; X += dt * VX;
            VY = (VY - dt * k * Y) / den; Y += dt * VY;
            VZ = (VZ - dt * k * Z) / den; Z += dt * VZ;
            double l = Length;
            if (l > maxLength && l > 0)
            {
                double nx = X / l, ny = Y / l, nz = Z / l, outward = VX * nx + VY * ny + VZ * nz;
                X = nx * maxLength; Y = ny * maxLength; Z = nz * maxLength;
                if (outward > 0) { VX -= nx * outward; VY -= ny * outward; VZ -= nz * outward; }
            }
        }
    }
}
