using System;
using System.Linq;
using GameSystems.HitReact;
using NUnit.Framework;
using K = GameSystems.Melee.MeleeEventKind;

namespace GameSystems.Melee.Tests
{
    public class ArenaTests
    {
        const double Step = 1.0 / 180;

        static (Sim sim, Sim.Body me, Sim.Body them) Pair(double distance = 1, IMeleeWorld world = null, FighterSetup setup = null, MeleeConfig config = null)
        {
            var sim = new Sim(16, world, config);
            var me = sim.Add(FighterSetup.Player(1), 0, 0);
            var them = sim.Add(setup ?? FighterSetup.Civilian(2), 0, distance, Math.PI);
            me.Walks = them.Walks = false;
            return (sim, me, them);
        }

        static void Press(Sim sim, Sim.Body who, MeleeInput input, int side = 0) => sim.Arena.Press(who.Id, input, side);

        /// <summary>Knocks someone down at once.</summary>
        static void Fell(Sim sim, Sim.Body who, HitReaction reaction, double seconds = 5) { reaction.KnockDown(seconds); sim.Frame(); }

        [Test]
        public void AJabLandsOnceWhenItsWindowOpens()
        {
            var (sim, me, them) = Pair();
            Press(sim, me, MeleeInput.Light);
            sim.Run(1, Step);
            Assert.AreEqual(1, sim.Number(K.Swing));
            Assert.AreEqual(1, sim.Number(K.Hit));
            var swing = sim.First(K.Swing);
            var hit = sim.First(K.Hit);
            Assert.AreEqual(them.Id, swing.Target);
            Assert.AreEqual(them.Id, hit.Target);
            Assert.AreEqual(MoveSet.Jab.Open, hit.Time - swing.Time, 1.5 * Step);
            Assert.AreEqual(11, hit.Damage);
            Assert.AreEqual(1, hit.DirZ, 1e-9);
            Assert.AreEqual(1.30, hit.Y, 1e-9);
            Assert.AreEqual(1, hit.Z, 1e-9);
        }

        [Test]
        public void OutOfReachMisses()
        {
            var (sim, me, _) = Pair(1.3);
            Press(sim, me, MeleeInput.Light);
            sim.Run(1);
            Assert.AreEqual(0, sim.Number(K.Hit));
            Press(sim, me, MeleeInput.Heavy);
            sim.Run(1);
            Assert.AreEqual(1, sim.Number(K.Hit), "a kick reaches 1.58 m");
        }

        [Test]
        public void WithoutSnapFacingABlowGoesWhereTheBodyFaces()
        {
            var setup = FighterSetup.Player();
            setup.SnapFacing = false;
            var arena = new MeleeArena(4);
            var me = arena.Add(setup, 0, 0, 0, 0);
            arena.Add(FighterSetup.Civilian(1), 0, 0, 1, 0);
            int Hits(double yaw)
            {
                arena.SetPose(me, 0, 0, 0, yaw, 0);
                arena.Press(me, MeleeInput.Light);
                int hits = 0;
                for (int i = 0; i < 60; i++) { arena.Tick(1.0 / 60); for (int e = 0; e < arena.EventCount; e++) if (arena.Event(e).Kind == K.Hit) hits++; }
                return hits;
            }
            Assert.AreEqual(1, Hits(.5));
            Assert.AreEqual(0, Hits(1), "past the jab's 36 degrees");
        }

        [Test]
        public void ComboRunsJabCrossHookAndStartsOver()
        {
            var (sim, me, them) = Pair(1);
            sim.Arena.SetOut(them.Id, true);
            for (int i = 0; i < 4; i++) { Press(sim, me, MeleeInput.Light); sim.Run(.75); }
            Assert.AreEqual("jab cross hook jab", sim.Moves(K.Swing, me));
            sim.Run(1.2);
            Press(sim, me, MeleeInput.Light);
            sim.Run(.1);
            Assert.AreEqual("jab cross hook jab jab", sim.Moves(K.Swing, me), "the window ran out");
        }

        [Test]
        public void APressIsKeptForTheEndOfAMoveButNotFromItsStart()
        {
            var (sim, me, _) = Pair();
            Press(sim, me, MeleeInput.Light);
            sim.Run(.1);
            Press(sim, me, MeleeInput.Light); // 0.32 s early
            sim.Run(.6);
            Assert.AreEqual("jab", sim.Moves(K.Swing, me));
            Press(sim, me, MeleeInput.Light);
            sim.Run(.40); // the cross takes 0.52
            Press(sim, me, MeleeInput.Light);
            sim.Run(.3);
            Assert.AreEqual("jab cross hook", sim.Moves(K.Swing, me));
        }

