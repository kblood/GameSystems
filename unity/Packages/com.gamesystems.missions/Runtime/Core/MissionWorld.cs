using System;
using System.Collections.Generic;

namespace GameSystems.Missions
{
    /// <summary>A world point in the JS frame (x east, z south, metres). Only x and z matter to the objectives.</summary>
    public readonly struct WorldPoint
    {
        public readonly double X, Y, Z;
        public WorldPoint(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    /// <summary>Who the objective is about: the mission car, a scripted actor, the rival car. Ids compare by value; null ids match each other.</summary>
    public sealed class WorldTarget
    {
        public string Id;
        public WorldPoint? Position;
    }

    /// <summary>The car the player is driving, or null on foot.</summary>
    public sealed class WorldDriving
    {
        public string Id;
        public double Speed;
    }

    public sealed class WorldEnemy
    {
        public bool Alive;
    }

    /// <summary>
    /// What the host reports to the runner each evaluated step (OpenCity index.js world()): the player, the current objective's
    /// point, its target, the car being driven, wanted stars, whether the player was wanted since the objective began, enemies.
    /// </summary>
    public sealed class MissionWorld
    {
        public WorldPoint? Position;
        public WorldPoint? Point;
        public WorldTarget Target;
        public WorldDriving Driving;
        public double Stars;
        public bool WantedSeen;
        /// <summary>The objective's enemies; an entry may be null (an actor that is gone).</summary>
        public IReadOnlyList<WorldEnemy> Enemies = Array.Empty<WorldEnemy>();
    }

    /// <summary>The JS objective predicates (OpenCity src/game/missions/runner.js evaluateObjective), distances by V8's Math.hypot.</summary>
    public static class Objectives
    {
        public const double DefaultRadius = 9, DeliverMaxSpeed = 2, FollowTargetRadius = 2, EscapeRadius = 18;

        /// <summary>The stars a heat objective asks for (its <c>stars</c>, default 1).</summary>
        public static double HeatStars(ObjectiveDefinition objective) => objective?.Stars ?? 1;

        static bool Near(WorldPoint? a, WorldPoint? b, double radius) =>
            a.HasValue && b.HasValue && JsHypot.Of(a.Value.X - b.Value.X, a.Value.Z - b.Value.Z) <= radius;

        static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

        /// <summary>Whether <paramref name="objective"/> is met in <paramref name="world"/>; <paramref name="elapsed"/> is the objective's time so far.</summary>
        public static bool Evaluate(ObjectiveDefinition objective, MissionWorld world, double elapsed)
        {
            if (objective == null) throw new ArgumentNullException(nameof(objective));
            if (world == null) throw new ArgumentNullException(nameof(world));
            double radius = objective.Radius ?? DefaultRadius;
            WorldTarget target = world.Target;
            WorldDriving driving = world.Driving;
            bool hasTargetKind = !string.IsNullOrEmpty(objective.Target);
            switch (objective.Type)
            {
                case ObjectiveTypes.Go:
                    return (!objective.InVehicle || (driving != null && SameId(driving.Id, target?.Id))) && Near(world.Position, world.Point, radius);
                case ObjectiveTypes.Enter:
                    return driving != null && (!hasTargetKind || SameId(driving.Id, target?.Id));
                case ObjectiveTypes.Deliver:
                    return driving != null && (!hasTargetKind || SameId(driving.Id, target?.Id)) &&
                        Math.Abs(driving.Speed) < DeliverMaxSpeed && Near(world.Position, world.Point, radius);
                case ObjectiveTypes.Follow:
                    return Near(world.Position, target?.Position, radius) && Near(target?.Position, world.Point, FollowTargetRadius);
                case ObjectiveTypes.Chase:
                    return Near(world.Position, target?.Position, radius);
                case ObjectiveTypes.Escape:
                    return world.Point.HasValue && Near(world.Position, world.Point, EscapeRadius) && !Near(world.Position, target?.Position, radius);
                case ObjectiveTypes.LoseWanted:
                    return world.WantedSeen && world.Stars == 0;
                case ObjectiveTypes.Eliminate:
                {
                    var enemies = world.Enemies ?? Array.Empty<WorldEnemy>();
                    if (enemies.Count == 0) return false;
                    foreach (WorldEnemy enemy in enemies) if (enemy == null || enemy.Alive) return false;
                    return true;
                }
                case ObjectiveTypes.Survive:
                    return objective.Seconds.HasValue && elapsed >= objective.Seconds.Value;
                case ObjectiveTypes.Heat:
                    return world.Stars >= HeatStars(objective);
                default:
                    throw new ArgumentException($"Unknown objective {objective.Type}");
            }
        }
    }

    /// <summary>Math.hypot(a, b) as V8 computes it (scaled, Kahan-summed), so boundary distances agree bit for bit with the JS.</summary>
    internal static class JsHypot
    {
        public static double Of(double a, double b)
        {
            if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            double x = Math.Abs(a), y = Math.Abs(b);
            double max = Math.Max(x, y);
            if (max == 0) return 0;
            double sum = 0, compensation = 0;
            Kahan(x / max, ref sum, ref compensation);
            Kahan(y / max, ref sum, ref compensation);
            return Math.Sqrt(sum) * max;
        }

        static void Kahan(double n, ref double sum, ref double compensation)
        {
            double summand = n * n - compensation;
            double preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
        }
    }
}
