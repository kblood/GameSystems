using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    /// <summary>Turns golden JSON into kit inputs (JSON trees, worlds, objectives) and kit outputs into comparable readouts.</summary>
    public static class Readouts
    {
        public static string GoldenPath(string file) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens", file);

        public static MissionCatalog Catalog() => MissionCatalog.Parse(File.ReadAllText(GoldenPath("missions.export.json")));

        public static JsonElement P(this JsonElement e, string name) => e.GetProperty(name);

        public static bool Has(this JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind != JsonValueKind.Null;

        /// <summary>A golden value as a MissionJson tree.</summary>
        public static object Tree(JsonElement e) => MissionJson.Parse(e.GetRawText());

        public static WorldPoint? Point(JsonElement e)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            double y = e.TryGetProperty("y", out JsonElement yv) ? yv.GetDouble() : 0;
            return new WorldPoint(e.P("x").GetDouble(), y, e.P("z").GetDouble());
        }

        static string Id(JsonElement e) => e.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;

        public static MissionWorld World(JsonElement e)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            var world = new MissionWorld
            {
                Position = e.TryGetProperty("position", out JsonElement position) ? Point(position) : null,
                Point = e.TryGetProperty("point", out JsonElement point) ? Point(point) : null,
                Stars = e.P("stars").GetDouble(),
                WantedSeen = e.P("wantedSeen").GetBoolean(),
            };
            if (e.Has("target"))
            {
                JsonElement t = e.P("target");
                world.Target = new WorldTarget { Id = Id(t), Position = t.TryGetProperty("position", out JsonElement tp) ? Point(tp) : null };
            }
            if (e.Has("driving"))
            {
                JsonElement d = e.P("driving");
                world.Driving = new WorldDriving { Id = Id(d), Speed = d.P("speed").GetDouble() };
            }
            var enemies = new List<WorldEnemy>();
            if (e.TryGetProperty("enemies", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                foreach (JsonElement enemy in list.EnumerateArray())
                    enemies.Add(enemy.ValueKind == JsonValueKind.Object ? new WorldEnemy { Alive = enemy.P("alive").GetBoolean() } : null);
            world.Enemies = enemies;
            return world;
        }

        /// <summary>An objective given as a loose JS object (the evaluate goldens), not as an export entry.</summary>
        public static ObjectiveDefinition Objective(JsonElement e)
        {
            double? Num(string name) => e.Has(name) ? e.P(name).GetDouble() : (double?)null;
            string Str(string name) => e.Has(name) ? e.P(name).GetString() : null;
            bool Flag(string name) => e.Has(name) && e.P(name).GetBoolean();
            return new ObjectiveDefinition
            {
                Type = Str("type"), Radius = Num("radius"), Seconds = Num("seconds"), MinHealth = Num("minHealth"), Limit = Num("limit"),
                InVehicle = Flag("inVehicle"), Target = Str("target"), Actor = Str("actor"),
            };
        }

        public static FailureFacts Facts(JsonElement e)
        {
            var facts = new FailureFacts { Dead = e.P("dead").GetBoolean(), Arrested = e.P("arrested").GetBoolean(), Vehicle = e.P("vehicle").GetBoolean() };
            if (e.Has("target")) facts.Target = new VehicleFacts { Destroyed = e.P("target").P("destroyed").GetBoolean(), Health = e.P("target").P("health").GetDouble() };
            if (e.Has("person")) facts.Person = new ActorFacts { Alive = e.P("person").P("alive").GetBoolean() };
            return facts;
        }

        public static List<object> Event(string name, MissionRunState state) => new List<object> { name, state.ToJson() };
    }
}
