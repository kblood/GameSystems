using System;

namespace GameSystems.HitReact
{
    /// <summary>Where a person was hit (the browser's regionClass: head, chest, arm, leg).</summary>
    public enum Region { Chest, Head, Arm, Leg }

    /// <summary>What hurt a person.</summary>
    public enum HitCause { Shot, Car, Melee, Blast }

    /// <summary>
    /// A person's health and what one hit does to it, ported from OpenCity's src/game/combat/pedestrians.js hit() and
    /// src/game/combat/index.js (the vehicle:pedestrian-hit handler): 100 health, a head hit counts 1.6 times, a car hit takes
    /// min(115, 4.9 x the closing speed in m/s) with an impulse of max(12, 1.6 x speed) N s. Plain doubles, no engine.
    /// </summary>
    public sealed class PersonHealth
    {
        public const double Max = 100, HeadScale = 1.6;

        public double Health { get; private set; } = Max;
        public bool Dead => Health <= 0;
        /// <summary>Hits taken, and the damage of the last one after the region's scale.</summary>
        public int Hits { get; private set; }
        public double LastDamage { get; private set; }

        /// <summary>Takes <paramref name="damage"/> at <paramref name="region"/>; returns the damage done (0 once dead).</summary>
        public double Take(double damage, Region region)
        {
            if (Dead || !(damage > 0)) return 0;
            double d = damage * (region == Region.Head ? HeadScale : 1);
            double before = Health;
            Health = Math.Max(0, Health - d);
            Hits++;
            LastDamage = before - Health;
            return LastDamage;
        }

        /// <summary>A fresh person (a recycled crowd slot).</summary>
        public void Reset() { Health = Max; Hits = 0; LastDamage = 0; }

        /// <summary>
        /// The region of a hit <paramref name="height"/> metres above the feet of a body <paramref name="bodyHeight"/> tall:
        /// the head above 86 % of the height, the legs below half, else the chest (arms are not told apart from a capsule).
        /// </summary>
        public static Region RegionAt(double height, double bodyHeight)
        {
            if (!(bodyHeight > 0)) return Region.Chest;
            double u = height / bodyHeight;
            return u >= 0.86 ? Region.Head : u < 0.5 ? Region.Leg : Region.Chest;
        }

        /// <summary>Rounds of <paramref name="damage"/> at <paramref name="region"/> it takes to kill a full-health person.</summary>
        public static int HitsToKill(double damage, Region region)
        {
            if (!(damage > 0)) return int.MaxValue;
            double d = damage * (region == Region.Head ? HeadScale : 1);
            return (int)Math.Ceiling(Max / d - 1e-9);
        }
    }

    /// <summary>A car hitting a person (the browser's vehicle:pedestrian-hit and impact-gore.js numbers).</summary>
    public static class CarImpact
    {
        /// <summary>Below this closing speed (m/s) a car only nudges a person aside (impact-gore.js BLUNT_MIN_SPEED).</summary>
        public const double KnockSpeed = 2.5;
        /// <summary>The closing speed (m/s) at and above which the hit kills a full-health person (115 cap at 4.9 a m/s: 20.4 m/s, 73 km/h).</summary>
        public static double KillSpeed => PersonHealth.Max / 4.9;

        /// <summary>The damage of a hit at <paramref name="speed"/> m/s: min(115, 4.9 x speed); none below <see cref="KnockSpeed"/>.</summary>
        public static double Damage(double speed) => speed < KnockSpeed ? 0 : Math.Min(115, speed * 4.9);

        /// <summary>The hit's impulse (N s): max(12, 1.6 x speed).</summary>
        public static double Impulse(double speed) => Math.Max(12, speed * 1.6);

        /// <summary>How long a person a car knocked down stays on the ground before getting up (s): longer the harder the hit.</summary>
        public static double DownSeconds(double speed) => Math.Max(1.8, Math.Min(4.5, 1.2 + speed * 0.2));

        /// <summary>
        /// Whether a person of radius <paramref name="radius"/> at (<paramref name="px"/>, <paramref name="pz"/>) touches a car's
        /// footprint: centre (<paramref name="cx"/>, <paramref name="cz"/>), heading <paramref name="yaw"/> (the browser frame:
        /// forward is (sin yaw, cos yaw)), half length and half width. <paramref name="ahead"/> and <paramref name="side"/> are the
        /// person's place in the car's frame (m along its forward and its right).
        /// </summary>
        public static bool Touches(double cx, double cz, double yaw, double halfLength, double halfWidth, double px, double pz, double radius,
            out double ahead, out double side)
        {
            double fx = Math.Sin(yaw), fz = Math.Cos(yaw), dx = px - cx, dz = pz - cz;
            ahead = dx * fx + dz * fz;
            side = dx * fz - dz * fx;
            return Math.Abs(ahead) <= halfLength + radius && Math.Abs(side) <= halfWidth + radius;
        }

