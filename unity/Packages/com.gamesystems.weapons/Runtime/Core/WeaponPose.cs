using System;
using System.Collections.Generic;

namespace GameSystems.Weapons
{
    /// <summary>
    /// How a hand holds a socket (the browser's weapon-pose classes.js): F = wrist to middle knuckle, D = back of the hand, both
    /// in the weapon frame (+X right, +Y up, -Z muzzle) or, for body keys, the character frame (+X left, +Y up, +Z forward).
    /// The socket sits <see cref="Along"/> times the hand's length (wrist to middle knuckle) along F from the wrist and
    /// <see cref="Depth"/> metres toward the palm (-D): the wrist goes where that point lands on the socket.
    /// </summary>
    public sealed class HandFrame
    {
        public readonly WeaponPoint F, D;
        public readonly double Along, Depth;

        public HandFrame(WeaponPoint f, WeaponPoint d, double along, double depth)
        {
            F = PoseMath.Unit(f);
            D = PoseMath.Unit(d);
            Along = along;
            Depth = depth;
        }

        /// <summary>Right-hand firing grip on a pistol grip: knuckles forward-down across the grip, back of the hand right.</summary>
        public static readonly HandFrame Firing = new HandFrame(new WeaponPoint(0, -0.26, -0.97), new WeaponPoint(1, 0.05, 0), 0.78, 0.03);
        /// <summary>Firing hand on a long gun's pistol grip: the elbow is out to the side, so the hand comes in from the right.</summary>
        public static readonly HandFrame FiringLong = new HandFrame(new WeaponPoint(-0.3, -0.25, -0.92), new WeaponPoint(0.95, 0, -0.31), 0.78, 0.03);
        /// <summary>Support hand on a pistol: over the firing hand's fingers on the left side, thumb forward, canted down.</summary>
        public static readonly HandFrame PistolSupport = new HandFrame(new WeaponPoint(0.3, -0.45, -0.84), new WeaponPoint(-0.94, -0.2, -0.25), 0.66, 0.042);
        /// <summary>Support hand under a handguard or a pump: diagonally across the palm, fingers up the right side.</summary>
        public static readonly HandFrame Handguard = new HandFrame(new WeaponPoint(0.38, -0.17, -0.91), new WeaponPoint(-0.4, -0.92, 0), 0.82, 0.034);
        /// <summary>Support hand holding a magazine from below (reloads).</summary>
        public static readonly HandFrame MagHold = new HandFrame(new WeaponPoint(0, 0.9, -0.42), new WeaponPoint(-1, 0, 0.1), 0.55, 0.03);
        /// <summary>Support hand on a rifle magazine's left side, fingers round its front (reloads).</summary>
        public static readonly HandFrame MagStrip = new HandFrame(new WeaponPoint(0.25, -0.2, -0.95), new WeaponPoint(-1, 0, 0.1), 0.6, 0.032);
        /// <summary>Overhand on a pistol slide; a pinch on a charging handle.</summary>
        public static readonly HandFrame Slide = new HandFrame(new WeaponPoint(1, -0.35, 0), new WeaponPoint(0, 1, 0.2), 0.62, 0.035);
        public static readonly HandFrame Pinch = new HandFrame(new WeaponPoint(0.2, 0.2, -0.95), new WeaponPoint(-0.7, 0.7, 0), 0.92, 0.02);
        /// <summary>Reaching into a belt pouch (character frame).</summary>
        public static readonly HandFrame Pouch = new HandFrame(new WeaponPoint(0.1, -0.95, 0.25), new WeaponPoint(0.9, 0.05, 0.3), 0.62, 0.03);
    }

    /// <summary>Finger curls 0..1 (thumb, index, middle, ring, little). The trigger finger lies along the frame unless firing.</summary>
    public static class FingerCurls
    {
        public static readonly double[] Firing = { 0.5, 0.18, 0.92, 0.96, 0.96 };
        public static readonly double[] Trigger = { 0.5, 0.62, 0.92, 0.96, 0.96 };
        public static readonly double[] Support = { 0.3, 0.8, 0.86, 0.9, 0.92 };
        public static readonly double[] Handguard = { 0.55, 0.7, 0.76, 0.8, 0.84 };
        public static readonly double[] Hold = { 0.62, 0.9, 0.92, 0.94, 0.95 };
        public static readonly double[] Open = { 0.12, 0.1, 0.1, 0.12, 0.14 };
        public static readonly double[] Pinch = { 0.62, 0.58, 0.7, 0.86, 0.9 };
        public static readonly double[] Mag = { 0.55, 0.15, 0.82, 0.9, 0.92 };

