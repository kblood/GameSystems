using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameSystems.Vehicles;
using NUnit.Framework;

namespace GameSystems.TwoWheel.Tests
{
    public sealed class TurnTests
    {
        const double Dt = TwoWheelSolver.FixedStep;
        public const string Bicycle = "tallow_city", Motorcycle = "basalt_roadster";

        internal static string Golden(string file) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Goldens", file);
        internal static TwoWheelSpec Spec(string id) => TwoWheelSpec.Parse(File.ReadAllText(Golden(id + ".json")));

        public sealed record Turn(string Id, double RequestedSpeedMps, double RequestedRadiusM, double SpeedMps,
            double RadiusM, double LeanRad, double TanLean, double AccelerationOverG, double ErrorPercent);

        [Test]
        public void SteadyTurns()
        {
            var results = new[]
            {
                RideCircle(Bicycle, 4, 8), RideCircle(Bicycle, 6, 15), RideCircle(Bicycle, 8, 30),
                RideCircle(Motorcycle, 10, 25), RideCircle(Motorcycle, 18, 60), RideCircle(Motorcycle, 28, 140)
            };
            var jsonOptions = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            string write = Environment.GetEnvironmentVariable("TWO_WHEEL_WRITE_GOLDEN");
            if (!string.IsNullOrEmpty(write)) File.WriteAllText(write, JsonSerializer.Serialize(results, jsonOptions) + "\n");
            else
            {
                var old = JsonSerializer.Deserialize<Turn[]>(File.ReadAllText(Golden("steady-turns.json")), jsonOptions);
                Assert.That(old.Length, Is.EqualTo(results.Length));
                for (int i = 0; i < old.Length; i++)
                {
                    Assert.That(results[i].Id, Is.EqualTo(old[i].Id));
                    Assert.That(results[i].SpeedMps, Is.EqualTo(old[i].SpeedMps).Within(1e-5));
                    Assert.That(results[i].RadiusM, Is.EqualTo(old[i].RadiusM).Within(1e-4));
                    Assert.That(results[i].LeanRad, Is.EqualTo(old[i].LeanRad).Within(1e-6));
                }
            }
        }

        static Turn RideCircle(string id, double targetSpeed, double targetRadius)
        {
            var bike = new TwoWheelReferencePhysics(Spec(id));
            bike.Reset(targetSpeed);
            double targetLean = Math.Atan(targetSpeed * targetSpeed / (TwoWheelSolver.Gravity * targetRadius));
            double integratedError = bike.Solver.Spec.IsBicycle ? 0.1 : 0.08;
            var input = new TwoWheelControls { Steer = targetLean / bike.Solver.Spec.MaxLeanRad, Sprint = true };
            var points = new List<Vec3>();
            double speedSum = 0, leanSum = 0, startYaw = 0;
            int samples = 0;
            bool complete = false;
            for (int tick = 0; tick < 120 * 180; tick++)
            {
                double speedError = targetSpeed - bike.Velocity.Norm();
                integratedError = Math.Clamp(integratedError + speedError * Dt * 0.18, 0, 1);
                input.Throttle = Math.Clamp(0.65 * speedError + integratedError, 0, 1);
                TwoWheelOutput output = bike.Tick(input);
                if (output.State == RiderState.Crashed) Assert.Fail($"{id} crashed at {tick * Dt:F2}s: {output.CrashCause}, lean {output.LeanRad:F4}");
                if (tick < 120 * 18 || tick % 4 != 0) continue;
                if (samples == 0) startYaw = bike.YawRad;
                points.Add(bike.CenterPosition);
                speedSum += bike.Velocity.Norm();
                leanSum += output.LeanRad;
                samples++;
                if (bike.YawRad - startYaw > 2 * Math.PI + 0.1)
                {
                    complete = true;
                    break;
                }
            }
            Assert.That(complete, Is.True, $"{id} must complete a measured lap");
            double radius = FitRadius(points);
            double speed = speedSum / samples, lean = leanSum / samples;
            double tan = Math.Tan(lean), ideal = speed * speed / (TwoWheelSolver.Gravity * radius);
            double error = 100 * Math.Abs(tan - ideal) / ideal;
            TestContext.WriteLine($"{id}: {speed:F5} m/s, {radius:F5} m, {lean:F6} rad, {tan:F6}, {ideal:F6}, {error:F5}%");
            Assert.That(speed, Is.EqualTo(targetSpeed).Within(0.12));
            Assert.That(radius / targetRadius, Is.EqualTo(1).Within(0.035));
            Assert.That(error, Is.LessThanOrEqualTo(2), $"{id} at {targetSpeed} m/s");
            return new Turn(id, targetSpeed, targetRadius, speed, radius, lean, tan, ideal, error);
        }

        static double FitRadius(List<Vec3> points)
        {
            double meanX = points.Average(p => p.X), meanZ = points.Average(p => p.Z);
            double xx = 0, zz = 0, xz = 0, xr = 0, zr = 0;
            foreach (Vec3 point in points)
            {
                double x = point.X - meanX, z = point.Z - meanZ;
                double r2 = x * x + z * z;
                xx += x * x;
                zz += z * z;
                xz += x * z;
                xr += x * r2 / 2;
                zr += z * r2 / 2;
            }
            double det = xx * zz - xz * xz;
            Assert.That(det, Is.GreaterThan(0));
            double cx = (zz * xr - xz * zr) / det;
            double cz = (xx * zr - xz * xr) / det;
            return Math.Sqrt((xx + zz) / points.Count + cx * cx + cz * cz);
        }
    }
}
