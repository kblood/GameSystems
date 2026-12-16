using System;
using System.Collections.Generic;

namespace GameSystems.Weapons
{
    /// <summary>
    /// How a firearm shoots: the manifest's firearm block (extensions/weapons catalog numbers, the browser build's arsenal.js
    /// combatProfile). Seconds, metres and radians.
    /// </summary>
    public sealed class FirearmStats
    {
        public string Ammo, Feed, Action, DefaultMode;
        public string[] Modes = { "semi" };
        public int Capacity, Pellets = 1, Burst = 3;
        public double Interval, Reload, Damage, Range, Falloff, Impulse, VehicleDamage, TireDamage;
        /// <summary>A tube or cylinder loaded one round at a time (<see cref="Reload"/> per round; may fire mid-reload).</summary>
        public bool ReloadPerRound;
        /// <summary>Spread cone half-angles: from the hip, aimed, the bloom per unit of recoil heat, the cap.</summary>
        public double SpreadHip, SpreadAim, SpreadPerShot, SpreadMax;
        /// <summary>Recoil per shot (vertical, horizontal; radians), recovery (radians per second), camera kick.</summary>
        public double RecoilVertical, RecoilHorizontal, RecoilRecovery, Kick;
        /// <summary>Muzzle flash seconds and relative light energy.</summary>
        public double FlashDuration, FlashEnergy;
        /// <summary>The reserve's cap (the browser's reserveMax: five magazines).</summary>
        public int ReserveMax => Capacity * 5;

        internal static FirearmStats Read(Dictionary<string, object> f, int capacity, double interval)
        {
            var s = new FirearmStats
            {
                Ammo = WeaponManifest.Str(f, "ammo"), Feed = WeaponManifest.Str(f, "feed"), Action = WeaponManifest.Str(f, "action"),
                Capacity = capacity, Interval = interval,
                Reload = WeaponManifest.Num(f, "reload", 1.5),
                Damage = WeaponManifest.Num(f, "damage", 0),
                Pellets = Math.Max(1, (int)WeaponManifest.Num(f, "pellets", 1)),
                Range = WeaponManifest.Num(f, "range", 60),
                Falloff = WeaponManifest.Num(f, "falloff", 1),
                Impulse = WeaponManifest.Num(f, "impulse", 0),
                VehicleDamage = WeaponManifest.Num(f, "vehicleDamage", 0),
                TireDamage = WeaponManifest.Num(f, "tireDamage", 0),
                Burst = Math.Max(1, (int)WeaponManifest.Num(f, "burst", 3)),
            };
            if (WeaponManifest.Opt(f, "modes") is List<object> modes && modes.Count > 0)
            {
                var list = new List<string>();
                foreach (object m in modes) if (m is string ms) list.Add(ms);
                if (list.Count > 0) s.Modes = list.ToArray();
            }
            s.DefaultMode = WeaponManifest.Str(f, "defaultMode");
            if (s.DefaultMode == null || Array.IndexOf(s.Modes, s.DefaultMode) < 0) s.DefaultMode = s.Modes[0];
            // older manifests lack reloadPerRound: a tube is loaded round by round
            s.ReloadPerRound = WeaponManifest.Opt(f, "reloadPerRound") is bool per ? per : s.Feed == "tube";
            if (WeaponManifest.Opt(f, "spread") is Dictionary<string, object> sp)
            {
                s.SpreadHip = WeaponManifest.Num(sp, "hip", 0);
                s.SpreadAim = Math.Min(WeaponManifest.Num(sp, "aim", 0), s.SpreadHip);
                s.SpreadPerShot = WeaponManifest.Num(sp, "perShot", 0);
                s.SpreadMax = WeaponManifest.Num(sp, "max", Math.Max(s.SpreadHip, 0.03));
            }
            if (WeaponManifest.Opt(f, "recoil") is Dictionary<string, object> r)
            {
                s.RecoilVertical = WeaponManifest.Num(r, "vertical", 0);
                s.RecoilHorizontal = WeaponManifest.Num(r, "horizontal", 0);
                s.RecoilRecovery = WeaponManifest.Num(r, "recovery", 0.3);
                s.Kick = WeaponManifest.Num(r, "kick", 0);
            }
            if (WeaponManifest.Opt(f, "flash") is Dictionary<string, object> fl)
            {
                s.FlashDuration = WeaponManifest.Num(fl, "duration", 0.04);
                s.FlashEnergy = WeaponManifest.Num(fl, "energy", 2.5);
            }
            return s;
        }

