using System;

namespace GameSystems.Missions
{
    /// <summary>What a host knows this step about the objective's person or car (the one to follow, eliminate or escape from).</summary>
    public sealed class WatchFacts
    {
        /// <summary>Whether the target is in the world at all (spawned and not removed).</summary>
        public bool Present;
        /// <summary>Whether it is alive (a person) or running (a car).</summary>
        public bool Alive = true;
        /// <summary>Metres from the player to the target (x/z), or +infinity when unknown.</summary>
        public double Distance = double.PositiveInfinity;
        /// <summary>The target is running from the player (a guard who saw a gun or was shot at, or a fleeing car).</summary>
        public bool Fleeing;
        /// <summary>The target's name in the failure line ("Neri", "the guard"); null gives "the target".</summary>
        public string Label;
    }

    /// <summary>The distances and grace times of <see cref="ObjectiveWatch"/> (metres, seconds).</summary>
    public sealed class WatchRules
    {
        /// <summary>A follow target farther than this from the player is out of reach (at least 3x the objective's radius).</summary>
        public double LoseDistance = 45;
        /// <summary>How long a follow target may stay out of reach before it is lost.</summary>
        public double LoseSeconds = 8;
        /// <summary>A fleeing eliminate target this far from the player got away.</summary>
        public double EscapeDistance = 95;
        /// <summary>How long a fleeing target must stay that far before it counts as gone.</summary>
        public double EscapeSeconds = 3;
        public static readonly WatchRules Default = new WatchRules();
    }

    /// <summary>
    /// The pursuit rules of the objectives the browser runner leaves to the world (extensions beyond OpenCity's runner.js): a follow
    /// target that stays out of reach is lost, a fleeing eliminate target that gets far enough away has escaped. Stateful (grace
    /// timers), one per running objective: <see cref="Reset"/> on enter and on retry. Engine-free; the host reports
    /// <see cref="WatchFacts"/> each frame and fails the objective with the returned reason (pass it to
    /// <see cref="MissionRunner.Step"/>). <see cref="Warning"/> and <see cref="Left"/> feed the HUD's "catch up" line.
    /// </summary>
    public sealed class ObjectiveWatch
    {
        readonly WatchRules rules;
        ObjectiveDefinition objective;
        double outFor, awayFor;

        public ObjectiveWatch(WatchRules rules = null) { this.rules = rules ?? WatchRules.Default; }

        public WatchRules Rules => rules;
        public ObjectiveDefinition Objective => objective;
        /// <summary>0 while all is well, rising to 1 as a grace timer runs out (follow: out of reach; eliminate: fleeing far away).</summary>
        public double Warning { get; private set; }
        /// <summary>Seconds left on the running grace timer, or null when none runs.</summary>
        public double? Left { get; private set; }

        /// <summary>The objective's follow ring: the distance the player must stay within, or 0 when it has none.</summary>
        public double FollowDistance(ObjectiveDefinition o = null)
        {
            o ??= objective;
            if (o == null || o.Type != ObjectiveTypes.Follow) return 0;
            return Math.Max(rules.LoseDistance, 3 * (o.Radius ?? Objectives.DefaultRadius));
        }

        /// <summary>Starts watching <paramref name="o"/> (enter or retry): the grace timers start over.</summary>
        public void Reset(ObjectiveDefinition o)
        {
            objective = o;
            outFor = awayFor = 0;
            Warning = 0;
            Left = null;
        }

        /// <summary>Steps the grace timers by <paramref name="dt"/> s; returns why the objective fails now, or null.</summary>
        public string Step(double dt, WatchFacts facts)
        {
            if (dt < 0 || double.IsNaN(dt)) throw new ArgumentOutOfRangeException(nameof(dt));
            Warning = 0;
            Left = null;
            if (objective == null || facts == null) return null;
            string who = string.IsNullOrEmpty(facts.Label) ? "the target" : facts.Label;
            switch (objective.Type)
            {
                case ObjectiveTypes.Follow:
                {
                    if (!facts.Present || !facts.Alive) { outFor = 0; return null; } // MissionOutcomes owns a missing contact
                    double reach = FollowDistance();
                    if (facts.Distance > reach) outFor += dt; else outFor = 0;
                    if (outFor <= 0) return null;
                    Warning = Math.Min(1, outFor / rules.LoseSeconds);
                    Left = Math.Max(0, rules.LoseSeconds - outFor);
                    return outFor >= rules.LoseSeconds ? $"You lost {who}." : null;
                }
                case ObjectiveTypes.Eliminate:
                {
                    if (!facts.Present || !facts.Alive || !facts.Fleeing) { awayFor = 0; return null; }
                    if (facts.Distance > rules.EscapeDistance) awayFor += dt; else awayFor = 0;
                    if (awayFor <= 0) return null;
                    Warning = Math.Min(1, awayFor / rules.EscapeSeconds);
                    Left = Math.Max(0, rules.EscapeSeconds - awayFor);
                    return awayFor >= rules.EscapeSeconds ? $"{Capital(who)} got away." : null;
                }
                default:
                    return null;
            }
        }

        static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
