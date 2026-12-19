using System;

namespace GameSystems.Parking
{
    /// <summary>The place a slot is: on the street's kerb, on a house's drive, or in a shop's or motel's lot.</summary>
    public enum SlotKind { Kerb = 0, Driveway = 1, Lot = 2 }

    /// <summary>The car a slot holds: which model and paint (indices into the host's catalogue), locked or not, alarmed or not,
    /// and a small scatter so a row of cars does not look stamped (yaw up to 3 degrees, lateral up to 12 cm).</summary>
    public readonly struct Occupant
    {
        public readonly int Model, Paint, Shade;
        public readonly bool Locked, Alarmed;
        public readonly float YawJitter, LateralJitter;

        public Occupant(int model, int paint, int shade, bool locked, bool alarmed, float yawJitter, float lateralJitter)
        {
            Model = model; Paint = paint; Shade = shade; Locked = locked; Alarmed = alarmed; YawJitter = yawJitter; LateralJitter = lateralJitter;
        }
    }

    /// <summary>
    /// Who is parked where, a port of GameSystems' JS kit extensions/parking/fill.js: pure and deterministic, an occupant is a
    /// function of (seed, slot id), so the same city parks the same cars after a reload. Since this port the share of full
    /// slots also follows the hour (offices and shops fill by day, homes by night) and the quality tier, and stays under
    /// <see cref="MaxRate"/>, so even downtown at noon some spaces are free.
    /// </summary>
    public static class ParkingFill
    {
        /// <summary>The kit's DENSITY: the share of slots that hold a car, per district.</summary>
        public static double Density(string table)
        {
            switch (table)
            {
                case "downtown": return 0.72;
                case "commercial": return 0.6;
                case "residential": return 0.4;
                case "suburbs": return 0.34;
                case "industrial": return 0.26;
                case "docks": return 0.3;
                case "park": return 0.12;
                case "highway": return 0;
                default: return 0.35;
            }
        }

        /// <summary>The kit's SECURITY: the chance a parked car is locked, and that it has an alarm, per district.</summary>
        public static (double locked, double alarm) Security(string table)
        {
            switch (table)
            {
                case "downtown": return (0.55, 0.34);
                case "commercial": return (0.5, 0.3);
                case "residential": return (0.45, 0.2);
                case "suburbs": return (0.4, 0.16);
                case "industrial": case "docks": return (0.35, 0.12);
                case "park": return (0.3, 0.1);
                default: return (0.45, 0.2);
            }
        }

        /// <summary>The share no slot class ever goes over, so a full street still shows gaps.</summary>
        public const double MaxRate = 0.9;
        /// <summary>A house's drive holds a car this often (before the hour): most homes have one.</summary>
        public const double DrivewayRate = 0.62;
        /// <summary>A shop's lot is this full at its busiest hour.</summary>
        public const double LotRate = 0.58;

        /// <summary>The fill table for a district of the OpenCity export (downtown, midrise, corridor, suburb); any other name
        /// is taken as a table key itself.</summary>
        public static string TableOf(string district)
        {
            switch (district)
            {
                case "midrise": return "residential";
                case "corridor": return "commercial";
                case "suburb": return "suburbs";
                default: return district ?? "";
            }
        }

        // the hour profiles: anchors at 0, 6, 9, 13, 18 and 22 h, linear between them, round the clock
        static readonly double[] Hours = { 0, 6, 9, 13, 18, 22, 24 };
        static readonly double[] Work = { 0.45, 0.5, 1.0, 1.0, 0.85, 0.6, 0.45 };
        static readonly double[] Home = { 1.25, 1.2, 0.75, 0.7, 1.0, 1.2, 1.25 };

        /// <summary>How the hour scales a slot's fill: downtown, commercial streets and every lot follow the working day, homes
        /// (residential and suburban kerbs, drives) the evening and night.</summary>
        public static double HourScale(string table, SlotKind kind, double hour)
        {
            bool work = kind == SlotKind.Lot || (kind == SlotKind.Kerb && (table == "downtown" || table == "commercial" || table == "industrial"));
            var curve = work ? Work : Home;
            double h = hour % 24; if (h < 0) h += 24;
            for (int i = 1; i < Hours.Length; i++)
                if (h <= Hours[i]) return curve[i - 1] + (curve[i] - curve[i - 1]) * (h - Hours[i - 1]) / (Hours[i] - Hours[i - 1]);
            return curve[0];
        }

        /// <summary>The share of a slot class that holds a car at this hour, scaled by the tier (1 on HIGH) and capped at
        /// <see cref="MaxRate"/>.</summary>
        public static double Rate(string district, SlotKind kind, double hour, double tierScale = 1)
        {
            string table = TableOf(district);
            double baseRate = kind == SlotKind.Driveway ? DrivewayRate : kind == SlotKind.Lot ? LotRate : Density(table);
            return Math.Max(0, Math.Min(MaxRate, baseRate * HourScale(table, kind, hour) * tierScale));
        }

        /// <summary>FNV-1a over the text, mixed with the seed: a double in [0, 1). The kit's unit(), bit for bit.</summary>
        public static double Unit(uint seed, string text)
        {
            uint h = 2166136261u ^ seed;
            for (int i = 0; i < text.Length; i++) h = unchecked((h ^ text[i]) * 16777619u);
            h ^= h >> 15; h = unchecked(h * 2246822507u); h ^= h >> 13; h = unchecked(h * 3266489909u); h ^= h >> 16;
            return h / 4294967296.0;
        }

        /// <summary>The kit's stream(): a small seeded LCG per (seed, text), so several draws for one slot stay independent.</summary>
        public static Func<double> Stream(uint seed, string text)
        {
            uint state = (uint)Math.Floor(Unit(seed, text) * 4294967296.0);
            return () => { state = unchecked(state * 1664525u + 1013904223u); return state / 4294967296.0; };
        }

        /// <summary>
        /// The car slot <paramref name="slotId"/> holds, or null when it is empty: the kit's occupantOf with the rate from
        /// <see cref="Rate"/>. The model and paint are drawn uniformly from the host's catalogue sizes; <c>shades</c> is the
        /// number of lightness steps the host's car shader has (0 for none). <paramref name="unlockedScale"/> scales the share
        /// of unlocked cars (1 the kit's table; 0.6 makes most cars locked and keeps the districts' order); the draws are the same.
        /// </summary>
        public static Occupant? OccupantOf(string slotId, string district, SlotKind kind, double hour, uint seed,
            int models, int paints, int shades = 0, double tierScale = 1, double unlockedScale = 1)
        {
            if (models <= 0 || paints <= 0) return null;
            if (Unit(seed, slotId + "#fill") >= Rate(district, kind, hour, tierScale)) return null;
            var random = Stream(seed, slotId + "#car");
            int model = Math.Min(models - 1, (int)(random() * models));
            int paint = Math.Min(paints - 1, (int)(random() * paints));
            int shade = shades > 0 ? Math.Min(shades - 1, (int)(random() * shades)) : 0;
            var security = Security(TableOf(district));
            double lockedShare = unlockedScale >= 1 ? security.locked : 1 - (1 - security.locked) * Math.Max(0, unlockedScale);
            bool locked = random() < lockedShare;
            bool alarmed = random() < security.alarm;
            double wobble = (random() - 0.5) * 2;
            return new Occupant(model, paint, shade, locked, alarmed, (float)(wobble * 0.05), (float)(wobble * 0.12));
        }
    }
}
