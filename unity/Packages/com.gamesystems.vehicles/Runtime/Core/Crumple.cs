using System;
using System.Collections;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>Surface kinds of crumple.js classifyMesh.</summary>
    public enum DentMeshKind { Body, Lining, Glass, Lamp }

    /// <summary>
    /// One deformable mesh of a car, in the car's model frame (+Y up, +Z forward, metres): positions and normals as float triples
    /// (like a three.js BufferAttribute or a Unity Mesh), an optional triangle index. The crumple writes Positions and Normals in
    /// place and moves small dense parts and linings rigidly through <see cref="Offset"/>; Rest* keep the undented source.
    /// </summary>
    public sealed class DentMesh
    {
        public readonly string Name;
        public readonly DentMeshKind Kind;
        public readonly float[] RestPositions, RestNormals;
        public readonly int[] Index;
        public float[] Positions, Normals;
        /// <summary>Rigid translation (model frame) of the whole mesh: crushed detail parts and pushed-in linings.</summary>
        public Vec3 Offset;
        /// <summary>True once the vertices have been written (the JS clones the geometry at that point).</summary>
        public bool Owned { get; internal set; }
        /// <summary>Counts the writes to this mesh (vertices or offset), so a host re-uploads only the meshes a hit changed.</summary>
        public int Version { get; internal set; }
        /// <summary>
        /// The crash marks (crumple.js's <c>crumple</c> vertex attribute: two normalised bytes a vertex), or null for a mesh that
        /// carries none (<see cref="CarryMarks"/>). x the most crush the vertex took on a face turned into a hit, 255 at
        /// <see cref="Crumple.MarkDepthM"/>; y how sharply the surface there is bent beyond its rest shape, 255 at
        /// <see cref="Crumple.MarkBendRad"/>. A paint layer draws scrapes and cracked paint from them.
        /// </summary>
        public byte[] Marks { get; private set; }
        /// <summary>Counts the writes to <see cref="Marks"/>.</summary>
        public int MarksVersion { get; internal set; }

        /// <summary>Gives the mesh the crash marks (vehicle-materials adds the attribute to every painted mesh); all zero until a dent.</summary>
        public void CarryMarks()
        {
            if (Marks == null) Marks = new byte[VertexCount * 2];
        }

        internal float[] Pristine;
        internal bool HasSphere, HasRestSphere, HasBox;
        internal Vec3 SphereCenter, RestSphereCenter, BoxMin, BoxMax;
        internal double SphereRadius, RestSphereRadius;
        internal Adjacency Table;
        internal Dictionary<(long, long, long), List<int>> Twins;

        public DentMesh(string name, DentMeshKind kind, float[] positions, float[] normals = null, int[] index = null)
        {
            if (positions == null || positions.Length % 3 != 0) throw new ArgumentException("Positions are xyz triples");
            if (normals != null && normals.Length != positions.Length) throw new ArgumentException("One normal per vertex");
            Name = name;
            Kind = kind;
            RestPositions = (float[])positions.Clone();
            RestNormals = normals == null ? null : (float[])normals.Clone();
            Positions = (float[])positions.Clone();
            Normals = normals == null ? null : (float[])normals.Clone();
            Index = index;
        }

        public int VertexCount => RestPositions.Length / 3;

        internal void Restore()
        {
            Positions = (float[])RestPositions.Clone();
            Normals = RestNormals == null ? null : (float[])RestNormals.Clone();
            Offset = Vec3.Zero;
            Owned = false;
            Version++;
            if (Marks != null) { Array.Clear(Marks, 0, Marks.Length); MarksVersion++; }
            Pristine = null;
            HasSphere = HasBox = false;
        }

        // three.js computeBoundingSphere: the box centre, the largest distance to it.
        internal static void Sphere(float[] p, out Vec3 center, out double radius)
        {
            Box(p, out Vec3 min, out Vec3 max);
            center = new Vec3((min.X + max.X) * 0.5, (min.Y + max.Y) * 0.5, (min.Z + max.Z) * 0.5);
            double maxSq = 0;
            for (int i = 0; i < p.Length; i += 3)
            {
                double dx = center.X - p[i], dy = center.Y - p[i + 1], dz = center.Z - p[i + 2];
                maxSq = JsMath.Max(maxSq, dx * dx + dy * dy + dz * dz);
            }
            radius = Math.Sqrt(maxSq);
        }

        internal static void Box(float[] p, out Vec3 min, out Vec3 max)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            for (int i = 0; i < p.Length; i += 3)
            {
                minX = JsMath.Min(minX, p[i]); minY = JsMath.Min(minY, p[i + 1]); minZ = JsMath.Min(minZ, p[i + 2]);
                maxX = JsMath.Max(maxX, p[i]); maxY = JsMath.Max(maxY, p[i + 1]); maxZ = JsMath.Max(maxZ, p[i + 2]);
            }
            min = new Vec3(minX, minY, minZ);
            max = new Vec3(maxX, maxY, maxZ);
        }

        internal void CurrentSphere(out Vec3 center, out double radius)
        {
            if (!HasSphere) { Sphere(Positions, out SphereCenter, out SphereRadius); HasSphere = true; }
            center = SphereCenter;
            radius = SphereRadius;
        }

        internal void RestSphere(out Vec3 center, out double radius)
        {
            if (!HasRestSphere) { Sphere(RestPositions, out RestSphereCenter, out RestSphereRadius); HasRestSphere = true; }
            center = RestSphereCenter;
            radius = RestSphereRadius;
        }

        internal void CurrentBox(out Vec3 min, out Vec3 max)
        {
            if (!HasBox) { Box(Positions, out BoxMin, out BoxMax); HasBox = true; }
            min = BoxMin;
            max = BoxMax;
        }

        /// <summary>Vertex to triangles, flat arrays (crumple.js adjacencyOf).</summary>
        internal sealed class Adjacency
        {
            public int[] Start, Triangles;
            public int[] IndexArray;

            public int VertexAt(int corner) => IndexArray != null ? IndexArray[corner] : corner;
        }

        internal Adjacency Adjacent()
        {
            if (Table != null) return Table;
            int vertices = VertexCount;
            int corners = Index != null ? Index.Length - Index.Length % 3 : vertices - vertices % 3;
            var table = new Adjacency { IndexArray = Index, Start = new int[vertices + 1], Triangles = new int[corners] };
            for (int corner = 0; corner < corners; corner++) table.Start[table.VertexAt(corner) + 1]++;
            for (int vertex = 0; vertex < vertices; vertex++) table.Start[vertex + 1] += table.Start[vertex];
            var next = new int[vertices];
            Array.Copy(table.Start, next, vertices);
            for (int corner = 0; corner < corners; corner++) table.Triangles[next[table.VertexAt(corner)]++] = corner / 3;
            return Table = table;
        }
    }

    /// <summary>A hit to crush: model-frame point and outward normal (or none: guessed), a delta-v or a damage amount, a crash id
    /// shared by the reports of one crash, and the damage zone (keys the accumulation spot).</summary>
    public struct DentHit
    {
        public Vec3 LocalPoint;
        public Vec3? LocalNormal;
        public double? DeltaV;
        public double? Damage;
        public int? Crash;
        public string Zone;
    }

    /// <summary>What a hit did: planned depth D, vertices moved, final radius, meshes struck.</summary>
    public struct DentResult
    {
        public double Depth, Radius;
        public int Vertices, Meshes;
    }

    /// <summary>A dent on record (for crushAt): where, which way, how deep and wide.</summary>
    public struct Dent
    {
        public Vec3 Point, Normal;
        public double Depth, Radius;
    }

    /// <summary>
    /// extensions/vehicle-damage/crumple.js createCrumple, engine-free: a hit (model-frame point, outward normal, delta-v) crushes
    /// every vertex near it back onto a plane behind the contact, with lateral falloff, folds and buckling, accumulating per spot.
    /// Meshes are given in the model frame; the host uploads the written Positions/Normals (and Offsets) to its meshes.
    /// Crash marks (markCrumple) go to the meshes that carry them (<see cref="DentMesh.CarryMarks"/>). Not ported: job slot
    /// bookkeeping (use <see cref="HitSteps"/>).
    /// </summary>
    public sealed class Crumple
    {
        public const double FrameBreakM = 0.06, FrameReachM = 0.05;
        /// <summary>crumple.js CRUMPLE_MARK_DEPTH_M and CRUMPLE_MARK_BEND_RAD: the crush (m) and the bend (rad) a crash mark is full at.</summary>
        public const double MarkDepthM = 0.25, MarkBendRad = 1;
        private const int MaxFitPasses = 3;
        private const double DetailRadiusM = 0.3;
        private const int DetailVertices = 400;

        private readonly List<DentMesh> records;
        private readonly CrumpleTier tier;
        private readonly CrumpleCurve curve;
        private readonly Action<DentMesh, Vec3?, double> onBreak;
        private readonly Vec3 size, middle;
        private readonly Dictionary<string, Spot> spots = new Dictionary<string, Spot>();
        private readonly List<Dent> dents = new List<Dent>();
        private readonly HashSet<DentMesh> broken = new HashSet<DentMesh>();
        private Vec3? hitting;

        private sealed class Spot
        {
            public int? Crash;
            public double Before, Current, Total;
        }

        private struct Planned
        {
            public Vec3 P, N;
            public double D, R;
            public bool Guessed;
        }

        private struct Push
        {
            public int Vertex;
            public double X, Y, Z, Lateral, Amount, Mark;
        }

        private sealed class Found
        {
            public DentMesh Record;
            public List<Push> Push;
            public bool Marks;
            public bool IsRigid;
            public Vec3 Rigid;
            public double Amount;
        }

        /// <param name="meshes">Deformable meshes in the model frame (classify them with <see cref="CrumpleMath.Classify"/>).</param>
        /// <param name="tier">Vertex cap, folds and buckle (default HIGH).</param>
        /// <param name="curve">Crush curve (default CRUMPLE_CURVE; per-car rig.dent overrides go here).</param>
        /// <param name="onBreak">Glass or a lamp broke: the mesh, where (model frame), how far it was crushed.</param>
        public Crumple(IEnumerable<DentMesh> meshes, CrumpleTier tier = null, CrumpleCurve curve = null, Action<DentMesh, Vec3?, double> onBreak = null)
        {
            records = new List<DentMesh>(meshes);
            this.tier = tier ?? CrumpleTier.High;
            this.curve = (curve ?? CrumpleCurve.Default()).Clone().Validate();
            this.onBreak = onBreak ?? ((mesh, point, depth) => { });
            bool any = false;
            Vec3 min = default, max = default;
            void Union(bool bodiesOnly)
            {
                foreach (DentMesh record in records)
                {
                    if (bodiesOnly && record.Kind != DentMeshKind.Body) continue;
                    DentMesh.Box(record.RestPositions, out Vec3 a, out Vec3 b);
                    a += record.Offset;
                    b += record.Offset;
                    if (!any) { min = a; max = b; any = true; continue; }
                    min = new Vec3(JsMath.Min(min.X, a.X), JsMath.Min(min.Y, a.Y), JsMath.Min(min.Z, a.Z));
                    max = new Vec3(JsMath.Max(max.X, b.X), JsMath.Max(max.Y, b.Y), JsMath.Max(max.Z, b.Z));
                }
            }
            Union(true);
            if (!any) Union(false);
            if (!any || max.X < min.X || max.Y < min.Y || max.Z < min.Z)
            {
                size = new Vec3(2, 1.5, 4.5);
                middle = new Vec3(0, 0.75, 0);
            }
            else
            {
                size = max - min;
                middle = new Vec3((min.X + max.X) * 0.5, (min.Y + max.Y) * 0.5, (min.Z + max.Z) * 0.5);
            }
        }

        public Vec3 Size => size;
        public Vec3 Middle => middle;
        public IReadOnlyList<DentMesh> Meshes => records;
        public IReadOnlyList<Dent> Dents => dents;
        public int BrokenCount => broken.Count;

        private double ExtentAlong(Vec3 n) => Math.Abs(n.X) * size.X + Math.Abs(n.Y) * size.Y + Math.Abs(n.Z) * size.Z;

        /// <summary>The outward normal of a hit without one: the dominant axis from the car's centre, never downwards.</summary>
        public Vec3 Outward(Vec3 point)
        {
            double[] r = new double[3];
            for (int i = 0; i < 3; i++) r[i] = (point[i] - middle[i]) / JsMath.Max(0.1, size[i]);
            if (r[1] < 0.5) r[1] = 0;
            double best = JsMath.Max(JsMath.Max(Math.Abs(r[0]), Math.Abs(r[1])), Math.Abs(r[2]));
            int axis = Math.Abs(r[0]) == best ? 0 : Math.Abs(r[1]) == best ? 1 : Math.Abs(r[2]) == best ? 2 : -1;
            double[] n = new double[3];
            for (int i = 0; i < 3; i++)
            {
                double sign = JsMath.Sign(r[i]);
                n[i] = i == axis ? (JsMath.Truthy(sign) ? sign : 1) : 0;
            }
            return new Vec3(n[0], n[1], n[2]);
        }

        /// <summary>
        /// A hit near the end of a face turned towards the neighbouring face (up to 45 degrees at the corner), and the corner weight
        /// (0 mid-face, 1 at the corner).
        /// </summary>
        public (Vec3 normal, double corner) CornerNormal(Vec3 point, Vec3 n)
        {
            if (!(curve.CornerZone > 0) || Math.Abs(n.Y) > 0.5) return (n, 0);
            int a = Math.Abs(n.X) >= Math.Abs(n.Z) ? 0 : 2, b = 2 - a;
            double Nearness(int axis) =>
                1 - JsMath.Max(0, size[axis] / 2 - Math.Abs(point[axis] - middle[axis])) / (curve.CornerZone * size[axis]);
            double near = JsMath.Min(Nearness(a), Nearness(b));
            if (near <= 0) return (n, 0);
            double side = point[b] >= middle[b] ? 1 : -1;
            if (n[b] * side < -0.25 * Math.Abs(n[a])) return (n, 0);
            double weight = near >= 1 ? 1 : near * near * (3 - 2 * near);
            double wanted = weight * Math.Abs(n[a]);
            if (n[b] * side >= wanted) return (n, weight);
            double[] turned = { n.X, n.Y, n.Z };
            turned[b] = side * wanted;
            double length = JsMath.Hypot(turned[0], turned[1], turned[2]);
            return (new Vec3(turned[0] / length, turned[1] / length, turned[2] / length), weight);
        }

        /// <summary>A guessed point moved onto the body's bounding face along n and into the panel area.</summary>
        public Vec3 OnBody(Vec3 point, Vec3 n)
        {
            double Axis(int i) => JsMath.Truthy(n[i]) ? middle[i] + n[i] * size[i] / 2
                : JsMath.Min(middle[i] + size[i] * 0.42, JsMath.Max(middle[i] - size[i] * 0.3, point[i]));
            return new Vec3(Axis(0), Axis(1), Axis(2));
        }

        private Vec3 OnSurface(Vec3 P, Vec3 n, double R)
        {
            double best = double.NegativeInfinity;
            foreach (DentMesh record in records)
            {
                if (record.Kind != DentMeshKind.Body) continue;
                record.RestSphere(out Vec3 sphere, out double sphereRadius);
                Vec3 center = sphere + record.Offset;
                double cx = center.X - P.X, cy = center.Y - P.Y, cz = center.Z - P.Z;
                double ch = cx * n.X + cy * n.Y + cz * n.Z;
                if (JsMath.Hypot(cx - ch * n.X, cy - ch * n.Y, cz - ch * n.Z) > R + sphereRadius * 1) continue;
                float[] p = record.RestPositions;
                Vec3 o = record.Offset;
                for (int i = 0; i < p.Length; i += 3)
                {
                    double dx = (p[i] + o.X) - P.X, dy = (p[i + 1] + o.Y) - P.Y, dz = (p[i + 2] + o.Z) - P.Z;
                    double h = dx * n.X + dy * n.Y + dz * n.Z;
                    if (h <= best) continue;
                    double ex = dx - h * n.X, ey = dy - h * n.Y, ez = dz - h * n.Z;
                    if (ex * ex + ey * ey + ez * ez < R * R) best = h;
                }
            }
            return double.IsInfinity(best) ? P : P + n * JsMath.Min(0, best);
        }

        private List<DentMesh> Candidates(Vec3 P, double D, double R)
        {
            double reach = R * JsMath.Max(1, curve.WidthRatio) + D + 0.05;
            var list = new List<DentMesh>();
            foreach (DentMesh record in records)
            {
                record.CurrentSphere(out Vec3 sphere, out double radius);
                Vec3 c = sphere + record.Offset;
                double dx = c.X - P.X, dy = c.Y - P.Y, dz = c.Z - P.Z;
                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) <= radius * 1 + reach) list.Add(record);
            }
            return list;
        }

        private static bool IsDetail(DentMesh record)
        {
            record.CurrentSphere(out _, out double radius);
            return record.VertexCount >= DetailVertices && radius * 1 < DetailRadiusM;
        }

        private Found GatherRigid(DentMesh record, Vec3 P, Vec3 n, double D, double R)
        {
            double band = JsMath.Max(0.3, 1.5 * D);
            record.CurrentSphere(out Vec3 sphere, out _);
            Vec3 v = sphere + record.Offset;
            double dx = v.X - P.X, dy = v.Y - P.Y, dz = v.Z - P.Z;
            double h = dx * n.X + dy * n.Y + dz * n.Z;
            if (h < -D - 0.02 || h > band) return null;
            double lateral = CrumpleMath.Footprint(dx - h * n.X, dy - h * n.Y, dz - h * n.Z, n, curve.WidthRatio);
            if (lateral >= R) return null;
            double amount = h + D * CrumpleMath.Falloff(lateral / R);
            if (amount <= 1e-5) return null;
            return MoveRigid(record, n, amount);
        }

        private static Found MoveRigid(DentMesh record, Vec3 n, double amount) =>
            new Found { Record = record, IsRigid = true, Rigid = new Vec3(-n.X * amount, -n.Y * amount, -n.Z * amount), Amount = amount };

        private Found Gather(DentMesh record, Vec3 P, Vec3 n, double D, double R)
        {
            bool lining = record.Kind == DentMeshKind.Lining;
            if (!lining && IsDetail(record)) return GatherRigid(record, P, n, D, R);
            double band = JsMath.Max(0.3, 1.5 * D);
            double clearance = lining ? JsMath.Min(0.09, D * 0.4) : 0;
            double deepest = D * (1 + tier.Wrinkle) + clearance;
            float[] position = record.Positions;
            float[] normals = tier.Buckle > 0 && !lining ? record.Normals : null;
            // The crush facing the hit, for the crash marks (only on a mesh that carries them).
            float[] facings = !lining && record.Marks != null ? record.Normals : null;
            Vec3 o = record.Offset;
            var push = new List<Push>();
            double linerShift = 0;
            for (int i = 0, count = position.Length / 3; i < count; i++)
            {
                double vx = position[3 * i] + o.X, vy = position[3 * i + 1] + o.Y, vz = position[3 * i + 2] + o.Z;
                double dx = vx - P.X, dy = vy - P.Y, dz = vz - P.Z;
                double h = dx * n.X + dy * n.Y + dz * n.Z;
                if (h < -deepest || h > band) continue;
                double lx = dx - h * n.X, ly = dy - h * n.Y, lz = dz - h * n.Z;
                double lateral = CrumpleMath.Footprint(lx, ly, lz, n, curve.WidthRatio);
                if (lateral >= R) continue;
                double fold = JsMath.Truthy(tier.Wrinkle) ? tier.Wrinkle * CrumpleMath.Wrinkle(vx - h * n.X, vy - h * n.Y, vz - h * n.Z) : 0;
                double local = CrumpleMath.Falloff(lateral / R) * (D * (1 + fold) + clearance);
                double amount = h + local;
                if (amount <= 1e-5) continue;
                if (lining)
                {
                    linerShift = JsMath.Max(linerShift, amount);
                    continue;
                }
                double wx = -n.X * amount, wy = -n.Y * amount, wz = -n.Z * amount;
                double mark = 0;
                if (facings != null)
                {
                    // Only a face turned into the hit rubbed on what it hit: weighted by its facing from 0.5 (60 degrees off the push)
                    // to 0.9, smoothly.
                    double fx = facings[3 * i], fy = facings[3 * i + 1], fz = facings[3 * i + 2];
                    double length = Math.Sqrt(fx * fx + fy * fy + fz * fz);
                    double facing = length > 0 ? (fx * n.X + fy * n.Y + fz * n.Z) / length : 0;
                    double into = JsMath.Min(1, JsMath.Max(0, (facing - 0.5) / 0.4));
                    mark = into * into * (3 - 2 * into) * amount;
                }
                if (normals != null)
                {
                    double ux = normals[3 * i], uy = normals[3 * i + 1], uz = normals[3 * i + 2];
                    double along = ux * n.X + uy * n.Y + uz * n.Z;
                    ux = ux - along * n.X; uy = uy - along * n.Y; uz = uz - along * n.Z;
                    double side = Math.Sqrt(ux * ux + uy * uy + uz * uz);
                    // Not for downward-facing panels, and never more than the dent's own depth times the buckle amount.
                    if (side > 0.3 && uy > -0.5 * side)
                    {
                        double s = JsMath.Min(amount, D) * tier.Buckle * CrumpleMath.Buckle(vx, vy, vz) / side;
                        wx += ux * s; wy += uy * s; wz += uz * s;
                    }
                }
                push.Add(new Push { Vertex = i, X = wx, Y = wy, Z = wz, Lateral = lateral, Amount = amount, Mark = mark });
            }
            if (linerShift > 0) return MoveRigid(record, n, linerShift);
            return push.Count > 0 ? new Found { Record = record, Push = push, Marks = facings != null } : null;
        }

        private static int Count(List<Found> found)
        {
            int sum = 0;
            foreach (Found f in found) if (f.Push != null) sum += f.Push.Count;
            return sum;
        }

        private void Relight(DentMesh record, List<int> moved)
        {
            if (record.Normals == null || !tier.Normals || moved.Count == 0) return;
            float[] position = record.Positions, normal = record.Normals;
            DentMesh.Adjacency table = record.Adjacent();
            var touched = new List<int>();
            var seen = new HashSet<int>();
            void Touch(int vertex) { if (seen.Add(vertex)) touched.Add(vertex); }
            foreach (int vertex in moved)
            {
                for (int k = table.Start[vertex]; k < table.Start[vertex + 1]; k++)
                {
                    int corner = table.Triangles[k] * 3;
                    Touch(table.VertexAt(corner)); Touch(table.VertexAt(corner + 1)); Touch(table.VertexAt(corner + 2));
                }
            }
            var sums = new Dictionary<int, Vec3>(touched.Count);
            foreach (int vertex in touched)
            {
                double x = 0, y = 0, z = 0;
                for (int k = table.Start[vertex]; k < table.Start[vertex + 1]; k++)
                {
                    int corner = table.Triangles[k] * 3;
                    int a = table.VertexAt(corner), b = table.VertexAt(corner + 1), c = table.VertexAt(corner + 2);
                    double bx = position[3 * b], by = position[3 * b + 1], bz = position[3 * b + 2];
                    double cx = position[3 * c] - bx, cy = position[3 * c + 1] - by, cz = position[3 * c + 2] - bz;
                    double ax = position[3 * a] - bx, ay = position[3 * a + 1] - by, az = position[3 * a + 2] - bz;
                    x += cy * az - cz * ay;
                    y += cz * ax - cx * az;
                    z += cx * ay - cy * ax;
                }
                sums[vertex] = new Vec3(x, y, z);
            }
            // Split vertices at one position share the sum with those whose original normal is similar (a seam), not a hard edge.
            var groupOrder = new List<List<int>>();
            var groups = new Dictionary<(long, long, long), List<int>>();
            foreach (int vertex in touched)
            {
                var key = ((long)JsMath.Round(position[3 * vertex] * 1e4), (long)JsMath.Round(position[3 * vertex + 1] * 1e4),
                    (long)JsMath.Round(position[3 * vertex + 2] * 1e4));
                if (!groups.TryGetValue(key, out List<int> members))
                {
                    groups[key] = members = new List<int>();
                    groupOrder.Add(members);
                }
                members.Add(vertex);
            }
            float[] original = record.Pristine;
            foreach (List<int> members in groupOrder)
            {
                foreach (int vertex in members)
                {
                    double x = 0, y = 0, z = 0;
                    foreach (int other in members)
                    {
                        bool similar = other == vertex || original == null ||
                            (double)original[3 * vertex] * original[3 * other] + (double)original[3 * vertex + 1] * original[3 * other + 1] +
                            (double)original[3 * vertex + 2] * original[3 * other + 2] > 0.6;
                        if (!similar) continue;
                        Vec3 sum = sums[other];
                        x += sum.X; y += sum.Y; z += sum.Z;
                    }
                    double length = JsMath.Hypot(x, y, z);
                    if (length > 1e-12)
                    {
                        normal[3 * vertex] = (float)(x / length);
                        normal[3 * vertex + 1] = (float)(y / length);
                        normal[3 * vertex + 2] = (float)(z / length);
                    }
                }
            }
        }

        private void BreakSurface(DentMesh record, double amount, Vec3? point)
        {
            if (record.Kind != DentMeshKind.Glass && record.Kind != DentMeshKind.Lamp) return;
            if (broken.Contains(record) || amount < (record.Kind == DentMeshKind.Glass ? 0.03 : 0.015)) return;
            broken.Add(record);
            onBreak(record, point, amount);
        }

        private void BreakFramed(List<Found> found)
        {
            var panes = new List<DentMesh>();
            foreach (DentMesh record in records) if (record.Kind == DentMeshKind.Glass && !broken.Contains(record)) panes.Add(record);
            if (panes.Count == 0) return;
            var boxMin = new Vec3[panes.Count];
            var boxMax = new Vec3[panes.Count];
            for (int j = 0; j < panes.Count; j++)
            {
                panes[j].CurrentBox(out Vec3 min, out Vec3 max);
                Vec3 o = panes[j].Offset;
                boxMin[j] = new Vec3(min.X + o.X - FrameReachM, min.Y + o.Y - FrameReachM, min.Z + o.Z - FrameReachM);
                boxMax[j] = new Vec3(max.X + o.X + FrameReachM, max.Y + o.Y + FrameReachM, max.Z + o.Z + FrameReachM);
            }
            var deepest = new float[panes.Count];
            var at = new Vec3[panes.Count];
            foreach (Found f in found)
            {
                if (f.Push == null) continue;
                float[] position = f.Record.Positions;
                Vec3 o = f.Record.Offset;
                foreach (Push p in f.Push)
                {
                    double moved = JsMath.Hypot(p.X, p.Y, p.Z);
                    if (moved < FrameBreakM) continue;
                    int i = p.Vertex;
                    var v = new Vec3((position[3 * i] - p.X) + o.X, (position[3 * i + 1] - p.Y) + o.Y, (position[3 * i + 2] - p.Z) + o.Z);
                    for (int j = 0; j < panes.Count; j++)
                    {
                        if (moved > deepest[j] && v.X >= boxMin[j].X && v.X <= boxMax[j].X && v.Y >= boxMin[j].Y && v.Y <= boxMax[j].Y &&
                            v.Z >= boxMin[j].Z && v.Z <= boxMax[j].Z)
                        {
                            deepest[j] = (float)moved;
                            at[j] = v;
                        }
                    }
                }
            }
            for (int j = 0; j < panes.Count; j++) if (deepest[j] > 0) BreakSurface(panes[j], deepest[j], at[j]);
        }

        private bool ReachOf(DentMesh record, Vec3 P, Vec3 n, double D, double R, out double amount, out Vec3 point)
        {
            double band = JsMath.Max(0.3, 1.5 * D);
            float[] position = record.Positions;
            Vec3 o = record.Offset;
            amount = 0;
            point = Vec3.Zero;
            for (int i = 0; i < position.Length; i += 3)
            {
                double vx = position[i] + o.X, vy = position[i + 1] + o.Y, vz = position[i + 2] + o.Z;
                double dx = vx - P.X, dy = vy - P.Y, dz = vz - P.Z;
                double h = dx * n.X + dy * n.Y + dz * n.Z;
                if (h < -D || h > band) continue;
                double lateral = CrumpleMath.Footprint(dx - h * n.X, dy - h * n.Y, dz - h * n.Z, n, curve.WidthRatio);
                if (lateral >= R) continue;
                double crush = h + D * CrumpleMath.Falloff(lateral / R);
                if (crush > amount) { amount = crush; point = new Vec3(vx, vy, vz); }
            }
            return amount > 0;
        }

        // three.js normalised Uint8 attribute: setX stores Math.round(value * 255), getX reads byte / 255.
        private static byte Normalise(double value) => (byte)JsMath.Round(value * 255.0);

        // crumple.js twinsOf: the vertices at each rest position (UV and normal seams split one point into several).
        private static Dictionary<(long, long, long), List<int>> TwinsOf(DentMesh record)
        {
            if (record.Twins != null) return record.Twins;
            var table = new Dictionary<(long, long, long), List<int>>();
            float[] rest = record.RestPositions;
            for (int vertex = 0; vertex < record.VertexCount; vertex++)
            {
                var key = RestKey(rest, vertex);
                if (table.TryGetValue(key, out List<int> list)) list.Add(vertex);
                else table[key] = new List<int> { vertex };
            }
            return record.Twins = table;
        }

        private static (long, long, long) RestKey(float[] rest, int vertex) =>
            ((long)JsMath.Round(rest[3 * vertex] * 1e4), (long)JsMath.Round(rest[3 * vertex + 1] * 1e4), (long)JsMath.Round(rest[3 * vertex + 2] * 1e4));

        // A triangle's unit normal (0 for a degenerate one) into out[at..at + 2] (a Float32Array in the JS).
        private static void FaceNormal(float[] p, DentMesh.Adjacency table, int triangle, float[] output, int at)
        {
            int a = table.VertexAt(triangle * 3), b = table.VertexAt(triangle * 3 + 1), c = table.VertexAt(triangle * 3 + 2);
            double ux = (double)p[3 * b] - p[3 * a], uy = (double)p[3 * b + 1] - p[3 * a + 1], uz = (double)p[3 * b + 2] - p[3 * a + 2];
            double vx = (double)p[3 * c] - p[3 * a], vy = (double)p[3 * c + 1] - p[3 * a + 1], vz = (double)p[3 * c + 2] - p[3 * a + 2];
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, length = JsMath.Hypot(nx, ny, nz);
            output[at] = length > 1e-12 ? (float)(nx / length) : 0;
            output[at + 1] = length > 1e-12 ? (float)(ny / length) : 0;
            output[at + 2] = length > 1e-12 ? (float)(nz / length) : 0;
        }

        // The largest angle between one of the normals and their mean (0 when they all agree or cancel).
        private static double Spread(float[] normals, int count)
        {
            double mx = 0, my = 0, mz = 0;
            for (int k = 0; k < count * 3; k += 3) { mx += normals[k]; my += normals[k + 1]; mz += normals[k + 2]; }
            double length = JsMath.Hypot(mx, my, mz);
            if (length < 1e-9) return 0;
            double least = 1;
            for (int k = 0; k < count * 3; k += 3)
            {
                if (normals[k] != 0 || normals[k + 1] != 0 || normals[k + 2] != 0)
                    least = JsMath.Min(least, (normals[k] * mx + normals[k + 1] * my + normals[k + 2] * mz) / length);
            }
            return Math.Acos(JsMath.Max(-1, JsMath.Min(1, least)));
        }

        private float[] markNow = new float[48], markBefore = new float[48];

        /// <summary>
        /// crumple.js markCrumple: the crash marks of the vertices a write moved. x the most crush facing a hit, y the bend now, the
        /// same for every vertex at one rest position (a UV seam must not step): its triangles are those of every vertex there, so a
        /// fold along a hard edge or a seam counts both sides.
        /// </summary>
        private void MarkCrumple(DentMesh record, List<Push> push, List<int> moved)
        {
            byte[] marks = record.Marks;
            for (int k = 0; k < moved.Count; k++)
            {
                int v = moved[k];
                marks[2 * v] = Normalise(JsMath.Min(1, JsMath.Max(marks[2 * v] / 255.0, push[k].Mark / MarkDepthM)));
            }
            DentMesh.Adjacency table = record.Adjacent();
            var touched = new List<int>();
            var seen = new HashSet<int>();
            foreach (int vertex in moved)
            {
                for (int k = table.Start[vertex]; k < table.Start[vertex + 1]; k++)
                {
                    int corner = table.Triangles[k] * 3;
                    for (int j = 0; j < 3; j++) { int t = table.VertexAt(corner + j); if (seen.Add(t)) touched.Add(t); }
                }
            }
            var twins = TwinsOf(record);
            var groups = new List<List<int>>();
            var keys = new HashSet<(long, long, long)>();
            foreach (int vertex in touched)
            {
                var key = RestKey(record.RestPositions, vertex);
                if (keys.Add(key)) groups.Add(twins[key]);
            }
            foreach (List<int> members in groups)
            {
                int count = 0;
                foreach (int vertex in members) count += table.Start[vertex + 1] - table.Start[vertex];
                if (markNow.Length < count * 3) { markNow = new float[count * 3]; markBefore = new float[count * 3]; }
                int at = 0;
                foreach (int vertex in members)
                {
                    for (int k = table.Start[vertex]; k < table.Start[vertex + 1]; k++, at += 3)
                    {
                        FaceNormal(record.Positions, table, table.Triangles[k], markNow, at);
                        FaceNormal(record.RestPositions, table, table.Triangles[k], markBefore, at);
                    }
                }
                double bend = JsMath.Max(0, Spread(markNow, count) - Spread(markBefore, count)) / MarkBendRad;
                byte y = Normalise(JsMath.Min(1, bend));
                foreach (int vertex in members) marks[2 * vertex + 1] = y;
            }
            record.MarksVersion++;
        }

        private int Write(Found entry)
        {
            DentMesh record = entry.Record;
            if (entry.IsRigid)
            {
                record.Offset = new Vec3(record.Offset.X + entry.Rigid.X, record.Offset.Y + entry.Rigid.Y, record.Offset.Z + entry.Rigid.Z);
                record.Version++;
                BreakSurface(record, entry.Amount, hitting);
                return 0;
            }
            if (!record.Owned)
            {
                record.Owned = true;
                record.Pristine = record.Normals == null ? null : (float[])record.Normals.Clone();
            }
            float[] position = record.Positions;
            var moved = new List<int>(entry.Push.Count);
            double deepest = 0;
            Vec3? origin = null;
            foreach (Push p in entry.Push)
            {
                int i = p.Vertex;
                // A pane cracks from its most crushed spot (where it was before this write), not from the hit snapped onto it.
                if (record.Kind == DentMeshKind.Glass && p.Amount > deepest) origin = new Vec3(position[3 * i], position[3 * i + 1], position[3 * i + 2]);
                position[3 * i] = (float)(position[3 * i] + p.X);
                position[3 * i + 1] = (float)(position[3 * i + 1] + p.Y);
                position[3 * i + 2] = (float)(position[3 * i + 2] + p.Z);
                moved.Add(i);
                deepest = JsMath.Max(deepest, p.Amount);
            }
            Relight(record, moved);
            if (entry.Marks && record.Marks != null) MarkCrumple(record, entry.Push, moved);
            record.Version++;
            record.HasSphere = record.HasBox = false;
            BreakSurface(record, deepest, origin.HasValue ? origin.Value + record.Offset : hitting);
            return entry.Push.Count;
        }

        private Planned? Plan(DentHit hit)
        {
            if (records.Count == 0) return null;
            Vec3 localPoint = hit.LocalPoint;
            bool guessed = !(hit.LocalNormal.HasValue && hit.LocalNormal.Value.Norm() > 1e-6);
            Vec3 n = guessed ? Outward(localPoint) : hit.LocalNormal.Value;
            if (guessed) localPoint = OnBody(localPoint, n);
            double length = n.Norm();
            double corner;
            (n, corner) = CornerNormal(localPoint, new Vec3(n.X / length, n.Y / length, n.Z / length));
            // The underbody bottoming out or scraping is not crushed (it would fold the sills up from below).
            if (n.Y < -0.7) return null;
            double baseDepth = hit.DeltaV.HasValue && !double.IsNaN(hit.DeltaV.Value) && !double.IsInfinity(hit.DeltaV.Value)
                ? CrumpleMath.Depth(hit.DeltaV.Value, curve, n)
                : JsMath.Min(curve.MaxDepthM, CrumpleMath.DamageDepth(hit.Damage ?? 0, curve) * CrumpleMath.Softness(n, curve));
            double depth = JsMath.Min(curve.MaxDepthM, baseDepth * (1 + curve.CornerGain * corner));
            if (depth < curve.MinDepthM) return null;
            // Hits at one spot (zone + 0.5 m cell) accumulate: reports of one crash replace each other, a new crash adds sqrt(a^2 + b^2).
            string key = $"{hit.Zone ?? ""}:{(long)JsMath.Round(localPoint.X / 0.5)},{(long)JsMath.Round(localPoint.Y / 0.5)},{(long)JsMath.Round(localPoint.Z / 0.5)}";
            if (!spots.TryGetValue(key, out Spot spot)) spot = new Spot();
            if (!hit.Crash.HasValue || spot.Crash != hit.Crash)
            {
                spot.Before = spot.Total;
                spot.Current = 0;
                spot.Crash = hit.Crash;
            }
            spot.Current = JsMath.Max(spot.Current, depth);
            spot.Total = JsMath.Hypot(spot.Before, spot.Current);
            spots[key] = spot;
            double limit = JsMath.Min(curve.MaxDepthM, curve.MaxFraction * ExtentAlong(n));
            double D = JsMath.Min(limit, spot.Total);
            return new Planned { P = localPoint, N = n, D = D, R = CrumpleMath.Radius(D, curve), Guessed = guessed };
        }

        private IEnumerator CrushSteps(Planned planned, DentResult[] result)
        {
            Vec3 P = planned.P, n = planned.N;
            double D = planned.D, R = planned.R;
            yield return null;
            P = OnSurface(P, n, JsMath.Max(0.12, 0.35 * R));
            double radius = R, depth = D, tooBig = double.PositiveInfinity;
            List<Found> found;
            List<Found> fitFound = null;
            double fitRadius = 0, fitDepth = 0;
            for (int tries = 0; ; tries++)
            {
                found = new List<Found>();
                foreach (DentMesh record in Candidates(P, depth, radius))
                {
                    yield return null;
                    Found gathered = Gather(record, P, n, depth, radius);
                    if (gathered != null) found.Add(gathered);
                }
                int total = Count(found);
                bool last = tries + 1 >= MaxFitPasses;
                if (total <= tier.Vertices)
                {
                    // Keep the largest dent that fits; a pass well under the cap tries again half way to a radius known to be too big.
                    fitFound = found; fitRadius = radius; fitDepth = depth;
                    if (last || double.IsPositiveInfinity(tooBig) || total >= 0.7 * tier.Vertices || tooBig - radius < 0.03) break;
                    radius = (radius + tooBig) / 2;
                }
                else
                {
                    tooBig = JsMath.Min(tooBig, radius);
                    if (last) break;
                    // The largest radius that fits: the cap-th smallest lateral distance bounds the next pass.
                    var laterals = new float[total];
                    int at = 0;
                    foreach (Found f in found) if (f.Push != null) foreach (Push p in f.Push) laterals[at++] = (float)p.Lateral;
                    Array.Sort(laterals);
                    radius = JsMath.Min(radius * 0.97, laterals[tier.Vertices]);
                }
                depth = JsMath.Min(D, radius);
            }
            if (fitFound != null) { found = fitFound; radius = fitRadius; depth = fitDepth; }
            // The tier's vertex cap trims the dent, not the crash: glass and lamps the planned crush reaches break on every tier.
            var reached = new List<(DentMesh record, double amount, Vec3 point)>();
            if (radius < R - 1e-6)
            {
                foreach (DentMesh record in Candidates(P, D, R))
                {
                    if ((record.Kind != DentMeshKind.Glass && record.Kind != DentMeshKind.Lamp) || broken.Contains(record)) continue;
                    yield return null;
                    if (ReachOf(record, P, n, D, R, out double amount, out Vec3 point)) reached.Add((record, amount, point));
                }
            }
            int vertices = 0;
            foreach (Found entry in found)
            {
                yield return null;
                hitting = P;
                try { vertices += Write(entry); } finally { hitting = null; }
            }
            yield return null;
            hitting = P;
            try { BreakFramed(found); } finally { hitting = null; }
            foreach (var (record, amount, point) in reached) BreakSurface(record, amount, point);
            dents.Add(new Dent { Point = P, Normal = n, Depth = D, Radius = radius });
            result[0] = new DentResult { Depth = D, Vertices = vertices, Radius = radius, Meshes = found.Count };
        }

        /// <summary>Crushes a hit at once; null when it dents nothing (too soft, from below, or no meshes).</summary>
        public DentResult? Hit(DentHit hit)
        {
            Planned? planned = Plan(hit);
            if (!planned.HasValue) return null;
            var result = new DentResult[1];
            IEnumerator steps = CrushSteps(planned.Value, result);
            while (steps.MoveNext()) { }
            return result[0];
        }

        /// <summary>
        /// The same crush as <see cref="Hit"/> as steps (about one struck mesh each) for a host that spreads a crash over frames: the
        /// spot bookkeeping happens now, the mesh work as the enumerator advances. Run a car's hits in order. Null when nothing dents.
        /// </summary>
        public IEnumerator HitSteps(DentHit hit, out DentResult[] result)
        {
            result = new DentResult[1];
            Planned? planned = Plan(hit);
            return planned.HasValue ? CrushSteps(planned.Value, result) : null;
        }

        /// <summary>Crush depth (m) at a model-frame point: what a door, lamp or pane there went through.</summary>
        public double CrushAt(Vec3 point)
        {
            double best = 0;
            foreach (Dent dent in dents)
            {
                Vec3 P = dent.Point, n = dent.Normal;
                double dx = point.X - P.X, dy = point.Y - P.Y, dz = point.Z - P.Z;
                double h = dx * n.X + dy * n.Y + dz * n.Z;
                if (h < -dent.Depth - 0.35) continue;
                double lateral = CrumpleMath.Footprint(dx - h * n.X, dy - h * n.Y, dz - h * n.Z, n, curve.WidthRatio);
                best = JsMath.Max(best, dent.Depth * CrumpleMath.Falloff(lateral / (dent.Radius * 1.15)));
            }
            return best;
        }

        /// <summary>Removes every dent and break (meshes back to their rest shape and place).</summary>
        public void Reset()
        {
            foreach (DentMesh record in records) record.Restore();
            spots.Clear();
            dents.Clear();
            broken.Clear();
        }
    }
}
