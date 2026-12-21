using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static GameSystems.Melee.PoseChannel;

namespace GameSystems.Melee.Tests
{
    /// <summary>The motions against a body of the reference size: contact on time, limbs that reach, hands outside the body, planted feet.</summary>
    public class PoseTests
    {
        static readonly (MeleeMove move, MoveSet set)[] Moves =
            new[] { MoveSet.Fists, MoveSet.Firearm, MoveSet.Bat, MoveSet.Crowbar }.SelectMany(s => Enumerable.Range(0, s.LightCount).Select(s.Light)
                .Concat(new[] { s.Heavy, s.Butt, s.Dodge, s.Takedown, s.Subdue }).Where(m => m != null).Select(m => (m, s))).ToArray();

        static float[] At(MeleeClip c, double t) { var p = new float[Count]; c.Sample(t, p); return p; }
        static IEnumerable<double> Times(MeleeClip c) { for (double t = 0; t <= c.Duration + 1e-9; t += 1 / 120.0) yield return t; }
        static double Len(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

        /// <summary>A shoulder of the reference body: 0.50 over the hips, 0.18 out, carried by the hips' and spine's bends (small-angle order as the host's).</summary>
        static (double x, double y, double z) Shoulder(float[] p, int side)
        {
            double x = 0.18 * side, y = 0.50, z = 0;
            void Turn(double pitch, double yaw, double roll)
            {
                double c = Math.Cos(roll), s = Math.Sin(roll); (x, y) = (x * c - y * s, x * s + y * c);
                c = Math.Cos(pitch); s = Math.Sin(pitch); (y, z) = (y * c - z * s, y * s + z * c);
                c = Math.Cos(yaw); s = Math.Sin(yaw); (x, z) = (x * c + z * s, z * c - x * s);
            }
            // half the spine's bend sits under the shoulders' lever
            Turn(p[SpinePitch] * .6, p[SpineYaw], p[SpineRoll] * .6);
            Turn(p[HipPitch], p[HipYaw], p[HipRoll]);
            return (x + p[PelvisX], y + p[PelvisY], z + p[PelvisZ]);
        }

        [Test]
        public void EveryMoveOfEverySetHasAClipThatLandsWhenItsWindowOpens()
        {
            foreach (var (move, set) in Moves)
            {
                var clip = MeleePoses.Of(move, set);
                Assert.That(clip, Is.Not.Null, $"{set.AnimClass} {move.Id}");
                Assert.That(clip.Contact / clip.Duration, Is.EqualTo(move.Open / move.Duration).Within(1e-6), $"{set.AnimClass} {move.Id}");
                if (move.Kind != MoveKind.Strike) continue;
                Assert.That(clip.With, Is.Not.EqualTo(StrikeWith.None));
                Assert.That(clip.Standoff, Is.InRange(.7, move.Reach), $"{set.AnimClass} {move.Id} looks right inside its reach");
            }
        }

        [Test]
        public void TheStrikingLimbIsOutAtTheContactAndHoldsThroughTheWindow()
        {
            foreach (var clip in new[] { MeleePoses.Jab, MeleePoses.Cross, MeleePoses.Kick })
            {
                int at = (clip.With == StrikeWith.LeftHand ? LeftHand : clip.With == StrikeWith.RightHand ? RightHand : RightFoot) + 2;
                double most = Times(clip).Max(t => At(clip, t)[at]), then = At(clip, clip.Contact)[at];
                Assert.That(then, Is.EqualTo(most).Within(.005), clip.Name);
                Assert.That(At(clip, clip.Contact - .06)[at], Is.LessThan(then - .10), clip.Name + " is still on its way just before");
            }
        }

        [Test]
        public void HandsAndFeetStayWithinReachOfTheBody()
        {
            foreach (var clip in MeleePoses.All)
                foreach (double t in Times(clip))
                {
                    var p = At(clip, t);
                    Assert.That(p.All(v => !float.IsNaN(v) && !float.IsInfinity(v)), clip.Name);
                    for (int i = 0; i < 2; i++)
                    {
                        int hand = i == 0 ? LeftHand : RightHand, foot = i == 0 ? LeftFoot : RightFoot, side = i == 0 ? -1 : 1;
                        if (i == 1 || p[TwoHands] < .5f)
                        {
                            var s = Shoulder(p, side);
                            Assert.That(Len(p[hand] - s.x, p[hand + 1] - s.y, p[hand + 2] - s.z), Is.LessThan(.60), $"{clip.Name} at {t:0.000}: the {(i == 0 ? "left" : "right")} wrist is out of reach");
                        }
                        Assert.That(Len(p[foot] - p[PelvisX] - .09 * side, p[foot + 1] - p[PelvisY], p[foot + 2] - p[PelvisZ]), Is.LessThan(.90), $"{clip.Name} at {t:0.000}: a foot is out of reach");
                        Assert.That(p[foot + 1], Is.GreaterThan(AnkleHeight - .003), $"{clip.Name} at {t:0.000}: a foot under the ground");
                    }
                }
        }

        [Test]
        public void HandsStayOutOfTheirOwnHeadAndChest()
        {
            foreach (var clip in MeleePoses.All.Where(c => !c.Name.StartsWith("recover") && c != MeleePoses.GroundTakedown))
                foreach (double t in Times(clip))
                {
                    var p = At(clip, t);
                    var l = Shoulder(p, -1); var r = Shoulder(p, 1);
                    double nx = (l.x + r.x) / 2, ny = (l.y + r.y) / 2, nz = (l.z + r.z) / 2;
                    for (int i = 0; i < 2; i++)
                    {
                        int hand = i == 0 ? LeftHand : RightHand;
                        if (i == 0 && p[TwoHands] >= .5f) continue;
                        double head = Len(p[hand] - nx, p[hand + 1] - (ny + .22), p[hand + 2] - (nz + .02));
                        Assert.That(head, Is.GreaterThan(.13), $"{clip.Name} at {t:0.000}: a wrist in the head");
                        bool chest = p[hand + 1] < ny && p[hand + 1] > p[PelvisY];
                        if (chest) Assert.That(Math.Sqrt(Math.Pow((p[hand] - nx) / .19, 2) + Math.Pow((p[hand + 2] - nz) / .12, 2)), Is.GreaterThan(1), $"{clip.Name} at {t:0.000}: a wrist in the chest");
                    }
                }
        }

        [Test]
        public void APlantedFootDoesNotDrift()
        {
            foreach (var clip in new[] { MeleePoses.Jab, MeleePoses.Cross, MeleePoses.Hook, MeleePoses.Kick, MeleePoses.Whip, MeleePoses.BatSwing, MeleePoses.BarOver })
                foreach (double t in Times(clip))
                {
                    var p = At(clip, t);
                    Assert.That(p[LeftFoot], Is.EqualTo(-.13f).Within(.011), clip.Name);
                    Assert.That(p[LeftFoot + 2], Is.EqualTo(.19f).Within(.011), clip.Name);
                }
        }

        [Test]
        public void ABlowEndsInTheStanceItStartedFrom()
        {
            foreach (var (move, set) in Moves)
            {
                if (move == MoveSet.Whip) continue;
                var clip = MeleePoses.Of(move, set);
                var ready = At(clip.Name.EndsWith("-bat") ? MeleePoses.ReadyBat : clip.Name.EndsWith("-bar") ? MeleePoses.ReadyBar : MeleePoses.Ready, 0);
                Assert.That(At(clip, clip.Duration), Is.EqualTo(ready).Within(1e-5f), clip.Name);
            }
        }

        [Test]
        public void AToolSwingsThroughTheContactPointedAtTheTarget()
        {
            foreach (var clip in MeleePoses.All.Where(c => c.With == StrikeWith.Tool))
            {
                foreach (double t in Times(clip))
                {
                    var q = At(clip, t);
                    Assert.That(Len(q[Tool], q[Tool + 1], q[Tool + 2]), Is.GreaterThan(.25), $"{clip.Name} at {t:0.000}: the tool has no direction");
                }
                var p = At(clip, clip.Contact);
                Assert.That(p[Tool + 2] / Len(p[Tool], p[Tool + 1], p[Tool + 2]), Is.GreaterThan(.97), clip.Name);
                var before = At(clip, clip.Contact - .02); var after = At(clip, clip.Contact + .02);
                double along = (after[Tool] - before[Tool]) * clip.AimX + (after[Tool + 1] - before[Tool + 1]) * clip.AimY;
                Assert.That(along, Is.GreaterThan(.15), clip.Name + " moves the way it lands");
            }
        }

        [Test]
        public void ASlowerToolPlaysTheSameClipSlower()
        {
            var move = MoveSet.Bat.Light(0);
            Assert.That(move.Damage, Is.EqualTo(37).Within(1e-9));
            Assert.That(move.Duration, Is.EqualTo(.62 / .85).Within(1e-9));
            var clip = MeleePoses.Of(move, MoveSet.Bat);
            var a = new float[Count];
            clip.Sample(move, move.Open, a);
            Assert.That(a, Is.EqualTo(At(clip, clip.Contact)).Within(1e-4f));
        }

        [Test]
        public void SamplingDoesNotAllocate()
        {
            var p = new float[Count];
            MeleePoses.Jab.Sample(.1, p);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) MeleePoses.Jab.Sample(i * .0004, p);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
        }
    }
}
