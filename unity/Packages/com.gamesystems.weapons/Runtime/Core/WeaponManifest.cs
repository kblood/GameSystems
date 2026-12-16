using System;
using System.Collections.Generic;

namespace GameSystems.Weapons
{
    /// <summary>A point in the weapon frame of export/weapons (glTF: metres, +Y up, -Z muzzle, +X right).</summary>
    public readonly struct WeaponPoint
    {
        public readonly double X, Y, Z;
        public WeaponPoint(double x, double y, double z) { X = x; Y = y; Z = z; }
        public override string ToString() => FormattableString.Invariant($"({X}, {Y}, {Z})");
    }

    /// <summary>One weapon of the manifest: what a host needs to show, hold, switch and fire it.</summary>
    public sealed class WeaponInfo
    {
        public string Id, Name, Kind, Class, Slot, AnimClass, Holster, Licence;
        public int Hands;
        /// <summary>The model file per LOD level (lod0 first), as named in export/weapons.</summary>
        public string[] Models;
        /// <summary>Sockets by role (grip_primary, grip_support, muzzle, sight_rear, ...), weapon frame.</summary>
        public Dictionary<string, WeaponPoint> Anchors = new Dictionary<string, WeaponPoint>();
        /// <summary>Bounds in the weapon frame.</summary>
        public WeaponPoint Min, Max;
        /// <summary>Firearm handling (seconds; move speed factor); 0 for weapons without them.</summary>
        public double AimTime, SwapTime, MoveSpeed = 1;
        /// <summary>Firearm only: rounds in the magazine, seconds between shots.</summary>
        public int Capacity;
        public double Interval;
        /// <summary>The sound bank names (shot, mechanism, dry) the host maps to its clips; null when absent.</summary>
        public string ShotSound, MechanismSound, DrySound;
        /// <summary>The gunshot bank (audio/gunshots layer files) and the hearing radius in metres (catalog sound.loudness; 0: none).</summary>
        public string SoundBank;
        public double Loudness;
        /// <summary>The gunshot layer mix (null: <see cref="GunshotProfile.Default"/>).</summary>
        public GunshotProfile SoundMix;
        /// <summary>Firearm only: how it shoots (null for weapons without a firearm block).</summary>
        public FirearmStats Fire;
        public bool Firearm => Kind == "firearm";

        public bool TryAnchor(string role, out WeaponPoint point) => Anchors.TryGetValue(role, out point);
    }

    /// <summary>
    /// The GameSystems weapon manifest (export/weapons/manifest.json, schema gamesystems.weapon-manifest.v1, written by
    /// extensions/weapons/tools/manifest.mjs), read without an engine: ids, names, classes and slot groups, sockets, bounds,
    /// model files per LOD and the firearm handling numbers. A host may ship a subset of the weapons with the same schema.
    /// </summary>
    public sealed class WeaponManifest
    {
        public const string Schema = "gamesystems.weapon-manifest.v1";

        readonly Dictionary<string, WeaponInfo> byId = new Dictionary<string, WeaponInfo>(StringComparer.Ordinal);
        public IReadOnlyList<WeaponInfo> Weapons { get; }

        WeaponManifest(List<WeaponInfo> list)
        {
            Weapons = list;
            foreach (var w in list) byId[w.Id] = w;
        }

        public WeaponInfo Get(string id) => id != null && byId.TryGetValue(id, out var w) ? w : null;
        public bool Has(string id) => Get(id) != null;

        public static WeaponManifest Parse(string json)
        {
            if (!(WeaponJson.Parse(json) is Dictionary<string, object> root)) throw new FormatException("weapon manifest: not an object");
            if (Str(root, "schema") != Schema) throw new FormatException($"weapon manifest: schema {Str(root, "schema") ?? "(none)"}, want {Schema}");
            if (!(Opt(root, "weapons") is List<object> weapons)) throw new FormatException("weapon manifest: no weapons array");
            var list = new List<WeaponInfo>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (object o in weapons)
            {
                if (!(o is Dictionary<string, object> w)) throw new FormatException("weapon manifest: a weapon is not an object");
                var info = Read(w);
                if (!seen.Add(info.Id)) throw new FormatException($"weapon manifest: {info.Id} twice");
                list.Add(info);
            }
            return new WeaponManifest(list);
        }

        static WeaponInfo Read(Dictionary<string, object> w)
        {
            string id = Str(w, "id");
            if (string.IsNullOrEmpty(id)) throw new FormatException("weapon manifest: a weapon has no id");
            var info = new WeaponInfo
            {
                Id = id, Name = Str(w, "name") ?? id, Kind = Str(w, "kind"), Class = Str(w, "class"), Slot = Str(w, "slot"),
                AnimClass = Str(w, "animClass"), Holster = Str(w, "holster"), Licence = Str(w, "licence"),
                Hands = (int)Num(w, "hands", 1),
            };
            var models = new List<string>();
            if (Opt(w, "lods") is List<object> lods)
                foreach (object l in lods) if (l is Dictionary<string, object> lod && Str(lod, "file") is string file) models.Add(file);
            if (models.Count == 0) throw new FormatException($"weapon manifest: {id} has no model");
            info.Models = models.ToArray();
            if (Opt(w, "anchors") is Dictionary<string, object> anchors)
                foreach (var kv in anchors)
                    if (kv.Value is Dictionary<string, object> a && Point(Opt(a, "position")) is WeaponPoint p) info.Anchors[kv.Key] = p;
            if (Opt(w, "bounds") is Dictionary<string, object> b)
            {
                info.Min = Point(Opt(b, "min")) ?? default;
                info.Max = Point(Opt(b, "max")) ?? default;
            }
            if (Opt(w, "firearm") is Dictionary<string, object> f)
            {
                info.Capacity = (int)Num(f, "capacity", 0);
                info.Interval = Num(f, "interval", 0);
                info.Fire = FirearmStats.Read(f, info.Capacity, info.Interval);
                if (Opt(f, "handling") is Dictionary<string, object> h)
                {
                    info.AimTime = Num(h, "aimTime", 0);
                    info.SwapTime = Num(h, "swapTime", 0);
                    info.MoveSpeed = Num(h, "moveSpeed", 1);
                }
            }
            if (Opt(w, "sounds") is Dictionary<string, object> s)
            {
                info.ShotSound = Str(s, "shot");
                info.MechanismSound = Str(s, "mechanism");
                info.DrySound = Str(s, "dry");
                info.SoundBank = Str(s, "bank");
                info.Loudness = Num(s, "loudness", 0);
                if (Opt(s, "mix") is Dictionary<string, object> mix) info.SoundMix = GunshotProfile.Read(mix);
            }
            if (info.Firearm && !info.Anchors.ContainsKey("grip_primary")) throw new FormatException($"weapon manifest: firearm {id} has no grip_primary socket");
            return info;
        }

        internal static object Opt(Dictionary<string, object> o, string key) => o.TryGetValue(key, out object v) ? v : null;
        internal static string Str(Dictionary<string, object> o, string key) => Opt(o, key) as string;
        internal static double Num(Dictionary<string, object> o, string key, double fallback) => Opt(o, key) is double d ? d : fallback;

        static WeaponPoint? Point(object o)
        {
            if (!(o is List<object> l) || l.Count != 3 || !(l[0] is double x) || !(l[1] is double y) || !(l[2] is double z)) return null;
            return new WeaponPoint(x, y, z);
        }
    }
}
