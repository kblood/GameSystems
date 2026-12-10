using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    public enum SourceKind { Building, Structure, ShopSolid, HighwayBarrier, Wall, Prop, Vehicle }

    /// <summary>How a source takes part in cover: Auto (cover from its height), Conceal (blocks sight, never bullets), Blocker (clips rails and stops bullets, never cover), None (ignored).</summary>
    public enum CoverUse { Auto, Conceal, Blocker, None }

    /// <summary>Why a source was kept or dropped as a cover face (COVER_PLAN §5.2 step 1).</summary>
    public enum SourceFilter { Kept, Pitched, Raised, Short, Pole, NotCover }

    /// <summary>
    /// One normalised source (COVER_PLAN §3.1 sources.js): an extruded oriented box in the JS world frame. A thin panel, a
    /// building box, a prop or one panel of a car's shape. Ids must be unique and stable; generation sorts by id.
    /// </summary>
    public sealed class CoverSource
    {
        public string Id;
        public SourceKind Kind;
        /// <summary>The prop kind ("crate_stack", ...) for props, the car template id for vehicle panels, otherwise null.</summary>
        public string Detail;
        public CoverUse Use = CoverUse.Auto;
        public Obb2 Box;
        public double Y0, Y1, Pitch;
        public bool BlocksBullets = true;
        public bool Dynamic;
        /// <summary>The car, prop or unit that owns a dynamic source (a car id for vehicle panels).</summary>
        public string Owner;

        public bool BlocksSight => Use != CoverUse.None;
        public bool StopsBullets => BlocksBullets && (Use == CoverUse.Auto || Use == CoverUse.Blocker);
        public double Height => Y1 - Y0;

        double bound = -1;
        /// <summary>The radius of the footprint's bounding circle (cached; used to cull rays cheaply).</summary>
        public double BoundR => bound >= 0 ? bound : (bound = CoverMath.Len(Box.Hu, Box.Hv));

        public override string ToString() => $"{Id} {Kind} {Use} c=({Box.Cx:0.###},{Box.Cz:0.###}) h=({Box.Hu:0.###},{Box.Hv:0.###}) y=[{Y0:0.###},{Y1:0.###}]";
    }

    /// <summary>Builds and filters sources (COVER_PLAN §5.2 step 1). Box yaw is passed as the local x axis (ux, uz) = (cos yaw, -sin yaw), computed at the engine boundary.</summary>
    public static class CoverSources
    {
        /// <summary>
        /// A city box: centre (x, y, z), size (width along the local x axis, height, depth along the local z axis), the local
        /// x axis (ux, uz) in world xz, and pitch in radians. Non-solid boxes get Use None.
        /// </summary>
        public static CoverSource FromBox(string id, SourceKind kind, double x, double y, double z, double width, double height, double depth,
            double ux, double uz, double pitch, bool solid, CoverConfig cfg)
        {
            double len = CoverMath.Len(ux, uz);
            if (!(len > 0)) { ux = 1; uz = 0; len = 1; }
            var s = new CoverSource
            {
                Id = id, Kind = kind,
                Box = new Obb2(x, z, ux / len, uz / len, width / 2, depth / 2),
                Y0 = y - height / 2, Y1 = y + height / 2, Pitch = pitch,
                Use = solid ? UseFor(kind, null, cfg) : CoverUse.None,
            };
            return s;
        }

        /// <summary>A wall segment a→b of the given thickness, standing from y0 to y1 (a fence run, a parapet, a test wall).</summary>
        public static CoverSource FromWall(string id, double ax, double az, double bx, double bz, double y0, double y1, double thickness, CoverConfig cfg, SourceKind kind = SourceKind.Wall)
        {
            double dx = bx - ax, dz = bz - az, len = CoverMath.Len(dx, dz);
            if (!(len > 0)) throw new ArgumentException($"cover: wall {id} has zero length");
            return new CoverSource
            {
                Id = id, Kind = kind, Use = UseFor(kind, null, cfg),
                Box = new Obb2((ax + bx) / 2, (az + bz) / 2, dx / len, dz / len, len / 2, thickness / 2),
                Y0 = y0, Y1 = y1,
            };
        }

        /// <summary>A street prop box: base centre (x, y0, z), footprint width × depth, height, local x axis (ux, uz). Its use comes from sources.props.</summary>
        public static CoverSource FromProp(string id, string propKind, double x, double y0, double z, double width, double depth, double height,
            double ux, double uz, CoverConfig cfg)
        {
            double len = CoverMath.Len(ux, uz);
            if (!(len > 0)) { ux = 1; uz = 0; len = 1; }
            var use = UseFor(SourceKind.Prop, propKind, cfg);
            return new CoverSource
            {
                Id = id, Kind = SourceKind.Prop, Detail = propKind, Use = use,
                Box = new Obb2(x, z, ux / len, uz / len, width / 2, depth / 2), Y0 = y0, Y1 = y0 + height,
                BlocksBullets = use == CoverUse.Auto || use == CoverUse.Blocker,
            };
        }

        public static CoverUse UseFor(SourceKind kind, string propKind, CoverConfig cfg)
        {
            string v;
            switch (kind)
            {
                case SourceKind.Building: v = cfg.sources.building; break;
                case SourceKind.Structure: v = cfg.sources.structure; break;
                case SourceKind.ShopSolid: v = cfg.sources.shopSolid; break;
                case SourceKind.HighwayBarrier: v = cfg.sources.highwayBarrier; break;
                case SourceKind.Wall: v = cfg.sources.wall; break;
                case SourceKind.Vehicle: return cfg.sources.vehicle.blocksBullets ? CoverUse.Auto : CoverUse.Conceal;
                case SourceKind.Prop:
                    v = propKind != null && cfg.sources.props.TryGetValue(propKind, out string p) ? p : "none";
                    break;
                default: v = "none"; break;
            }
            switch (v)
            {
                case "auto": return CoverUse.Auto;
                case "conceal": return CoverUse.Conceal;
                case "blocker": return CoverUse.Blocker;
                case "none": return CoverUse.None;
                default: throw new FormatException($"cover: source use '{v}' is not auto, conceal, blocker or none");
            }
        }

        /// <summary>
        /// Whether a source makes cover faces (COVER_PLAN §5.2 step 1): dropped when pitched over 5°, its base is more than
        /// 0.30 m above the local floor, it is shorter than 0.85 m above that floor, or it is a pole (both horizontal sizes under
        /// 0.45 m). Thin panels are kept.
        /// </summary>
        public static SourceFilter Filter(CoverSource s, double floorY, CoverConfig cfg)
        {
            if (s.Use != CoverUse.Auto && s.Use != CoverUse.Conceal) return SourceFilter.NotCover;
            var h = cfg.heights;
            if (Math.Abs(s.Pitch) > h.maxPitch) return SourceFilter.Pitched;
            if (s.Y0 - floorY > h.baseMaxAboveFloor) return SourceFilter.Raised;
            if (s.Y1 - floorY < h.ignoreBelow) return SourceFilter.Short;
            if (2 * s.Box.Hu < h.poleMax && 2 * s.Box.Hv < h.poleMax) return SourceFilter.Pole;
            return SourceFilter.Kept;
        }

        /// <summary>Sorts sources by id (ordinal) and throws on duplicates.</summary>
        public static List<CoverSource> Sorted(IEnumerable<CoverSource> sources)
        {
            var list = new List<CoverSource>(sources);
            list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            for (int i = 1; i < list.Count; i++)
                if (list[i].Id == list[i - 1].Id) throw new ArgumentException($"cover: duplicate source id {list[i].Id}");
            return list;
        }
    }
}
