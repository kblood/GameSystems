using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>The body-path tick of createVehicleDynamicsSystem.advance for one car (the JS harness in generate-goldens.mjs).</summary>
    internal sealed class Harness
    {
        public readonly ReferencePhysics Physics;
        public readonly VehicleChassis Car;
        public readonly List<TireEvent> Events = new List<TireEvent>();

        public Harness(string carId, DynamicsTier tier, string terrain)
        {
            Physics = new ReferencePhysics(Terrain(terrain));
            Car = new VehicleChassis(Golden.Tuning(carId), tier) { Id = carId };
            Quat q = Quat.Yaw(0);
            Car.Body = Physics.AddBody(Car.Tuning.MassKg, new BodyPose(Vec3.Zero + q.Rotate(Car.Tuning.CenterM), q), Vec3.Zero, Vec3.Zero);
            Car.WheelRay = new RayFilter { Mask = 1 };
            Car.ImpactRay = new RayFilter { Group = 8, Mask = -1, Ignore = Car.Body };
        }

        public static IEnumerable<ReferencePhysics.Plane> Terrain(string name) =>
            Golden.Load("runs.json").P("terrain").P(name).A().Select(p => new ReferencePhysics.Plane(p.V("point"), p.V("normal"),
                p.Has("zMin") ? p.D("zMin") : double.NaN, p.Has("zMax") ? p.D("zMax") : double.NaN)).ToArray();

        public BodyPose Motion(out BodyVelocity velocity)
        {
            BodyPose pose = Physics.Pose(Car.Body);
            velocity = Physics.Velocity(Car.Body);
            return new BodyPose(pose.Position - pose.Rotation.Rotate(Car.Tuning.CenterM), pose.Rotation);
        }

        public void Tick(VehicleControls controls, long tick)
        {
            double throttle = controls.Throttle * controls.Gear * 1;
            BodyPose pose = Physics.Pose(Car.Body);
            BodyVelocity velocity = Physics.Velocity(Car.Body);
            Car.SignedSpeed = VehicleDynamics.LongitudinalSpeed(velocity.Linear, pose.Rotation);
            ChassisSolver.StepChassis(Car, pose, velocity, Physics, controls, true, throttle, VehicleDynamics.Step, tick, 1);
            Physics.StepFixed(VehicleDynamics.Step);
            BodyVelocity after = Physics.Velocity(Car.Body);
            Car.SignedSpeed = VehicleDynamics.LongitudinalSpeed(after.Linear, Physics.Pose(Car.Body).Rotation);
            if (Car.ActiveTires) TireModel.Advance(Car, VehicleDynamics.Step, Events);
        }

        /// <summary>Per-tick controls from the compressed rows [tick, throttle, brake, steer, gear, handbrake].</summary>
        public static VehicleControls[] Controls(JsonElement run)
        {
            var script = new VehicleControls[run.I("ticks")];
            double[][] rows = run.A("controls").Select(r => r.Doubles()).ToArray();
            for (int k = 0, row = 0; k < script.Length; k++)
            {
                while (row + 1 < rows.Length && rows[row + 1][0] <= k) row++;
                double[] r = rows[row];
                script[k] = new VehicleControls(r[1], r[2], r[3], (int)r[4], r[5] != 0);
            }
            return script;
        }
    }

    /// <summary>Records every force the solver applies (and passes it on), for the per-step goldens.</summary>
    internal sealed class RecordingPhysics : IVehiclePhysics
    {
        public readonly ReferencePhysics Inner;
        public readonly List<(int handle, Vec3 force, Vec3? point)> Forces = new List<(int, Vec3, Vec3?)>();

        public RecordingPhysics(ReferencePhysics inner) { Inner = inner; }

        public bool Raycast(Vec3 from, Vec3 to, RayFilter filter, out RayHit hit) => Inner.Raycast(from, to, filter, out hit);
        public Vec3 LinearVelocity(int handle) => Inner.LinearVelocity(handle);
        public void ApplyForce(int handle, Vec3 force) { Forces.Add((handle, force, null)); Inner.ApplyForce(handle, force); }
        public void ApplyForce(int handle, Vec3 force, Vec3 point) { Forces.Add((handle, force, point)); Inner.ApplyForce(handle, force, point); }
    }

    public class SolverGoldenTests
    {
        private const double StepTolerance = 1e-6, RunTolerance = 1e-4;

        private static VehicleChassis Restore(JsonElement step, out RecordingPhysics physics)
        {
            JsonElement s = step.P("car");
            DynamicsTuning tuning = Golden.Tuning(step.S("carId"));
            var car = new VehicleChassis(tuning, Golden.Tier(s.S("tier")))
            {
                Id = step.S("carId"), MassKg = s.D("massKg"), SignedSpeed = s.D("signedSpeed"), Gear = s.I("gear"), Rpm = s.D("rpm"),
                SteerRad = s.D("steerRad"), DriveN = s.D("driveN"), MinimalRideM = s.D("minimalRideM"),
            };
            double[] tread = s.P("treadSpeed").Doubles();
            Array.Copy(tread, car.TreadSpeed, 4);
            if (s.Has("holds"))
                car.Holds = s.A("holds").Select(h => new TireHold { Active = h.B("active"), X = h.D("x"), Y = h.D("y") }).ToArray();
            TireModel.SetTires(car, Golden.Tires(s.P("tires")));
            car.TireProfiles = s.A("tireProfiles").Select(p =>
            {
                var profile = new TireProfile();
                Golden.Fill(profile, p);
                return profile;
            }).ToArray();
            car.ActiveTires = s.B("activeTires");
            car.ResampleTires = s.B("resampleTires");
            car.Wheels = s.A("wheels").Select((w, i) =>
            {
                int tireIndex = w.I("tireIndex");
                // -1: the wheel still holds the profile of an earlier tyre state (HIGH tier only, where every tick resamples).
                return new WheelSample
                {
                    Index = Array.IndexOf(VehicleDynamics.WheelNames, w.S("name")), Front = w.B("front"), RadiusM = w.D("radiusM"),
                    Grounded = w.B("grounded"), CompressionM = w.D("compressionM"), LocalHub = w.V("localHub"),
                    Point = w.NV("point") ?? Vec3.Zero, Normal = w.NV("normal") ?? Vec3.Zero, Ground = 0,
                    Lift = w.Has("lift") ? w.D("lift") : 0, StopM = w.Has("stopM") ? w.D("stopM") : 0, Load = w.Has("load") ? w.D("load") : 0,
                    Forward = w.NV("forward") ?? Vec3.Zero, Side = w.NV("side") ?? Vec3.Zero, LocalPoint = w.NV("localPoint") ?? Vec3.Zero,
                    LongSpeed = w.Has("longSpeed") ? w.D("longSpeed") : 0, SideSpeed = w.Has("sideSpeed") ? w.D("sideSpeed") : 0,
                    SlipAngle = w.Has("slipAngle") ? w.D("slipAngle") : 0, Lateral = w.Has("lateral") ? w.D("lateral") : 0,
                    SlipRatio = w.Has("slipRatio") ? w.D("slipRatio") : 0,
                    Tire = car.TireProfiles[tireIndex >= 0 ? tireIndex : i],
                };
            }).ToArray();
            var inner = new ReferencePhysics(Harness.Terrain(step.S("terrain")));
            car.Body = step.I("body");
            while (inner.AddBody(car.MassKg, new BodyPose(step.P("pose").V("position"), step.P("pose").P("quaternion").Q()),
                       step.P("velocity").V("linear"), step.P("velocity").V("angular")) < car.Body) { }
            physics = new RecordingPhysics(inner);
            return car;
        }

        private static void CheckCar(ErrorTracker errors, VehicleChassis car, JsonElement s, string at)
        {
            errors.Check(car.SignedSpeed, s.D("signedSpeed"), at + ".signedSpeed");
            errors.Exact(car.Gear, s.I("gear"), at + ".gear");
            errors.Check(car.Rpm, s.D("rpm"), at + ".rpm");
            errors.Check(car.SteerRad, s.D("steerRad"), at + ".steerRad");
            errors.Check(car.DriveN, s.D("driveN"), at + ".driveN");
            double[] tread = s.P("treadSpeed").Doubles();
            for (int i = 0; i < 4; i++) errors.Check(car.TreadSpeed[i], tread[i], $"{at}.treadSpeed[{i}]");
            int k = 0;
            foreach (JsonElement h in s.A("holds"))
            {
                errors.Exact(car.Holds[k].Active, h.B("active"), $"{at}.holds[{k}].active");
                errors.Check(car.Holds[k].X, h.D("x"), $"{at}.holds[{k}].x");
                errors.Check(car.Holds[k].Y, h.D("y"), $"{at}.holds[{k}].y");
                k++;
            }
            TyreGoldenTests.CheckTires(errors, car.Tires, s.P("tires"), at);
            errors.Exact(car.ActiveTires, s.B("activeTires"), at + ".activeTires");
            errors.Exact(car.ResampleTires, s.B("resampleTires"), at + ".resampleTires");
            JsonElement[] wheels = s.A("wheels").ToArray();
            errors.Exact(car.Wheels.Length, wheels.Length, at + ".wheels.length");
            for (int i = 0; i < Math.Min(wheels.Length, car.Wheels.Length); i++)
            {
                WheelSample w = car.Wheels[i];
                JsonElement e = wheels[i];
                string here = $"{at}.wheels[{i}]";
                errors.Exact(w.Grounded, e.B("grounded"), here + ".grounded");
                errors.Check(w.RadiusM, e.D("radiusM"), here + ".radiusM");
                errors.Check(w.CompressionM, e.D("compressionM"), here + ".compressionM");
                errors.Check(w.LocalHub, e.V("localHub"), here + ".localHub");
                if (e.Has("point")) errors.Check(w.Point, e.V("point"), here + ".point");
                if (e.Has("normal")) errors.Check(w.Normal, e.V("normal"), here + ".normal");
                foreach (string key in new[] { "lift", "stopM", "load", "longSpeed", "sideSpeed", "slipAngle", "lateral", "slipRatio" })
                {
                    if (!e.Has(key)) continue;
                    double value = key switch
                    {
                        "lift" => w.Lift, "stopM" => w.StopM, "load" => w.Load, "longSpeed" => w.LongSpeed, "sideSpeed" => w.SideSpeed,
                        "slipAngle" => w.SlipAngle, "lateral" => w.Lateral, _ => w.SlipRatio,
                    };
                    errors.Check(value, e.D(key), $"{here}.{key}");
                }
                if (e.Has("forward")) errors.Check(w.Forward, e.V("forward"), here + ".forward");
                if (e.Has("side")) errors.Check(w.Side, e.V("side"), here + ".side");
                if (e.Has("localPoint")) errors.Check(w.LocalPoint, e.V("localPoint"), here + ".localPoint");
            }
        }

        [Test]
        public void PerStepSolver()
        {
            var errors = new ErrorTracker("steps.solver", StepTolerance);
            foreach (JsonElement step in Golden.Load("steps.json").A("steps"))
            {
                string at = $"{step.S("run")}@{step.I("tick")}";
                VehicleChassis car = Restore(step, out RecordingPhysics physics);
                JsonElement c = step.P("controls");
                var controls = new VehicleControls(c.D("throttle"), c.D("brake"), c.D("steer"), c.I("gear"), c.B("handbrake"));
                var pose = new BodyPose(step.P("pose").V("position"), step.P("pose").P("quaternion").Q());
                var velocity = new BodyVelocity(step.P("velocity").V("linear"), step.P("velocity").V("angular"));
                ChassisSolver.StepChassis(car, pose, velocity, physics, controls, true, step.D("throttle"), VehicleDynamics.Step,
                    step.I("tick"), 1);
                JsonElement[] forces = step.A("forces").ToArray();
                errors.Exact(physics.Forces.Count, forces.Length, at + ".forces.length");
                for (int k = 0; k < Math.Min(forces.Length, physics.Forces.Count); k++)
                {
                    var (handle, force, point) = physics.Forces[k];
                    errors.Exact(handle, forces[k].I("handle"), $"{at}.forces[{k}].handle");
                    errors.Check(force, forces[k].V("force"), $"{at}.forces[{k}].force");
                    errors.Exact(point.HasValue, forces[k].Has("point"), $"{at}.forces[{k}].hasPoint");
                    if (point.HasValue && forces[k].Has("point")) errors.Check(point.Value, forces[k].V("point"), $"{at}.forces[{k}].point");
                }
                CheckCar(errors, car, step.P("after"), at);
            }
            errors.Assert();
        }

        private static IEnumerable<JsonElement> Runs(bool acceptance) =>
            Golden.Load("runs.json").A("runs").Where(r => (r.TryGetProperty("acceptance", out JsonElement a) && a.ValueKind == JsonValueKind.True) == acceptance);

        private static void Replay(JsonElement run, ErrorTracker end, ErrorTracker samples)
        {
            string name = run.S("name");
            var harness = new Harness(run.S("car"), Golden.Tier(run.S("tier")), run.S("terrain"));
            VehicleChassis car = harness.Car;
            VehicleControls[] script = Harness.Controls(run);
            JsonElement[] expectedSamples = run.A("samples").ToArray();
            int sample = 0;
            double distanceM = 0, maxSpeed = 0, maxYawRate = 0, maxRoll = 0;
            int stopTick = -1;
            BodyPose last = harness.Motion(out _);
            BodyVelocity velocity = default;
            for (int tick = 0; tick < script.Length; tick++)
            {
                if (run.S("script") == "puncture" && tick == 120)
                    TireModel.ApplyDamage(car, 0, new TireHit { Amount = car.Tuning.TireDamage.PunctureAmount, Cause = "impact" }, harness.Events);
                harness.Tick(script[tick], tick);
                BodyPose motion = harness.Motion(out velocity);
                distanceM += JsMath.Hypot(motion.Position.X - last.Position.X, motion.Position.Z - last.Position.Z);
                maxSpeed = JsMath.Max(maxSpeed, Math.Abs(car.SignedSpeed));
                maxYawRate = JsMath.Max(maxYawRate, Math.Abs(velocity.Angular.Y));
                maxRoll = JsMath.Max(maxRoll, Math.Abs(motion.Rotation.Rotate(new Vec3(1, 0, 0)).Y));
                if (stopTick < 0 && run.S("script") == "brake" && JsMath.Truthy(script[tick].Brake) && Math.Abs(car.SignedSpeed) < 0.05) stopTick = tick;
                last = motion;
                if ((tick + 1) % 60 == 0 && sample < expectedSamples.Length)
                {
                    JsonElement e = expectedSamples[sample++];
                    string at = $"{name}@{tick}";
                    samples.Check(motion.Position, e.V("position"), at + ".position");
                    samples.Check(motion.Rotation, e.P("quaternion").Q(), at + ".quaternion");
                    samples.Check(velocity.Linear, e.V("linear"), at + ".linear");
                    samples.Check(velocity.Angular, e.V("angular"), at + ".angular");
                    samples.Check(car.SignedSpeed, e.D("signedSpeed"), at + ".signedSpeed");
                    samples.Exact(car.Gear, e.I("gear"), at + ".gear");
                    samples.Check(car.Rpm, e.D("rpm"), at + ".rpm");
                }
            }
            JsonElement x = run.P("end");
            string here = name + ".end";
            end.Check(last.Position, x.V("position"), here + ".position");
            end.Check(last.Rotation, x.P("quaternion").Q(), here + ".quaternion");
            end.Check(velocity.Linear, x.V("linear"), here + ".linear");
            end.Check(velocity.Angular, x.V("angular"), here + ".angular");
            end.Check(car.SignedSpeed, x.D("signedSpeed"), here + ".signedSpeed");
            end.Exact(car.Gear, x.I("gear"), here + ".gear");
            end.Check(car.Rpm, x.D("rpm"), here + ".rpm");
            end.Check(car.SteerRad, x.D("steerRad"), here + ".steerRad");
            end.Check(car.DriveN, x.D("driveN"), here + ".driveN");
            double[] tread = x.P("treadSpeed").Doubles();
            for (int i = 0; i < 4; i++) end.Check(car.TreadSpeed[i], tread[i], $"{here}.treadSpeed[{i}]");
            TyreGoldenTests.CheckTires(end, car.Tires, x.P("tires"), here);
            JsonElement summary = run.P("summary");
            end.Check(distanceM, summary.D("distanceM"), name + ".distanceM");
            end.Check(maxSpeed, summary.D("maxSpeed"), name + ".maxSpeed");
            end.Check(maxYawRate, summary.D("maxYawRate"), name + ".maxYawRate");
            end.Check(maxRoll, summary.D("maxRoll"), name + ".maxRoll");
            end.Exact(stopTick, summary.I("stopTick"), name + ".stopTick");
            string events = string.Join(";", run.A("events").Select(e => $"{e[0].GetString()}@{e[1].GetString()}"));
            end.Exact(string.Join(";", harness.Events.Select(e => $"{e.Name}@{VehicleDynamics.WheelNames[e.Wheel]}")), events, name + ".events");
        }

        /// <summary>The acceptance runs: launch, brake and slalom for the three slice cars on the HIGH tier.</summary>
        [Test]
        public void ScriptedRunsEndState()
        {
            var end = new ErrorTracker("runs.acceptance.end", RunTolerance);
            var samples = new ErrorTracker("runs.acceptance.samples", RunTolerance);
            foreach (JsonElement run in Runs(true))
            {
                var one = new ErrorTracker($"runs.{run.S("name")}.end", RunTolerance);
                Replay(run, one, new ErrorTracker("ignored", 1));
                TestContext.Progress.WriteLine($"  {one.Name}: worst {one.Worst:E3} at {one.WorstAt}");
                ErrorTracker.Report.Add($"  {one.Name}: worst {one.Worst:E3}");
                Replay(run, end, samples);
            }
            samples.Assert();
            end.Assert();
        }

        /// <summary>Coverage runs: MEDIUM and LOW tiers, reverse, a kerb ramp, a puncture to the rim.</summary>
        [Test]
        public void CoverageRunsEndState()
        {
            var end = new ErrorTracker("runs.coverage.end", RunTolerance);
            var samples = new ErrorTracker("runs.coverage.samples", RunTolerance);
            foreach (JsonElement run in Runs(false)) Replay(run, end, samples);
            samples.Assert();
            end.Assert();
        }
    }
}
