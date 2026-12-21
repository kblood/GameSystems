using System;
using GameSystems.HitReact;

namespace GameSystems.Melee
{
    public sealed partial class MeleeArena
    {
        /// <summary>Turns are dealt, and fights looked over, every this many steps (22 times a second at 180 Hz).</summary>
        const int DealEvery = 8;
        /// <summary>While a blow's window is open, the wall in front of it is looked for every this many steps.</summary>
        const int WallEvery = 5;

        /// <summary>Advances the fights by <paramref name="dt"/> seconds (at most <see cref="MeleeConfig.MaxFrame"/>) in fixed steps.</summary>
        /// <returns>The steps taken; the rest of the time is kept for the next tick.</returns>
        public int Tick(double dt)
        {
            if (delivered > 0)
            {
                Array.Copy(events, delivered, events, 0, eventCount - delivered);
                eventCount -= delivered;
                delivered = 0;
            }
            int taken = 0;
            if (dt > 0)
            {
                remainder += Math.Min(dt, cfg.MaxFrame);
                while (remainder + 1e-9 >= cfg.Step)
                {
                    remainder -= cfg.Step;
                    Step();
                    taken++;
                }
                if (remainder < 0) remainder = 0;
            }
            delivered = eventCount;
            return taken;
        }

        void Step()
        {
            time = ++steps * cfg.Step;
            if (steps % DealEvery == 0) DealTurns();
            int due = 0;
            for (int i = 0; i < high; i++)
            {
                var s = slots[i];
                if (!s.Used || Idle(s)) continue;
                if (s.Setup.SharedReaction == null) s.Reaction.Update(cfg.Step);
                SyncBody(i);
                if (s.Out) { s.Fighter.Advance(cfg.Step); continue; }
                if (s.Fighting) Think(i);
                else Obey(i);
                CheckTakedown(s);
                s.Due = s.Fighter.Advance(cfg.Step) && !s.Setup.HostContacts && FindContact(i);
                if (s.Due) due++;
            }
            // Contacts are all found before any lands, so two blows that meet in one step both count, whoever comes first in the list.
            for (int i = 0; due > 0 && i < high; i++)
            {
                var s = slots[i];
                if (!s.Used || !s.Due) continue;
                due--;
                s.Due = false;
                var move = s.DueMove;
                if (s.Fighter.Move == move) s.Fighter.Landed = true;
                if (s.DueTarget >= 0) Land(i, s.DueTarget, move);
                else
                {
                    ref var e = ref Emit(MeleeEventKind.Surface, IdOf(i), FighterId.None);
                    e.Move = move; e.Moves = s.Moves;
                    e.X = s.DueSurface.X; e.Y = s.DueSurface.Y; e.Z = s.DueSurface.Z; e.Surface = s.DueSurface.Surface;
                    SetDirection(ref e, AimYaw(s, Find(s.Foe.IsNone ? s.Lock : s.Foe)));
                }
            }
            for (int i = 0; i < high; i++)
            {
                var s = slots[i];
                if (!s.Used || s.Fighter.Move == null) continue;
                var done = s.Fighter.Finish();
                if (done == null) continue;
                s.Anchored = false;
                s.ReadyUntil = time + cfg.ReadyAfterBlow;
                if (s.HasTurn && done.Kind != MoveKind.Dodge) EndTurn(s);
            }
        }

        /// <summary>Nothing to do until something happens to them. A few seconds after a blow the reaction's hit window still runs.</summary>
        bool Idle(Slot s) => s.Foe.IsNone && s.Lock.IsNone && s.Pressed == MeleeInput.None && !s.GuardHeld && !s.Fighter.Active && s.Body == s.Reaction.State &&
            (s.Setup.SharedReaction != null || s.Reaction.State == BodyState.Standing && s.Reaction.Instability <= 0 && time - s.StruckAt > s.Reaction.Config.HitWindow + 1);

        static bool CanAct(Slot s) => !s.Out && s.Reaction.State == BodyState.Standing && !s.Fighter.Staggered;

