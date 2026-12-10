using System;
using System.Collections.Generic;

namespace GameSystems.Traffic
{
    /// <summary>One stage as a plan states it; null fields take the controller's defaults (min 6, max 30, gap 2, clear 2.3).</summary>
    public sealed class SignalStageConfig
    {
        public string Id, Green;
        public double? Min, Max, Gap, Clear;
        public bool Recall;
    }

    public sealed class PedestrianConfig { public double? Walk, Clear, Lockout; }

    public sealed class CoordinationConfig { public double? Cycle, Offset, Yield; public string Stage; }

    /// <summary>A plan as written (traffic-signals controller.js). <c>Rest</c> null means "last"; <c>NoPedestrian</c> is the JS <c>pedestrian: false</c>.</summary>
    public sealed class SignalPlanConfig
    {
        public List<SignalStageConfig> Stages = new List<SignalStageConfig>();
        public string Rest;
        public PedestrianConfig Pedestrian;
        public bool NoPedestrian;
        public CoordinationConfig Coordination;
    }

    public sealed class SignalStage
    {
        public string Id, Green;
        public double Min, Max, Gap, Clear;
        public bool Recall;
    }

    public sealed class PedestrianTiming { public double Walk, Clear, Lockout; }

    public sealed class Coordination { public double Cycle, Offset, Yield; public string Stage; }

    /// <summary>A plan with every field filled in (normalizePlan).</summary>
    public sealed class SignalPlan
    {
        public IReadOnlyList<SignalStage> Stages;
        /// <summary>"last" or a stage id.</summary>
        public string Rest;
        public PedestrianTiming Pedestrian;
        public Coordination Coordination;
    }

    /// <summary>Detector reading for one stage: <c>Call</c> latches a call, <c>Extend</c> restarts the gap timer.</summary>
    public sealed class SignalReading
    {
        public bool Call, Extend;
        public SignalReading() { }
        public SignalReading(bool call, bool extend) { Call = call; Extend = extend; }
    }

    /// <summary>The signal now. <c>Interval</c> is "green", "clear", "ped" or "pedclear"; <c>Remaining</c> only what is fixed.</summary>
    public struct SignalState
    {
        public string Green;
        public bool Pedestrian;
        public string Stage;
        public string Interval;
        public double Remaining;
    }

    /// <summary>One history row: from <c>Tick</c> on the signal showed <c>Green</c> (null: none) and <c>Pedestrian</c>.</summary>
    public struct SignalHistoryRow
    {
        public long Tick;
        public string Green;
        public bool Pedestrian;
        public SignalHistoryRow(long tick, string green, bool pedestrian) { Tick = tick; Green = green; Pedestrian = pedestrian; }
    }

    /// <summary>The full controller state as plain data (snapshot / restore), field for field the JS snapshot.</summary>
    public sealed class SignalSnapshot
    {
        public int V = 1;
        public long Tick;
        public bool Started;
        public int At;
        public string Mode;
        public long Elapsed;
        public long? ConflictAt;
        public long LastExtend;
        public bool PedCall;
        public long LastPed;
        public bool[] Calls;
        public SignalHistoryRow[] History;
    }

    public sealed class SignalControllerOptions
    {
        public double Step = 0.1;
        public int History = 48;
        public double MaxCatchUp = 120;
    }

    /// <summary>
    /// Port of the GameSystems traffic-signals kit (extensions/traffic-signals/controller.js): an actuated, single-ring junction
    /// controller with minimum and maximum green, gap-out, recall, an exclusive pedestrian interval on demand and optional coordination.
    /// Time is an integer count of <c>Step</c> seconds, so the same readings at the same update times give the same phases everywhere.
    /// </summary>
    public sealed class SignalController
    {
        private const int Ped = -1;
        private const long Never = long.MaxValue;