        public static double[] Named(string name)
        {
            switch (name)
            {
                case "firing": return Firing;
                case "trigger": return Trigger;
                case "handguard": return Handguard;
                case "hold": return Hold;
                case "open": return Open;
                case "pinch": return Pinch;
                case "mag": return Mag;
                default: return Support;
            }
        }
    }

    public enum StancePlace { Grip, Stock, Sight, Hand }

    /// <summary>
    /// One stance (carry, run, hip, ads, reload space) of a pose class. Placement: Sight = the rear sight on the eye-target line
    /// <see cref="Eye"/> m ahead of the eye; Stock = the butt in the shoulder pocket, dropped <see cref="Drop"/> m; Grip = the
    /// grip at <see cref="At"/> (character frame offset from the upper chest); Hand = one-handed, the animated wrist stays and
    /// only the hand turns. Fixed orientations (not aimed): <see cref="Pitch"/> muzzle below the torso's horizon, <see cref="Yaw"/>
    /// muzzle left of its forward, <see cref="Roll"/> cant (top to the right), radians. Torso: <see cref="Twist"/> chest yaw
    /// (+ left) on top of the aim share, <see cref="Lean"/> forward pitch, Yaw/PitchShare = how much of the aim the spine takes,
    /// head pitch and roll, <see cref="Shrug"/> right clavicle lift, <see cref="Protract"/> both clavicles forward, <see cref="Look"/>
    /// the head's look at the target (0..1).
    /// </summary>
    public sealed class PoseStance
    {
        public StancePlace Place;
        public double Eye, Drop, Pitch, Yaw, Roll, Twist, Lean, YawShare, PitchShare, HeadPitch, HeadRoll, Shrug, Protract, Look;
        public WeaponPoint At = new WeaponPoint(0, 0.1, 0.35);
        public bool OneHand;
    }

    /// <summary>Visual recoil of one shot (the browser's recoil.js profile): rise (deg), back (m), body share, settle (s).</summary>
    public sealed class PoseRecoilProfile
    {
        public double Rise = 4, Back = 0.02, Body = 0.3, Settle = 0.22, Climb = 0.2, Recover = 0.35;
    }

    /// <summary>A holster or sling: <see cref="At"/> = where the weapon's holster socket sits from the bone (character frame),
    /// <see cref="Forward"/> the muzzle direction and <see cref="Up"/> the weapon's +Y, in the bone's rest frame.</summary>
    public sealed class PoseMount
    {
        public string Bone;
        public WeaponPoint At, Forward, Up;

        public static readonly PoseMount HipRight = new PoseMount { Bone = "hips", At = new WeaponPoint(-0.2, 0, 0), Forward = new WeaponPoint(0, -1, -0.12), Up = new WeaponPoint(0, 0.12, 1) };
        public static readonly PoseMount ThighRight = new PoseMount { Bone = "hips", At = new WeaponPoint(-0.19, -0.12, 0.03), Forward = new WeaponPoint(0, -1, -0.05), Up = new WeaponPoint(0, 0.05, 1) };
        public static readonly PoseMount Back = new PoseMount { Bone = "upperChest", At = new WeaponPoint(-0.06, 0.04, -0.15), Forward = new WeaponPoint(0.5, 0.85, -0.08), Up = new WeaponPoint(-0.85, 0.5, 0) };

        public static PoseMount Named(string holster) => holster == "back" ? Back : holster == "thigh-right" ? ThighRight : HipRight;
    }

    /// <summary>One reload key of the support hand: u = share of the reload, Space: support (its socket), weapon (weapon
    /// frame), mag (from the magazine well along its axis, At.Z along it), mechanism (likewise), hips (character frame from the
    /// hips); the hand frame there, the finger curl, and where the magazine is from this key on (weapon, hand, none).</summary>
    public sealed class ReloadKey
    {
        public double U;
        public string Space, Curl, Mag, Event;
        public WeaponPoint At;
        public HandFrame Hand;

