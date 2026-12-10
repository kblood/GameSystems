using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Crowd.Tests
{
    /// <summary>appearance.js against Goldens/units.json: lookSeed, the slot looks (lookFor), free silhouettes, adoptLook and castMatch, bodySliders.</summary>
    public class LooksGoldenTests
    {
        private static JsonElement Json => Golden.Load("units.json").P("looks");

        private static void Same(ErrorTracker t, Look look, JsonElement e, string at)
        {
            t.Exact(look.Sex, e.P("sex").GetString(), at + " sex");
            t.Check(look.Age, e.P("age").GetDouble(), at + " age");
            t.Exact(look.Skin, e.P("skin").GetString(), at + " skin");
            t.Exact(look.SkinIndex, e.P("skinIndex").GetInt32(), at + " skinIndex");
            t.Exact(look.HairColor, e.P("hairColor").GetString(), at + " hairColor");
            var colors = e.P("colors").EnumerateObject().ToList();
            t.Sequence(look.Colors.Keys.OrderBy(k => k, System.StringComparer.Ordinal), colors.Select(c => c.Name).OrderBy(k => k, System.StringComparer.Ordinal), at + " garments");
            foreach (var c in colors)
            {
                if (!look.Colors.TryGetValue(c.Name, out var pair)) continue;
                t.Exact(pair.primary, c.Value[0].Str(), $"{at} {c.Name} primary");
                t.Exact(pair.secondary, c.Value[1].Str(), $"{at} {c.Name} secondary");
            }
            var hat = e.P("hat");
            t.Exact(look.Hat == null, hat.IsNull(), at + " hat");
            if (look.Hat != null && !hat.IsNull())
            {
                t.Exact(look.Hat.Color, hat[0].Str(), at + " hat color");
                t.Exact(look.Hat.Band, hat[1].Str(), at + " hat band");
                t.Exact(look.Hat.Kind, hat[2].Str(), at + " hat kind");
            }
            var s = e.P("silhouette");
            var mine = look.Silhouette;
            t.Exact(mine.Top, s.P("top").Str(), at + " top");
            t.Exact(mine.Bottom, s.P("bottom").Str(), at + " bottom");
            t.Exact(mine.Legs, s.P("legs").Str(), at + " legs");
            t.Exact(mine.Skin, s.P("skin").Str(), at + " silhouette skin");
            t.Exact(mine.Hair, s.P("hair").Str(), at + " hair");
            t.Exact(mine.HairStyle, s.P("hairStyle").GetInt32(), at + " hairStyle");
            t.Exact(mine.Skirt, s.P("skirt").GetInt32(), at + " skirt");
            t.Exact(mine.Shorts, s.P("shorts").B(), at + " shorts");
            t.Exact(mine.Sleeves, s.P("sleeves").B(), at + " sleeves");
            t.Check(mine.Height, s.P("height").GetDouble(), at + " height");
            t.Check(mine.Width, s.P("width").GetDouble(), at + " width");
            t.Check(mine.Hips, s.P("hips").GetDouble(), at + " hips");
            t.Exact(look.Role, e.P("role").Str(), at + " role");
        }

        [Test]
        public void LookSeedMatchesTheJs()
        {
            var t = new ErrorTracker("lookSeed", 0);
            foreach (var c in Json.P("lookSeed").EnumerateArray())
                t.Exact(Looks.LookSeed(c[0].GetString(), c[1].GetUInt32()), c[2].GetUInt32(), $"lookSeed({c[0].GetString()}, {c[1]})");
            t.Assert();
        }

        [Test]
        public void SlotLooksMatchTheJs()
        {
            var t = new ErrorTracker("lookFor", 0);
            foreach (var c in Json.P("lookFor").EnumerateArray())
            {
                string id = c.P("id").GetString();
                int generation = c.P("generation").GetInt32();
                var look = Looks.LookFor(id, generation, Looks.PedestrianCast[c.P("castIndex").GetInt32()], c.P("seed").GetDouble());
                Same(t, look, c.P("look"), $"{c.P("seed")} {id}#{generation}");
            }
            t.Assert();
        }

        [Test]
        public void FreeLooksAdoptionAndSlidersMatchTheJs()
        {
            var t = new ErrorTracker("free looks", 0);
            foreach (var c in Json.P("free").EnumerateArray())
            {
                var look = Looks.RollLook(CrowdRng.Look(c.P("seed").GetUInt32()).Next, null, c.P("role").Str());
                Same(t, look, c.P("look"), $"free {c.P("seed")}");
            }
            foreach (var c in Json.P("adopt").EnumerateArray())
            {
                var from = Looks.RollLook(CrowdRng.Look(c.P("from").GetUInt32()).Next, null);
                var cast = Looks.PedestrianCast[c.P("cast").GetInt32()];
                Same(t, Looks.AdoptLook(cast, from, c.P("seed").GetUInt32()), c.P("look"), $"adopt {c.P("from")} as {c.P("cast")}");
                t.Exact(Looks.CastMatch(cast, from), c.P("match").GetInt32(), $"castMatch {c.P("from")} {c.P("cast")}");
            }
            foreach (var (c, i) in Json.P("sliders").EnumerateArray().Select((c, i) => (c, i)))
            {
                var sliders = Looks.BodySliders(Looks.PedestrianCast[i]);
                var keys = c.EnumerateObject().ToList();
                t.Sequence(sliders.Keys.OrderBy(k => k, System.StringComparer.Ordinal), keys.Select(k => k.Name).OrderBy(k => k, System.StringComparer.Ordinal), $"sliders {i} keys");
                foreach (var k in keys) if (sliders.TryGetValue(k.Name, out double v)) t.Check(v, k.Value.GetDouble(), $"sliders {i} {k.Name}");
            }
            t.Assert();
        }
    }
}