        void SyncBody(int i)
        {
            var s = slots[i];
            var now = s.Reaction.State;
            if (now == s.Body) return;
            var before = s.Body;
            s.Body = now;
            switch (now)
            {
                case BodyState.Staggered: Emit(MeleeEventKind.Staggered, IdOf(i), FighterId.None); break;
                case BodyState.Down:
                    StopMove(s, 0);
                    Emit(MeleeEventKind.KnockedDown, IdOf(i), FighterId.None);
                    break;
                case BodyState.Recovering: Emit(MeleeEventKind.GettingUp, IdOf(i), FighterId.None); break;
                case BodyState.Standing:
                    if (before == BodyState.Recovering) s.NextTurnAt = Math.Max(s.NextTurnAt, time + cfg.GetUpGrace);
                    Emit(MeleeEventKind.Recovered, IdOf(i), FighterId.None);
                    break;
                case BodyState.Dead: StopMove(s, 0); EndFight(i, true); break;
            }
        }

        // ---- the player (and anyone else driven by presses) ----

        void Obey(int i)
        {
            var s = slots[i];
            var f = s.Fighter;
            if (s.Pressed != MeleeInput.None)
            {
                if (f.Move == null && CanAct(s)) { var p = s.Pressed; s.Pressed = MeleeInput.None; StartPressed(i, p, s.PressedSide); }
                else if (time - s.PressedAt > cfg.BufferSeconds + 1e-9) s.Pressed = MeleeInput.None;
            }
            bool before = f.Guarding;
            f.Guard(s.GuardHeld && s.Moves.CanGuard && CanAct(s));
            if (f.Guarding)
            {
                if (!before) s.Lock = FindTarget(i, Victim.Standing, false);
                s.ReadyUntil = Math.Max(s.ReadyUntil, time + cfg.ReadyAfterGuard);
            }
            if (s.Lock.IsNone || f.Move != null) return;
            var t = Find(s.Lock);
            if (t == null || t.Out || !f.Guarding && time >= s.ReadyUntil || Flat(s, t) > cfg.LockRange) s.Lock = FighterId.None;
        }

        void StartPressed(int i, MeleeInput input, int side)
        {
            var s = slots[i];
            switch (input)
            {
                case MeleeInput.Light:
                    if (s.Moves.LightCount == 0) return;
                    int at = time < s.ComboUntil ? s.Combo % s.Moves.LightCount : 0;
                    var light = s.Moves.Light(at);
                    if (!StartStrike(i, light)) return;
                    s.Combo = (at + 1) % s.Moves.LightCount;
                    s.ComboUntil = time + Math.Max(cfg.ComboWindow, light.Duration + cfg.BufferSeconds);
                    break;
                case MeleeInput.Heavy: StartStrike(i, s.Moves.Heavy); break;
                case MeleeInput.Butt: StartStrike(i, s.Moves.Butt); break;
                case MeleeInput.Dodge:
                    side = side != 0 ? Math.Sign(side) : -s.DodgeSide;
                    if (StartDodge(i, side)) s.DodgeSide = side;
                    break;
                case MeleeInput.Takedown: StartTakedown(i); break;
            }
        }

        bool Begin(int i, MeleeMove move, int side)
        {
            var s = slots[i];
            if (move == null) return false;
            if (!s.Fighter.Start(move, side))
            {
                if (s.Fighter.Stamina < move.Cost) Emit(MeleeEventKind.Exhausted, IdOf(i), FighterId.None).Move = move;
                return false;
            }
            s.MovedAt = time;
            return true;
        }

        bool StartStrike(int i, MeleeMove move)
        {
            if (!Begin(i, move, 1)) return false;
            var s = slots[i];
            if (s.Foe.IsNone) s.Lock = FindTarget(i, Victim.Standing, false);
            Announce(i, MeleeEventKind.Swing, s.Foe.IsNone ? s.Lock : s.Foe);
            return true;
        }

        bool StartDodge(int i, int side)
        {
            var s = slots[i];
            if (!Begin(i, s.Moves.Dodge, side)) return false;
            Announce(i, MeleeEventKind.DodgeStarted, s.Foe.IsNone ? s.Lock : s.Foe);
            events[eventCount - 1].Side = side;
            return true;
        }

