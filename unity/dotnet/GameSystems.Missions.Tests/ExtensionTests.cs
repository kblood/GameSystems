using System;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    /// <summary>0.2.0 additions beyond the JS runner: the heat objective and ObjectiveWatch's lost / got-away rules.</summary>
    public class ExtensionTests
    {
        static ObjectiveDefinition O(string type, double? radius = null, double? stars = null) =>
            new ObjectiveDefinition { Type = type, Radius = radius, Stars = stars };

        [Test]
        public void HeatClearsAtItsStars()
        {
            var one = O(ObjectiveTypes.Heat);
            Assert.That(Objectives.Evaluate(one, new MissionWorld { Stars = 0 }, 0), Is.False);
            Assert.That(Objectives.Evaluate(one, new MissionWorld { Stars = 1 }, 0), Is.True);
            var three = O(ObjectiveTypes.Heat, stars: 3);
            Assert.That(Objectives.Evaluate(three, new MissionWorld { Stars = 2 }, 0), Is.False);
            Assert.That(Objectives.Evaluate(three, new MissionWorld { Stars = 3 }, 0), Is.True);
            Assert.That(Objectives.Evaluate(three, new MissionWorld { Stars = 5 }, 0), Is.True);
            Assert.That(ObjectiveTypes.Known("heat"), Is.True);
        }

        [Test]
        public void HeatRunsThroughTheRunner()
        {
            double stars = 0;
            bool done = false;
            var runner = new MissionRunner(new MissionHost
            {
                World = () => new MissionWorld { Stars = stars }, Enter = (o, i, r) => { }, Finish = m => done = true,
            });
            runner.Start(new MissionDefinition { Id = "h", Objectives = new[] { O(ObjectiveTypes.Heat, stars: 2) } });
            runner.Step(1);
            stars = 1; runner.Step(1);
            Assert.That(done, Is.False);
            stars = 2; runner.Step(0.05); runner.Step(0.06);
            Assert.That(done, Is.True);
        }

        [Test]
        public void CatalogReadsStarsAndRejectsOutOfRange()
        {
            string Export(string stars) => "{\"schema\":\"opencity.missions-export.v1\",\"rules\":{\"defaultRadius\":9,\"clearSeconds\":0.1,\"deliverMaxSpeed\":2," +
                "\"followTargetRadius\":2,\"escapeRadius\":18,\"startRadius\":2.5,\"repeatBonus\":{\"step\":35,\"maxCount\":20},\"followOffsetZ\":-13," +
                "\"vehicleOffsetX\":-2.5,\"sidewalkOffset\":[1,0,1]},\"anchors\":[{\"name\":\"a\",\"kind\":\"walk\",\"grid\":[0,0],\"legacy\":[0,0,0]}]," +
                "\"missions\":[{\"id\":\"m\",\"name\":\"M\",\"contact\":\"C\",\"payout\":1,\"repeat\":false,\"start\":\"a\",\"objectives\":[{\"index\":0,\"type\":\"heat\"" +
                stars + "}]}]}";
            Assert.That(MissionCatalog.Parse(Export(",\"stars\":2")).Missions[0].Objectives[0].Stars, Is.EqualTo(2));
            Assert.That(MissionCatalog.Parse(Export("")).Missions[0].Objectives[0].Stars, Is.Null);
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Export(",\"stars\":6")));
            Assert.Throws<FormatException>(() => MissionCatalog.Parse(Export(",\"stars\":0")));
        }

        static WatchFacts Near(double d, bool fleeing = false, string label = null) =>
            new WatchFacts { Present = true, Alive = true, Distance = d, Fleeing = fleeing, Label = label };

        [Test]
        public void FollowTargetOutOfReachIsLostAfterTheGrace()
        {
            var w = new ObjectiveWatch();
            var follow = O(ObjectiveTypes.Follow, radius: 11);
            w.Reset(follow);
            Assert.That(w.FollowDistance(), Is.EqualTo(45));
            Assert.That(w.Step(1, Near(30, label: "Neri")), Is.Null);
            Assert.That(w.Warning, Is.Zero);
            Assert.That(w.Left, Is.Null);
            Assert.That(w.Step(4, Near(50, label: "Neri")), Is.Null);
            Assert.That(w.Warning, Is.EqualTo(0.5).Within(1e-9));
            Assert.That(w.Left, Is.EqualTo(4).Within(1e-9));
            // back in reach: the timer starts over
            Assert.That(w.Step(0.5, Near(20, label: "Neri")), Is.Null);
            Assert.That(w.Step(7.9, Near(60, label: "Neri")), Is.Null);
            Assert.That(w.Step(0.2, Near(60, label: "Neri")), Is.EqualTo("You lost Neri."));
        }

        [Test]
        public void FollowRingGrowsWithTheRadiusAndIgnoresMissingTargets()
        {
            var w = new ObjectiveWatch();
            w.Reset(O(ObjectiveTypes.Follow, radius: 20));
            Assert.That(w.FollowDistance(), Is.EqualTo(60));
            // a missing or dead contact is MissionOutcomes' failure, not the watch's
            Assert.That(w.Step(100, new WatchFacts { Present = false, Distance = 500 }), Is.Null);
            Assert.That(w.Step(100, new WatchFacts { Present = true, Alive = false, Distance = 500 }), Is.Null);
            Assert.That(w.Step(9, Near(500)), Is.EqualTo("You lost the target."));
            Assert.That(new ObjectiveWatch().FollowDistance(O(ObjectiveTypes.Go)), Is.Zero);
        }

        [Test]
        public void FleeingEliminateTargetGetsAway()
        {
            var w = new ObjectiveWatch();
            w.Reset(O(ObjectiveTypes.Eliminate));
            // far but not fleeing (a guard standing his post): never escapes
            Assert.That(w.Step(60, Near(300, fleeing: false, label: "the guard")), Is.Null);
            Assert.That(w.Step(2, Near(120, fleeing: true, label: "the guard")), Is.Null);
            Assert.That(w.Warning, Is.EqualTo(2 / 3.0).Within(1e-9));
            Assert.That(w.Step(1.01, Near(120, fleeing: true, label: "the guard")), Is.EqualTo("The guard got away."));
            // retry: Reset starts over; dead targets never escape
            w.Reset(O(ObjectiveTypes.Eliminate));
            Assert.That(w.Step(10, new WatchFacts { Present = true, Alive = false, Fleeing = true, Distance = 500 }), Is.Null);
        }

        [Test]
        public void OtherObjectivesHaveNoWatchRules()
        {
            foreach (string type in new[] { ObjectiveTypes.Go, ObjectiveTypes.Survive, ObjectiveTypes.Escape, ObjectiveTypes.LoseWanted, ObjectiveTypes.Heat })
            {
                var w = new ObjectiveWatch();
                w.Reset(O(type));
                Assert.That(w.Step(100, Near(1000, fleeing: true)), Is.Null, type);
            }
            Assert.That(new ObjectiveWatch().Step(1, Near(1000)), Is.Null, "nothing watched before Reset");
            Assert.Throws<ArgumentOutOfRangeException>(() => new ObjectiveWatch().Step(-1, null));
        }
    }
}
