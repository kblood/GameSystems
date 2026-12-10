using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class TyreGoldenTests
    {
        private const double Tolerance = 1e-6;

        private static JsonElement Tyres => Golden.Load("tyres.json");

        [Test]
        public void TorqueCurve()
        {
            var errors = new ErrorTracker("tyres.torque", Tolerance);
            int k = 0;
            foreach (JsonElement c in Tyres.A("torque"))
                errors.Check(ChassisSolver.TorqueAt(Golden.Tuning(c.S("carId")).TorqueCurve, c.D("rpm")), c.D("value"), $"torque[{k++}]");
            errors.Assert();
        }

        [Test]
        public void Gearbox()
        {
            var errors = new ErrorTracker("tyres.gearbox", Tolerance);
            int k = 0;
            foreach (JsonElement c in Tyres.A("gearbox"))
            {
                string at = $"gearbox[{k++}]";
                var car = new VehicleChassis(Golden.Tuning(c.S("carId"))) { Gear = c.I("gear") };
                TireModel.SetTires(car, Golden.Tires(c.P("tires")));
                var controls = new VehicleControls { Gear = c.P("controls").I("gear") };
                double value = ChassisSolver.Gearbox(car, controls, c.D("throttle"), c.D("signedSpeed"), c.B("running"));
                errors.Check(value, c.D("value"), at + ".value");
                errors.Exact(car.Gear, c.I("gearAfter"), at + ".gear");
                errors.Check(car.Rpm, c.D("rpm"), at + ".rpm");
            }
            errors.Assert();
        }

        [Test]
        public void HighTierTread()
        {
            var errors = new ErrorTracker("tyres.tread", Tolerance);
            int k = 0;
            foreach (JsonElement c in Tyres.A("tread"))
            {
                string at = $"tread[{k++}]";
                var car = new VehicleChassis(Golden.Tuning(c.S("carId")));
                int i = c.I("i");
                car.TreadSpeed[i] = c.D("treadSpeed");
                var w = new WheelSample
                {
                    RadiusM = c.D("radiusM"), LongSpeed = c.D("longSpeed"), Lateral = c.D("lateral"),
                    Tire = new TireProfile { LongitudinalStiffness = c.D("longitudinalStiffness") },
                };
                var (longitudinal, lateral) = ChassisSolver.HighLongitudinal(car, i, w, c.D("motor"), c.D("brake"), c.D("limit"),
                    c.D("lateralScale"), c.D("dt"));
                errors.Check(longitudinal, c.D("longitudinal"), at + ".longitudinal");
                errors.Check(lateral, c.D("lateralOut"), at + ".lateral");
                errors.Check(car.TreadSpeed[i], c.D("treadAfter"), at + ".tread");
                errors.Check(w.SlipRatio, c.D("slipRatio"), at + ".slipRatio");
            }
            errors.Assert();
        }

        [Test]
        public void StaticFrictionHold()
        {
            var errors = new ErrorTracker("tyres.holds", Tolerance);
            int k = 0;
            foreach (JsonElement c in Tyres.A("holds"))
            {
                string at = $"holds[{k++}]";
                var car = new VehicleChassis(Golden.Tuning(c.S("carId"))) { MassKg = c.D("massKg") };
                JsonElement hold = c.P("hold");
                car.Holds = Enumerable.Range(0, 4).Select(_ => new TireHold { Active = hold.B("active") }).ToArray();
                int i = c.I("i");
                car.Holds[i].X = hold.D("x");
                car.Holds[i].Y = hold.D("y");
                var w = new WheelSample
                {
                    LongSpeed = c.D("longSpeed"), SideSpeed = c.D("sideSpeed"), Load = c.D("load"), Tire = new TireProfile { Grip = c.D("grip") },
                };
                bool held = ChassisSolver.HoldTire(car, i, w, c.D("drive"), c.D("brake"), c.D("dt"), c.D("update"), c.D("surfaceGrip"),
                    out double longitudinal, out double lateral);
                JsonElement value = c.P("value");
                errors.Exact(held, !value.IsNull(), at + ".held");
                if (held && !value.IsNull())
                {
                    double[] force = value.Doubles();
                    errors.Check(longitudinal, force[0], at + ".x");
                    errors.Check(lateral, force[1], at + ".y");
                }
                JsonElement after = c.P("holdAfter");
                errors.Exact(car.Holds[i].Active, after.B("active"), at + ".active");
                errors.Check(car.Holds[i].X, after.D("x"), at + ".holdX");
                errors.Check(car.Holds[i].Y, after.D("y"), at + ".holdY");
            }
            errors.Assert();
        }

        internal static void CheckTires(ErrorTracker errors, TireState[] tires, JsonElement expected, string at)
        {
            int i = 0;
            foreach (JsonElement e in expected.A())
            {
                TireState tire = tires[i];
                string here = $"{at}.tires[{i++}]";
                errors.Exact(TireState.Name(tire.Condition), e.S("state"), here + ".state");
                errors.Check(tire.Damage, e.D("damage"), here + ".damage");
                errors.Check(tire.DeflateSeconds, e.D("deflateSeconds"), here + ".deflateSeconds");
                errors.Check(tire.FlatDriveSeconds, e.D("flatDriveSeconds"), here + ".flatDriveSeconds");
            }
        }

        internal static void CheckProfile(ErrorTracker errors, TireProfile profile, JsonElement e, string at)
        {
            errors.Check(profile.RadiusScale, e.D("radiusScale"), at + ".radiusScale");
            errors.Check(profile.Grip, e.D("grip"), at + ".grip");
            errors.Check(profile.LongitudinalStiffness, e.D("longitudinalStiffness"), at + ".longitudinalStiffness");
            errors.Check(profile.CorneringStiffness, e.D("corneringStiffness"), at + ".corneringStiffness");
            errors.Check(profile.ExtraRollingN, e.D("extraRollingN"), at + ".extraRollingN");
            errors.Check(profile.MinimalSpeedLimitMps, e.D("minimalSpeedLimitMps"), at + ".minimalSpeedLimitMps");
        }

        [Test]
        public void DamageStateMachines()
        {
            var errors = new ErrorTracker("tyres.machines", Tolerance);
            int m = 0;
            foreach (JsonElement machine in Tyres.A("machines"))
            {
                var car = new VehicleChassis(Golden.Tuning(machine.S("carId"))) { Id = "car" };
                int n = 0;
                foreach (JsonElement op in machine.A("ops"))
                {
                    string at = $"machines[{m}].ops[{n++}]";
                    var events = new List<TireEvent>();
                    string kind = op.S("kind");
                    if (kind == "damage" || kind == "burst")
                        TireModel.ApplyDamage(car, op.I("index"), new TireHit { Amount = op.D("amount"), Burst = kind == "burst" }, events);
                    else if (kind == "advance") TireModel.Advance(car, op.D("dt"), events);
                    else car.SignedSpeed = op.D("signedSpeed");
                    CheckTires(errors, car.Tires, op.P("tires"), at);
                    int p = 0;
                    foreach (JsonElement profile in op.A("profiles")) { CheckProfile(errors, car.TireProfiles[p], profile, $"{at}.profiles[{p}]"); p++; }
                    errors.Exact(car.ActiveTires, op.B("activeTires"), at + ".activeTires");
                    errors.Exact(car.ResampleTires, op.B("resampleTires"), at + ".resampleTires");
                    string expectedEvents = string.Join(";", op.A("events").Select(e => $"{e[0].GetString()}@{e[1].GetString()}"));
                    errors.Exact(string.Join(";", events.Select(e => $"{e.Name}@{VehicleDynamics.WheelNames[e.Wheel]}")), expectedEvents, at + ".events");
                    MinimalTraction traction = TireModel.Traction(car);
                    JsonElement t = op.P("traction");
                    errors.Check(traction.BrakeScale, t.D("brakeScale"), at + ".brakeScale");
                    errors.Check(traction.DragMps2, t.D("dragMps2"), at + ".dragMps2");
                    errors.Check(traction.PullPerM, t.D("pullPerM"), at + ".pullPerM");
                    errors.Check(traction.SpeedLimitMps, t.D("speedLimitMps"), at + ".speedLimitMps");
                    errors.Check(traction.RideDropM, t.D("rideDropM"), at + ".rideDropM");
                    int s = 0;
                    foreach (JsonElement state in op.A("states"))
                    {
                        TireReport report = TireModel.Report(car, s);
                        double[] v = state.Doubles();
                        errors.Check(report.Pressure, v[0], $"{at}.states[{s}].pressure");
                        errors.Check(report.RadiusScale, v[1], $"{at}.states[{s}].radiusScale");
                        errors.Check(report.RadiusM, v[2], $"{at}.states[{s}].radiusM");
                        errors.Check(report.RadiusDropM, v[3], $"{at}.states[{s}].radiusDropM");
                        s++;
                    }
                }
                m++;
            }
            errors.Assert();
        }

        [Test]
        public void NearestWheel()
        {
            var errors = new ErrorTracker("tyres.nearest", 0);
            int k = 0;
            foreach (JsonElement c in Tyres.A("nearest"))
            {
                var car = new VehicleChassis(Golden.Tuning(c.S("carId"))) { MinimalRideM = c.D("minimalRideM") };
                TireModel.SetTires(car, Golden.Tires(c.P("tires")));
                if (c.Has("hubs")) car.Wheels = c.A("hubs").Select(h => new WheelSample { LocalHub = h.V() }).ToArray();
                errors.Exact(TireModel.NearestWheel(car, c.V("point"), c.D("radius")), c.I("value"), $"nearest[{k++}]");
            }
            errors.Assert();
        }
    }
}
