using System;

namespace GameSystems.Missions
{
    /// <summary>The host side of a <see cref="MissionRunner"/>: what it reads from the world and what it is told.</summary>
    public sealed class MissionHost
    {
        /// <summary>Required. The world as it is now, for the current objective (called once per evaluated step).</summary>
        public Func<MissionWorld> World;
        /// <summary>Optional. A snapshot of the host's world for a retry checkpoint. Return an immutable value: the runner keeps it.
        /// Without it the runner keeps no checkpoints and <see cref="MissionRunner.Retry"/> always returns false.</summary>
        public Func<object> Capture;
        /// <summary>Puts the world back to a snapshot <see cref="Capture"/> returned (a retry, or the rollback of a failed retry).</summary>
        public Action<object> Restore;
        /// <summary>Required. An objective begins: (objective, its index, whether this is a retry).</summary>
        public Action<ObjectiveDefinition, int, bool> Enter;
        /// <summary>Required. The last objective cleared; the mission is over.</summary>
        public Action<MissionDefinition> Finish;
        /// <summary>Optional. Replaces <see cref="Objectives.Evaluate"/>.</summary>
        public Func<ObjectiveDefinition, MissionWorld, double, bool> Evaluate;
        /// <summary>Optional. The engine's events (missions:started, :changed, :completed, :failed) with the objective state.</summary>
        public Action<string, MissionRunState> Emit;
    }

    /// <summary>
    /// Plays a mission's objectives in order: a port of GameSystems extensions/missions/runner.js createMissionRunner (lifted
    /// from OpenCity's C1 runner). Each objective is a <see cref="MissionEngine"/> run with a 0.1 s clear hold and the objective's
    /// time limit. A host-reported failure reason fails the current objective; <see cref="Retry"/> restores the checkpoint taken
    /// when the objective began (the engine state and the host's world snapshot) and re-enters it.
    /// </summary>
    public sealed class MissionRunner : IDisposable
    {
        public const double ClearSeconds = 0.1;

        readonly MissionHost host;
        readonly MissionEngine engine;
        readonly Func<ObjectiveDefinition, MissionWorld, double, bool> evaluate;
        MissionDefinition mission;
        int index;
        string failure;
        RetryPoint retryPoint;
        bool disposed;

        sealed class RetryPoint
        {
            public object Engine, World;
        }

        public MissionRunner(MissionHost host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            if (host.World == null || host.Enter == null || host.Finish == null) throw new ArgumentException("A mission host needs World, Enter and Finish");
            if (host.Capture != null && host.Restore == null) throw new ArgumentException("A mission host with Capture needs Restore");
            evaluate = host.Evaluate ?? Objectives.Evaluate;
            engine = new MissionEngine(Evaluate, host.Emit, "high", ClearSeconds);
        }

        ObjectiveResult Evaluate(MissionRunState state) =>
            failure != null ? ObjectiveResult.Fail(failure) : ObjectiveResult.Cleared(evaluate(mission.Objectives[index], host.World(), state.Elapsed));

        /// <summary>The mission being played, or null.</summary>
        public MissionDefinition Mission => mission;
        /// <summary>The current objective, or null.</summary>
        public ObjectiveDefinition Objective => mission?.Objectives[index];
        public int ObjectiveIndex => mission != null ? index : -1;
        public MissionRunState State() => engine.State();

        void Begin()
        {
            failure = null;
            ObjectiveDefinition objective = mission.Objectives[index];
            engine.Start(objective.Limit ?? 0);
            host.Enter(objective, index, false);
            retryPoint = host.Capture != null ? new RetryPoint { Engine = engine.Capture(), World = host.Capture() } : null;
        }

        /// <summary>Starts a mission; false when one is already running.</summary>
        public bool Start(MissionDefinition data)
        {
            if (mission != null) return false;
            mission = data ?? throw new ArgumentNullException(nameof(data));
            index = 0;
            try
            {
                if (data.Objectives == null || data.Objectives.Count == 0) throw new ArgumentException("A mission needs objectives");
                Begin();
            }
            catch
            {
                mission = null;
                engine.Reset();
                throw;
            }
            return true;
        }

        /// <summary>Advances the current objective by <paramref name="dt"/> seconds. A non-empty <paramref name="reason"/> fails it.</summary>
        public void Step(double dt, string reason = null)
        {
            if (mission == null || engine.State().Status != MissionStatus.Active) return;
            failure = string.IsNullOrEmpty(reason) ? null : reason;
            engine.Step(dt);
            if (engine.State().Status != MissionStatus.Succeeded) return;
            if (++index < mission.Objectives.Count) Begin();
            else
            {
                MissionDefinition completed = mission;
                mission = null;
                host.Finish(completed);
            }
        }

        /// <summary>After a failure: restores the objective's checkpoint and re-enters it. False when there is nothing to retry.</summary>
        public bool Retry()
        {
            if (retryPoint == null || engine.State().Status != MissionStatus.Failed) return false;
            Restore(retryPoint);
            failure = null;
            host.Enter(mission.Objectives[index], index, true);
            return true;
        }

        /// <summary>The checkpoint restore of GameSystems extensions/checkpoint: prepare every part (and its rollback) first, then
        /// commit in order, rolling back in reverse when a commit throws; observers are told after a complete commit.</summary>
        void Restore(RetryPoint point)
        {
            object beforeEngine = engine.Capture();
            object beforeWorld = host.Capture();
            MissionRestorePlan plan = engine.PrepareRestore(point.Engine);
            MissionRestorePlan rollback = engine.PrepareRestore(beforeEngine);
            try
            {
                plan.Commit();
                host.Restore(point.World);
            }
            catch (Exception error)
            {
                // Every part rolls back, last first, as in the JS; failures of the rollback itself are aggregated.
                Exception worldRollback = null, engineRollback = null;
                try { host.Restore(beforeWorld); } catch (Exception e) { worldRollback = e; }
                try { rollback.Commit(); } catch (Exception e) { engineRollback = e; }
                if (worldRollback != null || engineRollback != null)
                    throw new AggregateException("Checkpoint failed and rollback was incomplete",
                        Array.FindAll(new[] { error, worldRollback, engineRollback }, e => e != null));
                throw;
            }
            try { plan.Notify(); } catch { /* observer errors are reported, not thrown, by the JS checkpoint */ }
        }

        public void Cancel()
        {
            mission = null;
            retryPoint = null;
            engine.Reset();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            engine.Dispose();
        }
    }
}
