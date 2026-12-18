using System;

namespace GameSystems.Police
{
    /// <summary>What looks: a police car (the crew through the windscreen), an officer on foot, a helicopter.</summary>
    public enum ObserverKind { Car, Foot, Air }

    /// <summary>What can be heard (0.4.0): a gunshot, a crash, a horn, someone sprinting close by. Sirens are not listened for.</summary>
    public enum NoiseKind { Gunshot, Crash, Horn, Sprint }

    /// <summary>
    /// The police's eyes and ears (0.4.0), in metres and seconds. A unit sees in a cone ahead (<see cref="CarHalfAngle"/> for a car,
    /// <see cref="FootHalfAngle"/> on foot) out to <see cref="DayRange"/> by day and <see cref="NightRange"/> by night, and all round within
    /// <see cref="Awareness"/>. Seeing someone builds a sighting over <see cref="MinBuild"/> (close) to <see cref="MaxBuild"/> s (at the
    /// edge of the range); someone shooting in view is seen at once. Out of view the sighting fades at <see cref="Decay"/> a second.
    /// </summary>
    public struct PerceptionRules
    {
        public double DayRange, NightRange, CarHalfAngle, FootHalfAngle, AirRange, Awareness;
        public double MinBuild, MaxBuild, Decay;
        /// <summary>An identification holds while the sighting stays above this (a moment out of view does not lose him).</summary>
        public double Keep;
        /// <summary>Someone who does not match the description is still identified after this long in clear view within
        /// <see cref="CloseLookRange"/> (a good look at his face).</summary>
        public double CloseLook, CloseLookRange;
        /// <summary>How long a heard sprint or crash turns an officer round: he sees all round for this long (s).</summary>
        public double AlertSeconds;

        public static PerceptionRules Default => new PerceptionRules
        {
            DayRange = 60, NightRange = 35, CarHalfAngle = 65 * Math.PI / 180, FootHalfAngle = 60 * Math.PI / 180, AirRange = 140, Awareness = 8,
            MinBuild = 0.5, MaxBuild = 1.5, Decay = 0.7, Keep = 0.3, CloseLook = 2.2, CloseLookRange = 9, AlertSeconds = 2.5,
        };

        /// <summary>How far the observer sees at <paramref name="night"/> (0 day .. 1 full night).</summary>
        public double Range(ObserverKind kind, double night)
        {
            if (kind == ObserverKind.Air) return AirRange;
            double n = Math.Max(0, Math.Min(1, night));
            return DayRange + (NightRange - DayRange) * n;
        }

        public double HalfAngle(ObserverKind kind) => kind == ObserverKind.Foot ? FootHalfAngle : kind == ObserverKind.Air ? Math.PI : CarHalfAngle;

        /// <summary>Seconds of clear view for a full sighting at <paramref name="distance"/> of <paramref name="range"/>.</summary>
        public double BuildSeconds(double distance, double range)
        {
            double t = range > Awareness ? (distance - Awareness) / (range - Awareness) : 0;
            t = Math.Max(0, Math.Min(1, t));
            return MinBuild + (MaxBuild - MinBuild) * t;
        }

        /// <summary>Within the observer's field: the all-round awareness, or the cone ahead within the range.</summary>
        public bool InField(ObserverKind kind, double distance, double offAxis, double night, bool alerted = false)
        {
            if (distance <= Awareness) return true;
            if (distance > Range(kind, night)) return false;
            return alerted || Math.Abs(offAxis) <= HalfAngle(kind);
        }

        /// <summary>How far a noise carries (m): a gunshot 150, a crash 70, a horn 45, a sprint 10. Through a wall half of it.</summary>
        public static double Earshot(NoiseKind kind) => kind switch
        {
            NoiseKind.Gunshot => 150,
            NoiseKind.Crash => 70,
            NoiseKind.Horn => 45,
            _ => 10,
        };

        public static bool Hears(NoiseKind kind, double distance, bool clearLine) => distance <= Earshot(kind) * (clearLine ? 1 : 0.5);

        /// <summary>The angle (radians, -pi..pi) between a heading <paramref name="yaw"/> (forward = sin, cos) and the way to a point.</summary>
        public static double OffAxis(double yaw, double dx, double dz)
        {
            double a = Math.Atan2(dx, dz) - yaw;
            return Math.Atan2(Math.Sin(a), Math.Cos(a));
        }
    }

    /// <summary>What an observer has of the suspect this step, besides the geometry: the host's verdicts.</summary>
    public struct Suspicion
    {
        /// <summary>The suspect matches what the police know of him (his car, or his clothes on foot).</summary>
        public bool Matches;
        /// <summary>He is inside the wanted area.</summary>
        public bool InArea;
        /// <summary>He fires a gun (seen in view: identified at once).</summary>
        public bool Shooting;
        /// <summary>The observer saw him commit a crime just now.</summary>
        public bool Witnessed;
        /// <summary>He stands in the police helicopter's spotlight (0.6.0): whoever sees him there knows him at once.</summary>
        public bool Lit;
    }

