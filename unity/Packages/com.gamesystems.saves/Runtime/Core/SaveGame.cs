using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameSystems.Saves
{
    /// <summary>A place in the host's world frame (metres) and a heading (radians). The kit does not care which frame; the host
    /// writes and reads its own (OpenCity: the JS frame, x east, z south, yaw 0 along +z).</summary>
    public struct SavedPlace
    {
        public double X, Y, Z, Yaw;
        public SavedPlace(double x, double y, double z, double yaw) { X = x; Y = y; Z = z; Yaw = yaw; }
    }

    /// <summary>A gun the player carries: its slot (1..N), its id and its ammunition.</summary>
    public sealed class SavedWeapon
    {
        public int Slot;
        public string Id;
        public int Rounds, Reserve;
    }

    /// <summary>A story mission and how often it was passed.</summary>
    public sealed class SavedMission
    {
        public string Id;
        public int Passes;
    }

    /// <summary>A car the player keeps: its model, its paint and where it stands.</summary>
    public sealed class SavedCar
    {
        /// <summary>Before there is ownership: the car the player last drove.</summary>
        public const string LastDriven = "last-driven";
        public const string Owned = "owned";

        public string Model;
        /// <summary>A CSS hex colour ("#396c6b"); null: the model's own.</summary>
        public string Paint;
        public SavedPlace Place;
        /// <summary><see cref="LastDriven"/> or <see cref="Owned"/>.</summary>
        public string Role = LastDriven;
    }

    /// <summary>
    /// One save, GTA style and minimal: where the player stands, his cash, health and armour, his guns and their ammunition, the
    /// story missions passed, and his cars with where they are parked. Nothing of the world round him (traffic, people, the
    /// wanted level, a running mission) is kept: a load starts it afresh. The file carries <see cref="Version"/>; a file of
    /// another version is not read (no migration).
    /// </summary>
    public sealed class SaveGame
    {
        /// <summary>The file format's version. A save of any other version is refused (<see cref="SaveStatus.OtherVersion"/>).</summary>
        public const int Version = 1;
        public const string Schema = "gamesystems.save";

        /// <summary>What made it: a save chosen from a menu, the quick-save key, or a mission passed.</summary>
        public const string ByMenu = "menu", ByQuickSave = "quick", ByMission = "mission";

        /// <summary><see cref="ByMenu"/>, <see cref="ByQuickSave"/> or <see cref="ByMission"/>.</summary>
        public string Made = ByMenu;
        /// <summary>A line for a slot list ("Mission passed: Corner Courier"); may be null.</summary>
        public string Note;
        public DateTime SavedUtc;
        /// <summary>Time played up to the save (s).</summary>
        public double PlaySeconds;
        /// <summary>Where the player was, as the host names it (a district); may be null.</summary>
        public string Area;

        public SavedPlace Player;
        public double Health, Armour;
        public int Cash;
        public readonly List<SavedWeapon> Weapons = new List<SavedWeapon>();
        public readonly List<SavedMission> Missions = new List<SavedMission>();
        public readonly List<SavedCar> Cars = new List<SavedCar>();
        /// <summary>Marks the host keeps per save, plain ids in ordinal order (OpenCity: the first-run tips already shown,
        /// "tip.cars"; see <see cref="FirstRunTips"/>). Written only when there are any, so a save without them reads, and
        /// writes, exactly as before (same <see cref="Version"/>, no migration); a missing or malformed "flags" reads as none.</summary>
        public readonly SortedSet<string> Flags = new SortedSet<string>(StringComparer.Ordinal);

        /// <summary>The passes of mission <paramref name="id"/> (0: never passed).</summary>
        public int Passes(string id)
        {
            foreach (var m in Missions) if (m.Id == id) return m.Passes;
            return 0;
        }

        /// <summary>Missions passed at least once.</summary>
        public int MissionsPassed
        {
            get
            {
                int n = 0;
                foreach (var m in Missions) if (m.Passes > 0) n++;
                return n;
            }
        }

        // ---- JSON ----

        /// <summary>The save as a JSON tree (<see cref="SaveJson.Write"/> makes the file's text).</summary>
        public Dictionary<string, object> ToTree()
        {
            var weapons = new List<object>();
            foreach (var w in Weapons)
                weapons.Add(new Dictionary<string, object> { ["slot"] = w.Slot, ["id"] = w.Id, ["rounds"] = w.Rounds, ["reserve"] = w.Reserve });
            var missions = new List<object>();
            foreach (var m in Missions)
                missions.Add(new Dictionary<string, object> { ["id"] = m.Id, ["passes"] = m.Passes });
            var cars = new List<object>();
            foreach (var c in Cars)
                cars.Add(new Dictionary<string, object> { ["model"] = c.Model, ["paint"] = c.Paint, ["role"] = c.Role, ["place"] = Tree(c.Place) });
            var tree = new Dictionary<string, object>
            {
                ["schema"] = Schema,
                ["version"] = Version,
                ["made"] = Made,
                ["note"] = Note,
                ["savedUtc"] = SavedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["playSeconds"] = Math.Round(PlaySeconds, 1),
                ["area"] = Area,
                ["player"] = new Dictionary<string, object>
                {
                    ["place"] = Tree(Player),
                    ["health"] = Health,
                    ["armour"] = Armour,
                    ["cash"] = Cash,
                    ["weapons"] = weapons,
                },
                ["missions"] = missions,
                ["cars"] = cars,
            };
            if (Flags.Count > 0)
            {
                var flags = new List<object>();
                foreach (string f in Flags) flags.Add(f);
                tree["flags"] = flags;
            }
            return tree;
        }

        public string ToJson() => SaveJson.Write(ToTree());

        static Dictionary<string, object> Tree(SavedPlace p) => new Dictionary<string, object> { ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z, ["yaw"] = p.Yaw };

        /// <summary>
        /// Reads a save's text. <see cref="FormatException"/> when it is not JSON or lacks what a save must have (the schema, the
        /// player's place, finite numbers); <see cref="SaveVersionException"/> when its version is not <see cref="Version"/>.
        /// </summary>
        public static SaveGame FromJson(string text)
        {
            if (!(SaveJson.Parse(text) is Dictionary<string, object> root)) throw new FormatException("a save is a JSON object");
            if (Str(root, "schema") != Schema) throw new FormatException($"not a save (schema {Str(root, "schema") ?? "missing"})");
            if (!root.TryGetValue("version", out object v) || !(v is double version) || version != Math.Floor(version)) throw new FormatException("the save has no version");
            if ((int)version != Version) throw new SaveVersionException((int)version);
            var save = new SaveGame
            {
                Made = Str(root, "made") ?? ByMenu,
                Note = Str(root, "note"),
                PlaySeconds = Math.Max(0, Num(root, "playSeconds", 0)),
                Area = Str(root, "area"),
            };
            string when = Str(root, "savedUtc");
            if (when != null && DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime utc))
                save.SavedUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            if (!(Get(root, "player") is Dictionary<string, object> player)) throw new FormatException("the save has no player");
            save.Player = Place(Get(player, "place"), "the player's place");
            save.Health = Num(player, "health", double.NaN);
            save.Armour = Num(player, "armour", 0);
            if (!(save.Health > 0)) throw new FormatException("the save's health is not above 0");
            if (save.Armour < 0) throw new FormatException("the save's armour is below 0");
            double cash = Num(player, "cash", 0);
            if (cash < 0 || cash > int.MaxValue) throw new FormatException("the save's cash is out of range");
            save.Cash = (int)cash;
            foreach (var w in Objects(player, "weapons"))
            {
                string id = Str(w, "id");
                if (string.IsNullOrEmpty(id)) continue;
                save.Weapons.Add(new SavedWeapon { Slot = Int(w, "slot"), Id = id, Rounds = Int(w, "rounds"), Reserve = Int(w, "reserve") });
            }
            foreach (var m in Objects(root, "missions"))
            {
                string id = Str(m, "id");
                if (string.IsNullOrEmpty(id)) continue;
                save.Missions.Add(new SavedMission { Id = id, Passes = Int(m, "passes") });
            }
            foreach (var c in Objects(root, "cars"))
            {
                string model = Str(c, "model");
                if (string.IsNullOrEmpty(model)) continue;
                save.Cars.Add(new SavedCar { Model = model, Paint = Str(c, "paint"), Role = Str(c, "role") ?? SavedCar.LastDriven, Place = Place(Get(c, "place"), "a car's place") });
            }
            if (Get(root, "flags") is List<object> marks)
                foreach (object f in marks)
                    if (f is string id && id.Length > 0) save.Flags.Add(id);
            return save;
        }

        static object Get(Dictionary<string, object> map, string key) => map.TryGetValue(key, out object v) ? v : null;
        static string Str(Dictionary<string, object> map, string key) => Get(map, key) as string;

        static double Num(Dictionary<string, object> map, string key, double fallback)
        {
            object v = Get(map, key);
            if (v == null) return fallback;
            if (!(v is double d) || double.IsNaN(d) || double.IsInfinity(d)) throw new FormatException($"'{key}' is not a number");
            return d;
        }

        static int Int(Dictionary<string, object> map, string key)
        {
            double d = Num(map, key, 0);
            return d <= 0 ? 0 : d >= int.MaxValue ? int.MaxValue : (int)Math.Floor(d);
        }

        static SavedPlace Place(object value, string what)
        {
            if (!(value is Dictionary<string, object> p)) throw new FormatException(what + " is missing");
            double x = Num(p, "x", double.NaN), z = Num(p, "z", double.NaN);
            if (double.IsNaN(x) || double.IsNaN(z)) throw new FormatException(what + " lacks x or z");
            return new SavedPlace(x, Num(p, "y", 0), z, Num(p, "yaw", 0));
        }

        static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> map, string key)
        {
            object v = Get(map, key);
            if (v == null) yield break;
            if (!(v is List<object> list)) throw new FormatException($"'{key}' is not a list");
            foreach (object item in list)
                if (item is Dictionary<string, object> o) yield return o;
                else throw new FormatException($"an entry of '{key}' is not an object");
        }
    }

    /// <summary>A save of another file version than this kit's <see cref="SaveGame.Version"/> (no migration).</summary>
    public sealed class SaveVersionException : Exception
    {
        public readonly int FileVersion;
        public SaveVersionException(int version)
            : base(version > SaveGame.Version ? $"made by a newer game (save version {version}, this game reads {SaveGame.Version})" : $"made by an older game (save version {version}, this game reads {SaveGame.Version})")
        {
            FileVersion = version;
        }
    }
}