        static ReloadKey K(double u, string space, WeaponPoint at, HandFrame hand, string curl, string mag, string ev = null)
            => new ReloadKey { U = u, Space = space, At = at, Hand = hand, Curl = curl, Mag = mag, Event = ev };

        static readonly WeaponPoint None = new WeaponPoint(0, 0, 0);

        public static readonly ReloadKey[] PistolFull =
        {
            K(0, "support", None, null, "support", "weapon"),
            K(0.1, "weapon", new WeaponPoint(-0.07, -0.06, 0.05), HandFrame.PistolSupport, "open", "none", "magOut"),
            K(0.34, "hips", new WeaponPoint(0.13, 0.05, 0.13), HandFrame.Pouch, "hold", "hand", "magGrab"),
            K(0.54, "mag", new WeaponPoint(0, 0, -0.07), HandFrame.MagHold, "mag", "hand"),
            K(0.64, "mag", None, HandFrame.MagHold, "mag", "weapon", "magIn"),
            K(0.84, "support", None, null, "support", "weapon"),
            K(1, "support", None, null, "support", "weapon"),
        };

        public static readonly ReloadKey[] RifleFull =
        {
            K(0, "support", None, null, "handguard", "weapon"),
            K(0.13, "mag", new WeaponPoint(-0.02, 0, -0.035), HandFrame.MagStrip, "hold", "weapon"),
            K(0.22, "mag", new WeaponPoint(-0.02, 0, -0.2), HandFrame.MagStrip, "hold", "hand", "magOut"),
            K(0.42, "hips", new WeaponPoint(0.13, 0.06, 0.12), HandFrame.Pouch, "hold", "hand", "magGrab"),
            K(0.6, "mag", new WeaponPoint(-0.02, 0, -0.09), HandFrame.MagStrip, "hold", "hand"),
            K(0.7, "mag", new WeaponPoint(-0.02, 0, -0.035), HandFrame.MagStrip, "hold", "weapon", "magIn"),
            K(0.88, "support", None, null, "handguard", "weapon"),
            K(1, "support", None, null, "handguard", "weapon"),
        };

        /// <summary>A tube fed one round at a time (a pump shotgun): the support hand from the pump to the loading port and back.</summary>
        public static readonly ReloadKey[] TubeRound =
        {
            K(0, "support", None, null, "handguard", "weapon"),
            K(0.3, "hips", new WeaponPoint(0.12, 0.08, 0.14), HandFrame.Pouch, "hold", "none"),
            K(0.62, "mechanism", new WeaponPoint(0, -0.03, 0), HandFrame.MagHold, "hold", "none"),
            K(0.85, "support", None, null, "handguard", "weapon"),
            K(1, "support", None, null, "handguard", "weapon"),
        };

        /// <summary>The key pair around <paramref name="u"/> and the eased blend between them.</summary>
        public static void Between(ReloadKey[] keys, double u, out ReloadKey from, out ReloadKey to, out double s)
        {
            int i = 0;
            while (i < keys.Length - 2 && keys[i + 1].U <= u) i++;
            from = keys[i];
            to = keys[i + 1];
            s = PoseMath.Smooth01((u - from.U) / Math.Max(1e-4, to.U - from.U));
        }
    }

    /// <summary>What the weapon pose does per quality tier: finger curls, the head's look, recoil into the body.</summary>
    public sealed class PoseTier
    {
        public string Name;
        public bool Fingers, Look, RecoilBody;

        public static readonly PoseTier High = new PoseTier { Name = "HIGH", Fingers = true, Look = true, RecoilBody = true };
        public static readonly PoseTier Medium = new PoseTier { Name = "MEDIUM", Fingers = true, Look = true, RecoilBody = true };
        public static readonly PoseTier Low = new PoseTier { Name = "LOW", Fingers = false, Look = true, RecoilBody = false };
        public static readonly PoseTier Minimal = new PoseTier { Name = "MINIMAL", Fingers = false, Look = false, RecoilBody = false };

        public static PoseTier For(string tier)
        {
            switch ((tier ?? "").ToUpperInvariant())
            {
                case "MINIMAL": return Minimal;
                case "LOW": return Low;
                case "MEDIUM": return Medium;
                default: return High;
            }
        }
    }

