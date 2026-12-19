using System.Collections.Generic;

namespace GameSystems.Shops
{
    /// <summary>A respray colour: its name and CSS hex.</summary>
    public readonly struct PaintChoice
    {
        public readonly string Name, Hex;
        public PaintChoice(string name, string hex) { Name = name; Hex = hex; }
        public string Id => "paint-" + Name.ToLowerInvariant().Replace(' ', '-');
    }

    /// <summary>
    /// A repair and respray garage (the OpenCity browser build's Slant Motor Works, src/game/economy/shops.js garage mode): a repair
    /// for $90 (body, engine, tyres, glass) and a respray for $120 that includes the repair. A respray while wanted and unseen by the
    /// police loses them the way GTA's spray shops do: the car no longer matches the description and the stars clear. Seen by an
    /// officer, the garage will not touch the car. A wreck is past repair.
    /// </summary>
    public static class GarageRules
    {
        public const int RepairPrice = 90, ResprayPrice = 120;
        public const string RepairId = "repair";
        public const string CopsWatching = "Not with the cops watching";
        public const string Wreck = "Past repair";
        public const string NothingToFix = "Nothing to fix";
        public const string SameColour = "Current colour";
        public const string NoCar = "Drive a car into the bay";

        /// <summary>The colours on offer: the browser's four, a red and a near black.</summary>
        public static readonly PaintChoice[] Paints =
        {
            new PaintChoice("Sea glass", "#34776d"), new PaintChoice("Dune", "#b49565"), new PaintChoice("Mulberry", "#81475e"),
            new PaintChoice("Slate", "#4b596a"), new PaintChoice("Brick", "#9a3a2c"), new PaintChoice("Pitch", "#1f2326"),
        };

        /// <summary>Whether the garage turns the car away: an officer sees the player while he is wanted.</summary>
        public static bool Refuses(int stars, bool seenByPolice) => stars > 0 && seenByPolice;

        /// <summary>Whether a respray now clears the stars: wanted and nobody of the police sees him.</summary>
        public static bool ResprayClearsWanted(int stars, bool seenByPolice) => stars > 0 && !seenByPolice;

        /// <summary>Why the repair cannot be had (null: it can).</summary>
        public static string RepairRefusal(bool hasCar, bool wreck, bool damaged, int stars, bool seenByPolice)
        {
            if (!hasCar) return NoCar;
            if (wreck) return Wreck;
            if (Refuses(stars, seenByPolice)) return CopsWatching;
            return damaged ? null : NothingToFix;
        }

        /// <summary>Why a respray in <paramref name="paint"/> cannot be had (null: it can). A respray is had even with nothing to fix.</summary>
        public static string ResprayRefusal(bool hasCar, bool wreck, string currentPaint, string paint, int stars, bool seenByPolice)
        {
            if (!hasCar) return NoCar;
            if (wreck) return Wreck;
            if (Refuses(stars, seenByPolice)) return CopsWatching;
            return string.Equals(currentPaint, paint, System.StringComparison.OrdinalIgnoreCase) ? SameColour : null;
        }

        /// <summary>The garage's rows: the repair, then a respray per colour (each with the repair).</summary>
        public static List<ShopItem> Rows(bool hasCar, bool wreck, bool damaged, string currentPaint, int stars, bool seenByPolice)
        {
            var rows = new List<ShopItem>
            {
                new ShopItem(RepairId, "Repair", RepairPrice, "Body, engine, tyres and glass",
                    RepairRefusal(hasCar, wreck, damaged, stars, seenByPolice)),
            };
            string note = stars > 0 && !seenByPolice ? "New colour and the repair · loses the police" : "New colour and the repair";
            foreach (var p in Paints)
                rows.Add(new ShopItem(p.Id, "Respray · " + p.Name, ResprayPrice, note,
                    ResprayRefusal(hasCar, wreck, currentPaint, p.Hex, stars, seenByPolice), p.Hex));
            return rows;
        }

        /// <summary>The paint of a respray row's id, or null.</summary>
        public static PaintChoice? PaintOf(string id)
        {
            foreach (var p in Paints) if (p.Id == id) return p;
            return null;
        }
    }

    /// <summary>
    /// A corner market's counter (the browser's Wren Corner Market): first aid for $25 (+50 health) and a vest for $60 (full armour).
    /// Shut while the player is wanted.
    /// </summary>
    public static class CounterRules
    {
        public const int FirstAidPrice = 25, VestPrice = 60;
        public const double FirstAidHealth = 50;
        public const string FirstAidId = "first-aid", VestId = "vest";
        public const string Closed = "Closed while you're wanted";
        public const string HealthFull = "Health is full", ArmourFull = "Armour is full";

        /// <summary>The counter is shut: the player is wanted.</summary>
        public static bool Shut(int stars) => stars > 0;

        public static string FirstAidRefusal(double health, double maxHealth) => health >= maxHealth ? HealthFull : null;

        public static string VestRefusal(double armour, double maxArmour) => armour >= maxArmour ? ArmourFull : null;

        /// <summary>The counter's rows.</summary>
        public static List<ShopItem> Rows(double health, double maxHealth, double armour, double maxArmour)
        {
            return new List<ShopItem>
            {
                new ShopItem(FirstAidId, "First aid kit", FirstAidPrice, "+" + FirstAidHealth.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " health", FirstAidRefusal(health, maxHealth)),
                new ShopItem(VestId, "Vest", VestPrice, "Full armour", VestRefusal(armour, maxArmour)),
            };
        }
    }
}
