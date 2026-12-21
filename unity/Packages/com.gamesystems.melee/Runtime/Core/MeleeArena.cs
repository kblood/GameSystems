using System;
using GameSystems.HitReact;

namespace GameSystems.Melee
{
    /// <summary>
    /// Everyone who fights or can be hit, on one fixed-step clock. The host adds people, gives their places each frame, passes the
    /// player's presses, calls <see cref="Tick"/>, then reads <see cref="Event"/>s and <see cref="View"/>s: it owns movement,
    /// animation, health and sound. Planar rules: a yaw's forward is (sin yaw, cos yaw), and positive side is (cos yaw, -sin yaw),
    /// the right in Unity's world. Deterministic: the same calls give the same fight. No allocation in a tick.
    /// </summary>
    public sealed partial class MeleeArena
    {
        sealed class Slot
        {
            public int Generation;
            public bool Used, Out, Aware, Grounded;
            public FighterSetup Setup;
            public MoveSet Moves;
            public MeleeFighter Fighter;
            public HitReaction Reaction;
            public BodyState Body;
            public double X, Y, Z, Yaw, ViewYaw;

            // presses, combo, stance
            public MeleeInput Pressed;
            public int PressedSide, DodgeSide;
            public double PressedAt;
            public bool GuardHeld;
            public int Combo;
            public double ComboUntil, ReadyUntil;
            public FighterId Lock;

            // NPC fight
            public FightBrain Brain;
            public FightIntent Intent;
            public FighterId Foe;
            public double FoeUntil, EngagedAt;
            public bool Fighting, HasTurn;
            public double TurnAt, LastTurnAt;

            // as someone attacked by NPCs
            public int TurnsOut, NextUp;
            public double NextTurnAt;

            // bookkeeping for crimes
            public double StruckAt, ReportAt, MovedAt, AssaultAt, PoliceHitAt;
            /// <summary>Who struck this one first, and whom this one struck first: with both, neither a gang on one person nor one
            /// person on a crowd overwrites the other pairs.</summary>
            public FighterId FirstStruckBy, StruckFirst;
            public double FirstStruckAt, StruckFirstAt;

            // ground takedown
            public bool Anchored;
            public double FromX, FromZ, ShiftX, ShiftZ;

            // contact found this step
            public bool Due;
            public MeleeMove DueMove;
            public int DueTarget;
            public MeleeSurfaceHit DueSurface;
        }

        readonly MeleeConfig cfg;
        readonly IMeleeWorld world;
        readonly Slot[] slots;
        readonly int seed;
        int count, high, added;
        long steps;
        double remainder, time;
        MeleeEvent[] events;
        int eventCount, delivered;

        /// <param name="capacity">The most fighters and bystanders at once.</param>
        /// <param name="world">Null: nothing blocks and there is ground everywhere.</param>
        public MeleeArena(int capacity, IMeleeWorld world = null, MeleeConfig config = null, int seed = 1)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            cfg = config ?? MeleeConfig.Default;
            if (!(cfg.Step > 0 && cfg.MaxFrame >= cfg.Step)) throw new ArgumentException("want 0 < Step <= MaxFrame", nameof(config));
            this.world = world;
            this.seed = seed;
            slots = new Slot[capacity];
            for (int i = 0; i < capacity; i++) slots[i] = new Slot { Fighter = new MeleeFighter(cfg) };
            events = new MeleeEvent[64 + capacity * 8];
            MaxNpcFighters = cfg.MaxNpcFighters;
        }

        /// <summary>The arena's clock (s) in whole steps.</summary>
        public double Time => time;
        public int Count => count;
        public int Capacity => slots.Length;
        /// <summary>NPCs fighting at once; set from <see cref="MeleeTier.Of"/> when the quality changes. Those already fighting go on.</summary>
        public int MaxNpcFighters { get; set; }