        public readonly SignalPlan Plan;
        public readonly double Step;
        private readonly int historySize;
        private readonly double maxCatchUp;
        private readonly IReadOnlyList<SignalStage> stages;
        private readonly int count;
        private readonly Dictionary<string, int> index = new Dictionary<string, int>();
        private readonly long[] minT, maxT, gapT, clearT;
        private readonly bool hasPed;
        private readonly long pedWalk, pedClear, pedLockout;
        private readonly bool hasWave;
        private readonly long waveCycle, waveOffset, waveYield;
        private readonly int waveStage;
        private readonly int restAt;

        private long tick;
        private bool started;
        private int at;
        private string mode = "green";
        private long elapsed;
        private long? conflictAt;
        private long lastExtend;
        private bool pedCall;
        private long lastPed = -1000000000;
        private readonly bool[] calls;
        private readonly List<SignalHistoryRow> history = new List<SignalHistoryRow>();

        /// <summary>The plan with every field filled in; throws on one that cannot run (the JS messages).</summary>
        public static SignalPlan NormalizePlan(SignalPlanConfig plan)
        {
            if (plan == null || plan.Stages == null || plan.Stages.Count == 0) throw new ArgumentException("signal plan needs stages");
            var seen = new HashSet<string>();
            var stages = new List<SignalStage>();
            foreach (var raw in plan.Stages)
            {
                var stage = new SignalStage
                {
                    Id = raw.Id ?? raw.Green, Green = raw.Green, Min = raw.Min ?? 6, Max = raw.Max ?? 30, Gap = raw.Gap ?? 2, Clear = raw.Clear ?? 2.3, Recall = raw.Recall,
                };
                if (string.IsNullOrEmpty(stage.Id) || stage.Green == null) throw new ArgumentException("signal stage needs an id and a green group");
                if (seen.Contains(stage.Id)) throw new ArgumentException($"duplicate signal stage {stage.Id}");
                seen.Add(stage.Id);
                if (!(stage.Min >= 0) || !(stage.Max >= stage.Min) || !(stage.Gap >= 0) || !(stage.Clear >= 0)) throw new ArgumentException($"bad timing on stage {stage.Id}");
                stages.Add(stage);
            }
            string rest = plan.Rest ?? "last";
            if (rest != "last" && !seen.Contains(rest)) throw new ArgumentException($"rest stage {rest} is not a stage");
            PedestrianTiming pedestrian = plan.NoPedestrian ? null : new PedestrianTiming
            {
                Walk = plan.Pedestrian?.Walk ?? 5, Clear = plan.Pedestrian?.Clear ?? 1, Lockout = plan.Pedestrian?.Lockout ?? 24,
            };
            Coordination coordination = null;
            if (plan.Coordination != null)
            {
                coordination = new Coordination
                {
                    Cycle = plan.Coordination.Cycle ?? 50, Offset = plan.Coordination.Offset ?? 0, Yield = plan.Coordination.Yield ?? 0,
                    Stage = plan.Coordination.Stage ?? stages[0].Id,
                };
                if (!seen.Contains(coordination.Stage)) throw new ArgumentException($"coordinated stage {coordination.Stage} is not a stage");
            }
            return new SignalPlan { Stages = stages, Rest = rest, Pedestrian = pedestrian, Coordination = coordination };
        }

        private long T(double seconds) => (long)JsMath.Max(0, JsMath.Round(seconds / Step));

