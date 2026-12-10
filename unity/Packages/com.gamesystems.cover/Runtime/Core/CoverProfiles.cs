using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameSystems.Cover
{
    /// <summary>
    /// cover-profiles.data.json (COVER_PLAN §4.2): police and criminals run one brain and differ only in these numbers.
    /// <see cref="Resolve"/> merges base, the profile, its wanted-star rules (every star key up to the current stars, in
    /// order) and the tier. Every weight stays within [-1, 1]; every scoring term is 0..1.
    /// </summary>
    public sealed class CoverProfiles
    {
        /// <summary>The recommended defaults (identical to Runtime/Data/cover-profiles.data.json; a test checks).</summary>
        public const string DefaultJson = @"{
  ""schema"": ""gamesystems.cover-profiles.v1"",
  ""hostility"": { ""police"": { ""criminal"": true, ""player"": ""wanted"" },
                 ""criminal"": { ""police"": true, ""rival"": true, ""player"": ""provoked"" } },
  ""base"": {
    ""weights"": { ""proximity"": 0.20, ""fire"": 0.40, ""protect"": 0.20, ""range"": 0.10, ""stay"": 0.15, ""ownCar"": 0.0,
                 ""civilianCar"": 0.0, ""roadblock"": 0.0, ""onRoad"": -0.10, ""crowd"": -0.10, ""secondary"": 0.20, ""angle"": 0.0 },
    ""preferredRange"": [8, 22], ""minThreatDistance"": 5, ""maxPathRatio"": 1.8,
    ""coverHold"": 1.4, ""peekMax"": 3.5, ""holdMax"": 12, ""blindFireShare"": 0.0, ""suppressSpread"": 2.0,
    ""boundStep"": 4, ""boundGap"": 2.5, ""flankersMax"": 1, ""rusherChance"": 0.0, ""reserveDiscipline"": 1.0,
    ""allowLow"": true, ""allowHigh"": true, ""noProtectFilter"": false, ""contactCover"": false, ""arrestOnQuietS"": 0,
    ""useCover"": ""always"", ""flank"": true, ""flankAfterS"": 0,
    ""confidence"": { ""base"": 0.7, ""perAlly"": 0.08, ""perAllyDown"": -0.2, ""perHpLost"": -0.004, ""suppression"": -0.2,
                    ""perStar"": 0.03, ""flee"": 0.2, ""surrender"": null, ""recover"": 0.02 }
  },
  ""profiles"": {
    ""police"": { ""extends"": ""base"", ""weights"": { ""ownCar"": 0.25, ""roadblock"": 0.2 }, ""minThreatDistance"": 7,
                ""blindFireShare"": 0.05, ""contactCover"": true, ""arrestOnQuietS"": 6,
                ""confidence"": { ""base"": 0.85, ""flee"": 0.0 },
                ""stars"": { ""1"": { ""useCover"": ""whenShotAt"", ""boundStep"": 0, ""flank"": false, ""holdMax"": 15 },
                           ""3"": { ""useCover"": ""always"", ""flank"": true, ""flankAfterS"": 8 },
                           ""4"": { ""holdMax"": 8, ""flankersMax"": 2 } } },
    ""criminal"": { ""extends"": ""base"", ""weights"": { ""fire"": 0.30, ""protect"": 0.15, ""stay"": 0.05, ""civilianCar"": 0.10 },
                  ""minThreatDistance"": 3, ""coverHold"": 0.9, ""peekMax"": 2.0, ""holdMax"": 20,
                  ""blindFireShare"": 0.45, ""suppressSpread"": 3.0, ""reserveDiscipline"": 0.6, ""rusherChance"": 0.10,
                  ""flankersMax"": 2,
                  ""confidence"": { ""base"": 0.55, ""perAllyDown"": -0.25, ""suppression"": -0.3, ""flee"": 0.25,
                                  ""surrender"": 0.12, ""recover"": 0.01 } },
    ""player"": { ""extends"": ""base"", ""noProtectFilter"": true, ""weights"": { ""proximity"": 0.6, ""angle"": 0.4 } }
  }
}
";

        readonly IDictionary<string, object> root;

        public CoverProfiles(string json = null)
        {
            root = CoverJson.Parse(json ?? DefaultJson) as IDictionary<string, object> ?? throw new FormatException("cover profiles: not an object");
            if (!(root.TryGetValue("schema", out var s) && (s as string) == "gamesystems.cover-profiles.v1"))
                throw new FormatException("cover profiles: schema is not gamesystems.cover-profiles.v1");
        }

        public IEnumerable<string> Names => ((IDictionary<string, object>)root["profiles"]).Keys;

        /// <summary>The hostility entry of faction <paramref name="a"/> toward <paramref name="b"/>: "true", "false", or a condition such as "wanted" or "provoked".</summary>
        public string Hostility(string a, string b)
        {
            if (!(root.TryGetValue("hostility", out var h) && h is IDictionary<string, object> hm && hm.TryGetValue(a, out var row) && row is IDictionary<string, object> r && r.TryGetValue(b, out var v)))
                return "false";
            return v is bool bv ? (bv ? "true" : "false") : v as string ?? "false";
        }

        public ResolvedProfile Resolve(string name, int stars = 0, TierSettings tier = null)
        {
            var profiles = (IDictionary<string, object>)root["profiles"];
            if (!profiles.TryGetValue(name, out var po) || !(po is IDictionary<string, object> p)) throw new KeyNotFoundException($"cover profiles: no profile '{name}'");
            var chain = new List<IDictionary<string, object>> { p };
            string ext = p.TryGetValue("extends", out var e0) ? e0 as string : null;
            for (int guard = 0; ext != null; guard++)
            {
                if (guard > 8) throw new FormatException($"cover profiles: '{name}' extends too deep");
                if (ext == "base") { chain.Insert(0, (IDictionary<string, object>)root["base"]); break; }
                if (!(profiles.TryGetValue(ext, out var x) && x is IDictionary<string, object> parent)) throw new KeyNotFoundException($"cover profiles: '{name}' extends unknown '{ext}'");
                chain.Insert(0, parent);
                ext = parent.TryGetValue("extends", out var e1) ? e1 as string : null;
            }
            var merged = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var layer in chain) Merge(merged, layer);
            if (p.TryGetValue("stars", out var so) && so is IDictionary<string, object> starRules)
            {
                var keys = new List<int>();
                foreach (var k in starRules.Keys) keys.Add(int.Parse(k, CultureInfo.InvariantCulture));
                keys.Sort();
                foreach (int k in keys)
                    if (k <= stars) Merge(merged, (IDictionary<string, object>)starRules[k.ToString(CultureInfo.InvariantCulture)]);
            }
            merged.Remove("extends");
            merged.Remove("stars");
            var r = new ResolvedProfile { name = name, stars = stars };
            CoverJson.Bind(r, merged);
            r.Tier = tier;
            foreach (var kv in r.weights)
                if (kv.Value < -1 || kv.Value > 1) throw new FormatException($"cover profiles: weight {name}.{kv.Key} = {kv.Value} is outside [-1, 1]");
            return r;
        }

        static void Merge(SortedDictionary<string, object> into, IDictionary<string, object> layer)
        {
            foreach (var kv in layer)
            {
                if (kv.Value is IDictionary<string, object> sub && into.TryGetValue(kv.Key, out var existing) && existing is SortedDictionary<string, object> ex)
                    Merge(ex, sub);
                else if (kv.Value is IDictionary<string, object> sub2)
                {
                    var copy = new SortedDictionary<string, object>(StringComparer.Ordinal);
                    Merge(copy, sub2);
                    into[kv.Key] = copy;
                }
                else into[kv.Key] = kv.Value;
            }
        }
    }

    /// <summary>One resolved profile: base + profile + star rules (+ the tier settings it runs under).</summary>
    public sealed class ResolvedProfile
    {
        public string name;
        public int stars;
        public Dictionary<string, double> weights = new Dictionary<string, double>(StringComparer.Ordinal);
        public double[] preferredRange = { 8, 22 };
        public double minThreatDistance = 5, maxPathRatio = 1.8, coverHold = 1.4, peekMax = 3.5, holdMax = 12, blindFireShare,
            suppressSpread = 2.0, boundStep = 4, boundGap = 2.5, rusherChance, reserveDiscipline = 1.0, arrestOnQuietS, flankAfterS;
        public int flankersMax = 1;
        public bool allowLow = true, allowHigh = true, noProtectFilter, contactCover, flank = true;
        /// <summary>"always" or "whenShotAt".</summary>
        public string useCover = "always";
        public Confidence confidence = new Confidence();

        [NonBound] public TierSettings Tier;

        public double W(string term) => weights.TryGetValue(term, out var w) ? w : 0;
    }

    public sealed class Confidence
    {
        public double @base = 0.7, perAlly, perAllyDown, perHpLost, suppression, perStar, flee, recover;
        /// <summary>NaN when the profile never surrenders (JSON null).</summary>
        public double surrender = double.NaN;
    }

    /// <summary>Marks a public field the JSON binder and flattener skip.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class NonBoundAttribute : Attribute { }
}