    /// <summary>
    /// One observer's sighting of the suspect (0.4.0): <see cref="Confidence"/> 0..1 builds while he is in view and fades out of it;
    /// <see cref="Identified"/> once the observer knows him for the suspect: a full sighting of someone who matches the description inside
    /// the wanted area, a crime seen (or a shot), or a long close look. An identification holds while the sighting stays above
    /// <see cref="PerceptionRules.Keep"/>: an observer who keeps him in view follows him into another car.
    /// </summary>
    public sealed class Sighting
    {
        public readonly string Id;
        public readonly ObserverKind Kind;
        public double Confidence { get; private set; }
        public bool Identified { get; private set; }
        /// <summary>In view at the last step (field and line of sight).</summary>
        public bool Sees { get; private set; }
        /// <summary>Seconds of clear view within <see cref="PerceptionRules.CloseLookRange"/>.</summary>
        public double CloseLook { get; private set; }
        /// <summary>Host time of the last step in view, and of the identification.</summary>
        public double SeenAt { get; private set; } = double.NegativeInfinity;
        public double IdentifiedAt { get; private set; } = double.NegativeInfinity;
        /// <summary>A heard noise: where (the host's frame) and when; the observer turns to it.</summary>
        public double LeadX, LeadZ, LeadAt = double.NegativeInfinity;
        public NoiseKind LeadKind;
        double alertUntil = double.NegativeInfinity;

        public Sighting(string id, ObserverKind kind) { Id = id; Kind = kind; }

        public bool Alerted(double now) => now < alertUntil;

        /// <summary>
        /// One step of <paramref name="dt"/> s at host time <paramref name="now"/>: the suspect <paramref name="distance"/> m off,
        /// <paramref name="offAxis"/> radians off the observer's heading, with or without a clear line of sight.
        /// </summary>
        public void Step(in PerceptionRules rules, double now, double dt, double distance, double offAxis, bool lineOfSight, double night, in Suspicion s)
        {
            dt = Math.Max(0, dt);
            bool field = rules.InField(Kind, distance, offAxis, night, Alerted(now));
            Sees = field && lineOfSight;
            if (Sees)
            {
                SeenAt = now;
                Confidence = s.Shooting || s.Lit ? 1 : Math.Min(1, Confidence + dt / Math.Max(1e-3, rules.BuildSeconds(distance, rules.Range(Kind, night))));
                CloseLook = distance <= rules.CloseLookRange ? CloseLook + dt : Math.Max(0, CloseLook - dt);
            }
            else
            {
                Confidence = Math.Max(0, Confidence - rules.Decay * dt);
                CloseLook = Math.Max(0, CloseLook - 2 * dt);
            }
            if (!Identified)
            {
                bool full = Confidence >= 1;
                if (Sees && (s.Shooting || s.Witnessed || s.Lit) || full && (s.Matches && s.InArea || CloseLook >= rules.CloseLook))
                {
                    Identified = true;
                    Confidence = 1;
                    IdentifiedAt = now;
                }
            }
            else if (Confidence < rules.Keep) Identified = false;
            if (Identified && Sees) IdentifiedAt = now;
        }

        /// <summary>The observer saw the suspect commit a crime (the host's report): identified at once.</summary>
        public void Witness(double now)
        {
            Identified = true;
            Confidence = 1;
            SeenAt = IdentifiedAt = now;
        }

        /// <summary>A noise heard at (<paramref name="x"/>, <paramref name="z"/>): a lead, and the observer turns round for a moment.</summary>
        public void Hear(NoiseKind kind, double x, double z, double now, in PerceptionRules rules)
        {
            LeadKind = kind; LeadX = x; LeadZ = z; LeadAt = now;
            alertUntil = Math.Max(alertUntil, now + rules.AlertSeconds);
        }

        /// <summary>Everything forgotten (the stars gone, a respawn).</summary>
        public void Reset()
        {
            Confidence = 0; Identified = false; Sees = false; CloseLook = 0;
            SeenAt = IdentifiedAt = LeadAt = alertUntil = double.NegativeInfinity;
        }

        public override string ToString() => $"{Id} {Confidence:0.00}{(Identified ? " identified" : "")}{(Sees ? " sees" : "")}";
    }

    /// <summary>
    /// How often the host may test a line of sight per quality tier (0.4.0): each observer's line is tested again after
    /// <see cref="Interval"/> s, at most <see cref="RaysPerFrame"/> lines a frame (staggered by observer), the result kept between.
    /// </summary>
    public readonly struct PerceptionBudget
    {
        public readonly double Interval;
        public readonly int RaysPerFrame;
        public PerceptionBudget(double interval, int raysPerFrame) { Interval = interval; RaysPerFrame = raysPerFrame; }

        public static PerceptionBudget For(string tier)
        {
            switch ((tier ?? "").ToUpperInvariant())
            {
                case "MINIMAL": return new PerceptionBudget(0.4, 2);
                case "LOW": return new PerceptionBudget(0.3, 3);
                case "MEDIUM": return new PerceptionBudget(0.2, 5);
                default: return new PerceptionBudget(0.15, 8);
            }
        }
    }
}
