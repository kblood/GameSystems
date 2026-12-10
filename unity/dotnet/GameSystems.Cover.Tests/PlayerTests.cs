using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>Deterministic player scenarios for the cover controller (COVER_PLAN §6.2, §12 acceptance), 60 Hz ticks.</summary>
    public class PlayerTests
    {
        const double Dt = 1.0 / 60;

        sealed class Sim
        {
            public readonly CoverStore Store;
            public readonly PlayerCoverController Ctl;
            public readonly PlayerCoverState S = new PlayerCoverState();
            public double Px, Pz;
            public PlayerFrame F;
            public readonly List<string> Events = new List<string>();

            public Sim(IEnumerable<CoverSource> src, CoverConfig cfg = null, string tier = "HIGH")
            {
                cfg ??= Fx.Cfg;
                var list = src.ToList();
                Store = Fx.Store(Fx.Build("t", list, cfg: cfg), list, cfg);
                Ctl = new PlayerCoverController(Store, tier);
            }

            public PlayerFrame Tick(CoverIntents i, double vx = 0, double vz = 0)
            {
                F = Ctl.Step(S, i, Px, 0, Pz, vx, vz, Dt);
                Events.AddRange(F.Events);
                if (S.State == CoverState.Free || S.State == CoverState.Exit || S.State == CoverState.Stagger) { }
                else { Px = F.AnchorX; Pz = F.AnchorZ; }
                return F;
            }

            public void Run(double seconds, CoverIntents i) { for (int n = (int)Math.Round(seconds / Dt); n > 0; n--) Tick(i); }

            public void Enter(double x, double z, double mx, double mz)
            {
                Px = x; Pz = z;
                Tick(new CoverIntents { CoverPressed = true, MoveX = mx, MoveZ = mz });
                Run(0.5, default);
            }
        }

        static CoverIntents Move(double x, double z) => new CoverIntents { MoveX = x, MoveZ = z };

        [Test]
        public void EntersWithin2mTwentyOfTwenty()
        {
            int ok = 0;
            for (int k = 0; k < 20; k++)
            {
                var sim = new Sim(Fx.Corner());
                double d = 0.1 + k * 0.09, z = -4 + k * 0.4;
                sim.Enter(5.42 + d, z, -1, 0);
                if (sim.S.State == CoverState.Attached && sim.S.RailId == "t:bld:f0" && Math.Abs(sim.F.AnchorX - 5.42) < 1e-9 && Math.Abs(sim.F.AnchorZ - z) < 1e-6) ok++;
            }
            Assert.That(ok, Is.EqualTo(20));
        }

        [Test]
        public void NoEntryFrom2_5mOrMore()
        {
            for (int k = 0; k < 20; k++)
            {
                var sim = new Sim(Fx.Corner());
                sim.Enter(5.42 + 2.5 + k * 0.1, -4 + k * 0.4, -1, 0);
                Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
                Assert.That(sim.Events, Does.Contain("nocover"));
            }
        }

        [Test]
        public void EntryNeedsFacingTheRailAndTheCone()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, 0, 1); // moving along the wall: outside the 45° cone
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
            sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, 1, 0); // moving away
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
            sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, -0.8, 0.6); // 37° off: inside the cone
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
        }

        [Test]
        public void SnapTimingShortAndLongAndSlam()
        {
            var sim = new Sim(Fx.Corner());
            sim.Px = 6.4; sim.Pz = 0;
            sim.Tick(new CoverIntents { CoverPressed = true, MoveX = -1 });
            Assert.That(sim.S.Duration, Is.EqualTo(0.18));
            sim = new Sim(Fx.Corner());
            sim.Px = 7.4; sim.Pz = 0;
            sim.Tick(new CoverIntents { CoverPressed = true, MoveX = -1 }, -5, 0);
            Assert.That(sim.S.Duration, Is.EqualTo(Math.Min(1.98 / 6.5, 0.35)).Within(1e-9));
            Assert.That(sim.Events, Does.Contain("slam"));
            // Ease-out: monotone approach, no overshoot.
            double last = sim.Px;
            for (int n = 0; n < 30; n++) { var f = sim.Tick(default); Assert.That(f.AnchorX, Is.LessThanOrEqualTo(last + 1e-12).And.GreaterThanOrEqualTo(5.42 - 1e-12)); last = f.AnchorX; }
        }

        [Test]
        public void SlideStopsQuarterMetreBeforeConcaveEnd()
        {
            var sim = new Sim(Fx.InsideCorner());
            sim.Enter(6, 1.2, 0, -1);
            Assert.That(sim.S.RailId, Is.EqualTo("t:lx:f2"));
            sim.Run(8, Move(-1, 0));
            var r = sim.Store.Rail(sim.S.RailId);
            Assert.That(sim.S.T, Is.EqualTo(r.Length - 0.25).Within(1e-9));
            Assert.That(sim.F.AnchorX, Is.EqualTo(0.3 + 0.25).Within(0.002));
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached), "no wrap into a concave corner");
            // The other end is open: the slide reaches it.
            sim.Run(8, Move(1, 0));
            Assert.That(sim.S.T, Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void SlideSpeedsLowAndHigh()
        {
            var sim = new Sim(Fx.Barrier().Concat(Fx.Corner().Select(s => s)).Where(s => s.Id == "barrier"));
            sim.Enter(0, 1.5, 0, -1);
            double t0 = sim.S.T;
            sim.Run(0.5, Move(-1, 0)); // tangent of the +z face is (-1, 0)
            Assert.That(sim.S.T - t0, Is.EqualTo(0.5 * 1.8 - 0.08 * 1.8 / 2).Within(0.05), "1.8 m/s with an 0.08 s ramp");
        }

        [Test]
        public void PullAwayExitsAfter0_2s()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, -1, 0);
            sim.Run(0.15, Move(1, 0));
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
            sim.Run(0.1, Move(1, 0));
            Assert.That(sim.Events, Does.Contain("exit"));
            sim.Run(0.2, default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
            Assert.That(sim.Store.Reservations.SlotOf("player"), Is.Null);
        }

        [Test]
        public void TapExitsAndReentryIsBlockedBriefly()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, -1, 0);
            sim.Tick(new CoverIntents { CoverPressed = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Exit));
            sim.Run(0.2, default);
            sim.Px = 6.5;
            sim.Tick(new CoverIntents { CoverPressed = true, MoveX = -1 });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free), "re-entry on the same rail waits 0.45 s");
            sim.Run(0.3, default);
            sim.Tick(new CoverIntents { CoverPressed = true, MoveX = -1 });
            Assert.That(sim.S.State, Is.Not.EqualTo(CoverState.Free));
        }

        [Test]
        public void HoldModeLeavesOnRelease()
        {
            var cfg = new CoverConfig();
            cfg.player.entryMode = "hold";
            var sim = new Sim(Fx.Corner(), cfg);
            sim.Px = 6.5;
            sim.Tick(new CoverIntents { CoverPressed = true, CoverHeld = true, MoveX = -1 });
            sim.Run(0.5, new CoverIntents { CoverHeld = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
            sim.Tick(default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Exit));
        }

        [Test]
        public void PopOverLowCover()
        {
            var sim = new Sim(Fx.Barrier());
            sim.Enter(0, 1.5, 0, -1);
            Assert.That(sim.F.Posture, Is.EqualTo("low-hide"));
            Assert.That(sim.F.Crouch, Is.True);
            sim.Run(0.2, new CoverIntents { Aim = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Pop));
            Assert.That(sim.F.Posture, Is.EqualTo("pop"));
            Assert.That(sim.F.WeaponMode, Is.EqualTo("ads"));
            Assert.That(sim.F.AimBlocked, Is.False);
            Assert.That(sim.F.Exposure.DamageMul, Is.EqualTo(0.6));
            sim.Run(0.2, default);
            Assert.That(sim.F.Posture, Is.EqualTo("low-hide"));
        }

        [Test]
        public void LeanAtHighCoverEdgeAndBlockedMidWall()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 4.8, -1, 0);
            sim.Run(0.25, new CoverIntents { Aim = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Lean));
            Assert.That(sim.F.Posture, Is.EqualTo("lean"));
            Assert.That(sim.F.Side, Is.EqualTo(1));
            Assert.That(sim.F.AnchorZ, Is.EqualTo(5 + 0.42).Within(1e-9), "leaned 0.42 m past the corner");
            Assert.That(sim.F.CameraShoulder, Is.EqualTo(1.2));

            var mid = new Sim(Fx.Corner());
            mid.Enter(6.5, 0, -1, 0);
            mid.Tick(new CoverIntents { Aim = true });
            Assert.That(mid.F.AimBlocked, Is.True, "mid-wall aim is blocked by the barrel check");
            Assert.That(mid.F.Posture, Is.EqualTo("high-hide"));
        }

        [Test]
        public void AimNearAnEdgeAutoSlidesThenLeans()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 4.0, -1, 0);
            sim.Run(1.0, new CoverIntents { Aim = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Lean));
        }

        [Test]
        public void BlindFireExposesHands()
        {
            var sim = new Sim(Fx.Barrier());
            sim.Enter(0, 1.5, 0, -1);
            sim.Tick(new CoverIntents { Fire = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Blind));
            Assert.That(sim.F.Posture, Is.EqualTo("blind"));
            Assert.That(sim.F.WeaponMode, Is.EqualTo("blind"));
            Assert.That(sim.F.SpreadMul, Is.EqualTo(3.5));
            Assert.That(sim.F.Exposure.Points.Single().Name, Is.EqualTo("hands"));
            Assert.That(sim.F.Exposure.VisibleUntil, Is.EqualTo(sim.S.Now + 1.5).Within(1e-9));
            sim.Run(0.5, default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Blind), "held 0.6 s after the last shot");
            sim.Run(0.2, default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
        }

        [Test]
        public void VaultOverLowCover()
        {
            var sim = new Sim(Fx.Barrier());
            sim.Enter(0, 1.5, 0, -1);
            sim.Tick(new CoverIntents { Jump = true, MoveZ = -1 });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Vault));
            sim.Run(0.6, default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
            Assert.That(sim.S.Z, Is.EqualTo(-0.72).Within(1e-9), "landed past the barrier");
            Assert.That(sim.Events, Does.Contain("landed"));
        }

        [Test]
        public void VaultRefusedWhenLandingIsBlocked()
        {
            var src = Fx.Barrier();
            var sim = new Sim(src);
            var crate = Fx.Box("tall", 0, -1.3, 2, 1, 2.5);
            sim.Store.AddTile(new CoverTile { Id = "u" }, new[] { crate });
            sim.Enter(0, 1.5, 0, -1);
            sim.Tick(new CoverIntents { Jump = true, MoveZ = -1 });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
            Assert.That(sim.Events, Does.Contain("vault_refused"));
        }

        [Test]
        public void VaultNotOfferedOnHighCover()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, -1, 0);
            sim.Tick(new CoverIntents { Jump = true, MoveX = -1 });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
        }

        [Test]
        public void WrapAroundAConvexCorner()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 4.5, -1, 0);
            sim.Run(1.0, Move(0, 1));
            Assert.That(sim.Events, Does.Contain("wrap"));
            sim.Run(0.5, default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
            Assert.That(sim.S.RailId, Is.EqualTo("t:bld:f2"));
            Assert.That(sim.F.AnchorX, Is.EqualTo(5).Within(0.01));
            Assert.That(sim.F.AnchorZ, Is.EqualTo(5.42).Within(0.002));
        }

        [Test]
        public void WrapDisabledByAbility()
        {
            var cfg = new CoverConfig();
            cfg.player.abilities.wrap = false;
            var sim = new Sim(Fx.Corner(), cfg);
            sim.Enter(6.5, 4.5, -1, 0);
            sim.Run(1.0, Move(0, 1));
            Assert.That(sim.Events, Does.Not.Contain("wrap"));
            Assert.That(sim.S.RailId, Is.EqualTo("t:bld:f0"));
        }

        static List<CoverSource> TwoWalls() => new List<CoverSource>
        {
            Fx.Box("w1", 0, 0, 8, 0.4, 1.1, kind: SourceKind.Wall),
            Fx.Box("w2", 0, 8, 8, 0.4, 1.1, kind: SourceKind.Wall),
        };

        [Test]
        public void DashToAMarkedRail()
        {
            var sim = new Sim(TwoWalls());
            sim.Enter(0, 1.5, 0, -1);
            Assert.That(sim.S.RailId, Is.EqualTo("t:w1:f2"));
            sim.Run(0.2, new CoverIntents { CamZ = 1 });
            Assert.That(sim.F.DashTargetRailId, Is.EqualTo("t:w2:f3"));
            sim.Tick(new CoverIntents { Jump = true, CamZ = 1 });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Dash));
            sim.Run(2.0, new CoverIntents { CamZ = 1 });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Attached));
            Assert.That(sim.S.RailId, Is.EqualTo("t:w2:f3"));
            Assert.That(sim.F.AnchorZ, Is.EqualTo(8 - 0.2 - 0.42).Within(0.002));
        }

        [Test]
        public void DashScanRunsAtTierRate()
        {
            var sim = new Sim(TwoWalls(), tier: "MINIMAL");
            sim.Enter(0, 1.5, 0, -1);
            sim.S.DashScanTimer = 0;
            sim.Tick(new CoverIntents { CamZ = 1 });
            Assert.That(sim.S.DashScanTimer, Is.EqualTo(0.25).Within(1e-9), "4 Hz on MINIMAL");
        }

        [Test]
        public void AutoCrouchOnlyWhenEnabledAndInCombat()
        {
            var off = new Sim(Fx.Barrier());
            off.Px = 0; off.Pz = 1.3;
            off.Run(0.3, new CoverIntents { InCombat = true, CamZ = -1 });
            Assert.That(off.S.State, Is.EqualTo(CoverState.Free));
            var cfg = new CoverConfig();
            cfg.player.autoCrouch = true;
            var on = new Sim(Fx.Barrier(), cfg);
            on.Px = 0; on.Pz = 1.3;
            on.Run(0.3, new CoverIntents { CamZ = -1 });
            Assert.That(on.S.State, Is.EqualTo(CoverState.Free), "not out of combat");
            on.Run(0.3, new CoverIntents { InCombat = true, CamZ = -1 });
            Assert.That(on.S.State, Is.EqualTo(CoverState.Attached));
        }

        [Test]
        public void PromptByPolicy()
        {
            var sim = new Sim(Fx.Barrier());
            sim.Px = 0; sim.Pz = 1.5;
            Assert.That(sim.Tick(default).PromptRailId, Is.Null, "combat policy: no prompt out of combat");
            Assert.That(sim.Tick(new CoverIntents { InCombat = true }).PromptRailId, Is.EqualTo("t:barrier:f2"));
            var cfg = new CoverConfig();
            cfg.hud.promptPolicy = "never";
            var never = new Sim(Fx.Barrier(), cfg);
            never.Px = 0; never.Pz = 1.5;
            Assert.That(never.Tick(new CoverIntents { InCombat = true }).PromptRailId, Is.Null);
        }

        [Test]
        public void UnavailableLeavesImmediately()
        {
            var sim = new Sim(Fx.Corner());
            sim.Enter(6.5, 0, -1, 0);
            sim.Tick(new CoverIntents { Unavailable = true });
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
            Assert.That(sim.Events, Does.Contain("blocked"));
        }

        [Test]
        public void CompromisedRailStaggers()
        {
            var sim = new Sim(Fx.Barrier());
            sim.Enter(0, 1.5, 0, -1);
            Assert.That(sim.Store.Reservations.SlotOf("player"), Is.Not.Null, "the player holds the slot it is on");
            sim.Store.InvalidateSource("barrier", CompromiseReason.Smashed);
            sim.Tick(default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Stagger));
            sim.Run(0.4, default);
            Assert.That(sim.S.State, Is.EqualTo(CoverState.Free));
        }

        [Test]
        public void ReplayIsDeterministic()
        {
            string Run()
            {
                var sim = new Sim(Fx.Corner().Concat(Fx.Barrier().Select(b => CoverSources.FromProp("barrier", "barrier", 10, 0, 0, 3, 0.6, 1.05, 1, 0, Fx.Cfg))));
                var log = new List<string>();
                sim.Px = 6.5; sim.Pz = 1;
                for (int n = 0; n < 240; n++)
                {
                    var i = new CoverIntents { CoverPressed = n == 0, MoveX = n < 60 ? -1 : 0, MoveZ = n >= 60 && n < 150 ? 1 : 0, Aim = n >= 150 && n < 200, CamX = -1 };
                    var f = sim.Tick(i);
                    log.Add($"{f.State} {f.RailId} {f.T:R} {f.AnchorX:R} {f.AnchorZ:R} {f.Posture} {string.Join("+", f.Events)}");
                }
                return string.Join("\n", log);
            }
            string a = Run(), b = Run();
            Assert.That(a, Is.EqualTo(b));
            Assert.That(Fx.Sha1(a), Is.EqualTo(Fx.Sha1(b)));
        }
    }
}