    /// <summary>
    /// A firearm pose class (the browser's weapon-pose CLASSES, firearms only): pistol and rifle; shotguns, carbines, SMGs and
    /// the rest of the long guns use the rifle's, revolvers the pistol's. Positions are for the neutral body (eye height 1.553 m)
    /// and scale with the rig; directions and offsets in the character frame (+X left, +Y up, +Z forward).
    /// </summary>
    public sealed class PoseClass
    {
        public const double NeutralEye = 1.553;

        public string Name;
        public int Hands;
        public bool Long;
        public HandFrame Primary, Support;
        public double[] SupportCurl;
        /// <summary>The shoulder pocket from the right shoulder joint (upper-chest frame).</summary>
        public WeaponPoint Pocket = new WeaponPoint(0.05, 0.012, 0.075);
        public PoseStance Hip, Ads, Carry, Run, ReloadSpace;
        /// <summary>Elbow directions in the torso frame (right, left).</summary>
        public WeaponPoint PoleRight, PoleLeft;
        public string Holster;
        public double Draw, Stow, MassKg;
        public PoseRecoilProfile Recoil;

        public static readonly PoseClass Pistol = new PoseClass
        {
            Name = "pistol", Hands = 2, Long = false, Primary = HandFrame.Firing, Support = HandFrame.PistolSupport, SupportCurl = FingerCurls.Support,
            Ads = new PoseStance { Place = StancePlace.Sight, Eye = 0.58, Lean = 0.1, YawShare = 0.85, PitchShare = 0.45, HeadPitch = 0.22, Shrug = 0.06, Protract = 0.16, Look = 1 },
            Hip = new PoseStance { Place = StancePlace.Grip, At = new WeaponPoint(-0.02, 0.18, 0.46), Lean = 0.06, YawShare = 0.85, PitchShare = 0.35, Shrug = 0.02, Protract = 0.12, Look = 1 },
            Carry = new PoseStance { Place = StancePlace.Grip, At = new WeaponPoint(-0.005, -0.2, 0.3), Pitch = 0.65, Yaw = 0.1, Lean = 0.03, Protract = 0.08 },
            Run = new PoseStance { Place = StancePlace.Hand, Pitch = 1.05, Yaw = 0.1, Roll = -0.25, Lean = 0.05, OneHand = true },
            ReloadSpace = new PoseStance { Place = StancePlace.Grip, At = new WeaponPoint(0, 0.16, 0.3), Pitch = -0.28, Yaw = 0.32, Roll = 0.4 },
            PoleRight = new WeaponPoint(-0.35, -0.9, -0.15), PoleLeft = new WeaponPoint(0.35, -0.9, -0.15),
            Holster = "hip-right", Draw = 0.48, Stow = 0.55, MassKg = 0.9,
            Recoil = new PoseRecoilProfile { Rise = 7.5, Back = 0.03, Body = 0.08, Settle = 0.2 },
        };

        public static readonly PoseClass Rifle = new PoseClass
        {
            Name = "rifle", Hands = 2, Long = true, Primary = HandFrame.FiringLong, Support = HandFrame.Handguard, SupportCurl = FingerCurls.Handguard,
            Pocket = new WeaponPoint(0.05, 0.012, 0.06),
            Ads = new PoseStance { Place = StancePlace.Stock, Drop = -0.03, Twist = -0.32, Lean = 0.12, YawShare = 0.9, PitchShare = 0.75, HeadPitch = 0.1, HeadRoll = 0.25, Shrug = 0.14, Protract = 0.06, Look = 1 },
            Hip = new PoseStance { Place = StancePlace.Stock, Drop = 0.06, Twist = -0.28, Lean = 0.09, YawShare = 0.9, PitchShare = 0.65, HeadPitch = 0.04, HeadRoll = 0.05, Shrug = 0.08, Protract = 0.04, Look = 1 },
            Carry = new PoseStance { Place = StancePlace.Stock, Drop = 0.09, Pitch = 0.5, Yaw = 0.6, Roll = 0.05, Twist = -0.22, Lean = 0.04, Shrug = 0.05, Protract = 0.03 },
            Run = new PoseStance { Place = StancePlace.Grip, At = new WeaponPoint(-0.06, 0.02, 0.26), Pitch = 0.72, Yaw = 0.95, Roll = 0.3, Twist = -0.06, Lean = 0.1, Protract = 0.04 },
            ReloadSpace = new PoseStance { Place = StancePlace.Stock, Drop = 0.1, Pitch = 0.22, Yaw = 0.3, Roll = 0.45 },
            PoleRight = new WeaponPoint(-0.55, -0.8, -0.2), PoleLeft = new WeaponPoint(0.2, -1, 0.05),
            Holster = "back", Draw = 0.66, Stow = 0.72, MassKg = 3.2,
            Recoil = new PoseRecoilProfile { Rise = 3.2, Back = 0.024, Body = 0.45, Settle = 0.26 },
        };

