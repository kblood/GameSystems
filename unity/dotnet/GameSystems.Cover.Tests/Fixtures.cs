using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace GameSystems.Cover.Tests
{
    /// <summary>
    /// Small hand-built test worlds (COVER_PLAN §3.1 data/fixtures): a building corner, a party wall, a 30° OBB, a run of
    /// thin panels, a hollow shell, a crate row, an L-shaped inside corner, a pitched structure, a water edge, bins, and the
    /// slice's cars. There is no JS source of truth for cover, so expectations are hand-checked numbers.
    /// </summary>
    public static class Fx
    {
        public static readonly CoverConfig Cfg = new CoverConfig();

        /// <summary>An axis-aligned box standing on the floor (y0) with the given footprint centre and size.</summary>
        public static CoverSource Box(string id, double cx, double cz, double w, double d, double h, double y0 = 0, SourceKind kind = SourceKind.Building, CoverConfig cfg = null) =>
            CoverSources.FromBox(id, kind, cx, y0 + h / 2, cz, w, h, d, 1, 0, 0, true, cfg ?? Cfg);

        /// <summary>A box rotated by a yaw given as its local x axis (cos yaw, -sin yaw) from literal values.</summary>
        public static CoverSource Rotated(string id, double cx, double cz, double w, double d, double h, double ux, double uz) =>
            CoverSources.FromBox(id, SourceKind.Building, cx, h / 2, cz, w, h, d, ux, uz, 0, true, Cfg);

        public static CoverSource Prop(string id, string kind, double cx, double cz, double w, double d, double h, CoverConfig cfg = null) =>
            CoverSources.FromProp(id, kind, cx, 0, cz, w, d, h, 1, 0, cfg ?? Cfg);

        public static CoverTile Build(string tile, IEnumerable<CoverSource> own, IEnumerable<CoverSource> neighbours = null,
            IEnumerable<Obb2> interiors = null, IEnumerable<Obb2> blocked = null, CoverConfig cfg = null, Func<double, double, bool> onRoad = null)
        {
            var input = new CoverTileInput { TileId = tile, Own = own.ToList(), OnRoad = onRoad };
            if (neighbours != null) input.Neighbours = neighbours.ToList();
            if (interiors != null) input.Interiors = interiors.ToList();
            if (blocked != null) input.Blocked = blocked.ToList();
            return new CoverGenerator(cfg ?? Cfg).Build(input);
        }

        public static CoverStore Store(CoverTile tile, IEnumerable<CoverSource> sources, CoverConfig cfg = null)
        {
            var store = new CoverStore(cfg ?? Cfg);
            store.AddTile(tile, sources);
            return store;
        }

        public static string Sha1(string s)
        {
            using var sha = SHA1.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(b => b.ToString("x2")));
        }

        // ---- worlds --------------------------------------------------------------------------------------------------------

        /// <summary>A 10 × 10 × 8 m building at the origin: four high rails with convex corners.</summary>
        public static List<CoverSource> Corner() => new List<CoverSource> { Box("bld", 0, 0, 10, 10, 8) };

        /// <summary>Two 8 m buildings sharing a party wall at x = 0.</summary>
        public static List<CoverSource> PartyWall() => new List<CoverSource> { Box("a", -4, 0, 8, 10, 9), Box("b", 4, 0, 8, 10, 6) };

        /// <summary>Five 2 m × 0.25 m × 1.2 m panels along x with 0.2 m gaps (a low wall built from pieces).</summary>
        public static List<CoverSource> Panels() =>
            Enumerable.Range(0, 5).Select(i => Box($"p{i}", i * 2.2, 0, 2, 0.25, 1.2, kind: SourceKind.Wall)).ToList();

        /// <summary>A hollow 10 × 10 shell of 0.25 m walls, 4 m tall, with its footprint.</summary>
        public static (List<CoverSource> sources, Obb2 footprint) Shell()
        {
            var s = new List<CoverSource>
            {
                Box("w_n", 0, 4.875, 10, 0.25, 4), Box("w_s", 0, -4.875, 10, 0.25, 4),
                Box("w_e", 4.875, 0, 0.25, 9.5, 4), Box("w_w", -4.875, 0, 0.25, 9.5, 4),
            };
            return (s, new Obb2(0, 0, 1, 0, 5, 5));
        }

        /// <summary>A row of three crate stacks (1.2 × 1.0 × 1.1) 3 m apart.</summary>
        public static List<CoverSource> Crates() =>
            Enumerable.Range(0, 3).Select(i => Prop($"crate{i}", "crate_stack", i * 3.0, 0, 1.2, 1.0, 1.1)).ToList();

        /// <summary>An L of two 12 m walls, 2.5 m tall, meeting at the origin (an inside corner at +x +z).</summary>
        public static List<CoverSource> InsideCorner() => new List<CoverSource>
        {
            Box("lx", 6, -0.15, 12, 0.3, 2.5), Box("lz", -0.15, 6, 0.3, 12, 2.5),
        };

        /// <summary>A barrier (3.0 × 0.6 × 1.05) with open ground on both sides.</summary>
        public static List<CoverSource> Barrier() => new List<CoverSource> { Prop("barrier", "barrier", 0, 0, 3.0, 0.6, 1.05) };

        // ---- cars ----------------------------------------------------------------------------------------------------------

        public static VehicleDef Mote() => new VehicleDef { Id = "mote_hatch", DimensionsM = new[] { 2.007, 1.482, 4.051 }, ChassisSizeM = new[] { 1.72, 1.24, 4.0 }, ChassisOffsetM = new[] { 0, 0.84, 0.05 }, RadiusM = 0.315, WheelbaseM = 2.55, TrackM = 1.51 };
        public static VehicleDef Vireo() => new VehicleDef { Id = "vireo_coupe", DimensionsM = new[] { 2.064, 1.318, 4.621 }, ChassisSizeM = new[] { 1.876, 0.92, 4.501 }, ChassisOffsetM = new[] { 0, 0.7, 0.078 }, RadiusM = 0.33, WheelbaseM = 2.7, TrackM = 1.61 };
        public static VehicleDef Halden() => new VehicleDef { Id = "halden_suv", DimensionsM = new[] { 2.316, 1.731, 4.767 }, ChassisSizeM = new[] { 1.94, 1.24, 4.7 }, ChassisOffsetM = new[] { 0, 0.93, 0.0 }, RadiusM = 0.37, WheelbaseM = 2.85, TrackM = 1.64 };
        public static VehicleDef Tolvan() => new VehicleDef { Id = "tolvan_box", DimensionsM = new[] { 3.11, 3.4, 7.62 }, ChassisSizeM = new[] { 2.44, 2.95, 7.58 }, ChassisOffsetM = new[] { 0, 1.925, -0.31 }, RadiusM = 0.42, WheelbaseM = 4.2, TrackM = 1.94 };

        public static IEnumerable<VehicleDef> Cars() => new[] { Mote(), Vireo(), Halden(), Tolvan() };

        /// <summary>Whether a slot's floor position lies inside any source (inflated) that blocks standing.</summary>
        public static bool InsideAny(Slot s, IEnumerable<CoverSource> sources, double inflate, CoverConfig cfg = null)
        {
            cfg ??= Cfg;
            foreach (var src in sources)
            {
                if (src.Use == CoverUse.None || src.Y0 >= s.Y + cfg.heights.capsuleHeight || src.Y1 <= s.Y + cfg.heights.stepHeight) continue;
                if (CoverMath.Inside(s.X, s.Z, src.Box, inflate)) return true;
            }
            return false;
        }
    }
}