        [Test]
        public void StaminaRunsOutAndSaysSo()
        {
            var (sim, me, them) = Pair();
            sim.Arena.SetOut(them.Id, true);
            // each kick takes 28 and 12.9 come back before the next
            for (int i = 0; i < 6; i++) { Press(sim, me, MeleeInput.Heavy); sim.Run(.85); }
            Assert.AreEqual(5, sim.Number(K.Swing));
            Assert.AreEqual(1, sim.Number(K.Exhausted, me));
            sim.Run(5);
            Assert.AreEqual(100, sim.View(me).Stamina);
        }

        [Test]
        public void TheGuardBlocksInFrontBreaksWhenSpentAndNotFromBehind()
        {
            var (sim, me, them) = Pair();
            sim.Arena.Guard(them.Id, true);
            sim.Frame();
            Assert.IsTrue(sim.View(them).Guarding);
            for (int i = 0; i < 9; i++) { Press(sim, me, MeleeInput.Heavy); sim.Run(1.0); }
            Assert.Greater(sim.Number(K.Blocked), 1);
            Assert.AreEqual(1, sim.Number(K.GuardBroken), "costs 31 each, 30 a second come back between kicks after a pause");
            Assert.AreEqual(25 * .12, sim.First(K.Blocked).Damage, 1e-9);
            Assert.AreEqual(25 * .72, sim.First(K.GuardBroken).Damage, 1e-9);

            var (back, a, b) = Pair();
            b.Yaw = 0; // back turned
            back.Arena.Guard(b.Id, true);
            back.Arena.SetOut(a.Id, true); // or b would lock on and turn round
            back.Run(.1);
            b.Yaw = 0;
            back.Arena.SetOut(a.Id, false);
            Press(back, a, MeleeInput.Light);
            for (int i = 0; i < 30; i++) { b.Yaw = 0; back.Frame(); }
            Assert.AreEqual(1, back.Number(K.Hit));
            Assert.AreEqual(0, back.Number(K.Blocked));
        }

        [Test]
        public void ASidestepInTimeEvades()
        {
            var (sim, me, them) = Pair();
            Press(sim, me, MeleeInput.Light);
            Press(sim, them, MeleeInput.Dodge, -1);
            sim.Run(.5);
            Assert.AreEqual(1, sim.Number(K.Evaded));
            Assert.AreEqual(0, sim.Number(K.Hit));
            Assert.AreEqual(-1, sim.First(K.DodgeStarted).Side);
            Press(sim, them, MeleeInput.Dodge);
            sim.Frame();
            Assert.AreEqual(2.4, sim.View(them).Side, 1e-9, "the other side by itself");
        }

        [Test]
        public void BlowsStaggerThenFellAndTheyGetUp()
        {
            var (sim, me, them) = Pair();
            for (int i = 0; i < 6 && sim.Number(K.KnockedDown) == 0; i++) { Press(sim, me, MeleeInput.Light); sim.Run(.55); }
            Assert.AreEqual(1, sim.Number(K.Staggered, them));
            Assert.AreEqual(1, sim.Number(K.KnockedDown, them));
            Assert.AreEqual(BodyState.Down, sim.View(them).Body);
            Assert.IsTrue(sim.View(them).Immobile);
            int hits = sim.Number(K.Hit);
            Press(sim, me, MeleeInput.Light);
            sim.Run(.5);
            Assert.AreEqual(hits, sim.Number(K.Hit), "no punching someone on the ground");
            sim.Run(4);
            Assert.AreEqual(1, sim.Number(K.GettingUp, them));
            Assert.AreEqual(BodyState.Standing, sim.View(them).Body);
        }

        [Test]
        public void JabsFarApartNeverFell()
        {
            var (sim, me, them) = Pair();
            for (int i = 0; i < 12; i++) { Press(sim, me, MeleeInput.Light); sim.Run(6); }
            Assert.AreEqual(12, sim.Number(K.Hit));
            Assert.AreEqual(0, sim.Number(K.KnockedDown, them), "seven hits only count within three seconds");
        }