        /// <summary>
        /// Seconds until a car moving at <paramref name="speed"/> m/s along its forward reaches a person <paramref name="ahead"/> m in
        /// front of its centre and <paramref name="side"/> m beside it (infinity when it passes by or moves away).
        /// </summary>
        public static double TimeToContact(double ahead, double side, double speed, double halfLength, double halfWidth, double radius)
        {
            if (Math.Abs(side) > halfWidth + radius) return double.PositiveInfinity;
            double gap = ahead * Math.Sign(speed) - halfLength - radius;
            double v = Math.Abs(speed);
            if (v < 1e-6) return double.PositiveInfinity;
            if (gap <= 0) return ahead * Math.Sign(speed) > -halfLength ? 0 : double.PositiveInfinity;
            return gap / v;
        }

        /// <summary>
        /// A person in a fast car's path steps aside when it is still this far off (s), and is not too close to make it: between
        /// <see cref="DodgeLatest"/> and <see cref="DodgeEarliest"/> seconds before contact.
        /// </summary>
        public const double DodgeEarliest = 1.4, DodgeLatest = 0.35;
        /// <summary>How far a person steps aside (m beyond the car's flank).</summary>
        public const double DodgeClear = 0.45;

        /// <summary>Whether a person this long before contact can still step out of the way (half of them can: <paramref name="nimble"/>).</summary>
        public static bool CanDodge(double timeToContact, bool nimble) => nimble && timeToContact >= DodgeLatest && timeToContact <= DodgeEarliest;
    }

    /// <summary>The cost limits of people's injuries per quality tier (the browser's COMBAT_QUALITY ragdolls and decals).</summary>
    public sealed class InjuryQuality
    {
        /// <summary>Ragdolls simulating at once (HIGH 8, MEDIUM 6, LOW 4, MINIMAL 2): every dead person goes limp, and one past the cap
        /// freezes the oldest still simulating where it lies (a ragdoll is cheap once frozen; none falls by a canned pose).</summary>
        public int Ragdolls;
        /// <summary>Bodies (dead or knocked down) on the street at once; the oldest out of sight goes first.</summary>
        public int Bodies;
        /// <summary>Hit capsules round the walkers nearest the player.</summary>
        public int Hitboxes;
        /// <summary>Small dark stains under bodies at once (0: none).</summary>
        public int Stains;
        /// <summary>Hit flinches on the spine and head (off on MINIMAL: the person only flees).</summary>
        public bool Flinch;

        public static readonly InjuryQuality High = new InjuryQuality { Ragdolls = 8, Bodies = 8, Hitboxes = 32, Stains = 8, Flinch = true };
        public static readonly InjuryQuality Medium = new InjuryQuality { Ragdolls = 6, Bodies = 6, Hitboxes = 24, Stains = 5, Flinch = true };
        public static readonly InjuryQuality Low = new InjuryQuality { Ragdolls = 4, Bodies = 4, Hitboxes = 16, Stains = 3, Flinch = true };
        public static readonly InjuryQuality Minimal = new InjuryQuality { Ragdolls = 2, Bodies = 3, Hitboxes = 10, Stains = 0, Flinch = false };

        /// <summary>The tier by name (HIGH, MEDIUM, LOW, MINIMAL; anything else is MEDIUM).</summary>
        public static InjuryQuality Of(string tier) => tier switch
        {
            "HIGH" => High,
            "LOW" => Low,
            "MINIMAL" => Minimal,
            _ => Medium,
        };
    }

    /// <summary>When a body goes (the browser keeps one 7 s; a game that is played longer keeps them till nobody looks).</summary>
    public static class BodyRules
    {
        /// <summary>A body lies at least this long (s), then goes once it has been out of sight <see cref="UnseenSeconds"/> or is
        /// <see cref="FarMetres"/> away; after <see cref="MaxSeconds"/> it goes out of sight at once.</summary>
        public const double MinSeconds = 20, UnseenSeconds = 2.5, FarMetres = 90, MaxSeconds = 240;

        /// <summary>Whether a body <paramref name="age"/> s old, unseen for <paramref name="unseen"/> s and <paramref name="distance"/> m away goes now.</summary>
        public static bool Due(double age, double unseen, double distance) =>
            age >= MinSeconds && (unseen >= UnseenSeconds || distance >= FarMetres) || age >= MaxSeconds && unseen > 0;
    }

    /// <summary>How the crowd takes a death (it panics harder than at a shot).</summary>
    public static class PanicRules
    {
        /// <summary>Everyone within this radius (m) of a death runs; they run this long (s, a shot's flee is 5.2).</summary>
        public const double DeathRadius = 40, DeathFleeSeconds = 9;
        /// <summary>Everyone within this radius of someone hurt (not killed) runs.</summary>
        public const double HurtRadius = 16;
    }
}
