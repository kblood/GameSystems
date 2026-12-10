using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    /// <summary>
    /// MissionRunner against extensions/missions/runner.js createMissionRunner, for every exported mission and script: per frame
    /// the returned value, how often the world was read, the host calls (enter, finish, restore), the engine events, the current
    /// mission and objective, and the objective state.
    /// </summary>
    public class RunnerGoldenTests
    {
        static readonly JsonElement Root = Golden.Load("runner.golden.json");

        static IEnumerable<TestCaseData> Runs()
        {
            int k = 0;
            foreach (JsonElement run in Golden.Load("runner.golden.json").P("runs").EnumerateArray())
                yield return new TestCaseData(k++).SetName($"Runner {run.P("mission").GetString()} {run.P("script").GetString()}");
        }

        [TestCaseSource(nameof(Runs))]
        public void RunMatchesJs(int which)
        {
            JsonElement run = default;
            int k = 0;
            foreach (JsonElement r in Root.P("runs").EnumerateArray()) if (k++ == which) run = r;
            MissionCatalog catalog = Readouts.Catalog();
            MissionDefinition mission = catalog.Find(run.P("mission").GetString());
            Assert.That(mission, Is.Not.Null);

            MissionWorld world = null;
            int worldCalls = 0, captures = 0;
            var calls = new List<object>();
            var events = new List<object>();
            var runner = new MissionRunner(new MissionHost
            {
                World = () => { worldCalls++; return world; },
                Capture = () => new Dictionary<string, object> { ["capture"] = (double)++captures },
                Restore = snapshot => calls.Add(new List<object> { "restore", MissionJson.Clone(snapshot) }),
                Enter = (objective, index, retry) => calls.Add(new List<object> { "enter", index, objective.Type, retry }),
                Finish = completed => calls.Add(new List<object> { "finish", completed.Id }),
                Emit = (name, state) => events.Add(Readouts.Event(name, state)),
            });

            var golden = new Golden();
            int f = 0;
            foreach (JsonElement frame in run.P("frames").EnumerateArray())
            {
                object returned = null;
                switch (frame.P("op").GetString())
                {
                    case "start": returned = runner.Start(mission); break;
                    case "retry": returned = runner.Retry(); break;
                    case "cancel": runner.Cancel(); break;
                    case "step":
                        world = Readouts.World(frame.P("world"));
                        runner.Step(frame.P("dt").GetDouble(), frame.Has("reason") ? frame.P("reason").GetString() : null);
                        break;
                    default: Assert.Fail(frame.P("op").GetString()); break;
                }
                string at = $"{run.P("script").GetString()}.frames[{f}]({frame.P("op").GetString()})";
                golden.Compare(frame.P("returned"), returned, at + ".returned");
                golden.Compare(frame.P("worldCalls"), worldCalls, at + ".worldCalls");
                golden.Compare(frame.P("calls"), new List<object>(calls), at + ".calls");
                golden.Compare(frame.P("events"), new List<object>(events), at + ".events");
                golden.Compare(frame.P("mission"), runner.Mission?.Id, at + ".mission");
                golden.Compare(frame.P("index"), runner.Objective != null ? (object)runner.ObjectiveIndex : null, at + ".index");
                golden.Compare(frame.P("state"), runner.State().ToJson(), at + ".state");
                calls.Clear();
                events.Clear();
                worldCalls = 0;
                f++;
            }
            golden.AssertClean($"runner {run.P("mission").GetString()} {run.P("script").GetString()} ({f} frames)");
        }

        [Test]
        public void EveryExportedMissionHasACleanRunThatFinishes()
        {
            var finished = new HashSet<string>();
            foreach (JsonElement run in Root.P("runs").EnumerateArray())
                foreach (JsonElement frame in run.P("frames").EnumerateArray())
                    foreach (JsonElement call in frame.P("calls").EnumerateArray())
                        if (call[0].GetString() == "finish") finished.Add(call[1].GetString());
            foreach (MissionDefinition mission in Readouts.Catalog().Missions)
                Assert.That(finished, Does.Contain(mission.Id), $"{mission.Id} never finishes in the goldens");
        }

        [Test]
        public void GoldensCoverFailureTimeoutRetryAndCancel()
        {
            var kinds = new HashSet<string>();
            foreach (JsonElement run in Root.P("runs").EnumerateArray())
                foreach (JsonElement frame in run.P("frames").EnumerateArray())
                {
                    if (frame.P("state").P("failureKind").ValueKind == JsonValueKind.String) kinds.Add(frame.P("state").P("failureKind").GetString());
                    if (frame.P("op").GetString() == "retry" && frame.P("returned").GetBoolean()) kinds.Add("retry");
                    if (frame.P("op").GetString() == "cancel") kinds.Add("cancel");
                }
            Assert.That(kinds, Is.SupersetOf(new[] { "condition", "timeout", "retry", "cancel" }));
        }
    }
}