        /// <summary>
        /// Damage at <paramref name="distance"/> metres: full to <see cref="Falloff"/> of the range, then down linearly to a third at
        /// the range, none beyond it.
        /// </summary>
        public double DamageAt(double distance)
        {
            if (distance > Range) return 0;
            double start = Range * Math.Max(0, Math.Min(1, Falloff));
            if (distance <= start || Range <= start) return Damage;
            return Damage * (1 - (2.0 / 3.0) * (distance - start) / (Range - start));
        }
    }

    /// <summary>What a trigger pull did.</summary>
    public enum TriggerResult { None, Shot, Empty }

    /// <summary>
    /// Ammunition and trigger state of one firearm (a port of GameSystems extensions/weapons/state.js): magazine and reserve,
    /// semi, burst and automatic fire, whole-magazine or round-by-round reloads. Time is passed in (seconds, the game clock),
    /// so it is deterministic; ammunition only moves between the magazine and the reserve.
    /// </summary>
    public sealed class FirearmState
    {
        readonly FirearmStats stats;
        double readyAt = double.NegativeInfinity;
        double? reloadAt;
        int burstLeft;

        public int Rounds { get; private set; }
        public int Reserve { get; private set; }
        public int Shots { get; private set; }
        public string Mode { get; private set; }
        public int Capacity => stats.Capacity;
        public int ReserveMax => stats.ReserveMax;
        public bool Reloading => reloadAt.HasValue;
        /// <summary>When the running reload step completes (NaN: none).</summary>
        public double ReloadAt => reloadAt ?? double.NaN;
        /// <summary>A started burst keeps firing until it completes, without the trigger.</summary>
        public bool Bursting => burstLeft > 0;
        public FirearmStats Stats => stats;

        /// <summary>A full magazine and <paramref name="reserve"/> spare rounds (null: two magazines, as state.js).</summary>
        public FirearmState(FirearmStats stats, int? rounds = null, int? reserve = null)
        {
            this.stats = stats ?? throw new ArgumentNullException(nameof(stats));
            Rounds = Math.Max(0, Math.Min(stats.Capacity, rounds ?? stats.Capacity));
            Reserve = Math.Max(0, Math.Min(stats.ReserveMax, reserve ?? stats.Capacity * 2));
            Mode = stats.DefaultMode ?? stats.Modes[0];
        }

        /// <summary>Ready to fire now: not reloading, the interval passed and a round in the chamber.</summary>
        public bool Ready(double now) => !reloadAt.HasValue && now + 1e-9 >= readyAt && Rounds > 0;

        void Insert()
        {
            if (stats.ReloadPerRound)
            {
                if (Rounds < stats.Capacity && Reserve > 0) { Rounds++; Reserve--; }
            }
            else
            {
                int fill = Math.Min(stats.Capacity - Rounds, Reserve);
                Rounds += fill;
                Reserve -= fill;
            }
        }

        /// <summary>Finishes due reload steps. True when ammunition moved.</summary>
        public bool Update(double now)
        {
            bool moved = false;
            while (reloadAt.HasValue && now + 1e-9 >= reloadAt.Value)
            {
                Insert();
                moved = true;
                if (stats.ReloadPerRound && Rounds < stats.Capacity && Reserve > 0) reloadAt += stats.Reload;
                else reloadAt = null;
            }
            return moved;
        }

        /// <summary>Starts a reload; false when one runs, the reserve is empty or the magazine is full.</summary>
        public bool Reload(double now)
        {
            Update(now);
            if (reloadAt.HasValue || Reserve <= 0 || Rounds >= stats.Capacity) return false;
            burstLeft = 0;
            reloadAt = now + stats.Reload;
            return true;
        }

