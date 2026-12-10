using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>The input of one tile's generation: its own sources, the 3×3 ring's other sources, blocked areas and footprints.</summary>
    public sealed class CoverTileInput
    {
        public string TileId;
        /// <summary>Sources owned by this tile; only these make rails.</summary>
        public List<CoverSource> Own = new List<CoverSource>();
        /// <summary>Sources of the 8 neighbour tiles: they clip rails and shade masks, so the result never depends on load order.</summary>
        public List<CoverSource> Neighbours = new List<CoverSource>();
        /// <summary>Areas nobody stands in (water beds, world borders): rails are clipped out of them.</summary>
        public List<Obb2> Blocked = new List<Obb2>();
        /// <summary>Building footprints: a face whose outward probe lands inside one is an interior face and is dropped; nothing is generated inside.</summary>
        public List<Obb2> Interiors = new List<Obb2>();
        /// <summary>The walkable floor height at (x, z); null means 0.</summary>
        public Func<double, double, double> FloorAt;
        /// <summary>True inside a drivable lane (slot flag onRoad; the query rejects those unless the road is closed).</summary>
        public Func<double, double, bool> OnRoad;
    }

    /// <summary>
    /// Builds one tile's rails and slots (COVER_PLAN §5.2), pure and deterministic: sources sorted by id, positions rounded to
    /// millimetres with floor(x + 0.5), outputs sorted by id, no trig. Steps: normalise and filter sources, merge coplanar
    /// touching panel faces, drop interior faces, offset stand lines, clip them against inflated boxes, merge collinear
    /// pieces into rails, classify (class, ends, vaultable), place slots, build sector masks, apply sub-cell caps.
    /// </summary>
    public sealed class CoverGenerator
    {
        readonly CoverConfig cfg;

        public CoverGenerator(CoverConfig config) { cfg = config ?? new CoverConfig(); }

        sealed class Face
        {
            public int Src, FaceIdx;
            public double Nx, Nz, D, S0, S1, Top, Base;
            public CoverUse Use;
            public List<int> Members;
            public double Tx => -Nz;
            public double Tz => Nx;
        }

        sealed class Piece
        {
            public Face Face;
            public double S0, S1, Floor, Lip;
            public RailClass Cls;
            public double Ax, Az, Bx, Bz; // stand line end points
        }

        List<CoverSource> all;
        BoxIndex index;
        CoverTileInput input;
        readonly List<int> scratch = new List<int>();
        readonly List<int> scratch2 = new List<int>();

        double Floor(double x, double z) => input.FloorAt?.Invoke(x, z) ?? 0.0;

        /// <summary>True when a standing capsule at (x, z) would overlap a source (inflated by <paramref name="inflate"/>), a blocked area or a footprint.</summary>
        bool Obstructed(double x, double z, double floorY, double inflate)
        {
            foreach (var b in input.Blocked) if (CoverMath.Inside(x, z, b, inflate)) return true;
            foreach (var b in input.Interiors) if (CoverMath.Inside(x, z, b)) return true;
            index.Query(x - inflate, z - inflate, x + inflate, z + inflate, scratch2, false);
            foreach (int i in scratch2)
            {
                var s = all[i];
                if (!IsObstacle(s, floorY)) continue;
                if (CoverMath.Inside(x, z, s.Box, inflate)) return true;
            }
            return false;
        }

        bool IsObstacle(CoverSource s, double floorY) =>
            s.Use != CoverUse.None && s.Y0 < floorY + cfg.heights.capsuleHeight && s.Y1 > floorY + cfg.heights.stepHeight;

        readonly List<(double a, double b)> spans = new List<(double, double)>();

        /// <summary>
        /// How far solid obstacles continue from (x, z) along the unit direction (dx, dz), up to <paramref name="max"/>: the
        /// union of the obstacles' spans on that segment, followed from 0 across gaps under 5 cm.
        /// </summary>
        double SolidDepth(double x, double z, double dx, double dz, double max, double floorY)
        {
            double ex = x + dx * max, ez = z + dz * max;
            index.QuerySegment(x, z, ex, ez, 0.01, scratch2, false); // the spans are sorted below
            spans.Clear();
            foreach (int i in scratch2)
            {
                var s = all[i];
                if (!IsObstacle(s, floorY)) continue;
                if (CoverMath.ClipSegment(x, z, ex, ez, s.Box, out double te, out double tx) && tx > te) spans.Add((te * max, tx * max));
            }
            spans.Sort((p, q) => p.a != q.a ? p.a.CompareTo(q.a) : p.b.CompareTo(q.b));
            double reach = 0;
            foreach (var (a, b) in spans)
            {
                if (a > reach + 0.05) break;
                if (b > reach) reach = b;
            }
            return Math.Min(reach, max);
        }

        /// <summary>Inside a source that rises above step height (no inflation): the "is there a body behind this face" probe.</summary>
        bool Solid(double x, double z, double floorY)
        {
            index.Query(x, z, x, z, scratch2, false);
            foreach (int i in scratch2)
            {
                var s = all[i];
                if (IsObstacle(s, floorY) && CoverMath.Inside(x, z, s.Box)) return true;
            }
            return false;
        }

        public CoverTile Build(CoverTileInput tileInput)
        {
            input = tileInput;
            var g = cfg.generation;
            var tile = new CoverTile { Id = input.TileId };
            var st = tile.Stats;

            var own = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in input.Own) own.Add(s.Id);
            var merged = new List<CoverSource>(input.Own);
            merged.AddRange(input.Neighbours);
            all = CoverSources.Sorted(merged);
            index = new BoxIndex(g.cell);
            idIndex.Clear();
            ownRail = null;
            for (int i = 0; i < all.Count; i++) { index.Add(i, all[i].Box); idIndex[all[i].Id] = i; }

            // 1. Faces from the tile's own kept sources.
            var faces = new List<Face>();
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                if (!own.Contains(s.Id)) continue;
                st.Sources++;
                var f = CoverSources.Filter(s, Floor(s.Box.Cx, s.Box.Cz), cfg);
                switch (f)
                {
                    case SourceFilter.Kept: st.Kept++; break;
                    case SourceFilter.Pitched: st.Pitched++; continue;
                    case SourceFilter.Raised: st.Raised++; continue;
                    case SourceFilter.Short: st.Short++; continue;
                    case SourceFilter.Pole: st.Poles++; continue;
                    default: continue;
                }
                AddFaces(faces, i, s);
            }
            st.Faces = faces.Count;

            // 2. Merge coplanar touching panel faces.
            var groups = MergeFaces(faces);
            st.MergedFaces = groups.Count;

            // 3-5. Interior faces, stand lines, clipping, height class.
            var pieces = new List<Piece>();
            foreach (var face in groups)
            {
                double mx = face.Nx * face.D + face.Tx * (face.S0 + face.S1) / 2, mz = face.Nz * face.D + face.Tz * (face.S0 + face.S1) / 2;
                double px = mx + face.Nx * g.cornerProbe, pz = mz + face.Nz * g.cornerProbe;
                bool interior = false;
                foreach (var b in input.Interiors) if (CoverMath.Inside(px, pz, b)) { interior = true; break; }
                if (interior) { st.InteriorFaces++; continue; }
                ClipFace(face, pieces);
            }
            st.Pieces = pieces.Count;

            // 6. Merge collinear pieces into rails.
            var rails = MergePieces(pieces);

            // 7-9. Classify, slots, masks.
            var slots = new List<Slot>();
            foreach (var r in rails) Classify(r);
            AssignRailIds(rails);
            foreach (var r in rails) PlaceSlots(r, slots);

            // Sub-cell caps.
            ApplyCaps(slots, st);

            rails.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            slots.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            tile.Rails = rails;
            tile.Slots = slots;
            st.Rails = rails.Count;
            st.Slots = slots.Count;
            st.Bytes = rails.Count * 160L + slots.Count * 200L;
            foreach (var r in rails) foreach (var id in r.SourceIds) st.Bytes += 8 + 2L * id.Length;
            input = null;
            return tile;
        }

        void AddFaces(List<Face> faces, int i, CoverSource s)
        {
            var b = s.Box;
            double cu = b.Cx * b.Ux + b.Cz * b.Uz, cv = b.Cx * b.Vx + b.Cz * b.Vz;
            // +u, -u, +v, -v. The tangent is (-nz, nx); s ranges are along it.
            Add(faces, i, s, 0, b.Ux, b.Uz, cu + b.Hu, b.Cx * b.Vx + b.Cz * b.Vz, b.Hv);
            Add(faces, i, s, 1, -b.Ux, -b.Uz, -cu + b.Hu, -(b.Cx * b.Vx + b.Cz * b.Vz), b.Hv);
            Add(faces, i, s, 2, b.Vx, b.Vz, cv + b.Hv, -cu, b.Hu);
            Add(faces, i, s, 3, -b.Vx, -b.Vz, -cv + b.Hv, cu, b.Hu);
        }

        static void Add(List<Face> faces, int src, CoverSource s, int faceIdx, double nx, double nz, double d, double sMid, double half)
        {
            if (2 * half < 0.05) return;
            faces.Add(new Face { Src = src, FaceIdx = faceIdx, Nx = nx, Nz = nz, D = d, S0 = sMid - half, S1 = sMid + half, Top = s.Y1, Base = s.Y0, Use = s.Use });
        }

        static int Find(int[] parent, int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
        static void Union(int[] parent, int a, int b) { a = Find(parent, a); b = Find(parent, b); if (a == b) return; if (a < b) parent[b] = a; else parent[a] = b; }

        List<Face> MergeFaces(List<Face> faces)
        {
            var g = cfg.generation;
            var parent = new int[faces.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            var fi = new BoxIndex(4);
            for (int i = 0; i < faces.Count; i++)
            {
                var f = faces[i];
                Ends(f, f.S0, f.S1, f.D, out double ax, out double az, out double bx, out double bz);
                fi.Add(i, Math.Min(ax, bx), Math.Min(az, bz), Math.Max(ax, bx), Math.Max(az, bz));
            }
            var cand = new List<int>();
            for (int i = 0; i < faces.Count; i++)
            {
                var f = faces[i];
                Ends(f, f.S0, f.S1, f.D, out double ax, out double az, out double bx, out double bz);
                fi.QuerySegment(ax, az, bx, bz, g.panelMergeGap, cand);
                foreach (int j in cand)
                {
                    if (j <= i) continue;
                    var o = faces[j];
                    if (o.Use != f.Use || f.Nx * o.Nx + f.Nz * o.Nz < g.panelMergeCos) continue;
                    if (Math.Abs(f.Top - o.Top) > g.panelMergeHeight) continue;
                    Ends(o, o.S0, o.S1, o.D, out double oax, out double oaz, out double obx, out double obz);
                    if (Math.Abs(f.Nx * oax + f.Nz * oaz - f.D) > g.panelMergeOffset || Math.Abs(f.Nx * obx + f.Nz * obz - f.D) > g.panelMergeOffset) continue;
                    double s0 = f.Tx * oax + f.Tz * oaz, s1 = f.Tx * obx + f.Tz * obz;
                    double lo = Math.Min(s0, s1), hi = Math.Max(s0, s1);
                    if (Math.Max(lo - f.S1, f.S0 - hi) > g.panelMergeGap) continue;
                    Union(parent, i, j);
                }
            }
            var groups = new List<Face>();
            var byRoot = new Dictionary<int, Face>();
            for (int i = 0; i < faces.Count; i++)
            {
                int r = Find(parent, i);
                var f = faces[i];
                if (!byRoot.TryGetValue(r, out var g0))
                {
                    var rep = faces[r];
                    g0 = new Face { Src = rep.Src, FaceIdx = rep.FaceIdx, Nx = rep.Nx, Nz = rep.Nz, D = rep.D, S0 = double.PositiveInfinity, S1 = double.NegativeInfinity, Top = double.PositiveInfinity, Base = double.PositiveInfinity, Use = rep.Use, Members = new List<int>() };
                    byRoot[r] = g0;
                    groups.Add(g0);
                }
                Ends(f, f.S0, f.S1, f.D, out double ax, out double az, out double bx, out double bz);
                double s0 = g0.Tx * ax + g0.Tz * az, s1 = g0.Tx * bx + g0.Tz * bz;
                g0.S0 = Math.Min(g0.S0, Math.Min(s0, s1));
                g0.S1 = Math.Max(g0.S1, Math.Max(s0, s1));
                g0.Top = Math.Min(g0.Top, f.Top);
                g0.Base = Math.Min(g0.Base, f.Base);
                if (!g0.Members.Contains(f.Src)) g0.Members.Add(f.Src);
            }
            return groups;
        }

        static void Ends(Face f, double s0, double s1, double d, out double ax, out double az, out double bx, out double bz)
        {
            ax = f.Nx * d + f.Tx * s0; az = f.Nz * d + f.Tz * s0;
            bx = f.Nx * d + f.Tx * s1; bz = f.Nz * d + f.Tz * s1;
        }

        void ClipFace(Face face, List<Piece> pieces)
        {
            var g = cfg.generation;
            double off = face.D + g.wallOffset;
            Ends(face, face.S0, face.S1, off, out double ax, out double az, out double bx, out double bz);
            double len = face.S1 - face.S0;
            double floorMid = Floor((ax + bx) / 2, (az + bz) / 2);
            var keep = new List<double[]> { new[] { 0.0, 1.0 } };
            index.QuerySegment(ax, az, bx, bz, g.clipInflate + 1e-6, scratch);
            foreach (int k in scratch)
            {
                var s = all[k];
                if (!IsObstacle(s, floorMid)) continue;
                if (CoverMath.ClipSegment(ax, az, bx, bz, s.Box.Inflated(g.clipInflate), out double te, out double tx)) Cut(keep, te, tx);
            }
            foreach (var b in input.Blocked)
                if (CoverMath.ClipSegment(ax, az, bx, bz, b.Inflated(g.clipInflate), out double te, out double tx)) Cut(keep, te, tx);
            foreach (var b in input.Interiors)
                if (CoverMath.ClipSegment(ax, az, bx, bz, b, out double te, out double tx)) Cut(keep, te, tx);
            foreach (var iv in keep)
            {
                double s0 = face.S0 + iv[0] * len, s1 = face.S0 + iv[1] * len;
                if (s1 - s0 < g.minRail) continue;
                Ends(face, s0, s1, off, out double pax, out double paz, out double pbx, out double pbz);
                double fl = Floor((pax + pbx) / 2, (paz + pbz) / 2);
                double lip = face.Top - fl;
                if (lip < cfg.heights.ignoreBelow) continue;
                var cls = face.Use == CoverUse.Conceal || lip < cfg.LowLip ? RailClass.Conceal : lip < cfg.heights.lowMax ? RailClass.Low : RailClass.High;
                pieces.Add(new Piece { Face = face, S0 = s0, S1 = s1, Floor = fl, Lip = lip, Cls = cls, Ax = pax, Az = paz, Bx = pbx, Bz = pbz });
            }
        }

        static void Cut(List<double[]> keep, double te, double tx)
        {
            for (int i = keep.Count - 1; i >= 0; i--)
            {
                var iv = keep[i];
                if (tx <= iv[0] || te >= iv[1]) continue;
                keep.RemoveAt(i);
                if (tx < iv[1]) keep.Insert(i, new[] { tx, iv[1] });
                if (te > iv[0]) keep.Insert(i, new[] { iv[0], te });
            }
        }

        List<Rail> MergePieces(List<Piece> pieces)
        {
            var g = cfg.generation;
            var parent = new int[pieces.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            var pi = new BoxIndex(4);
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                pi.Add(i, Math.Min(p.Ax, p.Bx), Math.Min(p.Az, p.Bz), Math.Max(p.Ax, p.Bx), Math.Max(p.Az, p.Bz));
            }
            var cand = new List<int>();
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                var f = p.Face;
                pi.QuerySegment(p.Ax, p.Az, p.Bx, p.Bz, g.mergeGap, cand);
                foreach (int j in cand)
                {
                    if (j <= i) continue;
                    var o = pieces[j];
                    if (o.Cls != p.Cls || f.Nx * o.Face.Nx + f.Nz * o.Face.Nz < g.mergeCos) continue;
                    double line = f.D + g.wallOffset;
                    if (Math.Abs(f.Nx * o.Ax + f.Nz * o.Az - line) > g.mergeOffset || Math.Abs(f.Nx * o.Bx + f.Nz * o.Bz - line) > g.mergeOffset) continue;
                    double s0 = f.Tx * o.Ax + f.Tz * o.Az, s1 = f.Tx * o.Bx + f.Tz * o.Bz;
                    double lo = Math.Min(s0, s1), hi = Math.Max(s0, s1);
                    if (Math.Max(lo - p.S1, p.S0 - hi) > g.mergeGap) continue;
                    Union(parent, i, j);
                }
            }
            var rails = new List<Rail>();
            var byRoot = new Dictionary<int, (Piece rep, double s0, double s1, double top, double floor, SortedSet<string> ids)>();
            var order = new List<int>();
            for (int i = 0; i < pieces.Count; i++)
            {
                int r = Find(parent, i);
                var p = pieces[i];
                var rep = pieces[r];
                var f = rep.Face;
                double s0 = f.Tx * p.Ax + f.Tz * p.Az, s1 = f.Tx * p.Bx + f.Tz * p.Bz;
                if (!byRoot.TryGetValue(r, out var acc))
                {
                    acc = (rep, double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, rep.Floor, new SortedSet<string>(StringComparer.Ordinal));
                    order.Add(r);
                }
                acc.s0 = Math.Min(acc.s0, Math.Min(s0, s1));
                acc.s1 = Math.Max(acc.s1, Math.Max(s0, s1));
                acc.top = Math.Min(acc.top, p.Face.Top);
                foreach (int m in p.Face.Members) acc.ids.Add(all[m].Id);
                byRoot[r] = acc;
            }
            foreach (int r in order)
            {
                var acc = byRoot[r];
                var f = acc.rep.Face;
                double line = f.D + cfg.generation.wallOffset;
                Ends(f, acc.s0, acc.s1, line, out double ax, out double az, out double bx, out double bz);
                double fl = Floor((ax + bx) / 2, (az + bz) / 2);
                var src = all[f.Src];
                rails.Add(new Rail
                {
                    Tile = input.TileId,
                    Id = $"{input.TileId}:{src.Id}:f{f.FaceIdx}",
                    SourceIds = new List<string>(acc.ids).ToArray(),
                    AxMm = CoverMath.Mm(ax), AzMm = CoverMath.Mm(az), BxMm = CoverMath.Mm(bx), BzMm = CoverMath.Mm(bz),
                    YMm = CoverMath.Mm(fl), TopMm = CoverMath.Mm(acc.top),
                    Nx = CoverMath.Q4(f.Nx), Nz = CoverMath.Q4(f.Nz),
                    Cls = acc.rep.Cls, Kind = src.Kind,
                });
            }
            return rails;
        }

        static void AssignRailIds(List<Rail> rails)
        {
            var groups = new Dictionary<string, List<Rail>>(StringComparer.Ordinal);
            foreach (var r in rails)
            {
                if (!groups.TryGetValue(r.Id, out var l)) groups[r.Id] = l = new List<Rail>();
                l.Add(r);
            }
            foreach (var kv in groups)
            {
                if (kv.Value.Count < 2) continue;
                kv.Value.Sort((a, b) => a.AxMm != b.AxMm ? a.AxMm.CompareTo(b.AxMm) : a.AzMm != b.AzMm ? a.AzMm.CompareTo(b.AzMm) : a.BxMm.CompareTo(b.BxMm));
                for (int i = 0; i < kv.Value.Count; i++) kv.Value[i].Id = kv.Key + ":" + i;
            }
        }

        void Classify(Rail r)
        {
            var g = cfg.generation;
            r.EndA = EndOf(r, r.Ax, r.Az, -r.Tx, -r.Tz);
            r.EndB = EndOf(r, r.Bx, r.Bz, r.Tx, r.Tz);
            r.Vaultable = false;
            r.DepthMm = 0;
            if (r.Cls != RailClass.Low || r.Lip > cfg.heights.vaultTop) return;
            double depth = 0;
            bool ok = true;
            double len = r.Length;
            foreach (double q in new[] { 0.25, 0.5, 0.75 })
            {
                r.PointAt(len * q, out double x, out double z);
                double fx = x - r.Nx * g.wallOffset, fz = z - r.Nz * g.wallOffset;
                double d = SolidDepth(fx, fz, -r.Nx, -r.Nz, cfg.heights.vaultDepth + 0.15, r.Y);
                depth = Math.Max(depth, d);
                double lx = fx - r.Nx * (d + g.wallOffset), lz = fz - r.Nz * (d + g.wallOffset);
                if (CoverMath.Mm(d) > CoverMath.Mm(cfg.heights.vaultDepth) || Obstructed(lx, lz, r.Y, cfg.heights.capsuleRadius)) { ok = false; break; }
            }
            r.DepthMm = CoverMath.Mm(depth);
            r.Vaultable = ok;
        }

        EndKind EndOf(Rail r, double ex, double ez, double ox, double oz)
        {
            var g = cfg.generation;
            if (Obstructed(ex + ox * g.cornerProbe, ez + oz * g.cornerProbe, r.Y, g.clipInflate)) return EndKind.Concave;
            // The wall surface at this end, then a point 0.6 m behind it just inside the end: a body there means a corner to wrap.
            double fx = ex - r.Nx * g.wallOffset, fz = ez - r.Nz * g.wallOffset;
            bool body = Solid(fx - r.Nx * g.cornerProbe - ox * 0.05, fz - r.Nz * g.cornerProbe - oz * 0.05, r.Y);
            bool room = !Obstructed(fx + ox * g.wallOffset - r.Nx * g.cornerProbe, fz + oz * g.wallOffset - r.Nz * g.cornerProbe, r.Y, g.clipInflate - 0.01);
            return body && room ? EndKind.Convex : EndKind.Open;
        }

        void PlaceSlots(Rail r, List<Slot> slots)
        {
            if (r.Cls == RailClass.Conceal) return;
            var g = cfg.generation;
            double len = r.Length;
            var ts = new List<(double t, bool end)>();
            if (r.Kind == SourceKind.Prop || len <= 2 * g.endInset) ts.Add((len / 2, false));
            else
            {
                double a = g.endInset, b = len - g.endInset, span = b - a;
                ts.Add((a, true));
                double spacing = r.Cls == RailClass.Low ? g.slotSpacing : g.highWallSlotEvery;
                int n = Math.Max(1, (int)Math.Floor(span / spacing + 0.5));
                for (int i = 1; i < n; i++) ts.Add((a + span * i / n, false));
                if (span > 1e-9) ts.Add((b, true));
            }
            foreach (var (t, end) in ts)
            {
                r.PointAt(t, out double x, out double z);
                double fl = Floor(x, z);
                if (Obstructed(x, z, fl, cfg.heights.capsuleRadius - 0.01)) continue;
                var s = MakeSlot(r, t, x, z, fl, end);
                slots.Add(s);
            }
        }

        Slot MakeSlot(Rail r, double t, double x, double z, double floorY, bool end)
        {
            var g = cfg.generation;
            int tMm = CoverMath.Mm(t);
            string src = r.SourceIds[0];
            var s = new Slot
            {
                Id = r.Id + ":" + CoverMath.Hex8(CoverMath.Hash(src + "@" + tMm)),
                RailId = r.Id, SourceId = src, Tile = r.Tile, TMm = tMm,
                XMm = CoverMath.Mm(x), YMm = CoverMath.Mm(floorY), ZMm = CoverMath.Mm(z),
                Nx = r.Nx, Nz = r.Nz, Cls = r.Cls, Kind = r.Kind,
                LipMm = r.TopMm - CoverMath.Mm(floorY),
            };
            s.KeepRank = CoverMath.Rank(s.Id);
            s.HidePosture = s.Lip >= cfg.HighLip ? "high-hide" : "low-hide";
            bool nearA = t <= g.peekReach && r.EndA != EndKind.Concave, nearB = r.Length - t <= g.peekReach && r.EndB != EndKind.Concave;
            double lateral = cfg.Posture("lean").lateral;
            if (nearA) { s.HasPeekA = true; s.PeekAxMm = CoverMath.Mm(r.Ax - r.Tx * lateral); s.PeekAzMm = CoverMath.Mm(r.Az - r.Tz * lateral); }
            if (nearB) { s.HasPeekB = true; s.PeekBxMm = CoverMath.Mm(r.Bx + r.Tx * lateral); s.PeekBzMm = CoverMath.Mm(r.Bz + r.Tz * lateral); }
            s.PeekOver = r.Cls == RailClass.Low;
            s.Flags.Corner = end && ((t <= g.endInset + 1e-9 && r.EndA != EndKind.Concave) || (r.Length - t <= g.endInset + 1e-9 && r.EndB != EndKind.Concave));
            s.Flags.Point = r.Kind == SourceKind.Prop;
            s.Flags.OnRoad = input?.OnRoad?.Invoke(s.X, s.Z) ?? false;
            s.Priority = end ? 0 : (r.Kind == SourceKind.Prop || r.Kind == SourceKind.Vehicle) ? 1 : r.Cls == RailClass.Low ? 2 : 3;
            var occluders = new List<CoverSource>();
            // Unsorted: occluders only feed any-of ray tests, so their order cannot change a mask bit.
            index.Query(s.X - g.maskRadius, s.Z - g.maskRadius, s.X + g.maskRadius, s.Z + g.maskRadius, scratch, false);
            // The slot's own sources first: they decide most rays.
            var own = OwnSet(r);
            for (int pass = 0; pass < 2; pass++)
                foreach (int i in scratch)
                {
                    var o = all[i];
                    if (own.Contains(i) != (pass == 0) || !o.StopsBullets) continue;
                    // Own sources always; others only when their box comes within maskRadius of the slot (§5.2 step 9).
                    if (pass == 1 && !CoverMath.Inside(s.X, s.Z, o.Box, g.maskRadius)) continue;
                    occluders.Add(o);
                }
            CoverMasks.Build(s, occluders, cfg);
            return s;
        }

        Rail ownRail;
        readonly HashSet<int> ownSet = new HashSet<int>();
        readonly Dictionary<string, int> idIndex = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>The source indices of a rail (cached for the rail being filled).</summary>
        HashSet<int> OwnSet(Rail r)
        {
            if (ownRail == r) return ownSet;
            ownRail = r;
            ownSet.Clear();
            foreach (var id in r.SourceIds) if (idIndex.TryGetValue(id, out int i)) ownSet.Add(i);
            return ownSet;
        }

        void ApplyCaps(List<Slot> slots, CoverTileStats st)
        {
            var g = cfg.generation;
            var cells = new SortedDictionary<long, List<Slot>>();
            foreach (var s in slots)
            {
                long k = BoxIndex.Key((int)Math.Floor(s.X / g.subCell), (int)Math.Floor(s.Z / g.subCell));
                if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<Slot>();
                l.Add(s);
            }
            slots.Clear();
            foreach (var l in cells.Values)
            {
                l.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : string.CompareOrdinal(a.Id, b.Id));
                for (int i = 0; i < l.Count; i++)
                {
                    if (i < g.subCellCap) slots.Add(l[i]);
                    else st.Capped++;
                }
            }
        }
    }
}
