using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Traffic.Tests
{
    /// <summary>
    /// The traffic-signals controller (SIG-1) against the JS for 3 seeds x 5 plans: every update's tick, green group, pedestrian flag,
    /// stage, interval and remaining time, sinceGreen, stateAt, snapshot and restore. Plus actuatedPlan / greenWave on the real graph,
    /// the plan errors, the fixed-time plans and gap acceptance.
    /// </summary>
    public class SignalGoldenTests
    {
        private static JsonElement Signals => Golden.Load("signals.json");

        private static Dictionary<string, SignalReading> Readings(JsonElement json)
        {
            if (json.IsNull()) return null;
            var readings = new Dictionary<string, SignalReading>();
            foreach (var p in json.EnumerateObject()) readings[p.Name] = new SignalReading(p.Value.P("call").GetBoolean(), p.Value.P("extend").GetBoolean());
            return readings;
        }

        private static void Apply(SignalController controller, JsonElement op)
        {
            if (op.Has("callStage")) controller.CallStage(op.P("callStage").GetString());
            if (op.OptB("callPed")) controller.CallPedestrian();
            var readings = Readings(op.P("readings"));
            if (readings == null) controller.Advance(op.P("t").GetDouble());
            else controller.Advance(op.P("t").GetDouble(), readings, op.P("ped").GetBoolean());
        }

        private static void CheckPhase(SignalController controller, JsonElement op, ErrorTracker errors, string at)
        {
            var expected = op.P("phase");
            var phase = controller.Phase();
            errors.Exact(controller.Tick, expected[0].GetInt64(), at + ".tick");
            errors.Exact(phase.Green, expected[1].Str(), at + ".green");
            errors.Exact(phase.Pedestrian, expected[2].GetBoolean(), at + ".pedestrian");
            errors.Exact(phase.Stage, expected[3].Str(), at + ".stage");
            errors.Exact(phase.Interval, expected[4].Str(), at + ".interval");
            errors.Check(phase.Remaining, expected[5], at + ".remaining");
        }

        private static void CheckSnapshot(SignalSnapshot actual, JsonElement expected, ErrorTracker errors, string at)
        {
            errors.Exact(actual.V, expected.P("v").GetInt32(), at + ".v");
            errors.Exact(actual.Tick, expected.P("tick").GetInt64(), at + ".tick");
            errors.Exact(actual.Started, expected.P("started").GetBoolean(), at + ".started");
            errors.Exact(actual.At, expected.P("at").GetInt32(), at + ".at");
            errors.Exact(actual.Mode, expected.P("mode").GetString(), at + ".mode");
            errors.Exact(actual.Elapsed, expected.P("elapsed").GetInt64(), at + ".elapsed");
            errors.Exact(actual.ConflictAt, expected.P("conflictAt").IsNull() ? (long?)null : expected.P("conflictAt").GetInt64(), at + ".conflictAt");
            errors.Exact(actual.LastExtend, expected.P("lastExtend").GetInt64(), at + ".lastExtend");
            errors.Exact(actual.PedCall, expected.P("pedCall").GetBoolean(), at + ".pedCall");
            errors.Exact(actual.LastPed, expected.P("lastPed").GetInt64(), at + ".lastPed");
            errors.Sequence(actual.Calls, expected.P("calls").EnumerateArray().Select(x => x.GetBoolean()), at + ".calls");
            errors.Sequence(actual.History.Select(h => $"{h.Tick}/{h.Green ?? "null"}/{h.Pedestrian}"),
                expected.P("history").EnumerateArray().Select(h => $"{h[0].GetInt64()}/{h[1].Str() ?? "null"}/{h[2].GetBoolean()}"), at + ".history");
        }

        private static SignalSnapshot Snapshot(JsonElement json) => new SignalSnapshot
        {
            V = json.P("v").GetInt32(), Tick = json.P("tick").GetInt64(), Started = json.P("started").GetBoolean(), At = json.P("at").GetInt32(),
            Mode = json.P("mode").GetString(), Elapsed = json.P("elapsed").GetInt64(),
            ConflictAt = json.P("conflictAt").IsNull() ? (long?)null : json.P("conflictAt").GetInt64(), LastExtend = json.P("lastExtend").GetInt64(),
            PedCall = json.P("pedCall").GetBoolean(), LastPed = json.P("lastPed").GetInt64(),
            Calls = json.P("calls").EnumerateArray().Select(x => x.GetBoolean()).ToArray(),
            History = json.P("history").EnumerateArray().Select(h => new SignalHistoryRow(h[0].GetInt64(), h[1].Str(), h[2].GetBoolean())).ToArray(),
        };

        [Test]
        public void ControllerPhaseAndTimingSequencesMatchJs([Values(0, 1, 2)] int seedIndex)
        {
            var runs = Signals.P("runs").EnumerateArray().Where(r => r.P("seed").GetInt64() == new long[] { 1, 1704, 20261210 }[seedIndex]).ToList();
            Assert.That(runs.Count, Is.EqualTo(5));
            var errors = new ErrorTracker($"signals seed {runs[0].P("seed")}", 1e-9);
            foreach (var run in runs)
            {
                string name = $"P{run.P("planIndex").GetInt32() + 1}";
                var config = Golden.Plan(run.P("plan"));
                var controller = new SignalController(config);
                var groups = controller.Plan.Stages.Select(s => s.Green).Distinct().ToList();
                var ops = run.P("ops").A();
                int snapshotAt = -1;
                for (int u = 0; u < ops.Count; u++)
                {
                    var op = ops[u];
                    string at = $"{name}.op[{u}]";
                    Apply(controller, op);
                    CheckPhase(controller, op, errors, at);
                    if (op.HasKey("since"))
                    {
                        double t = op.P("t").GetDouble();
                        var since = op.P("since").A();
                        var sinceAt = op.P("sinceAt").A();
                        for (int g = 0; g < groups.Count; g++)
                        {
                            Check(controller.SinceGreen(groups[g]), since[g], $"{at}.since[{groups[g]}]");
                            Check(controller.SinceGreen(groups[g], t + 3.7), sinceAt[g], $"{at}.sinceAt[{groups[g]}]");
                        }
                        var stateAt = op.P("stateAt");
                        var row = controller.StateAt(stateAt[0].GetDouble());
                        var expected = stateAt[1];
                        errors.Exact(row.HasValue ? $"{row.Value.Green ?? "null"}/{row.Value.Pedestrian}" : "none",
                            expected.IsNull() ? "none" : $"{expected.P("green").Str() ?? "null"}/{expected.P("pedestrian").GetBoolean()}", at + ".stateAt");
                    }
                    if (op.OptB("snapshot"))
                    {
                        snapshotAt = u;
                        CheckSnapshot(controller.Snapshot(), run.P("snapshot"), errors, name + ".snapshot");
                    }
                }
                CheckSnapshot(controller.Snapshot(), run.P("finalSnapshot"), errors, name + ".finalSnapshot");

                // Restore: a fresh controller given the mid-run snapshot (as JSON data) runs the second half exactly as the original.
                Assert.That(snapshotAt, Is.GreaterThan(0));
                var restored = new SignalController(config).Restore(Snapshot(run.P("snapshot")));
                for (int u = snapshotAt + 1; u < ops.Count; u++)
                {
                    Apply(restored, ops[u]);
                    CheckPhase(restored, ops[u], errors, $"{name}.restored.op[{u}]");
                }
                CheckSnapshot(restored.Snapshot(), run.P("finalSnapshot"), errors, name + ".restored.finalSnapshot");
            }
            errors.Assert();

            void Check(double? actual, JsonElement expected, string at)
            {
                if (expected.IsNull()) errors.Exact(actual.HasValue ? "value" : "null", "null", at);
                else if (!actual.HasValue) errors.Exact("null", "value", at);
                else errors.Check(actual.Value, expected.GetDouble(), at);
            }
        }

        [Test]
        public void RestoreRejectsAnotherPlansSnapshot()
        {
            var small = new SignalController(new SignalPlanConfig { Stages = { new SignalStageConfig { Id = "a", Green = "x" } } });
            var big = new SignalController(Golden.Plan(Signals.P("runs")[0].P("plan")));
            Assert.Throws<ArgumentException>(() => small.Restore(big.Advance(3).Snapshot()));
        }

        [Test]
        public void PlanErrorsMatchJs()
        {
            foreach (var item in Signals.P("errors").EnumerateArray())
            {
                var config = Golden.Plan(item[0]);
                string expected = item[1].Str();
                string actual = null;
                try { SignalController.NormalizePlan(config); }
                catch (ArgumentException e) { actual = e.Message; }
                Assert.That(actual, Is.EqualTo(expected), item[0].GetRawText());
            }
        }

        private static void CheckPlan(SignalPlanConfig actual, JsonElement expected, ErrorTracker errors, string at)
        {
            var stages = expected.P("stages").A();
            errors.Exact(actual.Stages.Count, stages.Count, at + ".stages");
            for (int i = 0; i < Math.Min(stages.Count, actual.Stages.Count); i++)
            {
                var a = actual.Stages[i];
                var e = stages[i];
                errors.Exact(a.Id, e.OptS("id"), $"{at}.{i}.id");
                errors.Exact(a.Green, e.OptS("green"), $"{at}.{i}.green");
                errors.Exact(a.Min, e.OptD("min"), $"{at}.{i}.min");
                errors.Exact(a.Max, e.OptD("max"), $"{at}.{i}.max");
                errors.Exact(a.Gap, e.OptD("gap"), $"{at}.{i}.gap");
                errors.Exact(a.Clear, e.OptD("clear"), $"{at}.{i}.clear");
                errors.Exact(a.Recall, e.OptB("recall"), $"{at}.{i}.recall");
            }
            errors.Exact(actual.Rest, expected.OptS("rest"), at + ".rest");
            var p = expected.P("pedestrian");
            errors.Exact(actual.Pedestrian?.Walk, p.OptD("walk"), at + ".walk");
            errors.Exact(actual.Pedestrian?.Clear, p.OptD("clear"), at + ".pedclear");
            errors.Exact(actual.Pedestrian?.Lockout, p.OptD("lockout"), at + ".lockout");
        }

        private static void CheckWave(CoordinationConfig actual, JsonElement expected, ErrorTracker errors, string at)
        {
            if (expected.IsNull()) { errors.Exact(actual == null, true, at); return; }
            errors.Exact(actual?.Cycle, expected.OptD("cycle"), at + ".cycle");
            errors.Exact(actual?.Yield, expected.OptD("yield"), at + ".yield");
            errors.Check(actual?.Offset ?? double.NaN, expected.P("offset").GetDouble(), at + ".offset");
            errors.Exact(actual?.Stage, expected.OptS("stage"), at + ".stage");
        }

        [Test]
        public void ActuatedPlansAndGreenWavesMatchJs()
        {
            var network = new TrafficGraph(Golden.LaneGraph(Golden.Load("graph.json").P("laneGraph")));
            var signals = new ActuatedSignals(network, _ => null);
            var errors = new ErrorTracker("actuatedPlan+greenWave", 1e-12);
            var planned = Signals.P("planned").A();
            errors.Exact(signals.Info.Count * 3, planned.Count, "planned.count");
            foreach (var item in planned)
            {
                string id = item.P("intersection").GetString();
                var info = signals.Info.Get(id);
                errors.Sequence(info?.Groups, item.P("groups").Strings(), id + ".groups");
                var plan = ActuatedSignals.ActuatedPlan(item.P("groups").Strings(), item.P("major").Str());
                CheckPlan(plan, item.P("plan"), errors, $"{id}/{item.P("major").Str() ?? "null"}");
            }
            CollectionAssert.AreEqual(planned.Select(p => p.P("intersection").GetString()).Distinct(), signals.Info.Keys);
            foreach (var wave in Signals.P("waves").EnumerateArray())
            {
                string id = wave[0].GetString();
                double x = wave[1].GetDouble(), z = wave[2].GetDouble();
                var plan = ActuatedSignals.ActuatedPlan(new[] { "x", "z" }, "x");
                var plan2 = ActuatedSignals.ActuatedPlan(new[] { "x", "z" }, "z");
                CheckWave(ActuatedSignals.GreenWave()(network.Intersections.Get(id), plan), wave[3], errors, id + ".wave");
                CheckWave(ActuatedSignals.GreenWaveFor(x, z, plan2, 60, 0.5, 12), wave[4], errors, id + ".wave2");
            }
            // the P3 run's coordination is greenWave()({ x: 130, z: -212.5 }, P3)
            var p3 = Signals.P("runs").EnumerateArray().First(r => r.P("planIndex").GetInt32() == 2).P("plan");
            CheckWave(ActuatedSignals.GreenWaveFor(130, -212.5, ActuatedSignals.ActuatedPlan(new[] { "x", "x:1", "z", "z:-1" }, "z")), p3.P("coordination"), errors, "P3.coordination");
            errors.Assert();

            var timing = Signals.P("timing");
            void Timing(StageTiming t, JsonElement j)
            {
                Assert.That(new[] { t.Min, t.Max, t.Gap, t.Clear }, Is.EqualTo(new[] { j.P("min").GetDouble(), j.P("max").GetDouble(), j.P("gap").GetDouble(), j.P("clear").GetDouble() }));
            }
            Timing(ActuatedTiming.Default.Main, timing.P("main"));
            Timing(ActuatedTiming.Default.Side, timing.P("side"));
            Timing(ActuatedTiming.Default.Even, timing.P("even"));
            Timing(ActuatedTiming.Default.Left, timing.P("left"));
            Assert.That(ActuatedSignals.CallRange, Is.EqualTo(Signals.P("callRange").GetDouble()));
        }

        [Test]
        public void FixedTimePlansAndGapAcceptanceMatchJs()
        {
            var errors = new ErrorTracker("fixed+gaps", 1e-12);
            var real = Signals.P("realPhases").A();
            errors.Exact(FixedPlan.Real.Intervals.Count, real.Count, "realPhases.count");
            for (int i = 0; i < real.Count; i++)
            {
                errors.Exact(FixedPlan.Real.Intervals[i].Green, real[i][0].Str(), $"realPhases[{i}].green");
                errors.Exact(FixedPlan.Real.Intervals[i].Seconds, real[i][1].GetDouble(), $"realPhases[{i}].seconds");
            }
            int k = 0;
            foreach (var c in Signals.P("fixed").EnumerateArray())
            {
                string major = c[0].Str();
                FixedPlan plan = major == "legacy" ? null : FixedSignals.RealPlan(major);
                double offset = FixedSignals.SignalOffset(c[2].GetDouble(), c[3].GetDouble(), plan);
                errors.Check(offset, c[4], $"fixed[{k}].offset");
                var phase = FixedSignals.SignalPhase(c[1].GetDouble(), c[4].GetDouble(), plan);
                errors.Exact(phase.Green, c[5].OptS("green"), $"fixed[{k}].green");
                errors.Exact(phase.Pedestrian, c[5].P("pedestrian").GetBoolean(), $"fixed[{k}].pedestrian");
                errors.Check(phase.Remaining, c[5].P("remaining"), $"fixed[{k}].remaining");
                k++;
            }
            k = 0;
            foreach (var c in Signals.P("gaps").EnumerateArray())
            {
                errors.Exact(FixedSignals.GapAccepted(c[0].GetString(), c[1].GetBoolean(), c[2].GetBoolean(), c[3].D(), c[4].D(), c[5].GetBoolean()), c[6].GetBoolean(), $"gaps[{k++}]");
            }
            errors.Assert();
        }
    }
}