        /// <summary>
        /// Pull or hold the trigger. <paramref name="pressed"/> is a fresh press this frame; holding without a press only fires in
        /// auto or to finish a burst.
        /// </summary>
        public TriggerResult Fire(double now, bool pressed)
        {
            Update(now);
            if (reloadAt.HasValue)
            {
                // a tube or cylinder fed one round at a time may fire mid-reload; a magazine change cannot
                if (!(stats.ReloadPerRound && pressed && Rounds > 0)) return TriggerResult.None;
                reloadAt = null;
            }
            if (now + 1e-9 < readyAt) return TriggerResult.None;
            bool continuing = burstLeft > 0;
            if (!continuing && Mode != "auto" && !pressed) return TriggerResult.None;
            if (Rounds <= 0)
            {
                burstLeft = 0;
                return pressed ? TriggerResult.Empty : TriggerResult.None;
            }
            if (!continuing && Mode == "burst") burstLeft = stats.Burst;
            if (burstLeft > 0) burstLeft--;
            Rounds--;
            Shots++;
            readyAt = now + stats.Interval;
            return TriggerResult.Shot;
        }

        /// <summary>The next fire mode (semi, burst, auto as the weapon has them).</summary>
        public string ToggleMode()
        {
            Mode = stats.Modes[(Array.IndexOf(stats.Modes, Mode) + 1) % stats.Modes.Length];
            burstLeft = 0;
            return Mode;
        }

        /// <summary>Adds up to <paramref name="amount"/> rounds to the reserve; returns how many fit.</summary>
        public int Pickup(int amount)
        {
            int got = Math.Max(0, Math.Min(amount, stats.ReserveMax - Reserve));
            Reserve += got;
            return got;
        }

        /// <summary>Stops a reload (the weapon was put away); rounds already loaded stay.</summary>
        public void CancelReload()
        {
            reloadAt = null;
            burstLeft = 0;
        }
    }

    /// <summary>
    /// Recoil heat of the weapon in hand (the browser's combat/index.js recoil): each shot adds its vertical recoil (to 0.075 at
    /// most), it recovers at the weapon's rate, and it widens the next shot's cone (arsenal.js shotSpread).
    /// </summary>
    public sealed class RecoilState
    {
        public const double MaxHeat = 0.075;
        public double Heat { get; private set; }

        public void Shot(FirearmStats s) => Heat = Math.Min(MaxHeat, Heat + (s?.RecoilVertical ?? 0));
        public void Recover(double dt, FirearmStats s) => Heat = Math.Max(0, Heat - (s?.RecoilRecovery ?? 0.3) * Math.Max(0, dt));
        public void Clear() => Heat = 0;

        /// <summary>The next shot's cone half-angle (radians): the aimed or hip cone, the bloom per heat, the cap.</summary>
        public double Spread(FirearmStats s, bool aimed)
        {
            if (s == null) return 0;
            double heat = s.RecoilVertical > 0 ? Heat / s.RecoilVertical : 0;
            return Math.Min(s.SpreadMax > 0 ? s.SpreadMax : double.MaxValue, (aimed ? s.SpreadAim : s.SpreadHip) + s.SpreadPerShot * heat);
        }

        /// <summary>
        /// The camera kick for one shot (radians): up by the vertical recoil, sideways by up to the horizontal recoil either way
        /// (<paramref name="random"/> in [0, 1)).
        /// </summary>
        public static void Kick(FirearmStats s, double random, out double pitchUp, out double yaw)
        {
            pitchUp = s?.RecoilVertical ?? 0;
            yaw = (random * 2 - 1) * (s?.RecoilHorizontal ?? 0);
        }
    }

    /// <summary>Shot directions in a cone (arsenal.js firePellet): uniform over the disc of the cone's half-angle.</summary>
    public static class ShotCone
    {
        /// <summary>
        /// One pellet's offset from the aim line (radians along the view's right and up), from two uniform numbers in [0, 1).
        /// </summary>
        public static void Sample(double spread, double r1, double r2, out double right, out double up)
        {
            double angle = r1 * Math.PI * 2;
            double offset = Math.Sqrt(r2) * spread;
            right = Math.Cos(angle) * offset;
            up = Math.Sin(angle) * offset;
        }
    }
}