        static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pistol"] = "pistol", ["revolver"] = "pistol", ["rifle"] = "rifle", ["smg"] = "rifle", ["shotgun"] = "rifle",
            ["carbine"] = "rifle", ["assault-rifle"] = "rifle", ["battle-rifle"] = "rifle", ["marksman"] = "rifle",
            ["sniper"] = "rifle", ["lmg"] = "rifle",
        };

        /// <summary>The pose class of a catalog animClass or class (null: not a firearm class this table holds).</summary>
        public static PoseClass Of(string name) => name != null && Aliases.TryGetValue(name, out var c) ? (c == "rifle" ? Rifle : Pistol) : null;

        /// <summary>The pose class of a weapon: its animClass, else its class, else the pistol's.</summary>
        public static PoseClass For(WeaponInfo w) => Of(w?.AnimClass) ?? Of(w?.Class) ?? Pistol;

        /// <summary>The support hand's reload keys: a magazine change (pistol or rifle) or one round into a tube.</summary>
        public ReloadKey[] ReloadKeys(bool roundByRound) => roundByRound ? ReloadKey.TubeRound : Long ? ReloadKey.RifleFull : ReloadKey.PistolFull;
    }

    /// <summary>
    /// The sockets a pose holds a weapon by, read from the manifest anchors with the class fallbacks for the missing ones (the
    /// browser's weaponDescriptor). Weapon frame (+X right, +Y up, -Z muzzle). <see cref="Fallbacks"/> names what was made up.
    /// </summary>
    public sealed class PoseSockets
    {
        public WeaponPoint Grip, Muzzle, SightRear, SightFront, MagWell, Mechanism, Holster;
        public WeaponPoint? Support, Stock;
        public readonly List<string> Fallbacks = new List<string>();

        public static PoseSockets Of(WeaponInfo w, PoseClass c)
        {
            var s = new PoseSockets();
            WeaponPoint Get(string role, string name, Func<WeaponPoint> fallback)
            {
                if (w != null && w.TryAnchor(role, out var p)) return p;
                s.Fallbacks.Add(name);
                return fallback();
            }
            var g = s.Grip = Get("grip_primary", "grip", () => new WeaponPoint(0, -0.05, 0.015));
            var m = s.Muzzle = Get("muzzle", "muzzle", () => new WeaponPoint(0, g.Y + 0.1, g.Z - (c.Long ? 0.55 : 0.2)));
            double bore = m.Y;
            var rear = s.SightRear = Get("sight_rear", "sightRear", () => new WeaponPoint(0, bore + (c.Long ? 0.065 : 0.03), g.Z + (c.Long ? 0.03 : 0.02)));
            s.SightFront = Get("sight_front", "sightFront", () => new WeaponPoint(0, rear.Y, m.Z + 0.015));
            if (c.Long) s.Stock = Get("stock", "stock", () => new WeaponPoint(0, bore - 0.025, g.Z + 0.3));
            if (c.Hands > 1)
                s.Support = Get("grip_support", "support", () => c.Long ? new WeaponPoint(0, bore - 0.03, g.Z + (m.Z - g.Z) * 0.55) : new WeaponPoint(-0.028, g.Y - 0.004, g.Z - 0.004));
            s.MagWell = Get("magazine_well", "magWell", () => c.Long ? new WeaponPoint(0, g.Y + 0.03, g.Z - 0.11) : new WeaponPoint(0, g.Y - 0.05, g.Z + 0.005));
            s.Mechanism = Get("mechanism", "mechanism", () => c.Long ? new WeaponPoint(-0.04, bore + 0.01, g.Z - 0.06) : new WeaponPoint(0, bore + 0.012, g.Z + 0.01));
            s.Holster = Get("holster", "holster", () => new WeaponPoint(0, bore - 0.005, (g.Z + m.Z) / 2));
            return s;
        }
    }

    /// <summary>
    /// Visual recoil as damped springs in weapon space (the browser's recoil.js): a shot is a velocity impulse on muzzle rise,
    /// sideways jitter and rearward kick; each is an under-damped spring (damping 0.7) that peaks 40-60 ms after the shot and
    /// settles within the profile's settle time; each shot also leaves a slow climb that recovers over Recover seconds.
    /// Seeded, allocation-free. Pitch and Yaw in radians (yaw + = muzzle left), Back in metres, Body 0..1.
    /// </summary>
    public sealed class PoseRecoil
    {
        const double Zeta = 0.7, Sub = 1.0 / 240;
        static readonly double Zd = Math.Sqrt(1 - Zeta * Zeta);
        static readonly double Peak = Math.Exp(-Zeta / Zd * Math.Atan2(Zd, Zeta));

        readonly double rise, back, body, climb, recover, omega;
        readonly double[] x = new double[3], v = new double[3];
        uint seed;
        double drift;

        public double Pitch { get; private set; }
        public double Yaw { get; private set; }
        public double Back { get; private set; }
        public double Body { get; private set; }

        public PoseRecoil(PoseRecoilProfile p, uint seed = 1)
        {
            p = p ?? new PoseRecoilProfile();
            rise = p.Rise * Math.PI / 180;
            back = p.Back;
            body = p.Body;
            double settle = Math.Max(0.06, p.Settle);
            climb = rise * p.Climb;
            recover = Math.Max(0.05, p.Recover);
            omega = 4 / (Zeta * settle);
            this.seed = seed;
        }

        double Next()
        {
            // mulberry32
            seed += 0x6d2b79f5;
            uint t = seed;
            t = unchecked((t ^ (t >> 15)) * (t | 1));
            t ^= t + unchecked((t ^ (t >> 7)) * (t | 61));
            return (t ^ (t >> 14)) / 4294967296.0;
        }

        /// <summary>One shot (scale: a stronger load or a firmer grip).</summary>
        public void Kick(double scale = 1)
        {
            double s = scale * (0.9 + 0.2 * Next());
            v[0] += rise * omega / Peak * s;
            v[1] += rise * 0.28 * (Next() * 2 - 1) * omega / Peak * s;
            v[2] += back * omega / Peak * s;
            drift += climb * s;
        }

        public void Update(double dt)
        {
            if (!(dt > 0)) return;
            double left = Math.Min(dt, 0.25);
            while (left > 1e-9)
            {
                double h = Math.Min(Sub, left);
                left -= h;
                for (int i = 0; i < 3; i++)
                {
                    v[i] += (-omega * omega * x[i] - 2 * Zeta * omega * v[i]) * h;
                    x[i] += v[i] * h;
                }
            }
            drift *= Math.Exp(-Math.Min(dt, 0.25) / recover);
            Pitch = x[0] + drift;
            Yaw = x[1];
            Back = x[2];
            Body = body * Math.Max(0, back > 0 ? x[2] / back : 0);
        }

        public void Reset()
        {
            Array.Clear(x, 0, 3);
            Array.Clear(v, 0, 3);
            drift = Pitch = Yaw = Back = Body = 0;
        }
    }

    /// <summary>Small helpers of the weapon pose.</summary>
    public static class PoseMath
    {
        public static WeaponPoint Unit(WeaponPoint p)
        {
            double l = Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
            return l > 1e-12 ? new WeaponPoint(p.X / l, p.Y / l, p.Z / l) : p;
        }

        public static double Smooth01(double t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return t * t * (3 - 2 * t);
        }

        /// <summary>A critically damped follow of <paramref name="target"/> (exact for a constant target); x and v are the state.</summary>
        public static double Follow(ref double x, ref double v, double target, double omega, double dt)
        {
            double x0 = x - target, e = Math.Exp(-omega * dt), j = (v + omega * x0) * dt;
            x = target + (x0 + j) * e;
            v = (v - omega * j) * e;
            return x;
        }
    }
}
