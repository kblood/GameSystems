using System;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("GameSystems.Melee.Tests")]

namespace GameSystems.Melee
{
    /// <summary>Where a move is in its timeline.</summary>
    public enum MovePhase { None, WindUp, Active, Recovery }

    /// <summary>How a blow met the target's defence.</summary>
    public enum Defence { None, Evaded, Blocked, Broken }

    /// <summary>What is left of a blow after the target's defence.</summary>
    public readonly struct Received
    {
        public readonly Defence Defence;
        public readonly double Damage, Impulse;
        public Received(Defence defence, double damage, double impulse) { Defence = defence; Damage = damage; Impulse = impulse; }
    }

    /// <summary>
    /// One fighter's timeline, stamina and guard: a port of createMelee (extensions/melee/controller.js), stepped on a fixed step
    /// and checked against it (Goldens/melee.json). The arena supplies the contact test between <see cref="Advance"/> and
    /// <see cref="Finish"/>. No allocation after construction.
    /// </summary>
    public sealed class MeleeFighter
    {
        const double Eps = 1e-9;
        readonly MeleeConfig cfg;
        double time, energy, readyAt, stagger;

        public MeleeFighter(MeleeConfig config = null)
        {
            cfg = config ?? MeleeConfig.Default;
            energy = cfg.Stamina;
        }

        /// <summary>The move under way, null when none; its time (s), its side (dodge: +1 right, -1 left) and its number (1, 2, ... per fighter).</summary>
        public MeleeMove Move { get; private set; }
        public double MoveTime { get; private set; }
        public int MoveSide { get; private set; }
        public int Serial { get; private set; }
        /// <summary>The move already met something: one contact a swing.</summary>
        public bool Landed { get; internal set; }
        public bool Guarding { get; private set; }

        public double Stamina => Math.Min(cfg.Stamina, energy + Math.Max(0, time - readyAt) * cfg.Regen);
        public bool Staggered => stagger > 0;
        /// <summary>The contact window is open (a blow or a takedown).</summary>
        public bool ContactOpen => Move != null && Move.Kind != MoveKind.Dodge && InWindow;
        public bool Evading => Move != null && Move.Kind == MoveKind.Dodge && InWindow;
        /// <summary>Something is under way or stamina is still coming back; otherwise a step does nothing.</summary>
        public bool Active => Move != null || Guarding || stagger > 0 || Stamina < cfg.Stamina;

        bool InWindow => MoveTime + Eps >= Move.Open && MoveTime + Eps < Move.Close;

        public MovePhase Phase => Move == null ? MovePhase.None : MoveTime + Eps < Move.Open ? MovePhase.WindUp
            : MoveTime + Eps < Move.Close ? MovePhase.Active : MovePhase.Recovery;

        public bool CanStart(MeleeMove move) => move != null && Move == null && !(stagger > 0) && Stamina >= move.Cost;

        /// <summary>Starts a move when nothing else is under way and there is stamina for it. Lowers the guard.</summary>
        public bool Start(MeleeMove move, int side = 1)
        {
            if (!CanStart(move)) return false;
            Spend(move.Cost);
            Guarding = false;
            Move = move;
            MoveSide = side < 0 ? -1 : 1;
            MoveTime = 0;
            Landed = false;
            Serial++;
            return true;
        }

        public void Guard(bool held) => Guarding = held && Move == null && !(stagger > 0) && Stamina > 0;

        /// <summary>Drops the move and the guard; staggers for at least <paramref name="seconds"/>.</summary>
        public void Interrupt(double seconds = 0)
        {
            Move = null;
            Guarding = false;
            stagger = Math.Max(stagger, seconds);
        }

        /// <summary>A blow arrives; <paramref name="facing"/> is the cosine between this fighter's front and the attacker.</summary>
        public Received Receive(double damage, double impulse, double facing)
        {
            if (Evading) return new Received(Defence.Evaded, 0, 0);
            if (!Guarding || facing < cfg.GuardCone) return new Received(Defence.None, damage, impulse);
            Spend(cfg.GuardCostBase + damage * cfg.GuardCostScale);
            if (energy <= 0)
            {
                Interrupt(cfg.BreakStagger);
                return new Received(Defence.Broken, damage * cfg.BreakDamage, Math.Max(impulse, cfg.BreakImpulse));
            }
            return new Received(Defence.Blocked, damage * cfg.GuardLeak, 0);
        }

        /// <summary>One fixed step; true when the contact should be tested now.</summary>
        public bool Advance(double step)
        {
            if (!Active) return false;
            time += step;
            stagger = Math.Max(0, stagger - step);
            if (Move == null) return false;
            MoveTime = Math.Min(Move.Duration, MoveTime + step);
            return ContactOpen && !Landed;
        }

        /// <summary>Ends a move whose time is up; returns it, else null.</summary>
        public MeleeMove Finish()
        {
            var done = Move;
            if (done == null || MoveTime < done.Duration) return null;
            Move = null;
            return done;
        }

        public void Reset()
        {
            Move = null;
            Guarding = Landed = false;
            time = readyAt = stagger = MoveTime = 0;
            energy = cfg.Stamina;
        }

        void Spend(double amount)
        {
            energy = Math.Max(0, Stamina - amount);
            time = 0;
            readyAt = cfg.RegenDelay;
        }
    }
}