        void StartTakedown(int i)
        {
            var s = slots[i];
            if (!FindTakedown(i, out var target, out var move, out double dx, out double dz) || !Begin(i, move, 1)) return;
            s.Lock = target;
            if (move == s.Moves.Takedown)
            {
                s.Anchored = true;
                s.FromX = s.X; s.FromZ = s.Z; s.ShiftX = dx; s.ShiftZ = dz;
            }
            Announce(i, MeleeEventKind.TakedownStarted, target);
        }

        void Announce(int i, MeleeEventKind kind, FighterId target)
        {
            var s = slots[i];
            ref var e = ref Emit(kind, IdOf(i), target);
            e.Move = s.Fighter.Move; e.Moves = s.Moves;
        }

        /// <summary>A takedown is off when the victim got up, noticed or left, or the bodies are too close to do it.</summary>
        void CheckTakedown(Slot s)
        {
            var f = s.Fighter;
            if (f.Move == null || f.Move.Kind != MoveKind.Takedown || f.Landed) return;
            var t = Find(s.Lock);
            bool on = t != null && !t.Out && (s.Anchored
                ? IsDown(t) && !(f.MoveTime >= cfg.TakedownClearanceFrom && Flat(s, t) < cfg.TakedownClearance)
                : !IsDown(t) && !t.Aware);
            if (!on) StopMove(s, 0);
        }

        // ---- contacts ----

        double AimYaw(Slot s, Slot target) => target != null && s.Setup.SnapFacing && Flat(s, target) > 1e-6 ? Bearing(s, target)
            : s.Setup.SnapFacing && s.Foe.IsNone ? s.ViewYaw : s.Yaw;

        bool FindContact(int i)
        {
            var s = slots[i];
            var move = s.Fighter.Move;
            var id = s.Foe;
            if (id.IsNone)
            {
                if (Find(s.Lock) == null && move.Kind == MoveKind.Strike) s.Lock = FindTarget(i, Victim.Standing, false);
                id = s.Lock;
            }
            var t = Find(id);
            if (t != null && t.Out) t = null;
            if (move.Kind == MoveKind.Takedown && (t == null || s.Anchored && Flat(s, t) < cfg.TakedownClearance)) return false;
            double yaw = AimYaw(s, t);
            s.DueMove = move;
            if (t != null && Suits(move, i, id.Slot) && MeleeGeometry.InStrike(t.X - s.X, t.Y - s.Y, t.Z - s.Z, yaw, move))
            {
                s.DueTarget = id.Slot;
                if (world != null && world.Blocked(s.X, s.Y + move.Height, s.Z, t.X, t.Y + move.Height, t.Z, out s.DueSurface)) s.DueTarget = -1;
                return true;
            }
            if (world == null || move.Kind == MoveKind.Takedown || steps % WallEvery != 0) return false;
            s.DueTarget = -1;
            return world.Blocked(s.X, s.Y + move.Height, s.Z, s.X + Math.Sin(yaw) * move.Reach, s.Y + move.Height, s.Z + Math.Cos(yaw) * move.Reach, out s.DueSurface);
        }

        static void SetDirection(ref MeleeEvent e, double yaw) { e.DirX = Math.Sin(yaw); e.DirZ = Math.Cos(yaw); }

