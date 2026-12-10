using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>
    /// The SLICE_PLAN CV row over the real city export (opencity.city-export.v1): every tile's cover, the invariants
    /// (no slot inside a solid box, no rail from a pitched box, stable hashes) and the timing budgets. The export is not in
    /// this repo; set COVER_CITY_EXPORT to its folder (the one holding layout.json and tiles/). Skipped when absent.
    /// </summary>
    [Category("Bench")]
    public class CityBenchTests
    {
        static string ExportDir()
        {
            string env = Environment.GetEnvironmentVariable("COVER_CITY_EXPORT");
            if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "layout.json"))) return env;
            return null;
        }

        sealed class TileData
        {
            public string Id;
            public double MinX, MinZ, MaxX, MaxZ;
            public List<CoverSource> Sources = new List<CoverSource>();
            public List<Obb2> Interiors = new List<Obb2>();
            public int SolidBoxes;
        }

        // Prop sizes (w, d, h) for the export's prop kinds; the export carries only kind and position.
        static readonly Dictionary<string, double[]> PropDims = new Dictionary<string, double[]>
        {
            ["lamp"] = new[] { 0.3, 0.3, 4.5 }, ["bin"] = new[] { 0.6, 0.6, 1.0 }, ["bench"] = new[] { 1.8, 0.6, 0.85 }, ["hydrant"] = new[] { 0.3, 0.3, 0.8 },
        };

        static Dictionary<string, TileData> cache;

        static Dictionary<string, TileData> Load(string dir)
        {
            if (cache != null) return cache;
            var tiles = new Dictionary<string, TileData>(StringComparer.Ordinal);
            foreach (var jf in Directory.GetFiles(Path.Combine(dir, "tiles"), "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                var j = (IDictionary<string, object>)CoverJson.Parse(File.ReadAllText(jf));
                var t = new TileData { Id = (string)j["key"] };
                var b = (IDictionary<string, object>)j["bounds"];
                t.MinX = (double)b["minX"]; t.MinZ = (double)b["minZ"]; t.MaxX = (double)b["maxX"]; t.MaxZ = (double)b["maxZ"];
                var bin = File.ReadAllBytes(Path.ChangeExtension(jf, ".bin"));
                var boxes = (IDictionary<string, object>)((IDictionary<string, object>)((IDictionary<string, object>)j["binary"])["sections"])["boxes"];
                int off = (int)(double)boxes["offset"], count = (int)(double)boxes["count"], stride = (int)(double)boxes["stride"];
                for (int i = 0; i < count; i++)
                {
                    double F(int k) => BitConverter.ToDouble(bin, off + i * stride + k * 8);
                    double x = F(0), y = F(1), z = F(2), w = F(3), h = F(4), d = F(5), yaw = F(6), pitch = F(7), flags = F(9), facade = F(10);
                    bool solid = ((int)flags & 1) != 0;
                    if (!solid) continue; // decorative boxes have no collider: no cover, no obstacle
                    t.SolidBoxes++;
                    var kind = facade >= 0 ? SourceKind.Building : SourceKind.Structure;
                    t.Sources.Add(CoverSources.FromBox($"{t.Id}/b{i}", kind, x, y, z, w, h, d, Math.Cos(yaw), -Math.Sin(yaw), pitch, true, Fx.Cfg));
                }
                foreach (IDictionary<string, object> p in (List<object>)j["props"])
                {
                    string kind = (string)p["kind"];
                    var dims = PropDims.TryGetValue(kind, out var dd) ? dd : new[] { 0.5, 0.5, 1.0 };
                    double yaw = (double)p["yaw"];
                    t.Sources.Add(CoverSources.FromProp($"{t.Id}/{p["id"]}", kind, (double)p["x"], (double)p["y"], (double)p["z"], dims[0], dims[1], dims[2], Math.Cos(yaw), -Math.Sin(yaw), Fx.Cfg));
                }
                tiles[t.Id] = t;
            }
            cache = tiles;
            return tiles;
        }

        static CoverTileInput Input(Dictionary<string, TileData> tiles, TileData t)
        {
            var input = new CoverTileInput { TileId = t.Id, Own = t.Sources, Interiors = t.Interiors };
            const double pad = 6;
            foreach (var n in tiles.Values)
            {
                if (n == t || n.MaxX < t.MinX - pad || n.MinX > t.MaxX + pad || n.MaxZ < t.MinZ - pad || n.MinZ > t.MaxZ + pad) continue;
                foreach (var s in n.Sources)
                {
                    double cx = s.Box.Cx, cz = s.Box.Cz, ex = s.Box.ExtentX, ez = s.Box.ExtentZ;
                    if (cx + ex < t.MinX - pad || cx - ex > t.MaxX + pad || cz + ez < t.MinZ - pad || cz - ez > t.MaxZ + pad) continue;
                    input.Neighbours.Add(s);
                }
            }
            return input;
        }

        [Test]
        public void AllRealTiles()
        {
            string dir = ExportDir();
            if (dir == null) Assert.Ignore("COVER_CITY_EXPORT is not set to a city export folder");
            var tiles = Load(dir);
            var gen = new CoverGenerator(Fx.Cfg);
            var store = new CoverStore(Fx.Cfg);
            var railsPerTile = new List<int>();
            var ms = new List<(double ms, string id, int boxes)>();
            int insideBad = 0, pitchedRails = 0, slotsTotal = 0, railsTotal = 0, conceal = 0, low = 0, high = 0;
            long bytes = 0;
            var built = new Dictionary<string, CoverTile>(StringComparer.Ordinal);
            var bySource = tiles.Values.SelectMany(t => t.Sources).ToDictionary(s => s.Id, StringComparer.Ordinal);
            // Warm the JIT up to its optimised tier first (two dense tiles, several builds, a pause for the background compiler),
            // so short per-tile timings do not measure tier-0 code.
            foreach (var w in tiles.Values.OrderByDescending(x => x.SolidBoxes).Take(2))
            {
                var wi = Input(tiles, w);
                for (int k = 0; k < 8; k++) gen.Build(wi);
            }
            System.Threading.Thread.Sleep(300);
            foreach (var t in tiles.Values)
            {
                var input = Input(tiles, t);
                gen.Build(input); // warm up
                CoverTile tile = null;
                double best = double.MaxValue;
                for (int run = 0; run < 3; run++) // best of 3: the bench machine is shared and noisy
                {
                    var sw = Stopwatch.StartNew();
                    tile = gen.Build(input);
                    sw.Stop();
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                }
                ms.Add((best, t.Id, t.SolidBoxes));
                built[t.Id] = tile;
                store.AddTile(tile, t.Sources);
                railsPerTile.Add(tile.Rails.Count);
                railsTotal += tile.Rails.Count;
                slotsTotal += tile.Slots.Count;
                bytes += tile.Stats.Bytes;
                foreach (var r in tile.Rails)
                {
                    if (r.Cls == RailClass.Conceal) conceal++; else if (r.Cls == RailClass.Low) low++; else high++;
                    foreach (var id in r.SourceIds) if (bySource.TryGetValue(id, out var src) && Math.Abs(src.Pitch) > Fx.Cfg.heights.maxPitch) pitchedRails++;
                }
                var near = new List<CoverSource>();
                foreach (var s in tile.Slots)
                {
                    near.Clear();
                    store.SourcesNear(s.X, s.Z, 4, near);
                    foreach (var n in input.Neighbours) if (CoverMath.Len(n.Box.Cx - s.X, n.Box.Cz - s.Z) < 4 + n.Box.ExtentX + n.Box.ExtentZ) near.Add(n);
                    if (Fx.InsideAny(s, near, Fx.Cfg.heights.capsuleRadius - 0.01)) insideBad++;
                }
            }
            railsPerTile.Sort();
            var times = ms.Select(m => m.ms).OrderBy(v => v).ToList();
            var busiest = ms.OrderByDescending(m => m.boxes).First();
            TestContext.Progress.WriteLine($"cover bench: {tiles.Count} tiles, {tiles.Values.Sum(t => t.SolidBoxes)} solid boxes, rails {railsTotal} (conceal {conceal}, low {low}, high {high}), slots {slotsTotal}, ~{bytes / 1024} KiB");
            TestContext.Progress.WriteLine($"cover bench: median rails per tile {railsPerTile[railsPerTile.Count / 2]}, max {railsPerTile.Last()}");
            TestContext.Progress.WriteLine($"cover bench: build median {times[times.Count / 2]:0.00} ms, max {times.Last():0.00} ms ({ms.OrderBy(m => m.ms).Last().id}, {ms.OrderBy(m => m.ms).Last().boxes} solid boxes), busiest tile {busiest.id} ({busiest.boxes} solid boxes) {busiest.ms:0.00} ms, {built[busiest.id].Rails.Count} rails, {built[busiest.id].Slots.Count} slots, ~{built[busiest.id].Stats.Bytes / 1024} KiB");
            TestContext.Progress.WriteLine($"cover bench: slots inside solid boxes {insideBad}, rails from pitched boxes {pitchedRails}");
            TestContext.Progress.WriteLine($"cover bench: city sha1 {Fx.Sha1(string.Concat(built.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => built[k].Canonical())))}");
            Assert.That(insideBad, Is.EqualTo(0));
            Assert.That(pitchedRails, Is.EqualTo(0));
            Assert.That(railsTotal, Is.GreaterThan(0));
            if (busiest.ms > 40) Assert.Warn($"busiest tile {busiest.ms:0.0} ms is over the 40 ms budget");
            if (times[times.Count / 2] > 10) Assert.Warn($"median tile {times[times.Count / 2]:0.0} ms is over the 10 ms budget");

            // Same bytes on a second build.
            var any = tiles.Values.First(t => built[t.Id].Slots.Count > 0);
            Assert.That(Fx.Sha1(gen.Build(Input(tiles, any)).Canonical()), Is.EqualTo(Fx.Sha1(built[any.Id].Canonical())));

            // protects (exact path, threat within 8 m) and a K = 8 query with stub rays.
            var slots = built.Values.SelectMany(t => t.Slots).Where(s => s.Cls != RailClass.Conceal).Take(2000).ToList();
            Assume.That(slots.Count, Is.GreaterThan(100));
            int calls = 0, exact = 0;
            double bestUs = double.MaxValue;
            for (int warm = 0; warm < 4; warm++) // pass 0 warms up; best of the other three (shared, noisy machine)
            {
                var sw = Stopwatch.StartNew();
                calls = 0; exact = 0;
                foreach (var s in slots)
                    for (int k = 0; k < 16; k += 3)
                    {
                        double tx = s.X + CoverMath.Dirs48[3 * k, 0] * 6, tz = s.Z + CoverMath.Dirs48[3 * k, 1] * 6;
                        CoverMasks.Protects(s, tx, s.Y + 1.6, tz, null, store, Fx.Cfg, out bool ran);
                        calls++; if (ran) exact++;
                    }
                sw.Stop();
                if (warm > 0) bestUs = Math.Min(bestUs, sw.Elapsed.TotalMilliseconds * 1000 / calls);
            }
            TestContext.Progress.WriteLine($"cover bench: protects {bestUs:0.000} us per call ({calls} calls, {exact} exact)");
            if (bestUs > 2) Assert.Warn($"protects {bestUs:0.00} us is over the 2 us budget");
            var prof = new CoverProfiles().Resolve("police", 3);
            var tier = Fx.Cfg.Tier("MEDIUM");
            var rays = new StubRays();
            int queries = 0, found = 0;
            double bestMs = double.MaxValue;
            for (int warm = 0; warm < 4; warm++)
            {
                var sw = Stopwatch.StartNew();
                queries = 0; found = 0;
                foreach (var s in slots.Where((s, i) => i % 4 == 0))
                {
                    // An agent 3 m out from a slot, a threat 15 m beyond the wall.
                    var q = new CoverRequest { Agent = "a" + queries, X = s.X + s.Nx * 3, Y = s.Y, Z = s.Z + s.Nz * 3, Threat = new V3(s.X - s.Nx * 15, s.Y + 1.6, s.Z - s.Nz * 15) };
                    var r = CoverQuery.Query(store, q, prof, tier, new RayBudget(1000), rays);
                    queries++; if (r.Reason == "ok") found++;
                }
                sw.Stop();
                if (warm > 0) bestMs = Math.Min(bestMs, sw.Elapsed.TotalMilliseconds / queries);
            }
            TestContext.Progress.WriteLine($"cover bench: K=8 query {bestMs:0.0000} ms each ({queries} queries, {found} found)");
            if (bestMs > 0.1) Assert.Warn($"K=8 query {bestMs:0.000} ms is over the 0.1 ms budget");
        }

        [Test, Explicit]
        public void ProfileBusiestTile()
        {
            string dir = ExportDir();
            if (dir == null) Assert.Ignore("COVER_CITY_EXPORT is not set");
            var tiles = Load(dir);
            string pick = Environment.GetEnvironmentVariable("COVER_PROFILE_TILE");
            var t = pick != null && tiles.TryGetValue(pick, out var picked) ? picked : tiles.Values.OrderByDescending(x => x.SolidBoxes).First();
            var input = Input(tiles, t);
            var occ = new Dictionary<long, int>();
            foreach (var s in t.Sources.Concat(input.Neighbours)) { long k = ((long)Math.Floor(s.Box.Cx / 8) << 32) ^ (uint)(int)Math.Floor(s.Box.Cz / 8); occ[k] = occ.TryGetValue(k, out var c) ? c + 1 : 1; }
            TestContext.Progress.WriteLine($"diag {t.Id}: own {t.Sources.Count}, neighbours {input.Neighbours.Count}, max per 8 m cell {occ.Values.Max()}, cells over 100: {occ.Values.Count(v => v > 100)}, big (>40 m) {t.Sources.Count(s => s.Box.ExtentX > 20 || s.Box.ExtentZ > 20)}, tile {t.MaxX - t.MinX:0}x{t.MaxZ - t.MinZ:0}");
            foreach (var (name, mr) in new[] { ("full", 3.0), ("no masks", 0.0) })
            {
                var cfg = new CoverConfig();
                cfg.generation.maskRadius = mr;
                var gen = new CoverGenerator(cfg);
                for (int k = 0; k < 8; k++) gen.Build(input);
                System.Threading.Thread.Sleep(300);
                double best = double.MaxValue;
                CoverTile tile = null;
                for (int k = 0; k < 5; k++)
                {
                    var sw = Stopwatch.StartNew();
                    tile = gen.Build(input);
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                }
                TestContext.Progress.WriteLine($"profile {t.Id} {name}: {best:0.0} ms (best of 5), rails {tile.Rails.Count}, slots {tile.Slots.Count}, faces {tile.Stats.Faces}, pieces {tile.Stats.Pieces}");
            }
        }

        sealed class StubRays : ICoverRays
        {
            public bool Blocked(double ax, double ay, double az, double bx, double by, double bz) => true;
        }
    }
}