        public SignalController(SignalPlanConfig config, SignalControllerOptions options = null)
        {
            options ??= new SignalControllerOptions();
            Plan = NormalizePlan(config);
            Step = options.Step;
            historySize = options.History;
            maxCatchUp = options.MaxCatchUp;
            stages = Plan.Stages;
            count = stages.Count;
            minT = new long[count]; maxT = new long[count]; gapT = new long[count]; clearT = new long[count];
            for (int i = 0; i < count; i++)
            {
                index[stages[i].Id] = i;
                minT[i] = T(stages[i].Min);
                maxT[i] = double.IsInfinity(stages[i].Max) || double.IsNaN(stages[i].Max) ? Never : T(stages[i].Max);
                gapT[i] = T(stages[i].Gap);
                clearT[i] = Math.Max(1, T(stages[i].Clear));
            }
            if (Plan.Pedestrian != null)
            {
                hasPed = true;
                pedWalk = Math.Max(1, T(Plan.Pedestrian.Walk));
                pedClear = T(Plan.Pedestrian.Clear);
                pedLockout = T(Plan.Pedestrian.Lockout);
            }
            if (Plan.Coordination != null)
            {
                hasWave = true;
                waveCycle = Math.Max(1, T(Plan.Coordination.Cycle));
                waveOffset = T(Plan.Coordination.Offset);
                waveYield = T(Plan.Coordination.Yield);
                waveStage = index[Plan.Coordination.Stage];
            }
            restAt = Plan.Rest == "last" ? -1 : index[Plan.Rest];
            calls = new bool[count];
        }

        public long Tick => tick;

        private string GreenNow() => mode == "green" ? stages[at].Green : null;

        private void Record()
        {
            string green = GreenNow();
            bool pedestrian = mode == "ped";
            if (history.Count > 0)
            {
                var last = history[history.Count - 1];
                if (last.Green == green && last.Pedestrian == pedestrian) return;
            }
            history.Add(new SignalHistoryRow(tick, green, pedestrian));
            if (history.Count > historySize) history.RemoveAt(0);
        }

        private long Clock() => ((tick + waveOffset) % waveCycle + waveCycle) % waveCycle;
        private bool PedDue() => hasPed && pedCall && tick - lastPed >= pedLockout;

        // The stage wanted after `from`: the pedestrian interval when due, else the next stage in order with a call or a recall, else none (int.MinValue).
        private int Pick(int from)
        {
            if (PedDue()) return Ped;
            for (int k = 1; k < count; k++)
            {
                int j = (from + k) % count;
                if (!calls[j] && !stages[j].Recall) continue;
                if (hasWave && j != waveStage && Clock() < waveYield) continue;
                return j;
            }
            return int.MinValue;
        }

        private void BeginGreen(int j)
        {
            at = j; mode = "green"; elapsed = 0; conflictAt = null; lastExtend = tick; calls[j] = false;
        }

        private int Home() => restAt >= 0 ? restAt : hasWave ? waveStage : at;

        private static SignalReading Read(IReadOnlyDictionary<string, SignalReading> readings, string id) =>
            readings != null && readings.TryGetValue(id, out SignalReading reading) ? reading : null;

        private void Run(IReadOnlyDictionary<string, SignalReading> readings, bool pedestrian)
        {
            tick++;
            elapsed++;
            if (pedestrian) pedCall = true;
            if (readings != null) for (int j = 0; j < count; j++) if (Read(readings, stages[j].Id)?.Call == true) calls[j] = true;
            if (mode == "green")
            {
                if (Read(readings, stages[at].Id)?.Extend == true) lastExtend = tick;
                int other = Pick(at);
                bool idle = tick - lastExtend >= gapT[at];
                if (other == int.MinValue)
                {
                    // nobody else wants the junction: rest here, unless this is not the stage the plan rests on
                    int home = Home();
                    if (home != at && elapsed >= minT[at] && idle) { mode = "clear"; elapsed = 0; }
                    return;
                }
                if (conflictAt == null) conflictAt = tick;
                if (elapsed < minT[at]) return;
                bool forced = maxT[at] != Never && tick - conflictAt.Value >= maxT[at];
                bool end = idle || forced;
                if (hasWave) end = at == waveStage ? end && Clock() >= waveYield : end || Clock() < waveYield;
                if (end) { mode = "clear"; elapsed = 0; }
                return;
            }
            if (mode == "clear")
            {
                if (elapsed < clearT[at]) return;
                int next = Pick(at);
                if (next == int.MinValue) next = Home();
                if (next == Ped) { mode = "ped"; elapsed = 0; pedCall = false; lastPed = tick; }
                else BeginGreen(next);
                return;
            }
            if (mode == "ped")
            {
                if (elapsed < pedWalk) return;
                mode = "pedclear"; elapsed = 0;
            }
            if (mode == "pedclear" && elapsed >= pedClear) { mode = "clear"; elapsed = clearT[at]; }
        }

