using System;
using System.Globalization;

namespace GameSystems.Vehicles
{
    /// <summary>The four body damage zones (vehicle-damage/index.js DAMAGE_ZONES), in that order.</summary>
    public enum DamageZone { Front = 0, Rear = 1, Left = 2, Right = 3 }

    /// <summary>Engine smoke stages (DAMAGE_STAGES / engineStage).</summary>
    public enum EngineStage { Clean, Light, Dark, Fire, Wreck }

    /// <summary>Body health, engine damage and per-zone damage, each 0..1 (vehicle-damage/index.js newDamage).</summary>
    [Serializable]
    public sealed class DamageState
    {
        public double Health = 1, Engine;
        /// <summary>Indexed by <see cref="DamageZone"/>.</summary>
        public double[] Zones = new double[4];

        public DamageState Clone()
        {
            var copy = (DamageState)MemberwiseClone();
            copy.Zones = (double[])Zones.Clone();
            return copy;
        }

        /// <summary>0.7.1: as new (a garage's repair): full health, no engine damage, every zone clean.</summary>
        public void Repair()
        {
            Health = 1;
            Engine = 0;
            if (Zones == null || Zones.Length != 4) Zones = new double[4];
            else Array.Clear(Zones, 0, Zones.Length);
        }
    }

    /// <summary>
    /// extensions/vehicle-damage/index.js: health damage from a crash's delta-v (the crush excess curve), the struck zone, damage
    /// accumulation, engine stages and misfire. The visible dent is <see cref="Crumple"/>; this is the gameplay side.
    /// </summary>
    public static class VehicleDamage
    {
        public const double EngineFireFuse = 3.2;

        public static string ZoneName(DamageZone zone) => zone == DamageZone.Front ? "front" : zone == DamageZone.Rear ? "rear" : zone == DamageZone.Left ? "left" : "right";

        public static string StageName(EngineStage stage)
        {
            switch (stage)
            {
                case EngineStage.Clean: return "clean";
                case EngineStage.Light: return "light";
                case EngineStage.Dark: return "dark";
                case EngineStage.Fire: return "fire";
                default: return "wreck";
            }
        }

        /// <summary>The engine stage, with hysteresis on the way down from the previous stage.</summary>
        public static EngineStage Stage(double damage, bool destroyed, EngineStage previous)
        {
            if (destroyed) return EngineStage.Wreck;
            if (damage >= 0.72) return EngineStage.Fire;
            if (damage >= 0.55 || (previous == EngineStage.Dark && damage >= 0.50)) return EngineStage.Dark;
            if (damage >= 0.38 || (previous == EngineStage.Light && damage >= 0.34)) return EngineStage.Light;
            return EngineStage.Clean;
        }

        /// <summary>Engine power left: 1 - 0.85 x engine damage, 0 when destroyed.</summary>
        public static double EnginePowerScale(DamageState state) => JsMath.Truthy(state.Health) ? 1 - 0.85 * state.Engine : 0;

        /// <summary>
        /// Power multiplier of a misfiring engine at a tick: from 0.5 engine damage, a few ticks of every 29 run at 30 %. The phase is
        /// the number after the id's last '-' (JS Number(), 0 when not a number).
        /// </summary>
        public static double EngineMisfire(double damage, long tick, string id)
        {
            if (damage < 0.50) return 1;
            double phase = JsNumber(id.Substring(id.LastIndexOf('-') + 1));
            if (double.IsNaN(phase)) phase = 0;
            double cut = Math.Min(7, 2 + Math.Floor((damage - 0.50) * 12));
            return (tick + phase) % 29 < cut ? 0.30 : 1;
        }

        /// <summary>
        /// Crush excess above the threshold: (dv - threshold)^2, with a quartic soft onset over threshold +- knee that meets 0 and
        /// the square with matching slopes (knee 0 = hard threshold).
        /// </summary>
        public static double CrushExcess(double deltaV, double threshold = 4, double knee = 1)
        {
            double u = deltaV - threshold;
            if (u >= knee) return u * u;
            if (u <= -knee) return 0;
            double s = u + knee;
            return s * s * s * s / (16 * knee * knee);
        }

        /// <summary>Health damage (0..1) of a crash's delta-v: crushExcess x crushCoefficient / crushStrength.</summary>
        public static double ImpactAmount(double deltaV, double crushThresholdMps = 4, double crushKneeMps = 1, double crushCoefficient = 0.0024,
            double crushStrength = 1)
        {
            return JsMath.Min(1, CrushExcess(deltaV, crushThresholdMps, crushKneeMps) * crushCoefficient / crushStrength);
        }

        public static double ImpactAmount(double deltaV, DynamicsTuning tuning) =>
            ImpactAmount(deltaV, tuning.CrushThresholdMps, tuning.CrushKneeMps, tuning.CrushCoefficient, tuning.CrushStrength);

        private const double NormalMinHorizontal = 0.3;

        /// <summary>
        /// The struck zone: the dominant horizontal axis of the outward model-frame normal when it has one, else the contact point
        /// relative to the car's size.
        /// </summary>
        public static DamageZone Zone(Vec3 localPoint, Vec3 size, Vec3? localNormal)
        {
            if (localNormal.HasValue)
            {
                Vec3 n = localNormal.Value;
                if (JsMath.Hypot(n.X, n.Z) >= NormalMinHorizontal)
                {
                    return Math.Abs(n.Z) >= Math.Abs(n.X)
                        ? (n.Z >= 0 ? DamageZone.Front : DamageZone.Rear) : (n.X >= 0 ? DamageZone.Right : DamageZone.Left);
                }
            }
            double x = localPoint.X, z = localPoint.Z;
            return Math.Abs(z / size.Z) >= Math.Abs(x / size.X) ? (z >= 0 ? DamageZone.Front : DamageZone.Rear) : (x >= 0 ? DamageZone.Right : DamageZone.Left);
        }

        /// <summary>Adds a hit to the state (zone x 1.35, health, engine x 1.25 from the front, x 0.34 otherwise) and returns the zone.</summary>
        public static DamageZone Accumulate(DamageState state, double amount, Vec3 localPoint, Vec3? localNormal, Vec3 size, bool destroy = false)
        {
            DamageZone zone = Zone(localPoint, size, localNormal);
            int z = (int)zone;
            state.Zones[z] = JsMath.Min(1, state.Zones[z] + amount * 1.35);
            state.Health = destroy ? 0 : JsMath.Max(0, state.Health - amount);
            state.Engine = destroy ? 1 : JsMath.Min(1, state.Engine + amount * (zone == DamageZone.Front ? 1.25 : 0.34));
            return zone;
        }

        // JS Number(string) for the decimal forms an id suffix can take; anything else is NaN.
        private static double JsNumber(string text)
        {
            string s = text.Trim();
            if (s.Length == 0) return 0;
            if (s == "Infinity" || s == "+Infinity") return double.PositiveInfinity;
            if (s == "-Infinity") return double.NegativeInfinity;
            if (s.Length > 2 && s[0] == '0' && (s[1] == 'x' || s[1] == 'X'))
            {
                return ulong.TryParse(s.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex) ? hex : double.NaN;
            }
            foreach (char c in s)
            {
                if (!(char.IsDigit(c) || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')) return double.NaN;
            }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN;
        }
    }
}
