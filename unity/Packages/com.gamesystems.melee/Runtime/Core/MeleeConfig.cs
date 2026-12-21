using GameSystems.HitReact;

namespace GameSystems.Melee
{
    /// <summary>
    /// The tunables of <see cref="MeleeArena"/>. The defaults are the browser's (extensions/melee, OpenCity
    /// src/game/combat/melee.js and pedestrians.js); the ones it does not have say so.
    /// </summary>
    public sealed class MeleeConfig
    {
        public static readonly MeleeConfig Default = new MeleeConfig();

        /// <summary>The fixed step (s) and the longest frame taken (s).</summary>
        public double Step = 1.0 / 180, MaxFrame = 0.1;

        /// <summary>Stamina: the full amount, what comes back a second, and how long after the last cost.</summary>
        public double Stamina = 100, Regen = 30, RegenDelay = 0.42;

        /// <summary>A guard covers blows from within this cosine of the front; each costs base + damage x scale of stamina and lets
        /// this share of the damage through.</summary>
        public double GuardCone = 0.36, GuardCostBase = 8, GuardCostScale = 0.92, GuardLeak = 0.12;
        /// <summary>A guard broken at zero stamina: the share of the damage taken, the least push (N s), the stagger (s).</summary>
        public double BreakDamage = 0.72, BreakImpulse = 5.5, BreakStagger = 0.64;

        /// <summary>A light press within this long (s) after the last light blow started plays the next of the chain.</summary>
        public double ComboWindow = 1.1;
        /// <summary>A press is remembered this long (s) while another move finishes.</summary>
        public double BufferSeconds = 0.17;

        /// <summary>The soft lock: how far (m), how far off the view (rad), what a radian off counts in metres, how much higher or lower (m).</summary>
        public double LockRange = 4, LockAngle = 1.15, LockAngleCost = 1.8, LockHeight = 0.75;
        /// <summary>The fighter keeps the ready stance, and the lock, this long (s) after a blow and after a guard.</summary>
        public double ReadyAfterBlow = 0.48, ReadyAfterGuard = 0.40;

        /// <summary>A dodge moves this fast sideways (m/s) until this time in the move (s).</summary>
        public double DodgeSpeed = 2.4, DodgeMoveUntil = 0.265;

        /// <summary>A ground takedown: where the attacker ends up from the victim (m), the ease there (s), the least distance between
        /// the bodies at contact (m), checked from this time in the move (s), and the step up or down allowed (m).</summary>
        public double TakedownStandoff = 1.11, TakedownEase = 0.28, TakedownClearance = 1.03, TakedownClearanceFrom = 0.30, TakedownHeight = 0.25;
        /// <summary>A takedown from behind: the attacker's place behind the victim's back, as a cosine to the victim's front (new here).</summary>
        public double BehindCone = -0.5;

        /// <summary>NPCs striking the same person at the same time (the browser: 1).</summary>
        public int AttackersAtOnce = 1;
        /// <summary>Fair play for whoever the NPCs attack (new here; 0 each is the browser): a pause between two NPCs' blows, after a
        /// blow landed, and after getting up (s).</summary>
        public double TurnGap = 0.15, HitGrace = 0.45, GetUpGrace = 0.6;
        /// <summary>An NPC that does not strike within this long (s) of getting its turn passes it on; turns go to those within this distance (m).</summary>
        public double TurnTimeout = 1.6, TurnRange = 3.2;
        /// <summary>How much further out (m) those waiting for a turn stand, and the room NPCs keep between each other (m).</summary>
        public double WaitBack = 0.85, Elbow = 1.0;

        /// <summary>A victim's assault is reported again no sooner than this (s).</summary>
        public double AssaultEvery = 10;
        /// <summary>Hitting back within this long (s) of being struck first is self-defence (new here).</summary>
        public double SelfDefenceSeconds = 30;

        /// <summary>NPCs fighting at once (the browser's MELEE_TIERS; others wait until one is done).</summary>
        public int MaxNpcFighters = 3;
    }

    /// <summary>What a quality tier allows (the browser's MELEE_TIERS): NPCs fighting at once and pose samples a second.</summary>
    public readonly struct MeleeTier
    {
        public readonly int Fighters, PoseHz;
        MeleeTier(int fighters, int poseHz) { Fighters = fighters; PoseHz = poseHz; }

        /// <summary>The tier by name (HIGH, MEDIUM, LOW, MINIMAL; anything else is MEDIUM).</summary>
        public static MeleeTier Of(string tier) => tier switch
        {
            "HIGH" => new MeleeTier(4, 90),
            "LOW" => new MeleeTier(2, 45),
            "MINIMAL" => new MeleeTier(1, 30),
            _ => new MeleeTier(3, 60),
        };
    }

    /// <summary>Hit reaction numbers for fist fights, over com.gamesystems.hitreact.</summary>
    public static class MeleeReactions
    {
        /// <summary>An NPC (extensions/melee/reaction.js MELEE_REACTION): a jab stings, a cross soon after staggers, a hook then fells.</summary>
        public static readonly HitReactConfig Npc = new HitReactConfig { DestabilizedAt = 1.75, DownAt = 3.2, Decay = 1.7 };
        /// <summary>The player (src/game/combat/melee.js): harder to fell, slower to shake off.</summary>
        public static readonly HitReactConfig Player = new HitReactConfig { DestabilizedAt = 1.6, DownAt = 4.1, Decay = 0.9 };
    }
}