        void Land(int from, int to, MeleeMove move)
        {
            var s = slots[from];
            var t = slots[to];
            FighterId source = IdOf(from), target = IdOf(to);
            bool takedown = move.Kind == MoveKind.Takedown;
            var got = takedown ? new Received(Defence.None, move.Damage, 0) : t.Fighter.Receive(move.Damage, move.Impulse, Facing(t, s));
            ref var e = ref Emit(got.Defence switch
            {
                Defence.Evaded => MeleeEventKind.Evaded,
                Defence.Blocked => MeleeEventKind.Blocked,
                Defence.Broken => MeleeEventKind.GuardBroken,
                _ => MeleeEventKind.Hit,
            }, source, target);
            e.Move = move; e.Moves = s.Moves;
            e.Damage = got.Damage * t.Setup.DamageTaken; e.Impulse = got.Impulse;
            e.X = t.X; e.Y = t.Y + move.Height; e.Z = t.Z;
            SetDirection(ref e, Flat(s, t) > 1e-6 ? Bearing(s, t) : s.Yaw);
            t.Aware = true;
            if (got.Defence == Defence.Evaded) return;

            t.StruckAt = time;
            if (s.Setup.Police) t.PoliceHitAt = time;
            bool provoked = s.FirstStruckBy == target && time - s.FirstStruckAt < cfg.SelfDefenceSeconds
                || t.StruckFirst == source && time - t.StruckFirstAt < cfg.SelfDefenceSeconds;
            if (!provoked)
            {
                t.FirstStruckBy = source;
                s.StruckFirst = target;
                t.FirstStruckAt = s.StruckFirstAt = time;
            }

            if (takedown && move.DownSeconds > 0 && !IsDown(t)) t.Reaction.KnockDown(move.DownSeconds);
            else if (got.Impulse > 0)
            {
                t.Reaction.Hit(Region.Chest, got.Impulse);
                if (got.Defence == Defence.Broken) StopMove(t, cfg.BreakStagger);
                else if (t.Reaction.State != BodyState.Standing) StopMove(t, t.Setup.HitStun);
            }
            SyncBody(to);
            if (s.Brain != null && got.Defence != Defence.Blocked) t.NextTurnAt = Math.Max(t.NextTurnAt, time + cfg.HitGrace);

            if (s.Setup.ReportsAssaults)
            {
                s.AssaultAt = time;
                if (time >= t.ReportAt)
                {
                    t.ReportAt = time + cfg.AssaultEvery;
                    ref var a = ref Emit(MeleeEventKind.Assault, source, target);
                    a.Move = move; a.Moves = s.Moves; a.OnPolice = t.Setup.Police; a.SelfDefence = provoked;
                }
            }
            // Whoever is held from behind never saw who did it.
            if ((!takedown || (move.On & TakedownOn.Downed) != 0) && t.Setup.Brain != null && t.Setup.Brain.RetaliateSeconds > 0 && (t.Foe.IsNone || t.Foe == source)) Engage(target, source, t.Setup.Brain.RetaliateSeconds);
        }

        void StopMove(Slot s, double stagger)
        {
            s.Fighter.Interrupt(stagger);
            s.Anchored = false;
            s.Pressed = MeleeInput.None;
            s.ReadyUntil = double.NegativeInfinity;
            if (s.Foe.IsNone) s.Lock = FighterId.None;
            if (s.HasTurn) EndTurn(s);
        }

        // ---- NPCs: whose turn it is ----

        void EndTurn(Slot s)
        {
            s.HasTurn = false;
            s.LastTurnAt = time;
            var t = Find(s.Foe);
            if (t != null) t.NextTurnAt = Math.Max(t.NextTurnAt, time + cfg.TurnGap);
        }

        void EndFight(int i, bool tell)
        {
            var s = slots[i];
            if (s.Foe.IsNone) return;
            if (s.HasTurn) EndTurn(s);
            var foe = s.Foe;
            s.Foe = FighterId.None;
            s.Fighting = false;
            s.Intent = default;
            s.Fighter.Guard(false);
            if (tell) Emit(MeleeEventKind.Disengaged, IdOf(i), foe);
        }

