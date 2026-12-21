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

    /// <summary>
    /// The pedestrian timing as a plan states it. Exclusive (the default, the JS kit): all cars red while every crossing walks, on demand.
    /// <c>Concurrent</c>: walkers cross beside the parallel car green instead (WALK, then a flashing clearance, then DON'T WALK); a
    /// walk on an axis starts only early in that axis's through stage (<c>LateWalk</c>) or while it rests uncontested, and holds the
    /// stage until its clearance is over. <c>ClearX</c> / <c>ClearZ</c>: the clearance of the crossings walked along that axis (null or 0: <c>Clear</c>).
    /// </summary>
    public sealed class PedestrianConfig
    {
        public double? Walk, Clear, Lockout;
        public bool Concurrent;
        public double? ClearX, ClearZ, LateWalk;
        /// <summary>After a concurrent walk the stage keeps its green this long more (s) while its cars still extend it: the turners who yielded to the walkers go.</summary>
        public double? TurnAfter;
        public PedestrianConfig Clone() => (PedestrianConfig)MemberwiseClone();
    }

    /// <summary>A pedestrian signal head: the red standing figure, the green walking figure, or the green figure flashing (clearance).</summary>
    public enum WalkLamp { DontWalk, Walk, Clear }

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

    public sealed class PedestrianTiming
    {
        public double Walk, Clear, Lockout;
        public bool Concurrent;
        public double ClearX, ClearZ, LateWalk, TurnAfter;
    }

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

    /// <summary>
    /// Detector reading for one stage: <c>Call</c> latches a call, <c>Extend</c> restarts the gap timer. <c>Held</c>: the stage's first car
    /// at the line waits only for a car still standing in the junction across its way, so while the stage is green it neither gaps out
    /// nor runs out (up to <see cref="SignalControllerOptions.HeldMax"/> a green): the green is not spent on a box nobody can enter.
    /// </summary>
    public sealed class SignalReading
    {
        public bool Call, Extend, Held;
        public SignalReading() { }
        public SignalReading(bool call, bool extend) { Call = call; Extend = extend; }
    }

    /// <summary>
    /// The signal now. <c>Interval</c> is "green", "clear", "ped" or "pedclear"; <c>Remaining</c> only what is fixed. <c>Pedestrian</c>:
    /// the exclusive (scramble) interval. <c>WalkX</c> / <c>WalkZ</c>: the heads of the crossings walked along x / z (both walk in a scramble).
    /// </summary>
    public struct SignalState
    {
        public string Green;
        public bool Pedestrian;
        public WalkLamp WalkX, WalkZ;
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
        /// <summary>1 as the JS; 2 (a concurrent plan) adds the walk (PedCallX/Z, Walk, WalkElapsed). A 1 restores with them clear.</summary>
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
        public bool PedCallX, PedCallZ;
        public int Walk;
        public long WalkElapsed, WalkEnded;
        public bool[] Calls;
        public SignalHistoryRow[] History;
        /// <summary>Steps this green has already been kept for a held stage (<see cref="SignalReading.Held"/>); 0 in an older snapshot.</summary>
        public long HeldUsed;
    }

    public sealed class SignalControllerOptions
    {
        public double Step = 0.1;
        public int History = 48;
        public double MaxCatchUp = 120;
        /// <summary>
        /// The most a green is kept (s) while its stage reads <see cref="SignalReading.Held"/>: a car standing in the box for walkers
        /// gets this long to clear before the waiting stage loses its green anyway. 0: a held reading changes nothing.
        /// </summary>
        public double HeldMax = 10;
    }

    /// <summary>
    /// Port of the GameSystems traffic-signals kit (extensions/traffic-signals/controller.js): an actuated, single-ring junction
    /// controller with minimum and maximum green, gap-out, recall, an exclusive pedestrian interval on demand and optional coordination.
    /// With <see cref="PedestrianConfig.Concurrent"/> the walkers cross beside the parallel through green instead (no all-red scramble),
    /// per axis; a junction axis that has no stage of its own falls back to the exclusive interval for its walkers.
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
        private readonly bool concurrent;
        private readonly long[] walkClearT = new long[2];
        private readonly long lateWalkT, turnAfterT;
        private readonly long heldMaxT;
        // the stage whose green the walkers along x (0) and z (1) cross beside: the axis's through stage, else its first stage; -1: none
        private readonly int[] walkStage = { -1, -1 };

        private long tick;
        private bool started;
        private int at;
        private string mode = "green";
        private long elapsed;
        private long? conflictAt;
        private long lastExtend;
        private long heldUsed;
        private bool pedCall;
        private long lastPed = -1000000000;
        private readonly bool[] pedAxis = new bool[2];
        private WalkLamp walk;
        private long walkElapsed;
        private long walkEnded = -1000000000;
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
            bool concurrent = plan.Pedestrian?.Concurrent == true;
            PedestrianTiming pedestrian = plan.NoPedestrian ? null : new PedestrianTiming
            {
                Walk = plan.Pedestrian?.Walk ?? (concurrent ? 7 : 5), Clear = plan.Pedestrian?.Clear ?? 1, Lockout = plan.Pedestrian?.Lockout ?? 24,
                Concurrent = concurrent, LateWalk = plan.Pedestrian?.LateWalk ?? 2, TurnAfter = plan.Pedestrian?.TurnAfter ?? 4,
            };
            if (pedestrian != null)
            {
                double clearX = plan.Pedestrian?.ClearX ?? 0, clearZ = plan.Pedestrian?.ClearZ ?? 0;
                pedestrian.ClearX = clearX > 0 ? clearX : pedestrian.Clear;
                pedestrian.ClearZ = clearZ > 0 ? clearZ : pedestrian.Clear;
            }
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
            heldMaxT = T(options.HeldMax);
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
                concurrent = Plan.Pedestrian.Concurrent;
                walkClearT[0] = T(Plan.Pedestrian.ClearX);
                walkClearT[1] = T(Plan.Pedestrian.ClearZ);
                lateWalkT = T(Plan.Pedestrian.LateWalk);
                turnAfterT = T(Plan.Pedestrian.TurnAfter);
                for (int a = 0; a < 2; a++)
                {
                    string axis = a == 0 ? "x" : "z";
                    for (int i = 0; i < count && walkStage[a] < 0; i++) if (stages[i].Green == axis) walkStage[a] = i;
                    for (int i = 0; i < count && walkStage[a] < 0; i++) if (SignalFaces.IsLeftOf(stages[i].Green, axis, out _)) walkStage[a] = i;
                }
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
        /// <summary>The group green now (null in a clearance or walk interval), as <see cref="Phase"/> gives it, without building the state.</summary>
        public string GreenGroup => GreenNow();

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
            at = j; mode = "green"; elapsed = 0; conflictAt = null; lastExtend = tick; heldUsed = 0; calls[j] = false; walk = WalkLamp.DontWalk; walkElapsed = 0; walkEnded = -1000000000;
        }

        private int Home() => restAt >= 0 ? restAt : hasWave ? waveStage : at;

        private static SignalReading Read(IReadOnlyDictionary<string, SignalReading> readings, string id) =>
            readings != null && readings.TryGetValue(id, out SignalReading reading) ? reading : null;

        private static int AxisIndex(string axis) => axis == "x" ? 0 : axis == "z" ? 1 : -1;

        // Concurrent walk: the walk of the stage now green runs WALK then its clearance then DON'T WALK; a call on an axis starts it early in
        // that axis's stage, or while the stage rests uncontested (or a coordinated stage still has the time), and otherwise calls the stage.
        private void RunWalk(int other)
        {
            if (walk != WalkLamp.DontWalk)
            {
                walkElapsed++;
                int a = WalkAxis();
                if (walk == WalkLamp.Walk && walkElapsed >= pedWalk) { walk = WalkLamp.Clear; walkElapsed = 0; }
                if (walk == WalkLamp.Clear && walkElapsed >= (a >= 0 ? walkClearT[a] : pedClear)) { walk = WalkLamp.DontWalk; walkElapsed = 0; walkEnded = tick; }
            }
            for (int a = 0; a < 2; a++)
            {
                if (!pedAxis[a]) continue;
                int s = walkStage[a];
                if (s < 0) { pedCall = true; pedAxis[a] = false; continue; } // no stage of its own: the exclusive interval
                if (mode == "green" && at == s)
                {
                    if (walk == WalkLamp.Walk) { pedAxis[a] = false; continue; }
                    bool early = elapsed <= lateWalkT, resting = other == int.MinValue;
                    bool wave = hasWave && at == waveStage && Clock() + pedWalk + walkClearT[a] < waveYield;
                    if (walk == WalkLamp.DontWalk && (early || resting || wave)) { walk = WalkLamp.Walk; walkElapsed = 0; pedAxis[a] = false; continue; }
                }
                calls[s] = true;
            }
        }

        // the axis whose walkers cross beside the green now: its through stage, or the stage that stands in for it; -1 none
        private int WalkAxis()
        {
            if (mode != "green") return -1;
            int a = AxisIndex(stages[at].Green);
            if (a >= 0) return a;
            return walkStage[0] == at ? 0 : walkStage[1] == at ? 1 : -1;
        }

        private void Run(IReadOnlyDictionary<string, SignalReading> readings, bool pedX, bool pedZ)
        {
            tick++;
            elapsed++;
            if (concurrent) { pedAxis[0] |= pedX; pedAxis[1] |= pedZ; }
            else if (pedX || pedZ) pedCall = true;
            if (readings != null) for (int j = 0; j < count; j++) if (Read(readings, stages[j].Id)?.Call == true) calls[j] = true;
            if (concurrent && (mode == "green" || mode == "clear")) RunWalk(mode == "green" ? Pick(at) : int.MinValue);
            if (mode == "green")
            {
                if (Read(readings, stages[at].Id)?.Extend == true) lastExtend = tick;
                // the first car at the line waits only for a car still in the box across its way: the green neither gaps out nor runs out
                // meanwhile (the max-out clock stands still), for at most heldMaxT a green
                if (heldUsed < heldMaxT && Read(readings, stages[at].Id)?.Held == true)
                {
                    heldUsed++;
                    lastExtend = tick;
                    if (conflictAt != null) conflictAt = conflictAt.Value + 1;
                }
                int other = Pick(at);
                // the walkers beside this green finish their crossing first: no gap-out, max-out, rest change or wave end until it is clear
                if (walk != WalkLamp.DontWalk)
                {
                    if (other != int.MinValue && conflictAt == null) conflictAt = tick;
                    return;
                }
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
                // the turners who waited for the walkers beside this green get it a moment longer, while they still extend it
                if (end && !idle && tick - walkEnded < turnAfterT) end = false;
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
            mode = "green"; elapsed = minT[at]; conflictAt = null; lastExtend = tick - gapT[at]; heldUsed = 0;
            walk = WalkLamp.DontWalk; walkElapsed = 0; walkEnded = -1000000000;
            history.Clear();
            Record();
        }

        /// <summary>Run to <paramref name="now"/>. A first call, a long gap (nobody watched the junction) or time running backwards (a load) starts the junction at rest.</summary>
        public SignalController Advance(double now, IReadOnlyDictionary<string, SignalReading> readings = null, bool pedestrian = false) =>
            Advance(now, readings, pedestrian, pedestrian);

        /// <summary>As <see cref="Advance(double, IReadOnlyDictionary{string, SignalReading}, bool)"/>, with the walkers' calls per axis: along x, along z.</summary>
        public SignalController Advance(double now, IReadOnlyDictionary<string, SignalReading> readings, bool pedX, bool pedZ)
        {
            if (!started || now - tick * Step > maxCatchUp || now < tick * Step - 2 * Step) Begin(now);
            long target = (long)Math.Floor(now / Step + 1e-9);
            while (tick < target) { Run(readings, pedX, pedZ); Record(); }
            return this;
        }

        /// <summary>Whether this plan runs the walk beside the parallel green (<see cref="PedestrianConfig.Concurrent"/>).</summary>
        public bool Concurrent => concurrent;

        /// <summary>A green now with another stage called against it: it ends within its maximum (or sooner, once idle).</summary>
        public bool Contested => mode == "green" && conflictAt != null;

        public SignalState Phase()
        {
            long remaining = 0;
            if (mode == "clear") remaining = clearT[at] - elapsed;
            else if (mode == "ped") remaining = pedWalk - elapsed;
            else if (mode == "green") remaining = minT[at] - elapsed;
            var state = new SignalState { Green = GreenNow(), Pedestrian = mode == "ped", Stage = stages[at].Id, Interval = mode, Remaining = Math.Max(0, remaining) * Step };
            if (mode == "ped") { state.WalkX = WalkLamp.Walk; state.WalkZ = WalkLamp.Walk; }
            else if (mode == "pedclear") { state.WalkX = WalkLamp.Clear; state.WalkZ = WalkLamp.Clear; }
            else if (walk != WalkLamp.DontWalk)
            {
                int a = WalkAxis();
                if (a == 0) state.WalkX = walk;
                else if (a == 1) state.WalkZ = walk;
            }
            return state;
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

        public void CallPedestrian() { if (!hasPed) return; if (concurrent) { pedAxis[0] = true; pedAxis[1] = true; } else pedCall = true; }

        /// <summary>A walker's press for the crossings walked along <paramref name="axis"/> ("x" or "z"; anything else: both).</summary>
        public void CallPedestrian(string axis)
        {
            if (!hasPed) return;
            int a = AxisIndex(axis);
            if (!concurrent) pedCall = true;
            else if (a < 0) { pedAxis[0] = true; pedAxis[1] = true; }
            else pedAxis[a] = true;
        }

        public void CallStage(string id) { if (index.TryGetValue(id, out int j)) calls[j] = true; }

        public IReadOnlyList<SignalHistoryRow> History => history;

        public SignalSnapshot Snapshot() => new SignalSnapshot
        {
            V = concurrent ? 2 : 1, Tick = tick, Started = started, At = at, Mode = mode, Elapsed = elapsed, ConflictAt = conflictAt, LastExtend = lastExtend,
            PedCall = pedCall, LastPed = lastPed, PedCallX = pedAxis[0], PedCallZ = pedAxis[1], Walk = (int)walk, WalkElapsed = walkElapsed, WalkEnded = walkEnded,
            Calls = (bool[])calls.Clone(), History = history.ToArray(), HeldUsed = heldUsed,
        };

        public SignalController Restore(SignalSnapshot saved)
        {
            if (saved == null || (saved.V != 1 && saved.V != 2) || saved.Calls == null || saved.Calls.Length != count) throw new ArgumentException("signal snapshot does not match this plan");
            tick = saved.Tick; started = saved.Started; at = saved.At; mode = saved.Mode; elapsed = saved.Elapsed; conflictAt = saved.ConflictAt;
            lastExtend = saved.LastExtend; heldUsed = Math.Max(0, saved.HeldUsed); pedCall = saved.PedCall; lastPed = saved.LastPed;
            bool v2 = saved.V == 2;
            pedAxis[0] = v2 && saved.PedCallX; pedAxis[1] = v2 && saved.PedCallZ;
            walk = v2 && saved.Walk >= 0 && saved.Walk <= 2 ? (WalkLamp)saved.Walk : WalkLamp.DontWalk; walkElapsed = v2 ? saved.WalkElapsed : 0; walkEnded = v2 ? saved.WalkEnded : -1000000000;
            Array.Copy(saved.Calls, calls, count);
            history.Clear();
            history.AddRange(saved.History);
            return this;
        }
    }
}
