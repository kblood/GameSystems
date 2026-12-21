using GameSystems.Core;

namespace GameSystems.Melee
{
    /// <summary>How an NPC fights.</summary>
    public sealed class BrainProfile
    {
        /// <summary>0..1: shorter pauses between blows; the chance to raise the guard on a swing it reads.</summary>
        public double Aggression = 0.6, GuardChance = 0.46;
        /// <summary>The fight is off past this distance (m).</summary>
        public double FightRange = 16;
        /// <summary>Struck by someone, it fights them this long (s); 0: it never fights back by itself.</summary>
        public double RetaliateSeconds = 13;

        /// <summary>Someone who fights back, and an officer (the browser's numbers).</summary>
        public static readonly BrainProfile Regular = new BrainProfile();
        public static readonly BrainProfile Police = new BrainProfile { Aggression = 0.9, GuardChance = 0.62, FightRange = 38 };
    }

    /// <summary>What a brain wants: walk speeds in the frame facing the opponent (m/s, side + is right), the guard, a move to start.</summary>
    public struct FightIntent
    {
        public double Forward, Side;
        public bool Guard;
        public MeleeMove Move;
        public int MoveSide;
    }

    /// <summary>
    /// Spacing, delayed reads and blows of one NPC: a port of createFightBrain (extensions/melee/brain.js), random draw for random
    /// draw. It decides every 45 ms, reads a swing 62-202 ms after it starts, and strikes only when told it may.
    /// </summary>
    public sealed class FightBrain
    {
        readonly Mulberry32 random;
        readonly BrainProfile profile;
        double next, readAt, guardUntil, turnAt;
        int seen = -1, side;

        public FightBrain(int seed, BrainProfile profile = null)
        {
            random = new Mulberry32(seed);
            this.profile = profile ?? BrainProfile.Regular;
            side = random.NextDouble() < .5 ? -1 : 1;
        }

        /// <summary>The earliest time of the next blow.</summary>
        public double AttackAt { get; private set; }

        /// <param name="threat">The number of the opponent's swing under way, 0 when there is none.</param>
        /// <param name="back">Metres to stand further out than bare hands do (a longer weapon, waiting for a turn).</param>
        /// <returns>False between decisions: the last intent stands, without its move.</returns>
        public bool Think(double now, double distance, double stamina, bool busy, int threat, bool canAttack, MoveSet moves, double back, out FightIntent intent)
        {
            intent = default;
            if (now < next) return false;
            next = now + .045;
            if (now >= turnAt)
            {
                side = random.NextDouble() < .5 ? -1 : 1;
                turnAt = now + .75 + random.NextDouble() * .8;
            }
            if (threat != seen)
            {
                seen = threat;
                readAt = now + .062 + random.NextDouble() * .14;
            }
            if (busy) return true;
            if (threat != 0 && now >= readAt && distance < 1.75)
            {
                readAt = double.PositiveInfinity;
                double roll = random.NextDouble();
                if (roll < profile.GuardChance && stamina > 24) guardUntil = now + .25 + random.NextDouble() * .18;
                else if (roll > .89 && stamina > 35 && moves.Dodge != null)
                {
                    intent.Move = moves.Dodge;
                    intent.MoveSide = side;
                    return true;
                }
            }
            if (now < guardUntil && moves.CanGuard) { intent.Guard = true; return true; }
            double d = distance - back;
            intent.Forward = d > 1.17 ? 1.95 : d > 1.03 ? .68 : d < .82 ? -.78 : 0;
            intent.Side = d < 1.6 ? .53 * side : 0;
            if (canAttack && now >= AttackAt && d < 1.38 && moves.LightCount > 0 && stamina >= moves.Light(0).Cost)
            {
                double roll = random.NextDouble();
                MeleeMove move = d > 1.18 && moves.Heavy != null ? moves.Heavy
                    : moves.Light(System.Math.Min(moves.LightCount - 1, roll < .54 ? 0 : roll < .86 ? 1 : 2));
                if (distance <= move.Reach && stamina >= move.Cost)
                {
                    intent.Move = move;
                    intent.MoveSide = 1;
                    AttackAt = now + .76 + random.NextDouble() * (.95 - .45 * profile.Aggression);
                }
            }
            return true;
        }
    }
}
