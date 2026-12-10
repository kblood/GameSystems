using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>Two walkers stopped to talk (the social layer's NPC conversations, without the barks).</summary>
    public sealed class Conversation
    {
        public CrowdActor A, B;
        public int GenerationA, GenerationB;
        public double Started, TurnEnds;
        public int Turns, Turn;
        public bool Done;
        /// <summary>Who speaks this turn (A on even turns).</summary>
        public CrowdActor Speaker => Turn % 2 == 0 ? A : B;
    }

    /// <summary>
    /// Ambient conversations, after OpenCity src/game/social/index.js startConversations / stepConversations: every 4 to 8 s, two
    /// idle walkers near the player (24 m) and within 2.8 m of each other may stop to talk (35 % of the time; people already
    /// standing at a talk spot always do), facing each other for 4 to 8 turns of 1.6 to 3 s. Voices and captions stay in the game.
    /// </summary>
    internal sealed class ConversationDirector
    {
        private readonly CrowdSim sim;
        private readonly CrowdRng rng;
        private double nextConversation = 2;
        public readonly List<Conversation> Active = new List<Conversation>();
        private readonly List<CrowdActor> near = new List<CrowdActor>();

        public ConversationDirector(CrowdSim sim, CrowdRng rng)
        {
            this.sim = sim;
            this.rng = rng;
        }

        private static bool Idle(CrowdActor actor, double now) =>
            !actor.Expired && !actor.Reserved && actor.Conversation == null && actor.FleeUntil <= now && actor.FightUntil <= now && !actor.OnCrossing &&
            (actor.Mode == "wander" || actor.Mode == "idle" || actor.Mode == "talk" || actor.Mode == "phone");

        public void Step(double now)
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                var talk = Active[i];
                bool gone = talk.A.Expired || talk.B.Expired || talk.A.Generation != talk.GenerationA || talk.B.Generation != talk.GenerationB ||
                    talk.A.FleeUntil > now || talk.B.FleeUntil > now || WalkGraph.Flat(talk.A.X, talk.A.Z, talk.B.X, talk.B.Z) > 4;
                if (gone) { End(talk, true); continue; }
                if (now < talk.TurnEnds) continue;
                talk.Turn++;
                if (talk.Turn >= talk.Turns) { End(talk, false); continue; }
                talk.TurnEnds = now + 1.6 + rng.Next() * 1.4;
                sim.TalkLevel(talk.Speaker, 1, talk.TurnEnds);
            }
            if (Active.Count >= sim.Options.Conversations || now < nextConversation) return;
            nextConversation = now + 4 + rng.Next() * 4;
            near.Clear();
            foreach (var actor in sim.Visible)
            {
                if (actor.Distance > 24) break;
                near.Add(actor);
            }
            foreach (var a in near)
            {
                if (!Idle(a, now)) continue;
                foreach (var b in near)
                {
                    if (b == a || WalkGraph.Flat(a.X, a.Z, b.X, b.Z) > 2.8 || !Idle(b, now)) continue;
                    bool standing = a.Mode == "talk" && b.Mode == "talk";
                    if (!standing && rng.Next() > 0.35) continue;
                    var talk = new Conversation { A = a, B = b, GenerationA = a.Generation, GenerationB = b.Generation, Started = now, Turns = 4 + (int)Math.Floor(rng.Next() * 5) };
                    talk.TurnEnds = now + 1.6 + rng.Next() * 1.4;
                    a.Conversation = b.Conversation = talk;
                    sim.Hold(a, 30, now, true, b.X, b.Z, "talk");
                    sim.Hold(b, 30, now, true, a.X, a.Z, "talk");
                    sim.LookAt(a, b.X, b.Z, now + 30);
                    sim.LookAt(b, a.X, a.Z, now + 30);
                    sim.TalkLevel(talk.Speaker, 1, talk.TurnEnds);
                    Active.Add(talk);
                    sim.Stats.Conversations++;
                    return;
                }
            }
        }

        public void End(Conversation talk, bool interrupted)
        {
            if (talk.Done) return;
            talk.Done = true;
            Active.Remove(talk);
            foreach (var actor in new[] { talk.A, talk.B })
            {
                if (actor.Conversation != talk) continue;
                actor.Conversation = null;
                actor.Talk = 0;
                actor.HasLook = false;
                if (!actor.Expired && actor.FleeUntil <= sim.Now) sim.Hold(actor, 0, sim.Now);
            }
        }
    }
}
