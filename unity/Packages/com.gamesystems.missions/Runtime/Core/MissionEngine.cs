using System;
using System.Collections.Generic;

namespace GameSystems.Missions
{
    public enum MissionStatus { Idle, Active, Succeeded, Failed }

    public enum MissionFailureKind { None, Condition, Timeout }

    /// <summary>What an objective evaluator reports for one step: cleared this step, or failed with a reason.</summary>
    public readonly struct ObjectiveResult
    {
        public readonly bool Clear, Failed;
        /// <summary>The failure reason; null gives "condition", as in the JS.</summary>
        public readonly string Reason;
        public ObjectiveResult(bool clear, bool failed = false, string reason = null) { Clear = clear; Failed = failed; Reason = reason; }
        public static ObjectiveResult Cleared(bool clear) => new ObjectiveResult(clear);
        public static ObjectiveResult Fail(string reason) => new ObjectiveResult(false, true, reason);
    }

    /// <summary>A snapshot of one timed objective (a copy; changing it never changes the engine).</summary>
    public sealed class MissionRunState
    {
        public MissionStatus Status;
        public double Elapsed, ClearElapsed, TimeLimit;
        /// <summary>The run's data as a JSON tree (see <see cref="MissionJson"/>), or null.</summary>
        public object Data;
        public string Reason;
        public MissionFailureKind FailureKind;

        public MissionRunState Clone() => new MissionRunState
        {
            Status = Status, Elapsed = Elapsed, ClearElapsed = ClearElapsed, TimeLimit = TimeLimit,
            Data = MissionJson.Clone(Data), Reason = Reason, FailureKind = FailureKind,
        };

        public static string StatusName(MissionStatus status) => status switch
        {
            MissionStatus.Idle => "idle", MissionStatus.Active => "active", MissionStatus.Succeeded => "succeeded", _ => "failed",
        };

        public static string KindName(MissionFailureKind kind) => kind switch
        {
            MissionFailureKind.Condition => "condition", MissionFailureKind.Timeout => "timeout", _ => null,
        };

