using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>dent-queue.js createDentBacklog, case by case.</summary>
    public class DentBacklogTests
    {
        static DentHit Crush(int? crash, double x, double y, double z, double? deltaV, double? damage = null) => new DentHit
        {
            LocalPoint = new Vec3(x, y, z), LocalNormal = new Vec3(0, 0, 1), Crash = crash, DeltaV = deltaV, Damage = damage,
        };

        [Test]
        public void ReportsOfOneCrashAtOneSpotMergeKeepingTheLatestPointAndTheLargestSeverity()
        {
            var b = new DentBacklog();
            b.Push(Crush(1, 0.1, 0.6, 2.2, 3));
            b.Push(Crush(1, 0.2, 0.6, 2.1, 7, 0.02));
            b.Push(Crush(1, 0.15, 0.6, 2.2, 5));
            Assert.That(b.Count, Is.EqualTo(1));
            Assert.That(b.TryShift(out DentHit hit), Is.True);
            Assert.That(hit.LocalPoint.X, Is.EqualTo(0.15));
            Assert.That(hit.DeltaV, Is.EqualTo(7));
            Assert.That(hit.Damage, Is.EqualTo(0.02));
            Assert.That(b.TryShift(out _), Is.False);
        }

        [Test]
        public void OtherSpotsOtherCrashesAndCrashlessReportsStayApartInFirstReportedOrder()
        {
            var b = new DentBacklog();
            b.Push(Crush(1, 0, 0.6, 2.2, 3));
            b.Push(Crush(1, 0.9, 0.6, 2.2, 3));   // another 0.5 m cell
            b.Push(Crush(2, 0, 0.6, 2.2, 3));     // another crash
            b.Push(Crush(null, 0, 0.6, 2.2, 3));  // no crash id: never merges
            b.Push(Crush(null, 0, 0.6, 2.2, 3));
            b.Push(Crush(1, 0.05, 0.6, 2.2, 9));  // merges into the first, which keeps its place
            Assert.That(b.Count, Is.EqualTo(5));
            b.TryShift(out DentHit first);
            Assert.That(first.DeltaV, Is.EqualTo(9));
            b.TryShift(out DentHit second);
            Assert.That(second.LocalPoint.X, Is.EqualTo(0.9));
            b.TryShift(out DentHit third);
            Assert.That(third.Crash, Is.EqualTo(2));
        }

        [Test]
        public void ReportsThatCrushNothingAreDropped()
        {
            var b = new DentBacklog();
            b.Push(Crush(1, 0, 0.6, 2.2, 0));
            b.Push(Crush(1, 0, 0.6, 2.2, null, 0));
            b.Push(Crush(1, 0, 0.6, 2.2, double.NaN, 0));
            Assert.That(b.Count, Is.Zero);
            b.Push(Crush(1, 0, 0.6, 2.2, double.NaN, 0.1)); // no finite delta-v: the damage decides
            Assert.That(b.Count, Is.EqualTo(1));
            b.Clear();
            Assert.That(b.Count, Is.Zero);
        }

        [Test]
        public void EveryWriteBumpsTheMeshVersion()
        {
            // the golden synthetic car (DentGoldenTests.CrumpleHits): every hit that moves vertices bumps the struck meshes' versions
            System.Text.Json.JsonElement c = System.Linq.Enumerable.First(Golden.Load("dents.json").A("hits"));
            var meshes = new System.Collections.Generic.List<DentMesh>();
            foreach (var m in c.A("meshes"))
                meshes.Add(new DentMesh(m.S("name"), DentMeshKind.Body, m.P("positions").Floats(), m.P("normals").Floats(), m.P("index").Ints()));
            var crumple = new Crumple(meshes);
            int Sum() { int s = 0; foreach (DentMesh m in meshes) s += m.Version; return s; }
            int before = Sum();
            DentResult? r = crumple.Hit(Crush(1, 0, 0.6, 2.2, 12));
            Assert.That(r.HasValue && r.Value.Vertices > 0, Is.True);
            Assert.That(Sum(), Is.GreaterThan(before));
            int dented = Sum();
            crumple.Reset();
            Assert.That(Sum(), Is.GreaterThan(dented));
        }
    }
}
