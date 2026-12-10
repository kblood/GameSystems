using System;
using System.Collections.Generic;
using System.Linq;

namespace GameSystems.Crowd
{
    /// <summary>A rig of the pedestrian cast (appearance.js PEDESTRIAN_CAST): sex, hair style, garments, age and body sliders.</summary>
    public sealed class CastEntry
    {
        public readonly string Sex, Hair;
        public readonly string[] Outfit;
        public readonly double Age;
        /// <summary>CharacterCreator sliders as the JS lists them (height, weight, muscle, proportions); absent keys are absent.</summary>
        public readonly IReadOnlyDictionary<string, double> Body;

        public CastEntry(string sex, string hair, string[] outfit, double age, params (string key, double value)[] body)
        {
            Sex = sex; Hair = hair; Outfit = outfit; Age = age;
            var map = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (key, value) in body) map[key] = value;
            Body = map;
        }

        public double BodyValue(string key) => Body.TryGetValue(key, out double v) ? v : 0;
    }

    public sealed class Hat
    {
        public string Color, Band, Kind;
    }

    /// <summary>The batched far figure of a look (appearance.js rollLook silhouette).</summary>
    public sealed class Silhouette
    {
        public string Top, Bottom, Legs, Skin, Hair;
        /// <summary>0 bald, 1 short, 2 long, 3 hat.</summary>
        public int HairStyle;
        /// <summary>0 none, 1 skirt, 2 dress.</summary>
        public int Skirt;
        public bool Shorts, Sleeves;
        public double Height, Width, Hips;
    }

    /// <summary>A person's look: colours for a rig of a cast, or a full free silhouette (appearance.js rollLook).</summary>
    public sealed class Look
    {
        public string Sex;
        public double Age;
        public string Skin;
        public int SkinIndex;
        public string HairColor;
        /// <summary>Garment id to (primary, secondary) sRGB hex (secondary null when the garment has none).</summary>
        public Dictionary<string, (string primary, string secondary)> Colors;
        public Hat Hat;
        public Silhouette Silhouette;
        public Dictionary<string, string> Roles;
        public string Role;
        /// <summary>The outfit the look dresses (the cast's, or the rolled one for a free silhouette).</summary>
        public string[] Outfit;
    }

    /// <summary>Port of OpenCity src/game/people/appearance.js (C12 character variety): seeded looks for the cast rigs.</summary>
    public static class Looks
    {
        public static readonly string[] SkinTones = { "#ecc3a8", "#e0b294", "#d2a083", "#c99a80", "#bb8a6c", "#ab7a5c", "#98684a", "#86583c", "#724a31", "#5e3b26", "#4b2f1f", "#3b2519" };

        public static readonly IReadOnlyDictionary<string, string> Hair = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["black"] = "#151110", ["darkBrown"] = "#2b1e16", ["brown"] = "#4a3223", ["lightBrown"] = "#6f4d33", ["auburn"] = "#6b2f1e", ["ginger"] = "#9c4b25",
            ["darkBlonde"] = "#8c6e45", ["blonde"] = "#b99b62", ["platinum"] = "#d4c6a2", ["grey"] = "#87837e", ["white"] = "#cdc9c2",
        };

        /// <summary>HAIR_STYLES: the silhouette hair of each style (0 bald, 1 short, 2 long).</summary>
        public static readonly IReadOnlyDictionary<string, int> HairStyles = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["none"] = 0, ["short02"] = 1, ["short04"] = 1, ["afro01"] = 1, ["bob02"] = 2, ["long01"] = 2, ["ponytail01"] = 2, ["braid01"] = 2,
        };

        private sealed class Palette { public string[] Top, Bottom, Outer, Shoes; }

        private static readonly Dictionary<string, Palette> Palettes = new Dictionary<string, Palette>(StringComparer.Ordinal)
        {
            ["denim"] = new Palette { Top = new[] { "#f1efe9", "#9ea3a8", "#2a3550", "#1d1d20", "#6e2430", "#c9a13b", "#3f6b4f" },
                Bottom = new[] { "#3d5f8c", "#2c3f5c", "#1e2026", "#59779e" }, Outer = new[] { "#5a4632", "#2a2c30", "#7a5c3c", "#40556b" },
                Shoes = new[] { "#ececec", "#5a3a22", "#1c1b1b" } },
            ["office"] = new Palette { Top = new[] { "#f4f3ef", "#a9c4de", "#e7c9cf", "#c7c1dc", "#f0e6d2" },
                Bottom = new[] { "#33353b", "#232c40", "#1a1a1c", "#8b7d62" }, Outer = new[] { "#232c40", "#3a3c42", "#a5835a", "#1c1c1e" },
                Shoes = new[] { "#161515", "#4a2e1d" } },
            ["earth"] = new Palette { Top = new[] { "#68704a", "#b39467", "#9a4f2c", "#ece2cc", "#5b4331", "#7d7a5a" },
                Bottom = new[] { "#5c5240", "#8a7a58", "#3b3a30", "#6d5a44" }, Outer = new[] { "#6a5a3c", "#4d4f36", "#8b6a44" },
                Shoes = new[] { "#4a301f", "#6c5038", "#2a2420" } },
            ["street"] = new Palette { Top = new[] { "#141416", "#b8262b", "#f2f2f2", "#59606b", "#1f6f74", "#d8b24a" },
                Bottom = new[] { "#141416", "#3b3f46", "#2c3f5c", "#5f6268" }, Outer = new[] { "#141416", "#2f3a2d", "#6b1d22", "#3d4552" },
                Shoes = new[] { "#f4f4f4", "#141416", "#b8262b" } },
            ["summer"] = new Palette { Top = new[] { "#a7d8c7", "#f1a38e", "#9cc3e6", "#f4ecd6", "#e8d27a", "#d9a5c8" },
                Bottom = new[] { "#d9ccb0", "#f4f1ea", "#7f9fbf", "#b9a57f" }, Outer = new[] { "#c2b49a", "#8fa9bf" },
                Shoes = new[] { "#efefef", "#c9a77f", "#8a6a4a" } },
            ["evening"] = new Palette { Top = new[] { "#1c1a24", "#5b1a2e", "#22304d", "#3b2a4a", "#8b6c2c" },
                Bottom = new[] { "#141416", "#1c1a24", "#2b2b32" }, Outer = new[] { "#141416", "#2e2e34", "#4a3a30" },
                Shoes = new[] { "#101010", "#3a1f1a" } },
        };

        private static readonly (string, double)[] PaletteWeights = { ("denim", 5), ("office", 3), ("earth", 3), ("street", 3), ("summer", 2), ("evening", 1) };
        private static readonly (string, double)[] OlderPalettes = { ("office", 3), ("earth", 4), ("denim", 2), ("evening", 1) };
        public static readonly HashSet<string> HatHair = new HashSet<string>(StringComparer.Ordinal) { "none", "short02", "short04" };
        private static readonly string[] HatColors = { "#2a2a2e", "#4a3a2c", "#6b5a44", "#232c40", "#8a7a62", "#3b3f46", "#b9ab8c" };

        private static readonly Dictionary<string, string> PoliceUniform = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["top"] = "#1f2b45", ["topSecondary"] = "#18223a", ["bottom"] = "#181d28", ["outer"] = "#161c2a", ["shoes"] = "#0f0f10", ["hat"] = "#1b2438", ["hatBand"] = "#d9d6cf",
        };

        private static readonly Dictionary<string, string> GarmentRole = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["shirt"] = "top", ["tshirt"] = "top", ["hoodie"] = "top", ["dress"] = "top", ["jeans"] = "bottom", ["shorts"] = "bottom",
            ["skirt"] = "bottom", ["boots"] = "shoes", ["shoes"] = "shoes", ["jacket"] = "outer", ["trenchcoat"] = "outer",
        };

        /// <summary>PEDESTRIAN_CAST: eight ambient rigs, then four reserved (officers, suspects, fares, contacts).</summary>
        public static readonly CastEntry[] PedestrianCast =
        {
            new CastEntry("female", "long01", new[] { "dress", "shoes" }, 0.15, ("height", -0.15), ("weight", -0.2), ("proportions", 0.4)),
            new CastEntry("male", "short02", new[] { "tshirt", "jeans", "shoes" }, 0.1, ("height", 0.35), ("muscle", 0.35), ("weight", -0.1)),
            new CastEntry("female", "ponytail01", new[] { "shirt", "skirt", "boots" }, 0.3, ("height", 0.2), ("weight", 0.05)),
            new CastEntry("male", "none", new[] { "hoodie", "jeans", "shoes" }, 0.55, ("height", -0.25), ("weight", 0.55), ("muscle", -0.1)),
            new CastEntry("female", "bob02", new[] { "tshirt", "jeans", "jacket", "shoes" }, 0.4, ("height", -0.4), ("weight", 0.3)),
            new CastEntry("male", "afro01", new[] { "shirt", "jeans", "shoes" }, 0.2, ("height", 0.6), ("weight", -0.3), ("muscle", 0.1)),
            new CastEntry("female", "braid01", new[] { "hoodie", "shorts", "shoes" }, 0.05, ("height", -0.05), ("muscle", 0.2), ("weight", -0.25)),
            new CastEntry("male", "short04", new[] { "shirt", "jeans", "trenchcoat", "boots" }, 0.8, ("height", 0.05), ("weight", 0.2)),
            new CastEntry("male", "short04", new[] { "shirt", "jeans", "boots" }, 0.3, ("height", 0.3), ("muscle", 0.4)),
            new CastEntry("female", "ponytail01", new[] { "shirt", "jeans", "boots" }, 0.2, ("height", 0.1), ("muscle", 0.2)),
            new CastEntry("male", "short02", new[] { "shirt", "jeans", "boots" }, 0.45, ("height", -0.1), ("weight", 0.35)),
            new CastEntry("female", "bob02", new[] { "shirt", "jeans", "boots" }, 0.35, ("height", -0.2)),
        };

        /// <summary>lookSeed(value, salt): FNV-1a over the UTF-16 code units, the salt folded into the offset basis.</summary>
        public static uint LookSeed(string text, uint salt = 0)
        {
            unchecked
            {
                uint h = 2166136261u ^ salt;
                foreach (char c in text) h = (h ^ c) * 16777619u;
                return h;
            }
        }

        /// <summary>pedestrians.js lookFor(id, generation, cast, role): rollLook(lookRandom(lookSeed(id, (seed ^ generation * 7919) >>> 0)), cast, role).</summary>
        public static Look LookFor(string id, int generation, CastEntry cast, double citySeed, string role = null)
        {
            uint salt = unchecked((uint)(JsMath.ToInt32(citySeed) ^ JsMath.ToInt32(generation * 7919.0)));
            var rng = CrowdRng.Look(LookSeed(id, salt));
            return RollLook(rng.Next, cast, role);
        }

        private static string Pick(Func<double> random, string[] list) => list[(int)(Math.Floor(random() * list.Length) % list.Length)];

        private static string Weighted(Func<double> random, (string value, double weight)[] entries)
        {
            double total = 0;
            foreach (var (_, weight) in entries) total += weight;
            double roll = random() * total;
            foreach (var (value, weight) in entries) if ((roll -= weight) < 0) return value;
            return entries[entries.Length - 1].value;
        }

        /// <summary>hairColor(random, skinIndex, age).</summary>
        public static string HairColor(Func<double> random, int skinIndex, double age)
        {
            if (age > 0.72 || age > 0.5 && random() < 0.45) return random() < 0.55 ? Hair["grey"] : Hair["white"];
            double deep = skinIndex / (double)(SkinTones.Length - 1);
            double fair = 1 - deep;
            return Hair[Weighted(random, new[] { ("black", 2 + 6 * deep), ("darkBrown", 3 + 2 * deep), ("brown", 3.0), ("lightBrown", 1 + 2 * fair),
                ("auburn", 0.4 + fair), ("ginger", 0.1 + 0.8 * fair * fair), ("darkBlonde", 0.2 + 2 * fair * fair),
                ("blonde", 0.1 + 2 * fair * fair), ("platinum", 0.05 + 0.4 * fair * fair) })];
        }

        /// <summary>bodySliders(cast): the CharacterCreator sliders (age 0..1 maps to the age slider; breast size for women).</summary>
        public static Dictionary<string, double> BodySliders(CastEntry cast)
        {
            var sliders = new Dictionary<string, double>(cast.Body, StringComparer.Ordinal) { ["age"] = 0.05 + 0.75 * cast.Age };
            if (cast.Sex == "female") sliders["breastSize"] = 0.25 + 0.3 * (cast.BodyValue("weight") + 0.5);
            return sliders;
        }

        private static Dictionary<string, (string, string)> GarmentColors(string[] outfit, Dictionary<string, string> roles)
        {
            var colors = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
            foreach (var id in outfit)
            {
                if (!GarmentRole.TryGetValue(id, out string role)) continue;
                string primary = roles.TryGetValue(role, out var p) ? p : null, secondary = null;
                if (role == "top") secondary = roles.TryGetValue("topSecondary", out var s) ? s : roles["bottom"];
                else if (role == "outer") secondary = roles.TryGetValue("outerSecondary", out var s) ? s : roles["top"];
                else if (role == "shoes") secondary = roles.TryGetValue("shoesSecondary", out var s) ? s : roles["shoes"];
                colors[id] = (primary, secondary);
            }
            return colors;
        }

        /// <summary>rollLook(random, cast, role, from).</summary>
        public static Look RollLook(Func<double> random, CastEntry cast = null, string role = null, Look from = null)
        {
            string sex = cast?.Sex ?? (random() < 0.5 ? "female" : "male");
            double age = cast?.Age ?? JsMath.Min(1, random() * random() * 1.4);
            int skinIndex = from != null ? from.SkinIndex : (int)Math.Floor(random() * SkinTones.Length);
            string skin = SkinTones[skinIndex];
            string[] outfit = cast?.Outfit ?? RollOutfit(random, sex);
            var palette = Palettes[Weighted(random, age > 0.55 ? OlderPalettes : PaletteWeights)];
            var roles = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["top"] = Pick(random, palette.Top), ["bottom"] = Pick(random, palette.Bottom), ["outer"] = Pick(random, palette.Outer), ["shoes"] = Pick(random, palette.Shoes),
            };
            if (roles["top"] == roles["bottom"]) roles["bottom"] = Pick(random, palette.Bottom);
            if (from?.Roles != null) roles = new Dictionary<string, string>(from.Roles, StringComparer.Ordinal);
            Hat hat = null;
            if (role == "police")
            {
                roles = new Dictionary<string, string>(PoliceUniform, StringComparer.Ordinal);
                hat = new Hat { Color = PoliceUniform["hat"], Band = PoliceUniform["hatBand"], Kind = "police" };
            }
            int hairStyle;
            if (cast != null) hairStyle = HairStyles.TryGetValue(cast.Hair, out int style) ? style : 1;
            else hairStyle = sex == "female" ? (random() < 0.72 ? 2 : random() < 0.9 ? 1 : 0) : (random() < 0.2 + 0.4 * age ? 0 : random() < 0.94 ? 1 : 2);
            double hatChance = cast != null ? (HatHair.Contains(cast.Hair) ? 0.2 + 0.2 * age : 0) : 0.12;
            if (hat == null && random() < hatChance) hat = new Hat { Color = Pick(random, HatColors), Kind = random() < 0.7 ? "fedora" : "fedoraCocked" };
            string hair = from?.HairColor ?? HairColor(random, skinIndex, age);
            if (from != null && role == null) hat = from.Hat != null && cast != null && HatHair.Contains(cast.Hair) ? from.Hat : null;
            var colors = GarmentColors(outfit, roles);
            string outerId = outfit.FirstOrDefault(id => GarmentRole.TryGetValue(id, out var r) && r == "outer");
            int skirt = outfit.Contains("dress") ? 2 : outfit.Contains("skirt") ? 1 : 0;
            bool shorts = outfit.Contains("shorts");
            double bodyHeight, bodyWeight, bodyMuscle;
            if (cast != null) { bodyHeight = cast.BodyValue("height"); bodyWeight = cast.BodyValue("weight"); bodyMuscle = cast.BodyValue("muscle"); }
            else
            {
                bodyHeight = (random() - 0.5) * 1.1 + (sex == "male" ? 0.15 : -0.1);
                bodyWeight = (random() - 0.4) * 1.1;
                bodyMuscle = (random() - 0.5) * 0.8;
            }
            var silhouette = new Silhouette
            {
                Top = outerId != null ? roles["outer"] : roles["top"],
                Bottom = skirt == 2 ? roles["top"] : roles["bottom"],
                Legs = skirt != 0 || shorts ? skin : roles["bottom"],
                Skin = skin,
                Hair = hat != null ? hat.Color : hairStyle != 0 ? hair : skin,
                HairStyle = hat != null ? 3 : hairStyle,
                Skirt = skirt,
                Shorts = shorts,
                Sleeves = outerId == null && (outfit.Contains("tshirt") || outfit.Contains("dress")),
                Height = (sex == "male" ? 1.0 : 0.94) * (1 + 0.06 * bodyHeight) * (age > 0.75 ? 0.98 : 1),
                Width = (sex == "male" ? 1.04 : 0.92) * (1 + 0.12 * bodyWeight + 0.05 * bodyMuscle),
                Hips = sex == "male" ? 0.96 : 1.14,
            };
            return new Look { Sex = sex, Age = age, Skin = skin, SkinIndex = skinIndex, HairColor = hair, Colors = colors, Hat = hat, Silhouette = silhouette, Roles = roles, Role = role, Outfit = outfit };
        }

        private static string[] RollOutfit(Func<double> random, string sex)
        {
            bool female = sex == "female";
            string top = female ? Weighted(random, new[] { ("tshirt", 3.0), ("shirt", 3.0), ("hoodie", 1.5), ("dress", 2.5) })
                : Weighted(random, new[] { ("tshirt", 4.0), ("shirt", 4.0), ("hoodie", 2.0) });
            var outfit = new List<string> { top };
            if (top != "dress") outfit.Add(female ? Weighted(random, new[] { ("jeans", 4.0), ("skirt", 3.0), ("shorts", 1.0) }) : Weighted(random, new[] { ("jeans", 6.0), ("shorts", 1.0) }));
            outfit.Add(random() < 0.6 ? "shoes" : "boots");
            if (top != "hoodie" && random() < 0.35) outfit.Add(top == "dress" || random() < 0.5 ? "trenchcoat" : "jacket");
            if (top == "dress" && outfit.Contains("trenchcoat")) outfit.RemoveAt(outfit.Count - 1);
            return outfit.ToArray();
        }

        /// <summary>adoptLook(cast, look, seed): the same person worn by a rig of another cast.</summary>
        public static Look AdoptLook(CastEntry cast, Look look, uint seed = 1) => RollLook(CrowdRng.Look(seed).Next, cast, look.Role, look);

        /// <summary>castMatch(cast, look): sex 2, hair length 1.</summary>
        public static int CastMatch(CastEntry cast, Look look)
        {
            if (cast == null || look == null) return 0;
            int hair = HairStyles.TryGetValue(cast.Hair, out int style) ? style : 1;
            int wanted = look.Silhouette.HairStyle == 3 ? hair : look.Silhouette.HairStyle;
            return (cast.Sex == look.Sex ? 2 : 0) + (hair == wanted ? 1 : 0);
        }
    }
}