        [Test]
        public void TakedownNeedsSomeoneDownAndGroundToKneelOn()
        {
            var reaction = new HitReaction(MeleeReactions.Npc);
            var world = new Wall();
            var setup = new FighterSetup { SharedReaction = reaction };
            var (sim, me, them) = Pair(.8, world, setup);
            me.Walks = true;
            Assert.IsFalse(sim.Arena.CanTakedown(me.Id, out _, out _));
            Press(sim, me, MeleeInput.Takedown);
            sim.Run(.3);
            Assert.AreEqual(0, sim.Number(K.TakedownStarted));

            Fell(sim, them, reaction);
            world.GroundFrom = 1;
            Assert.IsFalse(sim.Arena.CanTakedown(me.Id, out _, out _), "no ground");
            world.GroundFrom = double.NegativeInfinity;
            world.Z = .4;
            Assert.IsFalse(sim.Arena.CanTakedown(me.Id, out _, out _), "a wall between");
            world.Z = double.PositiveInfinity;
            Assert.IsTrue(sim.Arena.CanTakedown(me.Id, out var whom, out var move));
            Assert.AreEqual(them.Id, whom);
            Assert.AreEqual("takedown", move.Id);

            Press(sim, me, MeleeInput.Takedown);
            sim.Run(1);
            Assert.AreEqual(1, sim.Number(K.TakedownStarted));
            Assert.AreEqual(16, sim.First(K.Hit).Damage);
            Assert.AreEqual(-.31, me.Z, 1e-6, "1.11 m from the victim");
        }

        [Test]
        public void ATakedownIsOffWhenTheHostDoesNotMakeRoomOrTheVictimGetsUp()
        {
            var reaction = new HitReaction(MeleeReactions.Npc);
            var (sim, me, them) = Pair(.8, null, new FighterSetup { SharedReaction = reaction });
            Fell(sim, them, reaction);
            Press(sim, me, MeleeInput.Takedown); // me.Walks is false: the body stays 0.8 m away
            sim.Run(1);
            Assert.AreEqual(1, sim.Number(K.TakedownStarted));
            Assert.AreEqual(0, sim.Number(K.Hit));
            me.Walks = true;
            Press(sim, me, MeleeInput.Takedown);
            sim.Run(.2);
            reaction.Reset();
            sim.Run(.1);
            Assert.IsNull(sim.View(me).Move);
        }

        [Test]
        public void SomeoneUnawareIsHeldFromBehindOnly()
        {
            var (sim, me, them) = Pair(1, null, FighterSetup.Civilian(2, BrainProfile.Regular));
            sim.Arena.SetAware(them.Id, false);
            sim.Frame();
            Assert.IsFalse(sim.Arena.CanTakedown(me.Id, out _, out _), "they face the player");
            them.Yaw = 0;
            sim.Frame();
            Assert.IsTrue(sim.Arena.CanTakedown(me.Id, out _, out var move));
            Assert.AreEqual("subdue", move.Id);
            Press(sim, me, MeleeInput.Takedown);
            sim.Run(1.7);
            Assert.AreEqual(1, sim.Number(K.KnockedDown, them));
            Assert.AreEqual(0, sim.First(K.Hit).Damage);
            Assert.AreEqual(1, sim.Number(K.Assault), "a witness still sees a crime");
            Assert.AreEqual(0, sim.Number(K.Engaged), "they never saw who it was");
            sim.Run(8);
            Assert.AreEqual(BodyState.Down, sim.View(them).Body);
            sim.Run(6);
            them.Yaw = 0;
            sim.Frame();
            Assert.IsFalse(sim.Arena.CanTakedown(me.Id, out _, out _), "awake and aware now");
        }

        [Test]
        public void AWallStopsTheBlowAndGivesItsSurface()
        {
            var world = new Wall { Z = .5 };
            var (sim, me, _) = Pair(1, world);
            Press(sim, me, MeleeInput.Light);
            sim.Run(1);
            Assert.AreEqual(0, sim.Number(K.Hit));
            Assert.AreEqual(1, sim.Number(K.Surface));
            var e = sim.First(K.Surface);
            Assert.AreEqual(7, e.Surface);
            Assert.AreEqual(.5, e.Z);
            Assert.Less(world.Rays, 20);
        }

        [Test]
        public void TheLockCyclesFromLeftToRightAndSkipsTheTeam()
        {
            var sim = new Sim();
            var me = sim.Add(FighterSetup.Player(), 0, 0);
            var right = sim.Add(FighterSetup.Civilian(1), 1, 1.5);
            var left = sim.Add(FighterSetup.Civilian(2), -1, 1.5);
            var middle = sim.Add(FighterSetup.Civilian(3), 0, 1.4);
            var friend = sim.Add(new FighterSetup { Team = 1 }, 0, 1);
            sim.Arena.Guard(me.Id, true);
            sim.Frame();
            Assert.AreEqual(middle.Id, sim.View(me).Target, "the nearest to the view");
            // The body turns to the lock; the camera stays.
            FighterId Next() { sim.Arena.SetPose(me.Id, 0, 0, 0, me.Yaw, 0); return sim.Arena.CycleTarget(me.Id); }
            Assert.AreEqual(right.Id, Next());
            Assert.AreEqual(left.Id, Next());
            Assert.AreEqual(middle.Id, Next());
            Assert.IsTrue(sim.Arena.Has(friend.Id));
            sim.Arena.Guard(me.Id, false);
            sim.Run(1);
            Assert.IsTrue(sim.View(me).Target.IsNone, "let go after the ready stance");
        }

