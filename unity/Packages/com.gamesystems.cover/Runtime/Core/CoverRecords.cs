using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameSystems.Cover
{
    /// <summary>Conceal: blocks sight only (lip under 1.02 m or a concealment source). Low: lip under 1.35 m. High: 1.35 m and up.</summary>
    public enum RailClass { Conceal, Low, High }

    /// <summary>Convex: free past the end and the source continues behind it (lean and wrap). Concave: blocked past the end (stop). Open: free past the end, no wall to wrap (lean only).</summary>
    public enum EndKind { Convex, Concave, Open }

    /// <summary>
    /// A continuous edge the player slides along (COVER_PLAN §4.3). Positions are integer millimetres; the stand line runs
    /// a→b at the wall offset, the normal points away from the source, and the tangent is (-nz, nx).
    /// </summary>
    public sealed class Rail
    {
        public string Id, Tile;
        public string[] SourceIds;
        public int AxMm, AzMm, BxMm, BzMm, YMm, TopMm;
        public double Nx, Nz;
        public RailClass Cls;
        public bool Vaultable, Dynamic;
        /// <summary>The obstacle depth behind the rail mid point (m), up to vaultDepth + 0.1 (vault landing distance).</summary>
        public int DepthMm;
        public EndKind EndA, EndB;
        public SourceKind Kind;

        public double Ax => AxMm / 1000.0;
        public double Az => AzMm / 1000.0;
        public double Bx => BxMm / 1000.0;
        public double Bz => BzMm / 1000.0;
        public double Y => YMm / 1000.0;
        public double Top => TopMm / 1000.0;
        public double Lip => (TopMm - YMm) / 1000.0;
        /// <summary>The unit tangent a→b (from the rounded end points; it equals (-nz, nx) to rounding).</summary>
        public double Tx => Length > 0 ? (Bx - Ax) / Length : -Nz;
        public double Tz => Length > 0 ? (Bz - Az) / Length : Nx;
        public double Length => CoverMath.Len(Bx - Ax, Bz - Az);

        /// <summary>The arc position (m from a) of the closest point on the rail to (x, z), clamped to [0, Length].</summary>
        public double Project(double x, double z)
        {
            double t = (x - Ax) * Tx + (z - Az) * Tz;
            double l = Length;
            return t < 0 ? 0 : t > l ? l : t;
        }

        public void PointAt(double t, out double x, out double z) { x = Ax + Tx * t; z = Az + Tz * t; }
    }

    public struct SlotFlags
    {
        public bool Corner, EngineBlock, OnRoad, Point;
    }

    /// <summary>
    /// A discrete spot NPCs reserve (COVER_PLAN §4.3). The id hashes the source id and the arc position, so it never depends
    /// on tier; a tier keeps the slot when KeepRank &lt; keepFraction. Masks: bit s set when the slot's hide posture is
    /// protected from a threat in sector s (level: 4 m with a 1.6 m eye; elevated: 12 m with a 2.6 m eye).
    /// </summary>
    public sealed class Slot
    {
        public string Id, RailId, SourceId, Tile;
        public int TMm, XMm, YMm, ZMm;
        public double Nx, Nz;
        public RailClass Cls;
        /// <summary>The lip above the slot floor (mm).</summary>
        public int LipMm;
        public double KeepRank;
        public ushort ProtectLevel, ProtectElevated, Shoot;
        public bool PeekOver, HasPeekA, HasPeekB;
        public int PeekAxMm, PeekAzMm, PeekBxMm, PeekBzMm;
        public SlotFlags Flags;
        public bool Dynamic;
        public SourceKind Kind;
        /// <summary>The posture that hides here: "low-hide" (lip ≥ 1.02 m) or "high-hide" (lip ≥ 1.80 m).</summary>
        public string HidePosture;
        /// <summary>Cap priority: 0 corners and ends, 1 props and cars, 2 low mid-rail, 3 high mid-rail.</summary>
        public int Priority;

        public double X => XMm / 1000.0;
        public double Y => YMm / 1000.0;
        public double Z => ZMm / 1000.0;
        public double Lip => LipMm / 1000.0;
        public bool Kept(double keepFraction) => KeepRank < keepFraction;
    }

    /// <summary>One tile's generated cover: rails and slots sorted by id, plus counters.</summary>
    public sealed class CoverTile
    {
        public string Id;
        public List<Rail> Rails = new List<Rail>();
        public List<Slot> Slots = new List<Slot>();
        public CoverTileStats Stats = new CoverTileStats();

        /// <summary>A canonical text form of every rail and slot (all integers and fixed-format numbers), for hashing and diffs.</summary>
        public string Canonical()
        {
            var sb = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;
            sb.Append("tile ").Append(Id).Append('\n');
            foreach (var r in Rails)
                sb.Append("rail ").Append(r.Id).Append(' ').Append(string.Join(",", r.SourceIds)).Append(' ')
                  .Append(string.Format(ci, "{0} {1} {2} {3} y{4} top{5} n{6:R},{7:R} {8} v{9} d{10} {11} {12} dyn{13}\n",
                      r.AxMm, r.AzMm, r.BxMm, r.BzMm, r.YMm, r.TopMm, r.Nx, r.Nz, r.Cls, r.Vaultable ? 1 : 0, r.DepthMm, r.EndA, r.EndB, r.Dynamic ? 1 : 0));
            foreach (var s in Slots)
                sb.Append("slot ").Append(s.Id).Append(' ').Append(s.RailId).Append(' ')
                  .Append(string.Format(ci, "t{0} {1} {2} {3} n{4:R},{5:R} {6} lip{7} k{8:R} p{9:x4}/{10:x4} s{11:x4} o{12} a{13},{14},{15} b{16},{17},{18} f{19}{20}{21}{22} {23} {24} pr{25}\n",
                      s.TMm, s.XMm, s.YMm, s.ZMm, s.Nx, s.Nz, s.Cls, s.LipMm, s.KeepRank, s.ProtectLevel, s.ProtectElevated, s.Shoot, s.PeekOver ? 1 : 0,
                      s.HasPeekA ? 1 : 0, s.PeekAxMm, s.PeekAzMm, s.HasPeekB ? 1 : 0, s.PeekBxMm, s.PeekBzMm,
                      s.Flags.Corner ? 1 : 0, s.Flags.EngineBlock ? 1 : 0, s.Flags.OnRoad ? 1 : 0, s.Flags.Point ? 1 : 0, s.SourceId, s.HidePosture, s.Priority));
            return sb.ToString();
        }
    }

    public sealed class CoverTileStats
    {
        public int Sources, Kept, Pitched, Raised, Short, Poles, Faces, MergedFaces, InteriorFaces, Pieces, Rails, Slots, Capped;
        /// <summary>Approximate managed bytes of the rails and slots.</summary>
        public long Bytes;
    }
}