        /// <summary>The JS shape: { status, elapsed, clearElapsed, timeLimit, data, reason, failureKind }.</summary>
        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["status"] = StatusName(Status), ["elapsed"] = Elapsed, ["clearElapsed"] = ClearElapsed, ["timeLimit"] = TimeLimit,
            ["data"] = MissionJson.Clone(Data), ["reason"] = Reason, ["failureKind"] = KindName(FailureKind),
        };
    }

    /// <summary>A validated restore that has not been applied yet (two-phase, so a checkpoint can restore several systems atomically).</summary>
    public sealed class MissionRestorePlan
    {
        readonly MissionEngine engine;
        readonly MissionRunState staged;
        internal MissionRestorePlan(MissionEngine engine, MissionRunState staged) { this.engine = engine; this.staged = staged; }
        public MissionRunState State() => staged.Clone();
        public void Commit() => engine.CommitRestore(staged);
        public void Notify() => engine.NotifyRestore();
    }

    /// <summary>
    /// One reusable timed objective: a port of GameSystems extensions/missions/index.js createMissionSystem. The objective
    /// clears once the evaluator has reported clear for <c>clearSeconds</c> in a row; it fails on a reported condition or when
    /// the time limit (0: none) runs out; success and timeout at the same instant resolve to success. Events (name, state):
    /// missions:started, missions:changed, missions:completed, missions:failed. Checkpoints use the browser build's schema
    /// (gamesystems.missions.v1), so a browser save restores here.
    /// </summary>
    public sealed class MissionEngine
    {
        public const string Schema = "gamesystems.missions.v1";
        public static readonly string[] Tiers = { "minimal", "low", "mid", "high" };

        readonly Func<MissionRunState, ObjectiveResult> evaluate;
        readonly Action<string, MissionRunState> emit;
        readonly double clearSeconds;
        string quality;
        MissionRunState run = Empty();
        bool disposed, busy, notifying, starting;

        public MissionEngine(Func<MissionRunState, ObjectiveResult> evaluate, Action<string, MissionRunState> emit = null,
            string quality = "high", double clearSeconds = 3)
        {
            this.evaluate = evaluate ?? throw new ArgumentException("Mission needs an evaluator");
            Positive(clearSeconds, nameof(clearSeconds), false);
            if (clearSeconds > 60) throw new ArgumentOutOfRangeException(nameof(clearSeconds), "Clear hold exceeds budget");
            this.emit = emit ?? ((_, __) => { });
            this.clearSeconds = clearSeconds;
            SetQuality(quality);
        }

        public double ClearSeconds => clearSeconds;
        public string Quality => quality;

        public void SetQuality(string tier)
        {
            if (Array.IndexOf(Tiers, tier) < 0) throw new ArgumentOutOfRangeException(nameof(tier), $"Unknown quality: {tier}");
            quality = tier;
        }

        static MissionRunState Empty() => new MissionRunState { Status = MissionStatus.Idle };

        void Live() { if (disposed) throw new ObjectDisposedException(nameof(MissionEngine), "Mission is disposed"); }

        void Publish(MissionRunState s) { if (!disposed && ReferenceEquals(run, s)) emit("missions:changed", s.Clone()); }

        static void Positive(double value, string name, bool zero)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentException($"{name} must be finite", name);
            if (zero ? value < 0 : value <= 0) throw new ArgumentOutOfRangeException(name, $"{name} must be {(zero ? "nonnegative" : "positive")}");
        }

        static double Limit(double value)
        {
            Positive(value, "timeLimit", true);
            if (value > 86400) throw new ArgumentOutOfRangeException(nameof(value), "Mission time exceeds budget");
            return value;
        }

        static string Reason(string value)
        {
            if (value == null || value.Trim().Length == 0 || value.Length > 256) throw new ArgumentException("Invalid mission failure reason");
            return value;
        }

        public MissionRunState State() { Live(); return run.Clone(); }

        /// <summary>Starts (or restarts) the objective. <paramref name="data"/> is a JSON tree of at most 16 KiB.</summary>
        public MissionRunState Start(double timeLimit = 120, object data = null)
        {
            Live();
            if (starting) throw new InvalidOperationException("Mission start is reentrant");
            starting = true;
            try
            {
                var s = Empty();
                s.Status = MissionStatus.Active;
                s.TimeLimit = Limit(timeLimit);
                s.Data = MissionJson.State(data, 16384);
                run = s;
                emit("missions:started", s.Clone());
                Publish(s);
                return s.Clone();
            }
            finally { starting = false; }
        }

        public void Reset()
        {
            Live();
            run = Empty();
            Publish(run);
        }

        public void Step(double dt)
        {
            Live();
            if (busy || notifying) throw new InvalidOperationException("Mission update is reentrant");
            Positive(dt, nameof(dt), true);
            if (dt > 10) throw new ArgumentOutOfRangeException(nameof(dt), "Mission update exceeds budget");
            if (run.Status != MissionStatus.Active) return;
            busy = true;
            try
            {
                var s = run;
                ObjectiveResult result = evaluate(s.Clone());
                bool clear = result.Clear, failed = result.Failed;
                string failureReason = failed ? Reason(result.Reason ?? "condition") : null;
                if (disposed || !ReferenceEquals(run, s)) return;
                double remaining = s.TimeLimit != 0 ? s.TimeLimit - s.Elapsed : double.PositiveInfinity;
                double toClear = clear ? Math.Max(0, clearSeconds - s.ClearElapsed) : double.PositiveInfinity;
                if (failed)
                {
                    s.Elapsed += Math.Min(dt, remaining);
                    s.Status = MissionStatus.Failed;
                    s.Reason = failureReason;
                    s.FailureKind = MissionFailureKind.Condition;
                }
                else if (toClear <= dt + 1e-9 && toClear <= remaining + 1e-9)
                {
                    s.Elapsed += Math.Min(toClear, remaining);
                    s.ClearElapsed = clearSeconds;
                    s.Status = MissionStatus.Succeeded;
                }
                else
                {
                    double seconds = Math.Min(dt, remaining);
                    s.Elapsed += seconds;
                    s.ClearElapsed = clear ? s.ClearElapsed + seconds : 0;
                    if (remaining <= dt)
                    {
                        s.Elapsed = s.TimeLimit;
                        s.Status = MissionStatus.Failed;
                        s.Reason = "timeout";
                        s.FailureKind = MissionFailureKind.Timeout;
                    }
                }
                if (s.Status != MissionStatus.Active) emit(s.Status == MissionStatus.Succeeded ? "missions:completed" : "missions:failed", s.Clone());
                Publish(s);
            }
            finally { busy = false; }
        }

        /// <summary>{ schema, config: { clearSeconds }, run } as a JSON tree, the browser build's checkpoint shape.</summary>
        public Dictionary<string, object> Capture()
        {
            Live();
            return new Dictionary<string, object>
            {
                ["schema"] = Schema,
                ["config"] = new Dictionary<string, object> { ["clearSeconds"] = clearSeconds },
                ["run"] = run.ToJson(),
            };
        }

        /// <summary>Validates a captured snapshot (a JSON tree) and returns a plan that applies it. Throws on anything inconsistent.</summary>
        public MissionRestorePlan PrepareRestore(object raw)
        {
            Live();
            if (busy || notifying) throw new InvalidOperationException("Cannot restore during mission update");
            var data = MissionJson.State(raw) as Dictionary<string, object>;
            if (data == null || !Is(data, "schema", Schema) || !(Get(data, "config") is Dictionary<string, object> config) ||
                !(Get(config, "clearSeconds") is double hold) || hold != clearSeconds || !(Get(data, "run") is Dictionary<string, object> s))
                throw new InvalidOperationException("Mission configuration differs");
            MissionStatus status = Get(s, "status") switch
            {
                "idle" => MissionStatus.Idle, "active" => MissionStatus.Active, "succeeded" => MissionStatus.Succeeded, "failed" => MissionStatus.Failed,
                _ => throw new InvalidOperationException("Invalid mission status"),
            };
            double elapsed = Number(s, "elapsed"), clearElapsed = Number(s, "clearElapsed");
            Positive(elapsed, "elapsed", true);
            Positive(clearElapsed, "clearElapsed", true);
            double timeLimit = Limit(Number(s, "timeLimit"));
            if (clearElapsed > clearSeconds || clearElapsed > elapsed + 1e-8 || (timeLimit != 0 && elapsed > timeLimit) ||
                (status == MissionStatus.Active && (clearElapsed >= clearSeconds || (timeLimit != 0 && elapsed >= timeLimit))) ||
                (status == MissionStatus.Succeeded && clearElapsed != clearSeconds))
                throw new InvalidOperationException("Invalid mission timers");
            s.TryGetValue("reason", out object reasonValue);
            s.TryGetValue("failureKind", out object kindValue);
            bool hasReason = s.ContainsKey("reason"), hasKind = s.ContainsKey("failureKind");
            MissionFailureKind kind = MissionFailureKind.None;
            string reason = null;
            if (status == MissionStatus.Failed)
            {
                reason = Reason(reasonValue as string);
                kind = kindValue as string == "condition" ? MissionFailureKind.Condition : kindValue as string == "timeout" ? MissionFailureKind.Timeout
                    : throw new InvalidOperationException("Invalid mission failure");
                if (kind == MissionFailureKind.Timeout && (timeLimit == 0 || elapsed != timeLimit)) throw new InvalidOperationException("Invalid mission failure");
            }
            // JS compares with !== null: a missing key (undefined) fails the check too.
            else if (!hasReason || reasonValue != null || !hasKind || kindValue != null) throw new InvalidOperationException("Failure outside failed mission");
            bool hasData = s.TryGetValue("data", out object dataValue);
            if (status == MissionStatus.Idle && (elapsed != 0 || clearElapsed != 0 || timeLimit != 0 || !hasData || dataValue != null))
                throw new InvalidOperationException("Invalid idle mission");
            var staged = new MissionRunState
            {
                Status = status, Elapsed = elapsed, ClearElapsed = clearElapsed, TimeLimit = timeLimit,
                Data = MissionJson.State(hasData ? dataValue : null, 16384), Reason = reason, FailureKind = kind,
            };
            return new MissionRestorePlan(this, staged);
        }

        public void Restore(object raw)
        {
            MissionRestorePlan plan = PrepareRestore(raw);
            plan.Commit();
            plan.Notify();
        }

        internal void CommitRestore(MissionRunState staged)
        {
            Live();
            if (busy || notifying) throw new InvalidOperationException("Cannot commit during mission update");
            run = staged.Clone();
        }

        internal void NotifyRestore()
        {
            if (disposed) return;
            if (busy || notifying) throw new InvalidOperationException("Mission notification is reentrant");
            notifying = true;
            try { Publish(run); }
            finally { notifying = false; }
        }

        public void Dispose()
        {
            disposed = true;
            run = Empty();
        }

        static object Get(Dictionary<string, object> map, string key) => map.TryGetValue(key, out object value) ? value : null;
        static bool Is(Dictionary<string, object> map, string key, string want) => Get(map, key) is string s && s == want;

        static double Number(Dictionary<string, object> map, string key)
        {
            if (!(Get(map, key) is double d)) throw new ArgumentException($"{key} must be finite");
            return d;
        }
    }
}