        /// <summary>Adds someone; throws when full. Allocates (a spawn, not a tick).</summary>
        public FighterId Add(FighterSetup setup, double x, double y, double z, double yaw)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (setup.Moves == null) throw new ArgumentException("a fighter needs a move set", nameof(setup));
            int i = 0;
            while (i < slots.Length && slots[i].Used) i++;
            if (i == slots.Length) throw new InvalidOperationException($"the arena is full ({slots.Length})");
            var old = slots[i];
            old.Fighter.Reset();
            var s = new Slot
            {
                Generation = old.Generation + 1, Used = true, Aware = true, Grounded = true, Setup = setup, Moves = setup.Moves,
                Fighter = old.Fighter, Reaction = setup.SharedReaction ?? new HitReaction(setup.Reactions ?? MeleeReactions.Npc),
                X = x, Y = y, Z = z, Yaw = yaw, ViewYaw = yaw, DodgeSide = -1,
                ReadyUntil = double.NegativeInfinity, StruckAt = double.NegativeInfinity, ReportAt = double.NegativeInfinity,
                FirstStruckAt = double.NegativeInfinity, StruckFirstAt = double.NegativeInfinity, MovedAt = double.NegativeInfinity, AssaultAt = double.NegativeInfinity,
                PoliceHitAt = double.NegativeInfinity, NextUp = -1,
            };
            s.Body = s.Reaction.State;
            if (setup.Brain != null) s.Brain = new FightBrain(unchecked(seed * 7919 + ++added * 104729), setup.Brain);
            slots[i] = s;
            count++;
            high = Math.Max(high, i + 1);
            return new FighterId(i, s.Generation);
        }

        public void Remove(FighterId id)
        {
            var s = Find(id);
            if (s == null) return;
            EndFight(id.Slot, false);
            s.Used = false;
            count--;
            while (high > 0 && !slots[high - 1].Used) high--;
        }

        public bool Has(FighterId id) => Find(id) != null;

        Slot Find(FighterId id)
        {
            if (id.Generation == 0 || id.Slot >= slots.Length) return null;
            var s = slots[id.Slot];
            return s.Used && s.Generation == id.Generation ? s : null;
        }

        FighterId IdOf(int i) => new FighterId(i, slots[i].Generation);

        /// <summary>Where someone is (feet) and faces, once a frame before <see cref="Tick"/>. <paramref name="viewYaw"/> is where the
        /// camera looks, for the soft lock (default: the body's yaw).</summary>
        public void SetPose(FighterId id, double x, double y, double z, double yaw, double viewYaw = double.NaN, bool grounded = true)
        {
            var s = Find(id);
            if (s == null) return;
            s.X = x; s.Y = y; s.Z = z; s.Yaw = yaw; s.Grounded = grounded;
            s.ViewYaw = double.IsNaN(viewYaw) ? yaw : viewYaw;
        }

        /// <summary>The floating origin moved: adds this to every place kept here.</summary>
        public void Shift(double dx, double dy, double dz)
        {
            for (int i = 0; i < high; i++)
            {
                var s = slots[i];
                s.X += dx; s.Y += dy; s.Z += dz;
                s.FromX += dx; s.FromZ += dz;
            }
            for (int i = 0; i < eventCount; i++) { events[i].X += dx; events[i].Y += dy; events[i].Z += dz; }
        }

        /// <summary>A press. It is kept <see cref="MeleeConfig.BufferSeconds"/> while another move finishes; the last press wins.</summary>
        /// <param name="side">A dodge: +1 right, -1 left, 0 the other side than last time.</param>
        public void Press(FighterId id, MeleeInput input, int side = 0)
        {
            var s = Find(id);
            if (s == null) return;
            s.Pressed = input; s.PressedSide = side; s.PressedAt = time;
        }

        /// <summary>The guard is held (or not); stays until changed. For the player: an NPC's brain guards by itself.</summary>
        public void Guard(FighterId id, bool held)
        {
            var s = Find(id);
            if (s != null) s.GuardHeld = held;
        }

        /// <summary>While guarding: locks the next person to the right, then round to the left. Returns the lock.</summary>
        public FighterId CycleTarget(FighterId id)
        {
            var s = Find(id);
            if (s == null) return FighterId.None;
            if (s.Fighter.Guarding && s.Fighter.Move == null) s.Lock = FindTarget(id.Slot, Victim.Standing, true);
            return s.Lock;
        }

        /// <summary>Another weapon in the hand: the move under way ends.</summary>
        public void SetMoves(FighterId id, MoveSet moves)
        {
            var s = Find(id);
            if (s == null || moves == null || s.Moves == moves) return;
            s.Moves = moves;
            s.Combo = 0;
            StopMove(s, 0);
        }

        /// <summary>Whether this person has noticed trouble; someone unaware can be subdued from behind. Added people are aware;
        /// being hit or engaged makes them aware.</summary>
        public void SetAware(FighterId id, bool aware)
        {
            var s = Find(id);
            if (s != null) s.Aware = aware;
        }

        /// <summary>Out of it (dead, in a car, cuffed): not a target, no moves, no fight; false brings them back.</summary>
        public void SetOut(FighterId id, bool isOut)
        {
            var s = Find(id);
            if (s == null || s.Out == isOut) return;
            s.Out = isOut;
            StopMove(s, 0);
            if (isOut) EndFight(id.Slot, true);
        }

        /// <summary>Ends the move and the guard (getting in a car, a cutscene), and staggers for <paramref name="seconds"/>.</summary>
        public void Interrupt(FighterId id, double seconds = 0)
        {
            var s = Find(id);
            if (s != null) StopMove(s, seconds);
        }

        /// <summary>An NPC fights someone for this long (s); again extends it. False without a brain or a target.</summary>
        public bool Engage(FighterId id, FighterId foe, double seconds = double.PositiveInfinity)
        {
            var s = Find(id);
            var f = Find(foe);
            if (s == null || s.Brain == null || s.Out || f == null || f.Out || id == foe) return false;
            if (s.Foe != foe)
            {
                EndFight(id.Slot, true);
                s.Foe = foe;
                s.EngagedAt = s.LastTurnAt = time;
                s.FoeUntil = time + seconds;
                s.Aware = true;
                Emit(MeleeEventKind.Engaged, id, foe);
            }
            else s.FoeUntil = Math.Max(s.FoeUntil, time + seconds);
            return true;
        }

        public void Disengage(FighterId id)
        {
            if (Find(id) != null) EndFight(id.Slot, true);
        }

        /// <summary>For hosts with <see cref="FighterSetup.HostContacts"/>: this fighter's fist or tool touched someone. Counts once a
        /// swing, while <see cref="MeleeView.Phase"/> is Active, on someone the move works on. True when it met them.</summary>
        public bool ReportContact(FighterId id, FighterId target)
        {
            var s = Find(id);
            var t = Find(target);
            if (s == null || t == null || id == target || t.Out || !s.Fighter.ContactOpen || s.Fighter.Landed || !Suits(s.Fighter.Move, id.Slot, target.Slot)) return false;
            s.Fighter.Landed = true;
            Land(id.Slot, target.Slot, s.Fighter.Move);
            return true;
        }

        /// <summary>Whom a takedown press would finish now, for the prompt; the lock does not change.</summary>
        public bool CanTakedown(FighterId id, out FighterId target, out MeleeMove move)
        {
            target = FighterId.None;
            move = null;
            var s = Find(id);
            return s != null && CanAct(s) && FindTakedown(id.Slot, out target, out move, out _, out _) && s.Fighter.CanStart(move);
        }

        /// <summary>
        /// An officer may hurt or cuff this fighter as one resisting arrest (the browser's rule): they assaulted someone in the last
        /// 55 s, made a move in the last 3 s, and no officer hit them in the last 1.5 s.
        /// </summary>
        public bool ResistingArrest(FighterId id)
        {
            var s = Find(id);
            return s != null && time - s.AssaultAt < 55 && time - s.MovedAt < 3 && time - s.PoliceHitAt > 1.5;
        }

        /// <summary>Events since the last tick began, plus those of calls made after the last tick; read them after <see cref="Tick"/>.</summary>
        public int EventCount => eventCount;
        public ref readonly MeleeEvent Event(int i)
        {
            if ((uint)i >= (uint)eventCount) throw new ArgumentOutOfRangeException(nameof(i));
            return ref events[i];
        }

        ref MeleeEvent Emit(MeleeEventKind kind, FighterId source, FighterId target)
        {
            // Sized for the busiest frame; growing instead of dropping keeps every hit.
            if (eventCount == events.Length) Array.Resize(ref events, events.Length * 2);
            ref var e = ref events[eventCount++];
            e = default;
            e.Kind = kind; e.Time = time; e.Source = source; e.Target = target;
            var s = slots[source.Slot];
            e.X = s.X; e.Y = s.Y; e.Z = s.Z;
            return ref e;
        }

        public bool View(FighterId id, out MeleeView v)
        {
            v = default;
            var s = Find(id);
            if (s == null) return false;
            var f = s.Fighter;
            bool standing = s.Reaction.State == BodyState.Standing;
            v.Tag = s.Setup.Tag;
            v.Move = f.Move; v.Moves = s.Moves; v.MoveTime = f.MoveTime; v.MoveSide = f.MoveSide; v.MoveSerial = f.Serial; v.Phase = f.Phase;
            v.Stamina = f.Stamina;
            v.Guarding = f.Guarding;
            v.Staggered = f.Staggered || s.Reaction.State == BodyState.Staggered;
            v.Body = s.Reaction.State; v.Fall = s.Reaction.Fall; v.GetUp = s.Reaction.GetUp;
            v.Engaged = !s.Foe.IsNone; v.Fighting = s.Fighting; v.HasTurn = s.HasTurn;
            v.Ready = !s.Out && f.Move == null && !f.Guarding && standing && (s.Fighting || time < s.ReadyUntil);
            v.Target = s.Foe.IsNone ? s.Lock : s.Foe;
            var t = Find(v.Target);
            bool busy = f.Move != null || f.Guarding || v.Ready;
            if (t != null && (busy || v.Engaged) && Flat(s, t) > 1e-6) { v.HasFace = true; v.FaceYaw = Bearing(s, t); }
            else if (busy) { v.HasFace = true; v.FaceYaw = s.ViewYaw; }
            v.Immobile = s.Out || f.Staggered || s.Reaction.State != BodyState.Standing && s.Reaction.State != BodyState.Staggered;
            v.Slowed = f.Move != null || f.Guarding;
            if (!v.Immobile)
            {
                if (f.Move != null) { if (f.Move.Kind == MoveKind.Dodge && f.MoveTime < cfg.DodgeMoveUntil) v.Side = cfg.DodgeSpeed * f.MoveSide; }
                else if (s.Fighting) { v.Forward = s.Intent.Forward; v.Side = s.Intent.Side; }
            }
            if (s.Anchored)
            {
                double u = Math.Min(1, f.MoveTime / Math.Max(1e-6, cfg.TakedownEase));
                u = u * u * (3 - 2 * u);
                v.HasAnchor = true;
                v.AnchorX = s.FromX + s.ShiftX * u; v.AnchorZ = s.FromZ + s.ShiftZ * u;
            }
            return true;
        }
    }
}
