using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// What a walker's knee ray hits (pedestrians.js <c>blocked</c>: a physics ray at +0.65 m against the city's solids). Points
    /// are the JS frame; the ray runs from (ax, ay, az) to (bx, by, bz). A ray that starts inside a solid is blocked.
    /// </summary>
    public interface IObstacleQuery
    {
        bool Blocked(double ax, double ay, double az, double bx, double by, double bz);
    }

    /// <summary>How far a point is from the solids (walkers with bodies, <see cref="BodyOptions"/>, keep their capsule out).</summary>
    public interface IObstacleClearance
    {
        /// <summary>
        /// The flat distance from (x, z) to the nearest solid spanning any height in [y0, y1] (negative inside one), capped at
        /// <paramref name="reach"/>, with the unit direction (gx, gz) that leads away from it (zero when none is in reach).
        /// Read only: safe beside a running walker.
        /// </summary>
        double Clearance(double x, double z, double y0, double y1, double reach, out double gx, out double gz);
    }

    /// <summary>
    /// The street's solids as flat shapes with a height range: upright circles (lamp and signal poles, tree trunks, hydrants,
    /// bollards) and yawed boxes (shelter walls, kiosks, benches, bins, building footprints). Kept on a uniform grid; a segment
    /// test against each shape the segment's cells touch. Engine-free, so the dotnet soak checks the same field the game uses.
    /// </summary>
    public sealed class ObstacleField : IObstacleQuery, IObstacleClearance
    {
        private struct Shape
        {
            public bool Box;
            public double X, Z, Radius, HalfWidth, HalfDepth, Cos, Sin, MinY, MaxY;
            public int Tag;
        }

        private readonly double cell;
        private readonly List<Shape> shapes = new List<Shape>();
        private readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
        private int stamp;
        private int[] marks = new int[0];
        public readonly List<string> Tags = new List<string>();

        public ObstacleField(double cellSize = 8) { cell = cellSize; }

        public int Count => shapes.Count;

        private int TagOf(string tag)
        {
            int i = Tags.IndexOf(tag);
            if (i >= 0) return i;
            Tags.Add(tag);
            return Tags.Count - 1;
        }

        /// <summary>An upright cylinder from minY to maxY.</summary>
        public void AddCircle(double x, double z, double radius, double minY, double maxY, string tag = "circle")
        {
            Add(new Shape { X = x, Z = z, Radius = radius, MinY = minY, MaxY = maxY, Tag = TagOf(tag) }, radius);
        }

        /// <summary>A box of width (along its local x) by depth (local z), turned by yaw about +y (JS: local x maps to (cos, -sin)).</summary>
        public void AddBox(double x, double z, double width, double depth, double yaw, double minY, double maxY, string tag = "box")
        {
            double hw = width / 2, hd = depth / 2;
            Add(new Shape { Box = true, X = x, Z = z, HalfWidth = hw, HalfDepth = hd, Cos = Math.Cos(yaw), Sin = Math.Sin(yaw), MinY = minY, MaxY = maxY, Tag = TagOf(tag) },
                Math.Sqrt(hw * hw + hd * hd));
        }

        private void Add(Shape shape, double reach)
        {
            int index = shapes.Count;
            shapes.Add(shape);
            int x0 = CellOf(shape.X - reach), x1 = CellOf(shape.X + reach), z0 = CellOf(shape.Z - reach), z1 = CellOf(shape.Z + reach);
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    long key = Key(cx, cz);
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(2);
                    list.Add(index);
                }
            }
        }

        private int CellOf(double v) => (int)Math.Floor(v / cell);
        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        public bool Blocked(double ax, double ay, double az, double bx, double by, double bz) => Hit(ax, ay, az, bx, by, bz, out _);

        /// <summary>The first shape (by insertion) the segment touches at its height, with its tag.</summary>
        public bool Hit(double ax, double ay, double az, double bx, double by, double bz, out string tag)
        {
            tag = null;
            if (marks.Length < shapes.Count) marks = new int[shapes.Count * 2];
            if (++stamp == int.MaxValue) { Array.Clear(marks, 0, marks.Length); stamp = 1; }
            int x0 = CellOf(Math.Min(ax, bx)), x1 = CellOf(Math.Max(ax, bx)), z0 = CellOf(Math.Min(az, bz)), z1 = CellOf(Math.Max(az, bz));
            double y = (ay + by) * 0.5;
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!grid.TryGetValue(Key(cx, cz), out var list)) continue;
                    foreach (int index in list)
                    {
                        if (marks[index] == stamp) continue;
                        marks[index] = stamp;
                        var s = shapes[index];
                        if (y < s.MinY || y > s.MaxY) continue;
                        if (s.Box ? SegmentBox(s, ax, az, bx, bz) : SegmentCircle(s, ax, az, bx, bz))
                        {
                            tag = Tags[s.Tag];
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>Whether a flat point at height y lies inside any shape (the soak's "walker inside a solid" check).</summary>
        public bool Inside(double x, double y, double z, double margin, out string tag)
        {
            tag = null;
            if (!grid.TryGetValue(Key(CellOf(x), CellOf(z)), out var list)) return false;
            foreach (int index in list)
            {
                var s = shapes[index];
                if (y < s.MinY || y > s.MaxY) continue;
                bool inside;
                if (s.Box)
                {
                    double dx = x - s.X, dz = z - s.Z;
                    double lx = dx * s.Cos - dz * s.Sin, lz = dx * s.Sin + dz * s.Cos;
                    inside = Math.Abs(lx) < s.HalfWidth - margin && Math.Abs(lz) < s.HalfDepth - margin;
                }
                else inside = (x - s.X) * (x - s.X) + (z - s.Z) * (z - s.Z) < (s.Radius - margin) * (s.Radius - margin) && s.Radius > margin;
                if (inside) { tag = Tags[s.Tag]; return true; }
            }
            return false;
        }

        public double Clearance(double x, double z, double y0, double y1, double reach, out double gx, out double gz)
        {
            gx = 0; gz = 0;
            double best = reach;
            int x0 = CellOf(x - reach), x1 = CellOf(x + reach), z0 = CellOf(z - reach), z1 = CellOf(z + reach);
            for (int cx = x0; cx <= x1; cx++)
            {
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!grid.TryGetValue(Key(cx, cz), out var list)) continue;
                    // A shape in several cells is visited once per cell: harmless for a minimum.
                    foreach (int index in list)
                    {
                        var s = shapes[index];
                        if (y1 < s.MinY || y0 > s.MaxY) continue;
                        double d, nx, nz;
                        double dx = x - s.X, dz = z - s.Z;
                        if (s.Box)
                        {
                            double lx = dx * s.Cos - dz * s.Sin, lz = dx * s.Sin + dz * s.Cos;
                            double qx = Math.Abs(lx) - s.HalfWidth, qz = Math.Abs(lz) - s.HalfDepth;
                            double lnx, lnz;
                            if (qx > 0 || qz > 0)
                            {
                                double ox = Math.Max(qx, 0), oz = Math.Max(qz, 0);
                                d = Math.Sqrt(ox * ox + oz * oz);
                                lnx = ox * Math.Sign(lx); lnz = oz * Math.Sign(lz);
                                double l = Math.Sqrt(lnx * lnx + lnz * lnz);
                                if (l > 0) { lnx /= l; lnz /= l; }
                            }
                            else if (qx > qz) { d = qx; lnx = lx < 0 ? -1 : 1; lnz = 0; }
                            else { d = qz; lnx = 0; lnz = lz < 0 ? -1 : 1; }
                            // Back to the world: dx = lx cos + lz sin, dz = -lx sin + lz cos.
                            nx = lnx * s.Cos + lnz * s.Sin;
                            nz = -lnx * s.Sin + lnz * s.Cos;
                        }
                        else
                        {
                            double r = Math.Sqrt(dx * dx + dz * dz);
                            d = r - s.Radius;
                            if (r > 1e-9) { nx = dx / r; nz = dz / r; } else { nx = 1; nz = 0; }
                        }
                        if (d < best) { best = d; gx = nx; gz = nz; }
                    }
                }
            }
            return best;
        }

        private static bool SegmentCircle(in Shape s, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az;
            double fx = ax - s.X, fz = az - s.Z;
            double len2 = dx * dx + dz * dz;
            double t = len2 > 0 ? -(fx * dx + fz * dz) / len2 : 0;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            double px = fx + dx * t, pz = fz + dz * t;
            return px * px + pz * pz < s.Radius * s.Radius;
        }

        private static bool SegmentBox(in Shape s, double ax, double az, double bx, double bz)
        {
            // Into the box's frame: local x = (cos, -sin), local z = (sin, cos) in world x / z (a JS yaw turns +z towards +x).
            double rax = ax - s.X, raz = az - s.Z, rbx = bx - s.X, rbz = bz - s.Z;
            double lax = rax * s.Cos - raz * s.Sin, laz = rax * s.Sin + raz * s.Cos;
            double lbx = rbx * s.Cos - rbz * s.Sin, lbz = rbx * s.Sin + rbz * s.Cos;
            double t0 = 0, t1 = 1;
            return Clip(lax, lbx - lax, s.HalfWidth, ref t0, ref t1) && Clip(laz, lbz - laz, s.HalfDepth, ref t0, ref t1);
        }

        private static bool Clip(double start, double delta, double half, ref double t0, ref double t1)
        {
            if (Math.Abs(delta) < 1e-12) return start > -half && start < half;
            double a = (-half - start) / delta, b = (half - start) / delta;
            if (a > b) { double swap = a; a = b; b = swap; }
            if (a > t0) t0 = a;
            if (b < t1) t1 = b;
            return t0 < t1;
        }
    }
}
