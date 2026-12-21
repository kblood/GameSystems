using System;
using GameSystems.HitReact;

namespace GameSystems.Melee
{
    /// <summary>The planar tests of the browser build (targetAngle, facing, inStrike).</summary>
    public static class MeleeGeometry
    {
        /// <summary>The turn from <paramref name="yaw"/> to the bearing of (dx, dz), -pi..pi; + is to the right in Unity's world.</summary>
        public static double Turn(double dx, double dz, double yaw)
        {
            double turn = Math.Atan2(dx, dz) - yaw;
            return Math.Atan2(Math.Sin(turn), Math.Cos(turn));
        }

        /// <summary>Within reach, in the arc and on about the same level.</summary>
        public static bool InStrike(double dx, double dy, double dz, double yaw, MeleeMove move, double maxHeight = 0.75) =>
            Math.Abs(dy) < maxHeight && Math.Sqrt(dx * dx + dz * dz) <= move.Reach && Math.Cos(Turn(dx, dz, yaw)) >= move.Arc;
    }

    public sealed partial class MeleeArena
    {
        enum Victim { Standing, Downed, Unaware }

        static double Flat(Slot a, Slot b) { double x = b.X - a.X, z = b.Z - a.Z; return Math.Sqrt(x * x + z * z); }
        static double Bearing(Slot a, Slot b) => Math.Atan2(b.X - a.X, b.Z - a.Z);
        /// <summary>The cosine between a's front and b.</summary>
        static double Facing(Slot a, Slot b) => Math.Cos(MeleeGeometry.Turn(b.X - a.X, b.Z - a.Z, a.Yaw));

        static bool IsDown(Slot s) => s.Reaction.State == BodyState.Down;

        bool Sees(Slot a, Slot b, double height)
        {
            return world == null || !world.Blocked(a.X, a.Y + height, a.Z, b.X, b.Y + height, b.Z, out _);
        }

        bool Behind(Slot attacker, Slot victim) => Facing(victim, attacker) <= cfg.BehindCone;

        /// <summary>The move works on this victim as they are now.</summary>
        bool Suits(MeleeMove move, int from, int to)
        {
            var t = slots[to];
            if (move.Kind == MoveKind.Strike) return !IsDown(t);
            if ((move.On & TakedownOn.Downed) != 0 && IsDown(t)) return true;
            return (move.On & TakedownOn.UnawareFromBehind) != 0 && !IsDown(t) && !t.Aware && Behind(slots[from], t);
        }

        /// <summary>
        /// The soft lock (selectMeleeTarget): people within the range and the angle of the view that nothing hides. Keeps the lock
        /// while it is among them, else the nearest with the angle counted as distance; cycling goes left to right and round.
        /// The sight ray is cast only for one who would win.
        /// </summary>
        FighterId FindTarget(int from, Victim kind, bool cycle)
        {
            var s = slots[from];
            int best = -1, first = -1;
            double bestScore = double.PositiveInfinity, bestDistance = 0, firstAngle = 0, firstDistance = 0;
            int current = Find(s.Lock) == null ? -1 : s.Lock.Slot;
            double currentAngle = 0, currentDistance = 0;
            if (current >= 0)
            {
                if (!Candidate(s, current, from, kind, out currentAngle, out currentDistance)) current = -1;
                else if (!cycle && Sees(s, slots[current], .8)) return s.Lock;
            }
            for (int i = 0; i < high; i++)
            {
                if (!Candidate(s, i, from, kind, out double angle, out double distance)) continue;
                if (!cycle)
                {
                    double score = distance + Math.Abs(angle) * cfg.LockAngleCost;
                    if (score < bestScore && Sees(s, slots[i], .8)) { bestScore = score; best = i; }
                    continue;
                }
                bool wins = first < 0 || After(firstAngle, firstDistance, first, angle, distance, i);
                bool next = current >= 0 && i != current && After(angle, distance, i, currentAngle, currentDistance, current)
                    && (best < 0 || After(bestScore, bestDistance, best, angle, distance, i));
                if (!wins && !next || !Sees(s, slots[i], .8)) continue;
                if (wins) { first = i; firstAngle = angle; firstDistance = distance; }
                if (next) { best = i; bestScore = angle; bestDistance = distance; }
            }
            if (cycle && best < 0) best = first;
            return best < 0 ? FighterId.None : IdOf(best);
        }

        /// <summary>a comes after b from left to right (then nearer first).</summary>
        static bool After(double angleA, double distanceA, int a, double angleB, double distanceB, int b) =>
            angleA != angleB ? angleA > angleB : distanceA != distanceB ? distanceA > distanceB : a > b;

        bool Candidate(Slot s, int i, int from, Victim kind, out double angle, out double distance)
        {
            angle = distance = 0;
            var t = slots[i];
            if (i == from || !t.Used || t.Out || t.Reaction.State == BodyState.Dead) return false;
            if (s.Setup.Team != 0 && s.Setup.Team == t.Setup.Team) return false;
            if (IsDown(t) != (kind == Victim.Downed) || kind == Victim.Unaware && (t.Aware || !Behind(s, t))) return false;
            double dx = t.X - s.X, dz = t.Z - s.Z;
            if (Math.Abs(dx) > cfg.LockRange || Math.Abs(dz) > cfg.LockRange || Math.Abs(t.Y - s.Y) > cfg.LockHeight) return false;
            distance = Math.Sqrt(dx * dx + dz * dz);
            if (distance > cfg.LockRange) return false;
            angle = MeleeGeometry.Turn(dx, dz, s.ViewYaw);
            return Math.Abs(angle) <= cfg.LockAngle;
        }

        /// <summary>Someone down (with a clear, walkable place to kneel at), else someone unaware from behind.</summary>
        bool FindTakedown(int from, out FighterId target, out MeleeMove move, out double shiftX, out double shiftZ)
        {
            var s = slots[from];
            shiftX = shiftZ = 0;
            target = FighterId.None;
            move = null;
            if (!s.Grounded) return false;
            if (s.Moves.Takedown != null)
            {
                target = FindTarget(from, Victim.Downed, false);
                if (!target.IsNone && Kneel(s, slots[target.Slot], s.Moves.Takedown, out shiftX, out shiftZ)) { move = s.Moves.Takedown; return true; }
            }
            if (s.Moves.Subdue != null)
            {
                target = FindTarget(from, Victim.Unaware, false);
                if (!target.IsNone && Flat(s, slots[target.Slot]) <= s.Moves.Subdue.Reach) { move = s.Moves.Subdue; return true; }
            }
            target = FighterId.None;
            return false;
        }

        bool Kneel(Slot s, Slot t, MeleeMove move, out double dx, out double dz)
        {
            dx = dz = 0;
            double distance = Flat(s, t);
            if (distance < .25 || distance > move.Reach || Math.Abs(t.Y - s.Y) > cfg.TakedownHeight) return false;
            double x = (t.X - s.X) / distance, z = (t.Z - s.Z) / distance;
            dx = x * (distance - cfg.TakedownStandoff);
            dz = z * (distance - cfg.TakedownStandoff);
            if (world == null) return true;
            for (int side = -1; side <= 1; side++)
                for (int up = 0; up < 2; up++)
                {
                    double ax = s.X + z * .34 * side, az = s.Z - x * .34 * side, ay = s.Y + (up == 0 ? .45 : .95);
                    if (world.Blocked(ax, ay, az, ax + dx, ay, az + dz, out _)) return false;
                }
            return world.CanStand(s.X + dx, s.Y, s.Z + dz);
        }
    }
}