        [Test]
        public void AssaultsAreReportedOnceInTenSecondsAndMarkThePolice()
        {
            var (sim, me, them) = Pair(1, null, FighterSetup.Officer(9));
            sim.Arena.Disengage(them.Id);
            Press(sim, me, MeleeInput.Light);
            sim.Run(.3);
            Assert.IsTrue(sim.First(K.Assault).OnPolice);
            Assert.IsFalse(sim.First(K.Assault).SelfDefence);
            Assert.AreEqual(1, sim.Number(K.Engaged, them), "an officer hits back");
            Assert.IsTrue(sim.Arena.ResistingArrest(me.Id));
            sim.Arena.Remove(them.Id);
            var other = sim.Add(FighterSetup.Civilian(3), 0, 1);
            other.Walks = false;
            for (int i = 0; i < 16; i++) { Press(sim, me, MeleeInput.Light); sim.Run(1); }
            Assert.AreEqual(3, sim.Number(K.Assault), "the officer, then the other at 0 and past 10 s");
            sim.Run(4);
            Assert.IsFalse(sim.Arena.ResistingArrest(me.Id), "stood still for three seconds");
        }

        [Test]
        public void HittingBackAtAGangIsSelfDefenceAgainstEachOfThem()
        {
            var sim = new Sim(8, null, new MeleeConfig { MaxNpcFighters = 4 });
            var me = sim.Add(FighterSetup.Player(), 0, 0);
            me.Walks = false;
            var gang = new[] { sim.Add(FighterSetup.Civilian(1, BrainProfile.Regular), .7, .8), sim.Add(FighterSetup.Civilian(2, BrainProfile.Regular), -.7, .8) };
            foreach (var g in gang) sim.Arena.Engage(g.Id, me.Id);
            for (int i = 0; i < 1200 && gang.Any(g => sim.Log.All(e => e.Kind != K.Hit || e.Source != g.Id)); i++) sim.Frame();
            foreach (var g in gang) { Assert.Greater(sim.Number(K.Hit, g), 0); sim.Arena.Disengage(g.Id); }
            sim.Run(3); // back on the feet
            foreach (var g in gang)
            {
                foreach (var o in gang) sim.Arena.SetOut(o.Id, o != g);
                g.X = 0; g.Z = 1; g.Walks = false; me.Yaw = 0;
                sim.Arena.Disengage(g.Id);
                Press(sim, me, MeleeInput.Light);
                sim.Run(.32);
                sim.Arena.SetOut(g.Id, true); // before their answer lands
                sim.Run(.4);
            }
            var assaults = sim.Log.Where(e => e.Kind == K.Assault).ToList();
            Assert.AreEqual(2, assaults.Count);
            Assert.IsTrue(assaults.All(e => e.SelfDefence));

            var (fresh, a, b) = Pair(1, null, FighterSetup.Civilian(2, BrainProfile.Regular));
            b.Walks = true;
            Press(fresh, a, MeleeInput.Light);
            fresh.Run(12.5);
            Assert.Greater(fresh.Number(K.Hit, b), 0, "they fought back");
            Press(fresh, a, MeleeInput.Heavy);
            fresh.Run(1);
            Assert.IsTrue(fresh.Log.Where(e => e.Kind == K.Assault).All(e => !e.SelfDefence), "the player started this one");
        }

        [Test]
        public void TwoBlowsInOneStepBothLandWhoeverIsFirstInTheList()
        {
            var (sim, me, them) = Pair(1, null, new FighterSetup { Reactions = new HitReactConfig { DownAt = .5 } });
            Press(sim, me, MeleeInput.Light);
            Press(sim, them, MeleeInput.Light);
            sim.Run(.3);
            Assert.AreEqual(1, sim.Number(K.Hit, me));
            Assert.AreEqual(1, sim.Number(K.Hit, them), "felled in the same step, their blow still counts");
        }