        /// <summary>
        /// Ends fights that are over, lets the longest waiting NPCs into the fight while there is room, and gives leave to strike:
        /// for each person attacked, to whoever among the NPCs near them has waited longest, at most
        /// <see cref="MeleeConfig.AttackersAtOnce"/> at a time, with a pause between blows, after a hit and after getting up.
        /// </summary>
        void DealTurns()
        {
            int fighting = 0;
            for (int i = 0; i < high; i++) { slots[i].TurnsOut = 0; slots[i].NextUp = -1; }
            for (int i = 0; i < high; i++)
            {
                var s = slots[i];
                if (!s.Used || s.Foe.IsNone) continue;
                var t = Find(s.Foe);
                if (t == null || t.Out || time >= s.FoeUntil || Math.Abs(t.Y - s.Y) > 1 || Flat(s, t) > s.Setup.Brain.FightRange) { EndFight(i, true); continue; }
                if (s.HasTurn && s.Fighter.Move == null && time - s.TurnAt > cfg.TurnTimeout) EndTurn(s);
                if (s.HasTurn) t.TurnsOut++;
                if (s.Fighting) fighting++;
            }
            while (fighting < MaxNpcFighters)
            {
                int next = -1;
                for (int i = 0; i < high; i++)
                {
                    var s = slots[i];
                    if (s.Used && !s.Foe.IsNone && !s.Fighting && (next < 0 || s.EngagedAt < slots[next].EngagedAt)) next = i;
                }
                if (next < 0) break;
                slots[next].Fighting = true;
                fighting++;
            }
            for (int i = 0; i < high; i++)
            {
                var s = slots[i];
                if (!s.Used || !s.Fighting || s.HasTurn || !CanAct(s) || s.Fighter.Move != null || s.Brain.AttackAt > time + .3) continue;
                var t = Find(s.Foe);
                if (t.Reaction.State != BodyState.Standing && t.Reaction.State != BodyState.Staggered || time < t.NextTurnAt || t.TurnsOut >= cfg.AttackersAtOnce) continue;
                if (s.Moves.LightCount == 0 || s.Fighter.Stamina < s.Moves.Light(0).Cost || Flat(s, t) > cfg.TurnRange + Longer(s)) continue;
                if (t.NextUp < 0 || s.LastTurnAt < slots[t.NextUp].LastTurnAt) t.NextUp = i;
            }
            for (int i = 0; i < high; i++)
            {
                var t = slots[i];
                if (!t.Used || t.NextUp < 0) continue;
                var s = slots[t.NextUp];
                s.HasTurn = true;
                s.TurnAt = time;
                t.NextTurnAt = time + cfg.TurnGap;
            }
        }

        static double Longer(Slot s) => s.Moves.Weapon == null ? 0 : .8 * s.Moves.Weapon.Reach;

        void Think(int i)
        {
            var s = slots[i];
            var t = Find(s.Foe);
            if (t == null) return; // the next deal ends the fight
            var f = s.Fighter;
            var their = t.Fighter;
            FighterId me = IdOf(i), theirs = t.Foe.IsNone ? t.Lock : t.Foe;
            bool threat = their.Move != null && !their.Landed && their.Move.Kind == MoveKind.Strike && (theirs.IsNone || theirs == me);
            bool open = t.Reaction.State == BodyState.Standing || t.Reaction.State == BodyState.Staggered;
            double distance = Flat(s, t);
            if (!s.Brain.Think(time, distance, f.Stamina, f.Move != null || !CanAct(s), threat ? their.Serial : 0,
                s.HasTurn && open, s.Moves, Longer(s) + (s.HasTurn ? 0 : cfg.WaitBack), out var intent)) return;
            KeepApart(i, t, ref intent);
            s.Intent = intent;
            f.Guard(intent.Guard && CanAct(s));
            if (intent.Move == null || !CanAct(s)) return;
            if (intent.Move.Kind == MoveKind.Dodge) StartDodge(i, intent.MoveSide);
            else StartStrike(i, intent.Move);
        }

        /// <summary>Walks round the opponent away from the nearest other NPC on them, so that several spread out instead of queueing in one spot.</summary>
        void KeepApart(int i, Slot foe, ref FightIntent intent)
        {
            var s = slots[i];
            double nearest = cfg.Elbow;
            Slot other = null;
            for (int k = 0; k < high; k++)
            {
                var o = slots[k];
                if (k == i || !o.Used || !o.Fighting || o.Foe != s.Foe) continue;
                double dx = o.X - s.X, dz = o.Z - s.Z;
                if (Math.Abs(dx) >= nearest || Math.Abs(dz) >= nearest) continue;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d < nearest || other == null && d <= nearest) { nearest = d; other = o; }
            }
            if (other == null) return;
            double turn = MeleeGeometry.Turn(other.X - s.X, other.Z - s.Z, Bearing(s, foe));
            intent.Side = turn > 0 ? -.8 : .8;
        }
    }
}
