using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>One contact of a car body with something else during a solver tick (world space).</summary>
    public struct CrashContact
    {
        /// <summary>What the car touched (any key; null for the static world). Contacts with one other thing in a tick are one crash.</summary>
        public object Other;
        public Vec3 Point;
        /// <summary>Unit normal pointing out of the car, towards what it hit.</summary>
        public Vec3 Normal;
        /// <summary>Closing speed along the normal (m/s).</summary>
        public double Speed;
        /// <summary>Impulse the physics engine applied this tick (N s), or null for speed x reduced mass.</summary>
        public double? Impulse;
        /// <summary>Mass of the other body (kg); null or infinite for the static world.</summary>
        public double? OtherMass;
        /// <summary>True for a contact that already touched last tick (a persisting contact, not a new one).</summary>
        public bool Continuation;
        /// <summary>
        /// The most delta-v a crash this contact starts can reach (m/s), or null for no bound. physics-jolt.js gives a contact with a
        /// static body whose impulse it estimated (1 + restitution) x the closing speed: an estimate summed over manifolds, or tick
        /// after tick while the solver still stops the car, cannot make a wall stop harder than the speed it hit at.
        /// </summary>
        public double? MaxDeltaV;
    }

    /// <summary>A visible crush to apply (vehicle-dynamics 'vehicle:crumple'): the crash's delta-v so far, where and how hard.</summary>
    public struct CrumpleEvent
    {
        public int Crash;
        public double DeltaV, Speed;
        public Vec3 Point, Normal;
        public bool Onset;
        /// <summary>True when the visible crush grew (apply a dent); false for a health-only update or a bare onset.</summary>
        public bool Crumple;
        /// <summary>Health damage this tick added (0 when only the visible crush grew).</summary>
        public double Damage;
    }

    /// <summary>
    /// The crash bookkeeping of extensions/vehicle-dynamics (index.js onContact, the per-tick contact loop, damage.js handleImpact):
    /// contacts are gathered per other body during a tick (the hardest one represents them, their impulses add); a crash with one
    /// body lives while it touches tick after tick; its delta-v grows by impulse / mass over its first four ticks; a crumple is
    /// reported once delta-v reaches <see cref="CrumpleMinDeltaV"/> and again whenever it grew by <see cref="CrumpleStepDeltaV"/>.
    /// Health damage follows <see cref="VehicleDamage.ImpactAmount(double, DynamicsTuning)"/>. Engine free.
    /// </summary>
    public sealed class CrashTracker
    {
        public const double CrumpleMinDeltaV = 1.2, CrumpleStepDeltaV = 0.4, GentleMps = 2;
        public const int OnsetTicks = 4;

        sealed class Crash
        {
            public int Id;
            public long Start, Last;
            public double DeltaV, Damage, Crumpled, MaxDeltaV = double.PositiveInfinity;
        }

        static readonly object World = new object();
        readonly Dictionary<object, (CrashContact contact, double impulse)> pending = new Dictionary<object, (CrashContact, double)>();
        readonly Dictionary<object, Crash> crashes = new Dictionary<object, Crash>();
        readonly List<object> stale = new List<object>();
        int serial;

        /// <summary>Number of crashes started so far ('vehicle:impact' onsets).</summary>
        public int Impacts { get; private set; }
        /// <summary>The largest delta-v any crash reached.</summary>
        public double PeakDeltaV { get; private set; }

        /// <summary>Gathers a contact for the tick in progress (index.js onContact). Gentle new touches (under 2 m/s) are ignored.</summary>
        public void Report(CrashContact contact, double massKg)
        {
            if (contact.Speed < GentleMps && !contact.Continuation) return;
            double other = contact.OtherMass ?? double.PositiveInfinity;
            double reduced = double.IsInfinity(other) ? massKg : massKg * other / (massKg + other);
            double impulse = contact.Impulse ?? contact.Speed * reduced;
            object key = contact.Other ?? World;
            if (pending.TryGetValue(key, out var hit))
            {
                var representative = hit.contact.Speed < contact.Speed ? contact : hit.contact;
                pending[key] = (representative, hit.impulse + impulse);
            }
            else pending[key] = (contact, impulse);
        }

        /// <summary>
        /// Closes tick <paramref name="tick"/>: updates the crashes and returns the crumples to apply (in contact order). A new
        /// crash always yields an <see cref="CrumpleEvent.Onset"/> event (with its closing speed), even when its first tick
        /// neither crumples nor damages; later ticks yield an event only when they crumple or damage.
        /// </summary>
        public List<CrumpleEvent> EndTick(long tick, double massKg, DynamicsTuning tuning, List<CrumpleEvent> into = null)
        {
            into ??= new List<CrumpleEvent>();
            stale.Clear();
            foreach (var pair in crashes) if (tick - pair.Value.Last > 1) stale.Add(pair.Key);
            foreach (object key in stale) crashes.Remove(key);
            foreach (var pair in pending)
            {
                var (contact, impulse) = pair.Value;
                bool continuing = crashes.TryGetValue(pair.Key, out Crash previous) && tick - previous.Last <= 1;
                if (contact.Continuation && !continuing) continue;
                Crash crash = continuing ? previous
                    : new Crash { Id = ++serial, Start = tick, MaxDeltaV = contact.MaxDeltaV ?? double.PositiveInfinity };
                if (!continuing) Impacts++;
                crash.Last = tick;
                crashes[pair.Key] = crash;
                if (tick - crash.Start >= OnsetTicks) continue;
                crash.DeltaV = Math.Min(crash.MaxDeltaV, crash.DeltaV + impulse / massKg);
                PeakDeltaV = Math.Max(PeakDeltaV, crash.DeltaV);
                double total = VehicleDamage.ImpactAmount(crash.DeltaV, tuning);
                double damage = total - crash.Damage;
                crash.Damage = total;
                bool crumple = crash.DeltaV >= CrumpleMinDeltaV && crash.DeltaV - crash.Crumpled >= CrumpleStepDeltaV;
                if (crumple) crash.Crumpled = crash.DeltaV;
                // the onset is always reported ('vehicle:impact' fires on every new crash), even when its first tick neither
                // crumples nor damages: the host reads the impact speed from it
                if (crumple || damage > 0 || !continuing)
                    into.Add(new CrumpleEvent { Crash = crash.Id, DeltaV = crash.DeltaV, Speed = contact.Speed, Point = contact.Point,
                        Normal = contact.Normal, Onset = !continuing, Crumple = crumple, Damage = damage > 0 ? damage : 0 });
            }
            pending.Clear();
            return into;
        }

        public void Clear()
        {
            pending.Clear();
            crashes.Clear();
        }
    }
}
