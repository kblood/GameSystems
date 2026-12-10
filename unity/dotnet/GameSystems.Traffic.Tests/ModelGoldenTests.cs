using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>model.js: IDM, MOBIL, pursuit steering, physics tiers and the spawn rule, against random cases and the per-step calls of the JS scenario runs.</summary>
    public class ModelGoldenTests
    {
        private static JsonElement Model => Golden.Load("model.json");

        private static void CheckIdm(JsonElement cases, string name)
        {
            var errors = new ErrorTracker(name, 1e-6);
            int i = 0;
            foreach (var c in cases.EnumerateArray())
            {
                double result = TrafficModel.IdmAcceleration(c[0].D(), c[1].D(), c[2].D(), c[3].D(), Golden.Tuning(c[4]));
                errors.Check(result, c[5], $"{name}[{i++}]");
            }
            Assert.That(errors.Count, Is.GreaterThan(1000));
            errors.Assert();
        }

        private static void CheckMobil(JsonElement cases, string name)
        {
            var errors = new ErrorTracker(name, 0);
            int i = 0;
            foreach (var c in cases.EnumerateArray())
            {
                var a = c[0];
                var input = new MobilInput
                {
                    Before = a[0].D(), After = a[1].D(), OldFollowerBefore = a[2].D(), OldFollowerAfter = a[3].D(), NewFollowerBefore = a[4].D(),
                    NewFollowerAfter = a[5].D(), Politeness = a[6].D(), Threshold = a[7].D(), SafeBrake = a[8].D(), Bias = a[9].D(),
                };
                errors.Exact(TrafficModel.MobilLaneChange(input), c[1].GetBoolean(), $"{name}[{i++}]");
            }
            Assert.That(errors.Count, Is.GreaterThan(1000));
            errors.Assert();
        }

        [Test] public void IdmMatchesJs() => CheckIdm(Model.P("idm"), "idm");
        [Test] public void IdmPerStepCallsOfTheScenarioRunsMatchJs() => CheckIdm(Model.P("scenarioIdm"), "scenarioIdm");
        [Test] public void MobilMatchesJs() => CheckMobil(Model.P("mobil"), "mobil");
        [Test] public void MobilPerStepCallsOfTheScenarioRunsMatchJs() => CheckMobil(Model.P("scenarioMobil"), "scenarioMobil");

        [Test]
        public void PursuitSteeringMatchesJs()
        {
            var errors = new ErrorTracker("pursuit", 1e-9);
            int i = 0;
            foreach (var c in Model.P("pursuit").EnumerateArray())
                errors.Check(TrafficModel.PursuitSteering(c[0].D(), c[1].D(), c[2].D(), c[3].D(), c[4].D(), c[5].D(), c[6].D()), c[7], $"pursuit[{i++}]");
            errors.Assert();
        }

        [Test]
        public void PhysicsTiersAndSpawnRuleMatchJs()
        {
            var errors = new ErrorTracker("tiers+spawn", 0);
            int i = 0;
            foreach (var c in Model.P("tiers").EnumerateArray())
                errors.Exact(TrafficModel.TrafficPhysicsTier(c[0].D(), Golden.Tier(c[1].Str()), Golden.Quality(c[2].Str()), c[3].GetBoolean()), Golden.Tier(c[4].Str()), $"tiers[{i++}]");
            i = 0;
            foreach (var c in Model.P("spawn").EnumerateArray())
                errors.Exact(TrafficModel.CanSpawnTraffic(c[0].D(), c[1].GetBoolean(), c[2].D(), c[3].GetBoolean(), c[4].D(), c[5].D()), c[6].GetBoolean(), $"spawn[{i++}]");
            errors.Assert();
        }

        [Test]
        public void ConstantsMatchJs()
        {
            var c = Model.P("constants");
            Assert.That(TrafficModel.CarLength, Is.EqualTo(c.P("carLength").GetDouble()));
            Assert.That(TrafficModel.ProxyRange, Is.EqualTo(c.P("proxyRange").GetDouble()));
            void Idm(IdmTuning t, JsonElement j)
            {
                Assert.That(t.TimeGap, Is.EqualTo(j.P("timeGap").GetDouble()));
                Assert.That(t.MinGap, Is.EqualTo(j.P("minGap").GetDouble()));
                Assert.That(t.Acceleration, Is.EqualTo(j.P("acceleration").GetDouble()));
                Assert.That(t.Braking, Is.EqualTo(j.P("braking").GetDouble()));
                Assert.That(t.Exponent, Is.EqualTo(j.P("exponent").GetDouble()));
            }
            Idm(IdmTuning.Defaults, c.P("idm"));
            var p = c.P("profile");
            var profile = TrafficProfile.Default;
            Idm(profile.Idm, p.P("idm"));
            Assert.That(profile.Length, Is.EqualTo(p.P("length").GetDouble()));
            Assert.That(profile.Wheelbase, Is.EqualTo(p.P("wheelbase").GetDouble()));
            Assert.That(profile.MaxSteer, Is.EqualTo(p.P("maxSteer").GetDouble()));
            Assert.That(profile.Lookahead, Is.EqualTo(p.P("lookahead").GetDouble()));
            Assert.That(profile.Politeness, Is.EqualTo(p.P("politeness").GetDouble()));
            Assert.That(profile.PaceScale, Is.EqualTo(p.P("paceScale").GetDouble()));
        }
    }
}
