using System;
using System.Text;

namespace GameSystems.Cover
{
    /// <summary>
    /// Deterministic maths shared by the cover core (COVER_PLAN §4.3 determinism rules): integer-millimetre rounding with
    /// floor(x + 0.5), lengths as sqrt of sums, a literal table of 48 unit directions 7.5° apart (no sin, cos or atan2 in the
    /// core), FNV-1a + fmix32 id hashes, 2D OBB maths and the 2.5D lip test.
    /// Frame: the JS world frame of the city export (right-handed, y up, metres). Conversion to Unity happens at the engine boundary.
    /// </summary>
    public static class CoverMath
    {
        /// <summary>Metres to integer millimetres, rounding halves up (never banker's rounding).</summary>
        public static int Mm(double metres) => (int)Math.Floor(metres * 1000.0 + 0.5);

        /// <summary>Quantises a normal component to 1e-4.</summary>
        public static double Q4(double v) => Math.Floor(v * 10000.0 + 0.5) / 10000.0;

        public static double Len(double x, double z) => Math.Sqrt(x * x + z * z);
        public static double Len(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

        /// <summary>48 literal unit vectors (x, z), 7.5° apart, counter-clockwise from +x. Sector s centres on direction 3s.</summary>
        public static readonly double[,] Dirs48 =
        {
            { 1.0, 0.0 }, { 0.9914448613738104, 0.13052619222005157 },
            { 0.9659258262890683, 0.25881904510252074 }, { 0.9238795325112867, 0.3826834323650898 },
            { 0.8660254037844387, 0.49999999999999994 }, { 0.7933533402912352, 0.6087614290087207 },
            { 0.7071067811865476, 0.7071067811865475 }, { 0.6087614290087207, 0.7933533402912352 },
            { 0.5000000000000001, 0.8660254037844386 }, { 0.38268343236508984, 0.9238795325112867 },
            { 0.25881904510252074, 0.9659258262890683 }, { 0.1305261922200517, 0.9914448613738104 },
            { 0.0, 1.0 }, { -0.13052619222005138, 0.9914448613738105 },
            { -0.25881904510252085, 0.9659258262890683 }, { -0.3826834323650897, 0.9238795325112867 },
            { -0.4999999999999998, 0.8660254037844387 }, { -0.6087614290087207, 0.7933533402912352 },
            { -0.7071067811865475, 0.7071067811865476 }, { -0.7933533402912353, 0.6087614290087204 },
            { -0.8660254037844387, 0.49999999999999994 }, { -0.9238795325112867, 0.3826834323650899 },
            { -0.9659258262890682, 0.258819045102521 }, { -0.9914448613738104, 0.13052619222005157 },
            { -1.0, 0.0 }, { -0.9914448613738105, -0.13052619222005132 },
            { -0.9659258262890684, -0.25881904510252035 }, { -0.923879532511287, -0.3826834323650892 },
            { -0.8660254037844386, -0.5000000000000001 }, { -0.7933533402912352, -0.6087614290087207 },
            { -0.7071067811865477, -0.7071067811865475 }, { -0.6087614290087209, -0.7933533402912349 },
            { -0.5000000000000004, -0.8660254037844385 }, { -0.3826834323650895, -0.9238795325112868 },
            { -0.25881904510252063, -0.9659258262890683 }, { -0.13052619222005163, -0.9914448613738104 },
            { 0.0, -1.0 }, { 0.13052619222005213, -0.9914448613738104 },
            { 0.25881904510252113, -0.9659258262890682 }, { 0.38268343236509, -0.9238795325112866 },
            { 0.5000000000000001, -0.8660254037844386 }, { 0.6087614290087205, -0.7933533402912352 },
            { 0.7071067811865474, -0.7071067811865477 }, { 0.7933533402912349, -0.6087614290087209 },
            { 0.8660254037844384, -0.5000000000000004 }, { 0.9238795325112868, -0.38268343236508956 },
            { 0.9659258262890683, -0.2588190451025207 }, { 0.9914448613738104, -0.13052619222005168 },
        };

        public const int SectorCount = 16;

        /// <summary>The sector (0..15) of a horizontal direction: argmax of the dot product over the 16 main directions, ties to the lower index.</summary>
        public static int Sector(double dx, double dz)
        {
            int best = 0;
            double bestDot = double.NegativeInfinity;
            for (int s = 0; s < SectorCount; s++)
            {
                double d = dx * Dirs48[3 * s, 0] + dz * Dirs48[3 * s, 1];
                if (d > bestDot) { bestDot = d; best = s; }
            }
            return best;
        }

        /// <summary>FNV-1a 32 over the UTF-8 bytes of <paramref name="s"/>, finished with murmur3's fmix32.</summary>
        public static uint Hash(string s)
        {
            uint h = 2166136261u;
            foreach (byte b in Encoding.UTF8.GetBytes(s)) { h ^= b; h *= 16777619u; }
            h ^= h >> 16; h *= 0x85ebca6bu; h ^= h >> 13; h *= 0xc2b2ae35u; h ^= h >> 16;
            return h;
        }

        /// <summary>A rank in [0, 1) from an id hash; a tier keeps a slot when keepRank &lt; keepFraction.</summary>
        public static double Rank(string id) => Hash(id) / 4294967296.0;

        public static string Hex8(uint h) => h.ToString("x8");

        /// <summary>
        /// Clips the 2D segment p0→p1 against an oriented box (centre c, unit axis u, half extents hu along u and hv along
        /// v = (-uz, ux)). Returns false when it misses; otherwise the entry and exit parameters in [0, 1].
        /// </summary>
        public static bool ClipSegment(double p0x, double p0z, double p1x, double p1z, in Obb2 box, out double tEnter, out double tExit)
        {
            double rx = p0x - box.Cx, rz = p0z - box.Cz;
            double dx = p1x - p0x, dz = p1z - p0z;
            double vx = -box.Uz, vz = box.Ux;
            double a0 = rx * box.Ux + rz * box.Uz, ad = dx * box.Ux + dz * box.Uz;
            double b0 = rx * vx + rz * vz, bd = dx * vx + dz * vz;
            tEnter = 0; tExit = 1;
            return Slab(a0, ad, box.Hu, ref tEnter, ref tExit) && Slab(b0, bd, box.Hv, ref tEnter, ref tExit);
        }

        static bool Slab(double p, double d, double h, ref double t0, ref double t1)
        {
            if (d == 0) return p >= -h && p <= h;
            double inv = 1.0 / d;
            double ta = (-h - p) * inv, tb = (h - p) * inv;
            if (ta > tb) { double t = ta; ta = tb; tb = t; }
            if (ta > t0) t0 = ta;
            if (tb < t1) t1 = tb;
            return t0 <= t1;
        }

        public static bool Inside(double x, double z, in Obb2 box, double inflate = 0)
        {
            double rx = x - box.Cx, rz = z - box.Cz;
            double a = rx * box.Ux + rz * box.Uz, b = -rx * box.Uz + rz * box.Ux;
            return a >= -box.Hu - inflate && a <= box.Hu + inflate && b >= -box.Hv - inflate && b <= box.Hv + inflate;
        }

        /// <summary>
        /// The 2.5D lip test: does the 3D segment a→b pass through the extruded box (its 2D OBB between y0 and y1)?
        /// The line height is linear in the segment parameter, so it blocks exactly when the height interval over the box's 2D
        /// span meets [y0, y1]. Touching the lip counts as blocked. It never claims a block that the box does not make.
        /// </summary>
        public static bool SegmentBlocked(double ax, double ay, double az, double bx, double by, double bz, in Obb2 box, double y0, double y1)
        {
            if (!ClipSegment(ax, az, bx, bz, box, out double te, out double tx)) return false;
            double he = ay + (by - ay) * te, hx = ay + (by - ay) * tx;
            double lo = he < hx ? he : hx, hi = he < hx ? hx : he;
            return lo <= y1 && hi >= y0;
        }
    }

    /// <summary>A 2D oriented box in the xz plane: centre, unit axis u (x, z), half extents along u and along v = (-uz, ux).</summary>
    public readonly struct Obb2
    {
        public readonly double Cx, Cz, Ux, Uz, Hu, Hv;
        public Obb2(double cx, double cz, double ux, double uz, double hu, double hv) { Cx = cx; Cz = cz; Ux = ux; Uz = uz; Hu = hu; Hv = hv; }
        public double Vx => -Uz;
        public double Vz => Ux;
        /// <summary>Half extents of the axis-aligned bounds.</summary>
        public double ExtentX => Math.Abs(Ux) * Hu + Math.Abs(Uz) * Hv;
        public double ExtentZ => Math.Abs(Uz) * Hu + Math.Abs(Ux) * Hv;
        public Obb2 Inflated(double d) => new Obb2(Cx, Cz, Ux, Uz, Hu + d, Hv + d);
    }
}
