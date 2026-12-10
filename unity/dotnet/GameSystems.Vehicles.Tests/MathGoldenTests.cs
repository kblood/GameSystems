using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class MathGoldenTests
    {
        [Test]
        public void HypotMatchesV8BitForBit()
        {
            var errors = new ErrorTracker("math.hypot", 0);
            int k = 0;
            foreach (JsonElement c in Golden.Load("math.json").A("hypot"))
            {
                double[] args = c.P("args").Doubles();
                double value = args.Length == 2 ? JsMath.Hypot(args[0], args[1]) : JsMath.Hypot(args[0], args[1], args[2]);
                errors.Exact(value, c.D("value"), $"hypot[{k++}]");
            }
            errors.Assert();
        }

        [Test]
        public void QuaternionHelpersMatchMathJs()
        {
            var errors = new ErrorTracker("math.quaternions", 1e-15);
            int k = 0;
            foreach (JsonElement c in Golden.Load("math.json").A("quats"))
            {
                Quat a = c.P("a").Q(), b = c.P("b").Q();
                Vec3 v = c.V("v"), w = c.V("w");
                double angle = c.D("angle");
                string at = $"quats[{k++}]";
                errors.Check(a.Rotate(v), c.V("rotate"), at + ".rotate");
                errors.Check(Quat.Multiply(a, b), c.P("multiply").Q(), at + ".multiply");
                errors.Check(Quat.Spin(w, VehicleDynamics.Step), c.P("spin").Q(), at + ".spin");
                errors.Check(a.Heading(), c.D("heading"), at + ".heading");
                errors.Check(Quat.Yaw(angle), c.P("yaw").Q(), at + ".yaw");
                errors.Check(Vec3.Horizontal(angle), c.V("horizontal"), at + ".horizontal");
                errors.Check(v.Unit(), c.V("unit"), at + ".unit");
                errors.Check(Vec3.Cross(v, w), c.V("cross"), at + ".cross");
            }
            errors.Assert();
        }
    }
}
