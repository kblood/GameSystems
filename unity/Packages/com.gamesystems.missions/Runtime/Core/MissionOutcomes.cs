using System;

namespace GameSystems.Missions
{
    /// <summary>The mission car's state as the host sees it.</summary>
    public sealed class VehicleFacts
    {
        public bool Destroyed;
        /// <summary>0..1.</summary>
        public double Health;
    }

    /// <summary>A scripted actor's state as the host sees it.</summary>
    public sealed class ActorFacts
    {
        public bool Alive;
    }

    /// <summary>The host facts that can fail an objective (OpenCity index.js tick()).</summary>
    public sealed class FailureFacts
    {
        public bool Dead, Arrested;
        /// <summary>Whether the mission has a car at all.</summary>
        public bool Vehicle;
        /// <summary>That car's state, or null when it is gone.</summary>
        public VehicleFacts Target;
        /// <summary>The scripted actor's state, or null when it is gone.</summary>
        public ActorFacts Person;
    }

    /// <summary>Payout and condition-failure rules (GameSystems extensions/missions/runner.js missionPayout and missionFailure).</summary>
    public static class MissionOutcomes
    {
        public const int RepeatStep = 35, RepeatMaxCount = 20;

        /// <summary>The payout of a mission completed <paramref name="count"/> times before: repeatable missions pay 35 more per earlier run, up to 20 runs.</summary>
        public static int Payout(MissionDefinition mission, int count)
        {
            if (mission == null) throw new ArgumentNullException(nameof(mission));
            return mission.Payout + (mission.Repeat ? Math.Min(count, RepeatMaxCount) * RepeatStep : 0);
        }

        /// <summary>The reason the current objective fails now, or null. Checked in the host's order: player, car, car health, actor.</summary>
        public static string Failure(ObjectiveDefinition objective, FailureFacts facts)
        {
            if (objective == null) throw new ArgumentNullException(nameof(objective));
            facts ??= new FailureFacts();
            if (facts.Dead) return "You were hospitalized.";
            if (facts.Arrested) return "You were arrested.";
            if (facts.Vehicle && (facts.Target == null || facts.Target.Destroyed)) return "The mission vehicle was lost.";
            if (objective.MinHealth is double minimum && minimum != 0)
            {
                // The JS reads target.health unguarded: a minHealth objective without a car state is a host error there too.
                if (facts.Target == null) throw new ArgumentException("A minHealth objective needs the mission car's state");
                if (facts.Target.Health < minimum) return "The coupe took too much damage.";
            }
            if (!string.IsNullOrEmpty(objective.Actor) && (facts.Person == null || (objective.Type == ObjectiveTypes.Follow && !facts.Person.Alive)))
                return "The mission contact is unavailable.";
            return null;
        }
    }
}
