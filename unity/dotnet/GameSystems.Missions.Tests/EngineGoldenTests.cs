using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Missions.Tests
{
    /// <summary>MissionEngine against extensions/missions/index.js createMissionSystem: every op's return, throw, state and events.</summary>
    public class EngineGoldenTests
    {
        static readonly JsonElement Root = Golden.Load("engine.golden.json");

        static IEnumerable<string> Scenarios()
        {
            foreach (JsonElement s in Golden.Load("engine.golden.json").P("scenarios").EnumerateArray()) yield return s.P("name").GetString();
        }

        [TestCaseSource(nameof(Scenarios))]
        public void ScenarioMatchesJs(string name)
        {
            JsonElement scenario = default;
            foreach (JsonElement s in Root.P("scenarios").EnumerateArray()) if (s.P("name").GetString() == name) scenario = s;
            var golden = new Golden();
            var events = new List<object>();
            JsonElement current = default;
            ObjectiveResult Evaluate(MissionRunState state)
            {
                if (current.Has("evaluateThrows")) throw new InvalidOperationException("evaluator failed");
                JsonElement r = current.P("result");
                return new ObjectiveResult(r.P("clear").GetBoolean(), r.Has("failed") && r.P("failed").GetBoolean(), r.Has("reason") ? r.P("reason").GetString() : null);
            }
            var engine = new MissionEngine(Evaluate, (e, state) => events.Add(Readouts.Event(e, state)), scenario.P("quality").GetString(), scenario.P("clearSeconds").GetDouble());
            int k = 0;
            foreach (JsonElement op in scenario.P("ops").EnumerateArray())
            {
                current = op;
                events.Clear();
                object value = null;
                bool threw = false;
                try
                {
                    switch (op.P("op").GetString())
                    {
                        case "start":
                        {
                            JsonElement args = op.P("args");
                            double limit = args.Has("timeLimit") ? args.P("timeLimit").GetDouble() : 120;
                            object data = args.TryGetProperty("data", out JsonElement d) ? Readouts.Tree(d) : null;
                            value = engine.Start(limit, data).ToJson();
                            break;
                        }
                        case "step": engine.Step(op.P("dt").GetDouble()); break;
                        case "reset": engine.Reset(); break;
                        case "capture": value = engine.Capture(); break;
                        case "restore": engine.Restore(Readouts.Tree(op.P("snapshot"))); break;
                        case "quality": engine.SetQuality(op.P("tier").GetString()); value = engine.Quality; break;
                        case "dispose": engine.Dispose(); break;
                        default: Assert.Fail(op.P("op").GetString()); break;
                    }
                }
                catch (Exception error) when (!(error is AssertionException)) { threw = true; value = null; }
                object state;
                try { state = engine.State().ToJson(); } catch (ObjectDisposedException) { state = "disposed"; }
                string at = $"{name}.ops[{k}]({op.P("op").GetString()}{(op.Has("label") ? " " + op.P("label").GetString() : "")})";
                golden.Compare(op.P("threw"), threw, at + ".threw");
                golden.Compare(op.P("value"), value, at + ".value");
                golden.Compare(op.P("state"), state, at + ".state");
                golden.Compare(op.P("events"), new List<object>(events), at + ".events");
                k++;
            }
            golden.AssertClean($"engine {name}");
        }
    }
}
