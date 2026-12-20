using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameSystems.Missions
{
    /// <summary>The objective types the runner knows (OpenCity src/game/missions/runner.js evaluateObjective).</summary>
    public static class ObjectiveTypes
    {
        public const string Go = "go", Enter = "enter", Deliver = "deliver", Follow = "follow", Chase = "chase", Escape = "escape",
            LoseWanted = "loseWanted", Eliminate = "eliminate", Survive = "survive",
            // 0.2.0, beyond OpenCity's runner.js: raise the wanted level to `stars` (default 1).
            Heat = "heat";
        public static readonly string[] All = { Go, Enter, Deliver, Follow, Chase, Escape, LoseWanted, Eliminate, Survive, Heat };
        public static bool Known(string type) => Array.IndexOf(All, type) >= 0;
    }

    /// <summary>One objective of an exported mission. Optional numbers are null when the export leaves them out.</summary>
    public sealed class ObjectiveDefinition
    {
        public int Index;
        public string Type;
        /// <summary>The mission anchor this objective happens at (<c>&lt;mission&gt;/&lt;index&gt;</c>), or null (enter, a moving target).</summary>
        public string Anchor;
        public string Text, Dialogue;
        /// <summary>Arrival radius in metres; null means the runner default (9).</summary>
        public double? Radius;
        /// <summary>Time limit in seconds; null means none (the engine's 0).</summary>
        public double? Limit;
        /// <summary>survive: how long to stay alive.</summary>
        public double? Seconds;
        /// <summary>The mission car's minimum health (0..1) the host enforces.</summary>
        public double? MinHealth;
        /// <summary>heat: the wanted stars to reach; null means 1.</summary>
        public double? Stars;
        public bool InVehicle, Heat, HeatOnRetry, Rival;
        /// <summary>Who or what the objective is about: "vehicle", "actor", "rival" (or null).</summary>
        public string Target;
        /// <summary>A scripted actor the host spawns for this objective: "guard", "contact" (or null).</summary>
        public string Actor;
        /// <summary>Every field as exported, for host features this kit does not model.</summary>
        public Dictionary<string, object> Fields;
    }

    public sealed class MissionVehicle
    {
        public string Model, Anchor;
        public bool Locked;
    }

    public sealed class MissionDefinition
    {
        public string Id, Name, Contact;
        public int Payout;
        public bool Repeat;
        /// <summary>The start ring's mission anchor.</summary>
        public string Start;
        /// <summary>The mission car, or null.</summary>
        public MissionVehicle Vehicle;
        public IReadOnlyList<ObjectiveDefinition> Objectives;
    }

    /// <summary>A named mission point. Legacy is the browser build's position (JS frame); Nearest the closest named city anchor.</summary>
    public sealed class MissionAnchor
    {
        public string Name, Kind;
        public int GridX, GridZ;
        public double X, Y, Z;
        public string NearestName;
        public double NearestDistance;
    }

    /// <summary>The runner and host numbers that are code in the JS, carried by the export so drift is visible.</summary>
    public sealed class MissionRules
    {
        public double DefaultRadius, ClearSeconds, DeliverMaxSpeed, FollowTargetRadius, EscapeRadius, StartRadius;
        public int RepeatStep, RepeatMaxCount;
        public double FollowOffsetZ, VehicleOffsetX;
        public double[] SidewalkOffset;
    }

    /// <summary>
    /// The missions OpenCity exports (`node tools/mission-export.mjs`, schema opencity.missions-export.v1), validated on load:
    /// unique ids, known objective types, every anchor reference resolves, numbers in range.
    /// </summary>
    public sealed class MissionCatalog
    {
        public const string Schema = "opencity.missions-export.v1";

        public MissionRules Rules { get; private set; }
        public IReadOnlyList<MissionDefinition> Missions { get; private set; }
        public IReadOnlyDictionary<string, MissionAnchor> Anchors { get; private set; }

        public MissionDefinition Find(string id)
        {
            foreach (var mission in Missions) if (mission.Id == id) return mission;
            return null;
        }

        public MissionAnchor Anchor(string name) =>
            name != null && Anchors.TryGetValue(name, out MissionAnchor anchor) ? anchor : null;

        public static MissionCatalog Parse(string json) => FromJson(MissionJson.Parse(json));

        public static MissionCatalog FromJson(object tree)
        {
            var root = Obj(tree, "export");
            string schema = Str(root, "schema", true);
            if (schema != Schema) throw new FormatException($"Unsupported mission export schema {schema}");

            var r = Obj(Req(root, "rules"), "rules");
            var bonus = Obj(Req(r, "repeatBonus"), "rules.repeatBonus");
            var offset = Arr(Req(r, "sidewalkOffset"), "rules.sidewalkOffset");
            var rules = new MissionRules
            {
                DefaultRadius = Num(r, "defaultRadius").Value, ClearSeconds = Num(r, "clearSeconds").Value,
                DeliverMaxSpeed = Num(r, "deliverMaxSpeed").Value, FollowTargetRadius = Num(r, "followTargetRadius").Value,
                EscapeRadius = Num(r, "escapeRadius").Value, StartRadius = Num(r, "startRadius").Value,
                RepeatStep = Int(bonus, "step"), RepeatMaxCount = Int(bonus, "maxCount"),
                FollowOffsetZ = Num(r, "followOffsetZ").Value, VehicleOffsetX = Num(r, "vehicleOffsetX").Value,
                SidewalkOffset = new[] { D(offset, 0), D(offset, 1), D(offset, 2) },
            };

            var anchors = new Dictionary<string, MissionAnchor>(StringComparer.Ordinal);
            foreach (object item in Arr(Req(root, "anchors"), "anchors"))
            {
                var a = Obj(item, "anchor");
                var grid = Arr(Req(a, "grid"), "anchor.grid");
                var legacy = Arr(Req(a, "legacy"), "anchor.legacy");
                var anchor = new MissionAnchor
                {
                    Name = Str(a, "name", true), Kind = Str(a, "kind", true),
                    GridX = (int)D(grid, 0), GridZ = (int)D(grid, 1), X = D(legacy, 0), Y = D(legacy, 1), Z = D(legacy, 2),
                };
                if (a.TryGetValue("nearest", out object near) && near is Dictionary<string, object> n)
                {
                    anchor.NearestName = Str(n, "name", true);
                    anchor.NearestDistance = Num(n, "distance").Value;
                }
                if (anchor.Kind != "walk" && anchor.Kind != "drive" && anchor.Kind != "vehicle") throw new FormatException($"{anchor.Name}: unknown anchor kind {anchor.Kind}");
                if (anchors.ContainsKey(anchor.Name)) throw new FormatException($"duplicate anchor {anchor.Name}");
                anchors.Add(anchor.Name, anchor);
            }

            var missions = new List<MissionDefinition>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (object item in Arr(Req(root, "missions"), "missions"))
            {
                var m = Obj(item, "mission");
                var mission = new MissionDefinition
                {
                    Id = Str(m, "id", true), Name = Str(m, "name", true), Contact = Str(m, "contact", true),
                    Payout = Int(m, "payout"), Repeat = Bool(m, "repeat"), Start = Str(m, "start", true),
                };
                if (!ids.Add(mission.Id)) throw new FormatException($"duplicate mission {mission.Id}");
                if (mission.Payout < 0) throw new FormatException($"{mission.Id}: negative payout");
                Resolve(anchors, mission.Start, mission.Id);
                if (m.TryGetValue("vehicle", out object v) && v != null)
                {
                    var vehicle = Obj(v, "vehicle");
                    mission.Vehicle = new MissionVehicle { Model = Str(vehicle, "model", true), Anchor = Str(vehicle, "anchor", true), Locked = Bool(vehicle, "locked") };
                    Resolve(anchors, mission.Vehicle.Anchor, mission.Id);
                }
                var objectives = new List<ObjectiveDefinition>();
                foreach (object o in Arr(Req(m, "objectives"), "objectives"))
                {
                    var f = Obj(o, "objective");
                    var objective = new ObjectiveDefinition
                    {
                        Index = Int(f, "index"), Type = Str(f, "type", true), Anchor = Str(f, "anchor", false),
                        Text = Str(f, "text", false), Dialogue = Str(f, "dialogue", false),
                        Radius = Num(f, "radius", false), Limit = Num(f, "limit", false), Seconds = Num(f, "seconds", false),
                        MinHealth = Num(f, "minHealth", false), Stars = Num(f, "stars", false),
                        InVehicle = Bool(f, "inVehicle"), Heat = Bool(f, "heat"), HeatOnRetry = Bool(f, "heatOnRetry"), Rival = Bool(f, "rival"),
                        Target = Str(f, "target", false), Actor = Str(f, "actor", false), Fields = f,
                    };
                    if (objective.Index != objectives.Count) throw new FormatException($"{mission.Id}: objective {objectives.Count} has index {objective.Index}");
                    if (!ObjectiveTypes.Known(objective.Type)) throw new FormatException($"{mission.Id}: unknown objective type {objective.Type}");
                    if (objective.Limit is double limit && (limit < 0 || limit > 86400)) throw new FormatException($"{mission.Id}/{objective.Index}: limit out of range");
                    if (objective.Stars is double stars && (stars < 1 || stars > 5)) throw new FormatException($"{mission.Id}/{objective.Index}: stars out of range");
                    if (objective.Anchor != null) Resolve(anchors, objective.Anchor, mission.Id);
                    objectives.Add(objective);
                }
                if (objectives.Count == 0) throw new FormatException($"{mission.Id}: no objectives");
                mission.Objectives = objectives;
                missions.Add(mission);
            }
            return new MissionCatalog { Rules = rules, Missions = missions, Anchors = anchors };
        }

        static void Resolve(Dictionary<string, MissionAnchor> anchors, string name, string mission)
        {
            if (!anchors.ContainsKey(name)) throw new FormatException($"{mission}: unknown anchor {name}");
        }

        static Dictionary<string, object> Obj(object value, string what) =>
            value as Dictionary<string, object> ?? throw new FormatException($"{what} must be an object");

        static List<object> Arr(object value, string what) => value as List<object> ?? throw new FormatException($"{what} must be an array");

        static object Req(Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out object value) ? value : throw new FormatException($"missing {key}");

        static string Str(Dictionary<string, object> map, string key, bool required)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                if (required) throw new FormatException($"missing {key}");
                return null;
            }
            return value as string ?? throw new FormatException($"{key} must be a string");
        }

        static double? Num(Dictionary<string, object> map, string key, bool required = true)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                if (required) throw new FormatException($"missing {key}");
                return null;
            }
            if (!(value is double d) || double.IsNaN(d) || double.IsInfinity(d)) throw new FormatException($"{key} must be a finite number");
            return d;
        }

        static int Int(Dictionary<string, object> map, string key)
        {
            double d = Num(map, key).Value;
            if (d != Math.Floor(d) || Math.Abs(d) > int.MaxValue) throw new FormatException($"{key} must be an integer, got {d.ToString(CultureInfo.InvariantCulture)}");
            return (int)d;
        }

        static bool Bool(Dictionary<string, object> map, string key)
        {
            if (!map.TryGetValue(key, out object value) || value == null) return false;
            return value is bool b ? b : throw new FormatException($"{key} must be a boolean");
        }

        static double D(List<object> list, int index) =>
            index < list.Count && list[index] is double d ? d : throw new FormatException($"coordinate {index} must be a number");
    }
}