        private void Begin(double now)
        {
            started = true;
            tick = (long)Math.Floor(now / Step + 1e-9);
            at = restAt >= 0 ? restAt : hasWave ? waveStage : 0;
            mode = "green"; elapsed = minT[at]; conflictAt = null; lastExtend = tick - gapT[at];
            history.Clear();
            Record();
        }

        /// <summary>Run to <paramref name="now"/>. A first call, a long gap (nobody watched the junction) or time running backwards (a load) starts the junction at rest.</summary>
        public SignalController Advance(double now, IReadOnlyDictionary<string, SignalReading> readings = null, bool pedestrian = false)
        {
            if (!started || now - tick * Step > maxCatchUp || now < tick * Step - 2 * Step) Begin(now);
            long target = (long)Math.Floor(now / Step + 1e-9);
            while (tick < target) { Run(readings, pedestrian); Record(); }
            return this;
        }

        public SignalState Phase()
        {
            long remaining = 0;
            if (mode == "clear") remaining = clearT[at] - elapsed;
            else if (mode == "ped") remaining = pedWalk - elapsed;
            else if (mode == "green") remaining = minT[at] - elapsed;
            return new SignalState { Green = GreenNow(), Pedestrian = mode == "ped", Stage = stages[at].Id, Interval = mode, Remaining = Math.Max(0, remaining) * Step };
        }

        /// <summary>What the signal showed at <paramref name="time"/>, inside the kept history; null before it.</summary>
        public SignalHistoryRow? StateAt(double time)
        {
            long when = (long)Math.Floor(time / Step + 1e-9);
            for (int i = history.Count - 1; i >= 0; i--) if (history[i].Tick <= when) return history[i];
            return null;
        }

        /// <summary>Seconds since <paramref name="group"/> last had green (0 while it has it); null when older than the kept history.</summary>
        public double? SinceGreen(string group, double? now = null)
        {
            double at = now ?? tick * Step;
            if (GreenNow() == group) return 0;
            for (int i = history.Count - 1; i >= 0; i--)
            {
                if (history[i].Green != group) continue;
                if (i + 1 < history.Count) return JsMath.Max(0, at - history[i + 1].Tick * Step);
                return 0;
            }
            return null;
        }

        public void CallPedestrian() { if (hasPed) pedCall = true; }

        public void CallStage(string id) { if (index.TryGetValue(id, out int j)) calls[j] = true; }

        public IReadOnlyList<SignalHistoryRow> History => history;

        public SignalSnapshot Snapshot() => new SignalSnapshot
        {
            V = 1, Tick = tick, Started = started, At = at, Mode = mode, Elapsed = elapsed, ConflictAt = conflictAt, LastExtend = lastExtend,
            PedCall = pedCall, LastPed = lastPed, Calls = (bool[])calls.Clone(), History = history.ToArray(),
        };

        public SignalController Restore(SignalSnapshot saved)
        {
            if (saved == null || saved.V != 1 || saved.Calls == null || saved.Calls.Length != count) throw new ArgumentException("signal snapshot does not match this plan");
            tick = saved.Tick; started = saved.Started; at = saved.At; mode = saved.Mode; elapsed = saved.Elapsed; conflictAt = saved.ConflictAt;
            lastExtend = saved.LastExtend; pedCall = saved.PedCall; lastPed = saved.LastPed;
            Array.Copy(saved.Calls, calls, count);
            history.Clear();
            history.AddRange(saved.History);
            return this;
        }
    }
}
