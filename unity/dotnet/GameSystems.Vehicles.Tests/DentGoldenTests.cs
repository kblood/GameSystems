using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class DentGoldenTests
    {
        private const double Tolerance = 1e-6;

        private static JsonElement Dents => Golden.Load("dents.json");

        private static CrumpleCurve Curve(JsonElement overrides)
        {
            CrumpleCurve curve = CrumpleCurve.Default();
            if (!overrides.IsNull()) Golden.Fill(curve, overrides);
            return curve.Validate();
        }

        [Test]
        public void CurveAndTierDefaultsMatchJs()
        {
            Assert.That(Golden.Differences(CrumpleCurve.Default(), Dents.P("curve")), Is.Empty);
            foreach (JsonProperty tier in Dents.P("tiers").EnumerateObject())
            {
                CrumpleTier t = CrumpleTier.ForQuality(tier.Name);
                Assert.That(t.Vertices, Is.EqualTo(tier.Value.I("vertices")), tier.Name);
                Assert.That(t.Wrinkle, Is.EqualTo(tier.Value.D("wrinkle")), tier.Name);
                Assert.That(t.Buckle, Is.EqualTo(tier.Value.D("buckle")), tier.Name);
                Assert.That(t.Normals, Is.EqualTo(tier.Value.B("normals")), tier.Name);
            }
        }

        [Test]
        public void CrushEnergyDepthAndRadius()
        {
            var errors = new ErrorTracker("dents.energy", Tolerance);
            CrumpleCurve[] curves = Dents.A("curves").Select(Curve).ToArray();
            int k = 0;
            foreach (JsonElement c in Dents.A("energy"))
            {
                string at = $"energy[{k++}]";
                CrumpleCurve curve = curves[c.I("curve")];
                double deltaV = c.D("deltaV");
                Vec3? normal = c.NV("normal");
                errors.Check(CrumpleMath.Energy(deltaV, curve), c.D("energy"), at + ".energy");
                errors.Check(CrumpleMath.Softness(normal, curve), c.D("softness"), at + ".softness");
                double depth = CrumpleMath.Depth(deltaV, curve, normal);
                errors.Check(depth, c.D("depth"), at + ".depth");
                errors.Check(CrumpleMath.DamageDepth(c.D("damage"), curve), c.D("damageDepth"), at + ".damageDepth");
                errors.Check(CrumpleMath.Radius(depth, curve), c.D("radius"), at + ".radius");
            }
            errors.Assert();
        }

        [Test]
        public void DentShapes()
        {
            var errors = new ErrorTracker("dents.shapes", Tolerance);
            int k = 0;
            foreach (JsonElement c in Dents.A("shapes"))
            {
                string at = $"shapes[{k++}]";
                Vec3 n = c.V("n"), l = c.V("l");
                errors.Check(CrumpleMath.Falloff(c.D("t")), c.D("falloff"), at + ".falloff");
                errors.Check(CrumpleMath.Footprint(l.X, l.Y, l.Z, n, c.D("wide")), c.D("footprint"), at + ".footprint");
                errors.Check(CrumpleMath.Wrinkle(l.X, l.Y, l.Z), c.D("wrinkle"), at + ".wrinkle");
                errors.Check(CrumpleMath.Buckle(l.X, l.Y, l.Z), c.D("buckle"), at + ".buckle");
            }
            errors.Assert();
        }

        [Test]
        public void ImpactDamage()
        {
            var errors = new ErrorTracker("dents.impact", Tolerance);
            JsonElement[] variants = Dents.A("variants").ToArray();
            int k = 0;
            foreach (JsonElement c in Dents.A("impact"))
            {
                string at = $"impact[{k++}]";
                var tuning = new DynamicsTuning();
                Golden.Fill(tuning, variants[c.I("variant")]);
                errors.Check(VehicleDamage.CrushExcess(c.D("deltaV"), tuning.CrushThresholdMps, tuning.CrushKneeMps), c.D("excess"), at + ".excess");
                errors.Check(VehicleDamage.ImpactAmount(c.D("deltaV"), tuning), c.D("amount"), at + ".amount");
            }
            errors.Assert();
        }

        [Test]
        public void DamageZones()
        {
            var errors = new ErrorTracker("dents.zones", 0);
            int k = 0;
            foreach (JsonElement c in Dents.A("zones"))
                errors.Exact(VehicleDamage.ZoneName(VehicleDamage.Zone(c.V("localPoint"), c.V("size"), c.NV("localNormal"))), c.S("zone"), $"zones[{k++}]");
            errors.Assert();
        }

        [Test]
        public void DamageAccumulation()
        {
            var errors = new ErrorTracker("dents.accumulate", Tolerance);
            int k = 0;
            foreach (JsonElement list in Dents.A("accumulate"))
            {
                var state = new DamageState();
                EngineStage previous = EngineStage.Clean;
                int n = 0;
                foreach (JsonElement op in list.A())
                {
                    string at = $"accumulate[{k}][{n}]";
                    DamageZone zone = VehicleDamage.Accumulate(state, op.D("amount"), op.V("localPoint"), op.NV("localNormal"), op.V("size"),
                        op.B("destroy"));
                    errors.Exact(VehicleDamage.ZoneName(zone), op.S("zone"), at + ".zone");
                    JsonElement after = op.P("after");
                    errors.Check(state.Health, after.D("health"), at + ".health");
                    errors.Check(state.Engine, after.D("engine"), at + ".engine");
                    foreach (DamageZone z in new[] { DamageZone.Front, DamageZone.Rear, DamageZone.Left, DamageZone.Right })
                        errors.Check(state.Zones[(int)z], after.P("zones").D(VehicleDamage.ZoneName(z)), $"{at}.zones.{VehicleDamage.ZoneName(z)}");
                    previous = VehicleDamage.Stage(state.Engine, state.Health == 0, previous);
                    errors.Exact(VehicleDamage.StageName(previous), op.S("stage"), at + ".stage");
                    errors.Check(VehicleDamage.EnginePowerScale(state), op.D("power"), at + ".power");
                    errors.Check(VehicleDamage.EngineMisfire(state.Engine, n * 7, $"car-{k}"), op.D("misfire"), at + ".misfire");
                    n++;
                }
                k++;
            }
            errors.Assert();
        }

        private static DentMeshKind Kind(string name) => name switch
        {
            "body" => DentMeshKind.Body, "lining" => DentMeshKind.Lining, "glass" => DentMeshKind.Glass, "lamp" => DentMeshKind.Lamp,
            _ => throw new ArgumentException(name),
        };

        /// <summary>
        /// Whole crumple hits on a synthetic car (a segmented body box, a lining, a pane, a lamp, a dense badge) per quality tier: every
        /// vertex position after each hit (Float32 like three.js), rigid offsets, planned depth/radius/vertex counts, breaks, crushAt.
        /// </summary>
        [Test]
        public void CrumpleHits()
        {
            var errors = new ErrorTracker("dents.crumple", Tolerance);
            foreach (JsonElement c in Dents.A("hits"))
            {
                string quality = c.S("quality");
                var meshes = c.A("meshes").Select(m => new DentMesh(m.S("name"), Kind(m.S("kind")), m.P("positions").Floats(),
                    m.P("normals").Floats(), m.P("index").Ints())).ToList();
                // the meshes that carry crash marks (vehicle-materials' painted meshes: the generator gives the body kinds the attribute)
                JsonElement[] firstMarks = c.A("results").First().A("marks").ToArray();
                for (int m = 0; m < meshes.Count; m++) if (!firstMarks[m].IsNull()) meshes[m].CarryMarks();
                var broken = new List<(DentMesh mesh, Vec3? point, double depth)>();
                var crumple = new Crumple(meshes, CrumpleTier.ForQuality(quality), Curve(c.P("curve")), (m, p, d) => broken.Add((m, p, d)));
                errors.Check(crumple.Size, c.V("size"), quality + ".size");
                float[][] expected = meshes.Select(m => (float[])m.RestPositions.Clone()).ToArray();
                int h = 0;
                foreach (JsonElement result in c.A("results"))
                {
                    string at = $"{quality}.hits[{h++}]";
                    JsonElement e = result.P("hit");
                    var hit = new DentHit
                    {
                        LocalPoint = e.V("localPoint"), LocalNormal = e.NV("localNormal"),
                        DeltaV = e.Has("deltaV") ? e.D("deltaV") : (double?)null, Damage = e.Has("damage") ? e.D("damage") : (double?)null,
                        Crash = e.Has("crash") ? e.I("crash") : (int?)null, Zone = e.Has("zone") ? e.S("zone") : null,
                    };
                    int before = broken.Count;
                    DentResult? value = crumple.Hit(hit);
                    JsonElement v = result.P("value");
                    errors.Exact(value.HasValue, !v.IsNull(), at + ".dents");
                    if (value.HasValue && !v.IsNull())
                    {
                        errors.Check(value.Value.Depth, v.D("depth"), at + ".depth");
                        errors.Check(value.Value.Radius, v.D("radius"), at + ".radius");
                        errors.Exact(value.Value.Vertices, v.I("vertices"), at + ".vertices");
                        errors.Exact(value.Value.Meshes, v.I("meshes"), at + ".meshes");
                    }
                    JsonElement[] breaks = result.A("broken").ToArray();
                    errors.Exact(broken.Count - before, breaks.Length, at + ".broken.length");
                    for (int b = 0; b < Math.Min(breaks.Length, broken.Count - before); b++)
                    {
                        var (mesh, point, depth) = broken[before + b];
                        errors.Exact(mesh.Name, breaks[b].S("name"), $"{at}.broken[{b}].name");
                        errors.Exact(point.HasValue, breaks[b].Has("point"), $"{at}.broken[{b}].hasPoint");
                        if (point.HasValue && breaks[b].Has("point")) errors.Check(point.Value, breaks[b].V("point"), $"{at}.broken[{b}].point");
                        errors.Check(depth, breaks[b].D("depth"), $"{at}.broken[{b}].depth");
                    }
                    JsonElement[] dents = result.A("dents").ToArray();
                    errors.Exact(crumple.Dents.Count, dents.Length, at + ".dents.length");
                    for (int d = 0; d < Math.Min(dents.Length, crumple.Dents.Count); d++)
                    {
                        Dent dent = crumple.Dents[d];
                        errors.Check(dent.Point, dents[d].V("point"), $"{at}.dents[{d}].point");
                        errors.Check(dent.Normal, dents[d].V("normal"), $"{at}.dents[{d}].normal");
                        errors.Check(dent.Depth, dents[d].D("depth"), $"{at}.dents[{d}].depth");
                        errors.Check(dent.Radius, dents[d].D("radius"), $"{at}.dents[{d}].radius");
                    }
                    int mIndex = 0;
                    foreach (JsonElement moved in result.A("moved"))
                    {
                        double[] list = moved.Doubles();
                        for (int q = 0; q < list.Length; q += 4)
                        {
                            int vertex = (int)list[q];
                            for (int axis = 0; axis < 3; axis++) expected[mIndex][3 * vertex + axis] = (float)list[q + 1 + axis];
                        }
                        float[] actual = meshes[mIndex].Positions;
                        for (int i = 0; i < actual.Length; i++) errors.Check(actual[i], expected[mIndex][i], $"{at}.{meshes[mIndex].Name}[{i / 3}]");
                        mIndex++;
                    }
                    int markIndex = 0;
                    foreach (JsonElement marks in result.A("marks"))
                    {
                        DentMesh mesh = meshes[markIndex++];
                        errors.Exact(mesh.Marks != null, !marks.IsNull(), $"{at}.{mesh.Name}.marks");
                        if (mesh.Marks == null || marks.IsNull()) continue;
                        var want = new byte[mesh.Marks.Length];
                        double[] list = marks.Doubles();
                        for (int q = 0; q < list.Length; q += 3) { want[2 * (int)list[q]] = (byte)list[q + 1]; want[2 * (int)list[q] + 1] = (byte)list[q + 2]; }
                        for (int i = 0; i < want.Length; i++) errors.Exact(mesh.Marks[i], want[i], $"{at}.{mesh.Name}.marks[{i / 2}].{(i % 2 == 0 ? "x" : "y")}");
                    }
                    int o = 0;
                    foreach (JsonElement offset in result.A("offsets")) { errors.Check(meshes[o].Offset, offset.V(), $"{at}.{meshes[o].Name}.offset"); o++; }
                    foreach (JsonElement crush in result.A("crushAt"))
                        errors.Check(crumple.CrushAt(crush.V("point")), crush.D("value"), $"{at}.crushAt{crush.V("point")}");
                }
            }
            errors.Assert();
        }
    }
}