        [Test]
        public void SwitchingWeaponOrLeavingEndsTheMove()
        {
            var (sim, me, them) = Pair(1.6);
            Press(sim, me, MeleeInput.Light);
            sim.Run(.1);
            sim.Arena.SetMoves(me.Id, MoveSet.For(MeleeWeapon.Bat));
            sim.Run(.5);
            Assert.AreEqual(0, sim.Number(K.Hit));
            Press(sim, me, MeleeInput.Light);
            sim.Run(.5);
            Assert.AreEqual(1, sim.Number(K.Hit), "a bat reaches 1.68 m");
            Assert.AreEqual("bat", sim.First(K.Hit).Moves.AnimClass);
            sim.Arena.SetMoves(me.Id, MoveSet.Firearm);
            Press(sim, me, MeleeInput.Light);
            sim.Arena.Guard(me.Id, true);
            sim.Frame();
            Assert.IsNull(sim.View(me).Move);
            Assert.IsFalse(sim.View(me).Guarding);
            them.Z = 1;
            Press(sim, me, MeleeInput.Butt);
            sim.Run(.4);
            Assert.AreEqual("jab whip", sim.Moves(K.Hit, me));
            sim.Arena.SetOut(them.Id, true);
            Assert.IsTrue(sim.View(them).Immobile);
        }

        [Test]
        public void TheHostCanTestItsOwnHitShapes()
        {
            var setup = FighterSetup.Player();
            setup.HostContacts = true;
            var sim = new Sim();
            var me = sim.Add(setup, 0, 0);
            var them = sim.Add(FighterSetup.Civilian(1), 0, 1);
            Press(sim, me, MeleeInput.Light);
            sim.Run(.1);
            Assert.IsFalse(sim.Arena.ReportContact(me.Id, them.Id), "still winding up");
            sim.Run(.1);
            Assert.AreEqual(MovePhase.Active, sim.View(me).Phase);
            Assert.IsTrue(sim.Arena.ReportContact(me.Id, them.Id));
            Assert.IsFalse(sim.Arena.ReportContact(me.Id, them.Id), "once a swing");
            sim.Frame();
            Assert.AreEqual(1, sim.Number(K.Hit), "an event made between ticks is read after the next one");
            sim.Run(.5);
            Assert.AreEqual(1, sim.Number(K.Hit), "and only once");
        }

        [Test]
        public void StaleIdsAndAMovedOriginAreHarmless()
        {
            var (sim, me, them) = Pair();
            sim.Arena.Remove(them.Id);
            Assert.IsFalse(sim.Arena.Has(them.Id));
            var next = sim.Arena.Add(FighterSetup.Civilian(5), 0, 0, 1, 0);
            Assert.AreNotEqual(them.Id, next);
            Assert.IsFalse(sim.Arena.View(them.Id, out _));
            Assert.IsFalse(sim.Arena.Engage(them.Id, me.Id));
            sim.Arena.Press(them.Id, MeleeInput.Light);
            sim.Arena.Remove(them.Id);
            Assert.AreEqual(2, sim.Arena.Count);
            Press(sim, me, MeleeInput.Light);
            sim.Run(.1);
            sim.Arena.Shift(768, 0, -768);
            me.X += 768; me.Z -= 768;
            sim.Arena.SetPose(next, 768, 0, -767, 0);
            sim.Run(.2);
            Assert.AreEqual(1, sim.Number(K.Hit));
            Assert.AreEqual(768, sim.First(K.Hit).X);
        }

        [Test]
        public void BadNumbersAreRefused()
        {
            Assert.Throws<ArgumentException>(() => MeleeMove.Timed("x", .4, .3, .2, 1, 1, 0, 1, 1, 1));
            Assert.Throws<ArgumentException>(() => MeleeMove.Strike("x", .1, .1, .1, 1, 1, 2, 1, 1, 1));
            Assert.Throws<ArgumentException>(() => MeleeMove.Strike("x", .1, double.NaN, .1, 1, 1, 0, 1, 1, 1));
            Assert.Throws<ArgumentException>(() => new MoveSet("x", new[] { MoveSet.Sidestep }));
            var arena = new MeleeArena(1);
            arena.Add(FighterSetup.Player(), 0, 0, 0, 0);
            Assert.Throws<InvalidOperationException>(() => arena.Add(FighterSetup.Player(), 0, 0, 0, 0));
            Assert.AreEqual(0, arena.Tick(double.NaN));
            Assert.AreEqual(0, arena.Tick(-1));
            Assert.AreEqual(18, arena.Tick(100), "a long frame counts as 0.1 s");
        }
    }
}
