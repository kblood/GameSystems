using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>Tyre condition, in the order it can progress (detached is set by body damage).</summary>
    public enum TireCondition { Intact, Punctured, Flat, Rim, Detached }

    /// <summary>One tyre's damage state (tires.js newTires entry).</summary>
    [Serializable]
    public sealed class TireState
    {
        public TireCondition Condition;
        public double Damage, DeflateSeconds, FlatDriveSeconds;

        public TireState Clone() => (TireState)MemberwiseClone();

        public static string Name(TireCondition condition)
        {
            switch (condition)
            {
                case TireCondition.Intact: return "intact";
                case TireCondition.Punctured: return "punctured";
                case TireCondition.Flat: return "flat";
                case TireCondition.Rim: return "rim";
                default: return "detached";
            }
        }

        public static TireCondition Parse(string name)
        {
            switch (name)
            {
                case "intact": return TireCondition.Intact;
                case "punctured": return TireCondition.Punctured;
                case "flat": return TireCondition.Flat;
                case "rim": return TireCondition.Rim;
                case "detached": return TireCondition.Detached;
                default: throw new ArgumentException($"Unknown tyre state: {name}");
            }
        }
    }

    /// <summary>A tyre event (vehicle:tire-punctured, -flat, -rim) with the wheel index and its cause.</summary>
    public readonly struct TireEvent
    {
        public readonly string Name;
        public readonly int Wheel;
        public readonly string Cause;

        public TireEvent(string name, int wheel, string cause) { Name = name; Wheel = wheel; Cause = cause; }
        public override string ToString() => $"{Name} {VehicleDynamics.WheelNames[Wheel]}";
    }

    /// <summary>What a tyre reports (tires.js tireState): pressure 0..1 and the effective radius.</summary>
    public struct TireReport
    {
        public TireCondition Condition;
        public double Damage, DeflateSeconds, FlatDriveSeconds, Pressure, RadiusScale, RadiusM, RadiusDropM;
    }

    /// <summary>Traction of the kinematic minimal tier on damaged tyres (tires.js minimalTraction).</summary>
    public struct MinimalTraction
    {
        public double BrakeScale, DragMps2, PullPerM, SpeedLimitMps, RideDropM;
    }

    /// <summary>A tyre hit to apply: damage amount 0..1, whether it bursts, and the cause reported in events.</summary>
    public struct TireHit
    {
        public double Amount;
        public bool Burst;
        public string Cause;
    }

    /// <summary>extensions/vehicle-dynamics/tires.js: tyre damage states, their drive profiles, deflation and wear.</summary>
    public static class TireModel
    {
        public static TireState[] NewTires()
        {
            var tires = new TireState[4];
            for (int i = 0; i < 4; i++) tires[i] = new TireState();
            return tires;
        }

        /// <summary>The drive profile of a tyre in its state.</summary>
        public static TireProfile Profile(TireDamageTuning tuning, TireState tire)
        {
            switch (tire.Condition)
            {
                case TireCondition.Detached:
                {
                    TireProfile rim = tuning.Rim.Clone();
                    rim.Grip = 0;
                    return rim;
                }
                case TireCondition.Intact: return TireProfile.Intact;
                case TireCondition.Flat: return tuning.Flat;
                case TireCondition.Rim: return tuning.Rim;
            }
            double loss = tire.DeflateSeconds / tuning.DeflateSeconds;
            TireProfile flat = tuning.Flat;
            return new TireProfile
            {
                RadiusScale = 1 + (flat.RadiusScale - 1) * loss,
                Grip = 1 + (flat.Grip - 1) * loss,
                LongitudinalStiffness = 1 + (flat.LongitudinalStiffness - 1) * loss,
                CorneringStiffness = 1 + (flat.CorneringStiffness - 1) * loss,
                ExtraRollingN = flat.ExtraRollingN * loss,
                MinimalSpeedLimitMps = 58 + (flat.MinimalSpeedLimitMps - 58) * loss,
            };
        }

        public static void SetTires(VehicleChassis car, TireState[] tires)
        {
            if (tires == null || tires.Length != 4) throw new ArgumentException("A car has four tyres");
            car.Tires = tires;
            car.TireProfiles = new TireProfile[4];
            bool active = false;
            for (int i = 0; i < 4; i++)
            {
                car.TireProfiles[i] = Profile(car.Tuning.TireDamage, tires[i]);
                active |= tires[i].Condition != TireCondition.Intact;
            }
            car.ActiveTires = active;
        }

        public static TireReport Report(VehicleChassis car, int index)
        {
            TireState tire = car.Tires[index];
            double radiusScale = car.TireProfiles[index].RadiusScale;
            return new TireReport
            {
                Condition = tire.Condition, Damage = tire.Damage, DeflateSeconds = tire.DeflateSeconds, FlatDriveSeconds = tire.FlatDriveSeconds,
                Pressure = 1 - tire.DeflateSeconds / car.Tuning.TireDamage.DeflateSeconds,
                RadiusScale = radiusScale, RadiusM = car.Tuning.RadiusM * radiusScale, RadiusDropM = car.Tuning.RadiusM * (1 - radiusScale),
            };
        }

        private static void Transition(VehicleChassis car, int index, TireCondition state, string cause, List<TireEvent> events)
        {
            TireState tire = car.Tires[index];
            TireDamageTuning tuning = car.Tuning.TireDamage;
            tire.Condition = state;
            if (state != TireCondition.Punctured) tire.DeflateSeconds = tuning.DeflateSeconds;
            car.TireProfiles[index] = Profile(tuning, tire);
            car.ActiveTires = true;
            car.ResampleTires = true;
            events?.Add(new TireEvent("vehicle:tire-" + TireState.Name(state), index, cause));
        }

        /// <summary>Adds damage to a tyre: past rimAmount it runs on the rim, a burst flattens it, past punctureAmount it punctures.</summary>
        public static void ApplyDamage(VehicleChassis car, int index, TireHit hit, List<TireEvent> events)
        {
            TireState tire = car.Tires[index];
            TireDamageTuning tuning = car.Tuning.TireDamage;
            if (tire.Condition == TireCondition.Detached) return;
            tire.Damage = JsMath.Clamp(tire.Damage + hit.Amount, 0, 1);
            if (tire.Condition != TireCondition.Rim && tire.Damage >= tuning.RimAmount) Transition(car, index, TireCondition.Rim, hit.Cause, events);
            else if (hit.Burst && (tire.Condition == TireCondition.Intact || tire.Condition == TireCondition.Punctured))
                Transition(car, index, TireCondition.Flat, hit.Cause, events);
            else if (tire.Condition == TireCondition.Intact && tire.Damage >= tuning.PunctureAmount)
                Transition(car, index, TireCondition.Punctured, hit.Cause, events);
        }

        /// <summary>Deflates punctured tyres and wears flat ones driven on (grounded, over wearSpeedMps) down to the rim.</summary>
        public static void Advance(VehicleChassis car, double dt, List<TireEvent> events)
        {
            TireDamageTuning tuning = car.Tuning.TireDamage;
            bool moving = Math.Abs(car.SignedSpeed) >= tuning.WearSpeedMps;
            for (int i = 0; i < car.Tires.Length; i++)
            {
                TireState tire = car.Tires[i];
                if (tire.Condition == TireCondition.Punctured)
                {
                    tire.DeflateSeconds = JsMath.Min(tuning.DeflateSeconds, tire.DeflateSeconds + dt);
                    if (tire.DeflateSeconds >= tuning.DeflateSeconds - 1e-10) Transition(car, i, TireCondition.Flat, "deflation", events);
                    else car.TireProfiles[i] = Profile(tuning, tire);
                }
                else if (tire.Condition == TireCondition.Flat && moving &&
                         (car.Body == 0 || (i < car.Wheels.Length && car.Wheels[i] != null && car.Wheels[i].Grounded)))
                {
                    tire.FlatDriveSeconds = JsMath.Min(tuning.FlatDriveSeconds, tire.FlatDriveSeconds + dt);
                    if (tire.FlatDriveSeconds >= tuning.FlatDriveSeconds - 1e-10) Transition(car, i, TireCondition.Rim, "wear", events);
                }
            }
        }

        /// <summary>
        /// The wheel (index, or -1) nearest a model-frame point within radius: sampled hubs when the solver has run, else the rest hubs.
        /// </summary>
        public static int NearestWheel(VehicleChassis car, Vec3 localPoint, double radius)
        {
            DynamicsTuning t = car.Tuning;
            double closest = radius * radius;
            int wheel = -1;
            for (int i = 0; i < 4; i++)
            {
                if (car.Tires[i].Condition == TireCondition.Detached) continue;
                Vec3 hub = i < car.Wheels.Length && car.Wheels[i] != null
                    ? car.Wheels[i].LocalHub + t.CenterM
                    : new Vec3((i % 2 != 0 ? 1.0 : -1.0) * t.TrackM / 2, t.RadiusM * car.TireProfiles[i].RadiusScale + car.MinimalRideM,
                        (i < 2 ? 1.0 : -1.0) * t.WheelbaseM / 2);
                Vec3 delta = localPoint - hub;
                double distance = Vec3.Dot(delta, delta);
                if (distance > closest || (wheel != -1 && distance == closest)) continue;
                closest = distance;
                wheel = i;
            }
            return wheel;
        }

        public static MinimalTraction Traction(VehicleChassis car)
        {
            double grip = 0, rollingN = 0, imbalanceN = 0, radiusScale = 0, speedLimitMps = 58;
            for (int i = 0; i < car.TireProfiles.Length; i++)
            {
                TireProfile p = car.TireProfiles[i];
                grip += p.Grip;
                rollingN += p.ExtraRollingN;
                imbalanceN += i % 2 != 0 ? p.ExtraRollingN : -p.ExtraRollingN;
                radiusScale += p.RadiusScale;
                speedLimitMps = JsMath.Min(speedLimitMps, p.MinimalSpeedLimitMps);
            }
            DynamicsTuning t = car.Tuning;
            return new MinimalTraction
            {
                BrakeScale = grip / 4, DragMps2 = rollingN / car.MassKg,
                PullPerM = imbalanceN / (car.MassKg * 9.81 / 4) * t.TireDamage.MinimalPullPerM,
                SpeedLimitMps = speedLimitMps, RideDropM = t.RadiusM * (1 - radiusScale / 4),
            };
        }

        /// <summary>Checks a saved tyre set against the allowed state progression (tires.js validateTires); throws on invalid data.</summary>
        public static TireState[] Validate(TireState[] raw, TireDamageTuning tuning)
        {
            if (raw == null) return NewTires();
            if (raw.Length != 4) throw new ArgumentException("Invalid saved tires");
            var result = new TireState[4];
            for (int i = 0; i < 4; i++)
            {
                TireState tire = raw[i] ?? throw new ArgumentException("Invalid saved tires");
                double damage = tire.Damage, deflate = tire.DeflateSeconds, flatDrive = tire.FlatDriveSeconds;
                foreach (var (value, max) in new[] { (damage, 1.0), (deflate, tuning.DeflateSeconds), (flatDrive, tuning.FlatDriveSeconds) })
                {
                    if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentException("tire damage or timer must be finite");
                    if (value < 0 || value > max) throw new ArgumentOutOfRangeException(nameof(raw), "Invalid saved tire damage or timer");
                }
                bool punctureDamage = damage >= tuning.PunctureAmount && damage < tuning.RimAmount;
                bool ok;
                switch (tire.Condition)
                {
                    case TireCondition.Detached: ok = damage == 1 && deflate == tuning.DeflateSeconds && flatDrive == 0; break;
                    case TireCondition.Intact: ok = damage < tuning.PunctureAmount && deflate == 0 && flatDrive == 0; break;
                    case TireCondition.Punctured: ok = punctureDamage && deflate < tuning.DeflateSeconds && flatDrive == 0; break;
                    case TireCondition.Flat: ok = punctureDamage && deflate == tuning.DeflateSeconds && flatDrive < tuning.FlatDriveSeconds; break;
                    case TireCondition.Rim:
                        ok = deflate == tuning.DeflateSeconds && (damage >= tuning.RimAmount || (punctureDamage && flatDrive == tuning.FlatDriveSeconds));
                        break;
                    default: ok = false; break;
                }
                if (!ok) throw new ArgumentOutOfRangeException(nameof(raw), "Invalid saved tire state progression");
                result[i] = tire.Clone();
            }
            return result;
        }
    }
}
