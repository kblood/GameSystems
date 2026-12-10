using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    /// <summary>SLICE_PLAN CV row: two generations hash the same, load order does not matter, tiers keep slot ids.</summary>
    public class DeterminismTests
    {
        const double TileSize = 32;

        /// <summary>A 3 × 3 block of tiles; each tile has a building, a low wall and a crate, and a wall that crosses into the next tile.</summary>
        static Dictionary<string, List<CoverSource>> Grid()
        {
            var tiles = new Dictionary<string, List<CoverSource>>(StringComparer.Ordinal);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double ox = i * TileSize, oz = j * TileSize;
                    string id = $"{i}_{j}";
                    tiles[id] = new List<CoverSource>
                    {
                        Fx.Box($"{id}/b", ox + 10, oz + 10, 8 + i, 6 + j, 7),
                        Fx.Box($"{id}/w", ox + 24, oz + 20, 0.3, 9, 1.1, kind: SourceKind.Wall),
                        Fx.Prop($"{id}/c", "crate_stack", ox + 20, oz + 4, 1.2, 1.0, 1.1),
                        // Crosses the tile's +x edge into the neighbour.
                        Fx.Box($"{id}/x", ox + TileSize, oz + 28, 6, 0.3, 1.2, kind: SourceKind.Wall),
                    };
                }
            return tiles;
        }

        static CoverTile BuildTile(Dictionary<string, List<CoverSource>> grid, string id, int shuffle)
        {
            var own = grid[id].ToList();
            var nb = grid.Where(kv => kv.Key != id).SelectMany(kv => kv.Value).ToList();
            if (shuffle % 2 == 1) { own.Reverse(); nb.Reverse(); }
            if (shuffle % 3 == 2) { own = own.OrderBy(s => CoverMath.Hash(s.Id)).ToList(); nb = nb.OrderBy(s => CoverMath.Hash(s.Id)).ToList(); }
            return Fx.Build(id, own, nb);
        }

        static string WholeGrid(Dictionary<string, List<CoverSource>> grid, IEnumerable<string> order, int shuffle)
        {
            var built = new Dictionary<string, string>(StringComparer.Ordinal);
            var store = new CoverStore(Fx.Cfg);
            foreach (var id in order)
            {
                var t = BuildTile(grid, id, shuffle);
                built[id] = t.Canonical();
                store.AddTile(t, grid[id]);
            }
            // The store answers queries identically whatever the load order.
            var near = new List<Slot>();
            store.SlotsNear(48, 48, 40, near);
            return string.Concat(built.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value)) + "|" + string.Join(",", near.Select(s => s.Id));
        }

        [Test]
        public void TwoGenerationsHaveTheSameSha1()
        {
            var a = Fx.Build("t", Fx.Corner().Concat(Fx.Crates()).Concat(Fx.Panels().Select(p => { return p; })));
            var b = Fx.Build("t", Fx.Corner().Concat(Fx.Crates()).Concat(Fx.Panels()));
            Assert.That(Fx.Sha1(a.Canonical()), Is.EqualTo(Fx.Sha1(b.Canonical())));
            var g = Grid();
            Assert.That(Fx.Sha1(WholeGrid(g, g.Keys, 0)), Is.EqualTo(Fx.Sha1(WholeGrid(Grid(), Grid().Keys, 0))));
        }

        [Test]
        public void SixPermutedLoadOrdersGiveIdenticalBytes()
        {
            var g = Grid();
            var ids = g.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            var orders = new List<List<string>>
            {
                ids,
                ids.AsEnumerable().Reverse().ToList(),
                ids.OrderBy(k => CoverMath.Hash(k)).ToList(),
                ids.OrderBy(k => CoverMath.Hash(k + "x")).ToList(),
                ids.Skip(4).Concat(ids.Take(4)).ToList(),
                ids.Where((k, i) => i % 2 == 0).Concat(ids.Where((k, i) => i % 2 == 1)).ToList(),
            };
            Assert.That(orders.Select(o => string.Join(",", o)).Distinct().Count(), Is.EqualTo(6));
            string first = null;
            for (int o = 0; o < orders.Count; o++)
            {
                string bytes = WholeGrid(g, orders[o], o);
                if (first == null) first = bytes;
                else Assert.That(bytes, Is.EqualTo(first), $"order {o}");
            }
            StringAssert.Contains("rail 1_1:", first);
        }

        [Test]
        public void TierChangeKeepsEverySlotId()
        {
            var g = Grid();
            var tiles = g.Keys.Select(id => BuildTile(g, id, 0)).ToList();
            var all = tiles.SelectMany(t => t.Slots).ToList();
            Assert.That(all.Count, Is.GreaterThan(80));
            HashSet<string> prev = null;
            foreach (var tier in CoverConfig.TierOrder.Reverse())
            {
                var kept = new HashSet<string>(all.Where(s => s.Kept(Fx.Cfg.KeepFraction(tier))).Select(s => s.Id));
                if (prev != null) Assert.That(kept.IsSubsetOf(prev), Is.True, $"{tier} keeps a subset of the tier above");
                prev = kept;
            }
            Assert.That(prev.Count, Is.InRange((int)(all.Count * 0.2), (int)(all.Count * 0.55)), "MINIMAL keeps about 37.5 %");
            // Slot ids hash the source and arc position only: an unrelated source far away changes no id in this tile.
            var t0 = Fx.Build("t", Fx.Corner());
            var t1 = Fx.Build("t", Fx.Corner().Concat(new[] { Fx.Box("far", 300, 300, 5, 5, 5) }));
            Assert.That(t1.Slots.Where(s => s.SourceId == "bld").Select(s => s.Id), Is.EqualTo(t0.Slots.Select(s => s.Id)));
        }

        [Test]
        public void CanonicalIsCultureInvariant()
        {
            var t = Fx.Build("t", Fx.Corner());
            var old = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("da-DK");
                string da = t.Canonical();
                System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
                Assert.That(t.Canonical(), Is.EqualTo(da));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = old; }
        }

        [Test]
        public void DuplicateSourceIdsThrow()
        {
            Assert.Throws<ArgumentException>(() => Fx.Build("t", new[] { Fx.Box("a", 0, 0, 1, 1, 2), Fx.Box("a", 5, 0, 1, 1, 2) }));
        }

        [Test]
        public void DebugSvgRenders()
        {
            var src = Fx.Corner().Concat(Fx.Crates().Select(c => c)).ToList();
            var t = Fx.Build("t", src);
            string svg = CoverDebugSvg.Render(src, t.Rails, t.Slots, -10, -10, 12, 10, 20, "corner");
            StringAssert.StartsWith("<svg", svg.TrimStart());
            StringAssert.Contains("</svg>", svg);
        }
    }
}
