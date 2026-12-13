using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// The crumple deformer (<see cref="Crumple"/>, a port of vehicle-damage/crumple.js) on a Unity car model. Every submesh under
    /// the model root is one deformable part, as each glTF primitive is one three.js mesh in the browser: it is classified by the
    /// names from its node up to the root and its material (<see cref="CrumpleMath.Classify"/>), and its vertices are handed to the
    /// deformer in the JS model frame (x mirrored, triangle winding restored). A hit takes a world contact point, an outward
    /// normal and the crash's delta-v; the struck meshes are written to per-instance copies of the Unity meshes. Meshes must be
    /// readable.
    ///
    /// Live crashes go through <see cref="Queue"/> and <see cref="Pump"/> (the browser's dent backlog and dent queue,
    /// vehicle-render dent-queue.js): reports of one crash at one spot merge, the crush itself and the conversion of the struck
    /// parts back to Unity's frame run on a worker thread, one hit at a time in order, and the main thread only uploads the
    /// changed vertex ranges, a few milliseconds a frame at most. A submesh whose vertex range ends with a back-face twin of
    /// itself (the same positions with negated normals: how an importer draws a double-sided glTF material with correct back
    /// lighting) is crushed once and written to both halves, so the crumple's vertex budget matches the browser's.
    /// Upload fast path: a mesh whose vertex stream 0 is exactly position and normal (Float32 x3 each) gets the touched ranges
    /// through <see cref="Mesh.SetVertexBufferData{T}(T[], int, int, int, int, MeshUpdateFlags)"/>; any other layout gets whole-mesh
    /// SetVertices and SetNormals.
    /// Crash marks (crumple.js markCrumple, drawn by the browser's paint program): a mesh that carries a mark channel (TexCoord3 as
    /// UNorm8 x4, alone in its own vertex stream; the host's importer adds it, all zero, as vehicle-materials adds the `crumple`
    /// attribute) gets, on every body part drawn with a wear material (<see cref="WearMaterial"/>), the crush facing the hit in x
    /// and the bend in y, byte for byte as the browser's normalised Uint8 attribute, uploaded with the part's positions.
    /// </summary>
    public sealed class DentBinding
    {
        sealed class Part
        {
            public MeshFilter Filter;
            public Renderer Renderer;
            public int Sub;              // material slot (submesh index)
            public MeshState State;
            public int First, Count;     // vertex range of the submesh in the Unity mesh (front half when Twin)
            public bool Twin;            // the range continues with Count back-face twins
            public DentMesh Dent;
            public Matrix4x4 ToNode;     // Unity model space -> Unity node space
            public int Uploaded;         // Dent.Version last staged
            public bool Marks;           // carries crash marks (Dent.Marks) into the mesh's mark stream
        }

        sealed class MeshState
        {
            public MeshFilter Filter;
            public Mesh Source, Copy;
            public bool Fast;
            public PosNormal[] Stream;   // fast path staging (only the parts' ranges are written)
            public Vector3[] V, N;       // fallback staging (the whole mesh)
            public bool Dirty;           // fallback: a part changed since the last upload
            public int MarkStream = -1;  // the vertex stream holding only the crash marks (TexCoord3, UNorm8 x4), -1 for none
            public uint[] MarkData;      // its staging (the marked parts' ranges)
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PosNormal { public Vector3 P, N; }

        const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds |
            MeshUpdateFlags.DontResetBoneBounds;
        /// <summary>How far the copies' bounds reach past the rest shape (m): a dent never moves metal further.</summary>
        public const float BoundsSlackM = 0.8f;

        readonly Transform root;
        readonly List<Part> parts = new List<Part>();
        readonly List<MeshState> meshes = new List<MeshState>();
        readonly DentBacklog backlog = new DentBacklog();
        // Filled by the worker, read by the main thread only once the job is complete.
        List<Part> staged = new List<Part>(), workerStaged = new List<Part>();
        List<MeshState> stagedFallback = new List<MeshState>(), workerFallback = new List<MeshState>();
        int stagedNext;
        int stagedOffset;                // vertices of staged[stagedNext] already uploaded
        /// <summary>Vertices per upload call: a large body part goes up in pieces, so one part never blows a frame's budget.</summary>
        public const int UploadChunk = 8192;
        Task job;
        DentResult? jobResult;
        // Glass and lamps the crush broke (Crumple onBreak, on the worker), painted on the main thread once the job is collected.
        readonly Dictionary<DentMesh, Part> partOf = new Dictionary<DentMesh, Part>();
        readonly List<(Part part, DentMeshKind kind)> breaks = new List<(Part, DentMeshKind)>(), workerBreaks = new List<(Part, DentMeshKind)>();
        readonly List<string> brokenNames = new List<string>();
        double jobMax;
        bool prepared;

        public Crumple Crumple { get; }
        /// <summary>Largest distance any deformable vertex has moved from its rest place (m, model frame), as last uploaded.</summary>
        public double MaxDisplacementM { get; private set; }
        public int DeformableVertices { get; }
        public int Parts => parts.Count;
        /// <summary>Parts drawn with a back-face twin (crushed once, written twice).</summary>
        public int TwinParts { get; }
        /// <summary>Hits applied (a dent that moved metal, uploaded).</summary>
        public int Hits { get; private set; }
        /// <summary>The last hit's dent, once uploaded.</summary>
        public DentResult? LastResult { get; private set; }
        /// <summary>Reports waiting, a crush running or uploads left.</summary>
        public bool Busy => backlog.Count > 0 || job != null || stagedNext < staged.Count || stagedFallback.Count > 0;
        /// <summary>A crush is running on the worker right now.</summary>
        public bool Working => job != null && !job.IsCompleted;
        /// <summary>Panes cracked and lamps broken by the crush (crumple.js breakSurface: glass at 3 cm, lamps at 1.5 cm).</summary>
        public int CrackedPanes { get; private set; }
        public int BrokenLamps { get; private set; }
        /// <summary>The broken parts' node names, in the order they broke.</summary>
        public IReadOnlyList<string> BrokenNames => brokenNames;
        /// <summary>
        /// Called on the main thread for each pane or lamp the crush broke, after it is painted (cracked tint, or dark): the renderer,
        /// its material slot and the kind. A host holding lamp emission (CarkitVisual) keeps a broken lamp dark through it.
        /// </summary>
        public Action<Renderer, int, DentMeshKind> Broken;
        /// <summary>Parts that carry crash marks into their mesh.</summary>
        public int MarkedParts { get; }
        /// <summary>Worker milliseconds of the last crush (crumple and staging), off the main thread.</summary>
        public double LastWorkerMs { get; private set; }
        double workerMs;

        public DentBinding(Transform modelRoot, CrumpleTier tier = null, CrumpleCurve curve = null, ICollection<string> wheels = null)
        {
            root = modelRoot;
            var dents = new List<DentMesh>();
            var names = new List<string>();
            var material = new CrumpleMath.MaterialInfo[1];
            foreach (MeshFilter filter in modelRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var renderer = filter.GetComponent<MeshRenderer>();
                Material[] mats = renderer != null ? renderer.sharedMaterials : new Material[0];
                Vector3[] vertices = mesh.vertices, normals = mesh.normals;
                bool hasNormals = normals.Length == vertices.Length;
                Matrix4x4 toModel = modelRoot.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                MeshState state = null;
                int markStream = MarkStreamOf(mesh);
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var sub = mesh.GetSubMesh(s);
                    if (sub.topology != MeshTopology.Triangles || sub.vertexCount == 0) continue;
                    names.Clear();
                    names.Add(mesh.subMeshCount > 1 ? $"{mesh.name}_{s}" : mesh.name);
                    for (Transform t = filter.transform; t != null && t != modelRoot; t = t.parent) names.Add(t.name);
                    Material m = s < mats.Length ? mats[s] : null;
                    string materialName = m == null ? "" : m.name.Replace(" (Instance)", "");
                    bool transparent = m != null && m.HasProperty("_Surface") && m.GetFloat("_Surface") > 0.5f;
                    float opacity = m != null && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").a : 1f;
                    material[0] = new CrumpleMath.MaterialInfo(materialName, 0, transparent, opacity);
                    DentMeshKind? kind = CrumpleMath.Classify(names, material, wheels);
                    if (kind == null) continue;
                    int first = sub.firstVertex, count = sub.vertexCount;
                    bool twin = hasNormals && IsTwinned(vertices, normals, first, count);
                    if (twin) count /= 2;
                    var p = new float[count * 3];
                    var n = hasNormals ? new float[count * 3] : null;
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 v = toModel.MultiplyPoint3x4(vertices[first + i]);
                        p[i * 3] = -v.x; p[i * 3 + 1] = v.y; p[i * 3 + 2] = v.z;
                        if (n != null)
                        {
                            Vector3 w = toModel.MultiplyVector(normals[first + i]).normalized;
                            n[i * 3] = -w.x; n[i * 3 + 1] = w.y; n[i * 3 + 2] = w.z;
                        }
                    }
                    int[] tri = mesh.GetIndices(s, true);
                    var index = new List<int>(tri.Length);
                    for (int i = 0; i + 2 < tri.Length; i += 3)
                    {
                        int a = tri[i] - first, b = tri[i + 1] - first, c = tri[i + 2] - first;
                        if (twin && (a >= count || b >= count || c >= count)) continue; // the twin's triangles
                        // the mirror flipped the winding on import: swap two corners back
                        index.Add(a); index.Add(c); index.Add(b);
                    }
                    var dent = new DentMesh(names[0], kind.Value, p, n, index.ToArray());
                    dents.Add(dent);
                    if (state == null)
                    {
                        state = new MeshState { Filter = filter, Source = mesh, Fast = FastLayout(mesh), MarkStream = markStream };
                        meshes.Add(state);
                    }
                    // vehicle-materials: the paint program's meshes carry the marks; crumple.js marks no lining
                    bool marks = markStream >= 0 && kind.Value == DentMeshKind.Body && WearMaterial.Is(materialName);
                    if (marks) { dent.CarryMarks(); MarkedParts++; }
                    var bound = new Part
                    {
                        Filter = filter, Renderer = renderer, Sub = s, State = state, First = first, Count = count, Twin = twin, Dent = dent,
                        ToNode = toModel.inverse, Uploaded = dent.Version, Marks = marks,
                    };
                    parts.Add(bound);
                    partOf[dent] = bound;
                    DeformableVertices += count;
                    if (twin) TwinParts++;
                }
            }
            // crumple.js onBreak (visuals.js: glass cracks, a lamp goes dark); runs on the worker inside the crush
            Crumple = new Crumple(dents, tier, curve, (mesh, point, depth) =>
            {
                if (partOf.TryGetValue(mesh, out Part part)) workerBreaks.Add((part, mesh.Kind));
            });
        }

        // The second half of the range repeats the first with negated normals.
        static bool IsTwinned(Vector3[] v, Vector3[] n, int first, int count)
        {
            if (count < 6 || (count & 1) != 0) return false;
            int half = count / 2;
            for (int i = 0; i < half; i++)
            {
                if (v[first + i] != v[first + half + i]) return false;
                Vector3 a = n[first + i], b = n[first + half + i];
                if (Mathf.Abs(a.x + b.x) > 1e-4f || Mathf.Abs(a.y + b.y) > 1e-4f || Mathf.Abs(a.z + b.z) > 1e-4f) return false;
            }
            return true;
        }

        // The crash marks' stream: TexCoord3 as UNorm8 x4, the only attribute of its stream (4 bytes a vertex). -1 when absent.
        static int MarkStreamOf(Mesh mesh)
        {
            if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord3)) return -1;
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.TexCoord3);
            if (mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord3) != VertexAttributeFormat.UNorm8 ||
                mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord3) != 4 || mesh.GetVertexBufferStride(stream) != 4) return -1;
            return stream;
        }

        static bool FastLayout(Mesh mesh)
        {
            if (mesh.GetVertexBufferStride(0) != 24) return false;
            if (mesh.GetVertexAttributeStream(VertexAttribute.Position) != 0 || mesh.GetVertexAttributeOffset(VertexAttribute.Position) != 0) return false;
            if (mesh.GetVertexAttributeStream(VertexAttribute.Normal) != 0 || mesh.GetVertexAttributeOffset(VertexAttribute.Normal) != 12) return false;
            return mesh.GetVertexAttributeFormat(VertexAttribute.Position) == VertexAttributeFormat.Float32 &&
                mesh.GetVertexAttributeFormat(VertexAttribute.Normal) == VertexAttributeFormat.Float32 &&
                mesh.GetVertexAttributeDimension(VertexAttribute.Position) == 3 && mesh.GetVertexAttributeDimension(VertexAttribute.Normal) == 3;
        }

        /// <summary>A world point and outward world normal in the JS model frame.</summary>
        public (Vec3 point, Vec3 normal) ToModel(Vector3 worldPoint, Vector3 worldNormal)
        {
            Vector3 p = root.InverseTransformPoint(worldPoint);
            Vector3 n = root.InverseTransformDirection(worldNormal).normalized;
            return (new Vec3(-p.x, p.y, p.z), new Vec3(-n.x, n.y, n.z));
        }

        /// <summary>
        /// Makes the per-instance mesh copies and staging buffers now (at spawn) instead of in the frame of the first crash.
        /// </summary>
        public void Prepare()
        {
            prepared = true;
            foreach (MeshState state in meshes) Own(state);
            EnsureStaging();
        }

        void Own(MeshState state)
        {
            if (state.Copy != null) return;
            Mesh copy = Object.Instantiate(state.Source);
            copy.name = state.Source.name;
            copy.MarkDynamic();
            Bounds b = state.Source.bounds;
            b.Expand(BoundsSlackM * 2f);
            copy.bounds = b;
            state.Copy = copy;
            state.Filter.sharedMesh = copy;
        }

        // Main thread, before a crush starts: every buffer the worker writes exists.
        void EnsureStaging()
        {
            foreach (MeshState state in meshes)
            {
                if (state.MarkStream >= 0 && state.MarkData == null) state.MarkData = new uint[state.Source.vertexCount];
                if (state.Fast) { if (state.Stream == null) state.Stream = new PosNormal[state.Source.vertexCount]; }
                else if (state.V == null)
                {
                    state.V = state.Source.vertices;
                    state.N = state.Source.normals;
                }
            }
        }

        /// <summary>Queues a crush report (merged with a waiting report of the same crash and spot); <see cref="Pump"/> runs it.</summary>
        public void Queue(DentHit hit) => backlog.Push(hit);

        /// <summary>
        /// The main thread's share, once a frame: collects a finished crush, uploads changed parts for about
        /// <paramref name="budgetMs"/> (at least one per call, so a backlog always drains) and starts the next waiting crush on a
        /// worker. Returns the parts uploaded.
        /// </summary>
        public int Pump(double budgetMs = 2.0)
        {
            long start = Stopwatch.GetTimestamp();
            int uploaded = 0;
            if (job != null)
            {
                if (!job.IsCompleted) return 0;
                Task done = job;
                job = null;
                if (done.IsFaulted)
                {
                    Debug.LogException(done.Exception?.GetBaseException() ?? new Exception("dent job failed"));
                    workerStaged.Clear(); workerFallback.Clear(); jobResult = null;
                }
                breaks.AddRange(workerBreaks);
                workerBreaks.Clear();
                PaintBreaks();
                LastWorkerMs = workerMs;
                (staged, workerStaged) = (workerStaged, staged);
                (stagedFallback, workerFallback) = (workerFallback, stagedFallback);
                stagedNext = 0;
                stagedOffset = 0;
            }
            while (stagedNext < staged.Count)
            {
                Part part = staged[stagedNext];
                int total = part.Twin ? part.Count * 2 : part.Count;
                int count = Math.Min(UploadChunk, total - stagedOffset);
                Upload(part, stagedOffset, count);
                stagedOffset += count;
                if (stagedOffset >= total) { stagedNext++; stagedOffset = 0; }
                uploaded++;
                if (Elapsed(start) >= budgetMs) return uploaded;
            }
            while (stagedFallback.Count > 0)
            {
                MeshState state = stagedFallback[stagedFallback.Count - 1];
                stagedFallback.RemoveAt(stagedFallback.Count - 1);
                UploadWhole(state);
                uploaded++;
                if (Elapsed(start) >= budgetMs && stagedFallback.Count > 0) return uploaded;
            }
            if (staged.Count > 0 || jobResult.HasValue) Publish();
            if (backlog.TryShift(out DentHit hit)) Start(hit);
            return uploaded;
        }

        // Main thread: the breaks the last crush reported, painted (visuals.js onBreak: once per part).
        void PaintBreaks()
        {
            foreach (var (part, kind) in breaks)
            {
                if (part.Renderer == null) continue;
                if (kind == DentMeshKind.Glass) { BreakPaint.Crack(part.Renderer, part.Sub); CrackedPanes++; }
                else { BreakPaint.Darken(part.Renderer, part.Sub); BrokenLamps++; }
                brokenNames.Add(part.Filter != null ? part.Filter.name : part.Dent.Name);
                Broken?.Invoke(part.Renderer, part.Sub, kind);
            }
            breaks.Clear();
        }

        static double Elapsed(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

        void Publish()
        {
            staged.Clear();
            stagedNext = 0;
            stagedOffset = 0;
            MaxDisplacementM = Math.Max(MaxDisplacementM, jobMax);
            if (jobResult.HasValue) { LastResult = jobResult; Hits++; }
            jobResult = null;
        }

        void Start(DentHit hit)
        {
            EnsureStaging();
            job = Task.Run(() => Crush(hit));
        }

        // Worker: the crush, then every part it changed converted to Unity node space in the staging buffers.
        void Crush(DentHit hit)
        {
            long start = Stopwatch.GetTimestamp();
            jobResult = Crumple.Hit(hit);
            Stage();
            workerMs = Elapsed(start);
        }

        void Stage()
        {
            double max = 0;
            workerStaged.Clear();
            workerFallback.Clear();
            foreach (Part part in parts)
            {
                DentMesh d = part.Dent;
                if (d.Version == part.Uploaded) continue;
                part.Uploaded = d.Version;
                MeshState state = part.State;
                float[] p = d.Positions, n = d.Normals, rest = d.RestPositions;
                Vector3 offset = new Vector3((float)-d.Offset.X, (float)d.Offset.Y, (float)d.Offset.Z);
                Matrix4x4 toNode = part.ToNode;
                int twin = part.Twin ? part.Count : 0;
                for (int i = 0; i < part.Count; i++)
                {
                    var model = new Vector3(-p[i * 3], p[i * 3 + 1], p[i * 3 + 2]) + offset;
                    Vector3 position = toNode.MultiplyPoint3x4(model);
                    Vector3 normal = n != null ? toNode.MultiplyVector(new Vector3(-n[i * 3], n[i * 3 + 1], n[i * 3 + 2])).normalized : Vector3.zero;
                    double dx = p[i * 3] - rest[i * 3] + d.Offset.X, dy = p[i * 3 + 1] - rest[i * 3 + 1] + d.Offset.Y, dz = p[i * 3 + 2] - rest[i * 3 + 2] + d.Offset.Z;
                    double moved = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (moved > max) max = moved;
                    int at = part.First + i;
                    if (state.Fast)
                    {
                        state.Stream[at] = new PosNormal { P = position, N = normal };
                        if (twin > 0) state.Stream[at + twin] = new PosNormal { P = position, N = -normal };
                    }
                    else
                    {
                        state.V[at] = position;
                        if (n != null && state.N.Length == state.V.Length) state.N[at] = normal;
                        if (twin > 0)
                        {
                            state.V[at + twin] = position;
                            if (n != null && state.N.Length == state.V.Length) state.N[at + twin] = -normal;
                        }
                    }
                }
                if (part.Marks) StageMarks(part);
                if (state.Fast) workerStaged.Add(part);
                else if (!state.Dirty) { state.Dirty = true; workerFallback.Add(state); }
            }
            jobMax = max;
        }

        // Worker: a marked part's crash marks (x, y bytes) into the mark stream's staging, and its twin's.
        static void StageMarks(Part part)
        {
            byte[] marks = part.Dent.Marks;
            uint[] data = part.State.MarkData;
            if (marks == null || data == null) return;
            int twin = part.Twin ? part.Count : 0;
            for (int i = 0; i < part.Count; i++)
            {
                uint value = marks[i * 2] | (uint)marks[i * 2 + 1] << 8;
                data[part.First + i] = value;
                if (twin > 0) data[part.First + i + twin] = value;
            }
        }

        // Main thread: one part's range (and its twin) into the copy's vertex stream 0 (and its marks into the mark stream).
        // A part's range (its back-face twins follow it) goes up from `offset` for `count` vertices.
        void Upload(Part part, int offset, int count)
        {
            MeshState state = part.State;
            Own(state);
            int first = part.First + offset;
            state.Copy.SetVertexBufferData(state.Stream, first, first, count, 0, UploadFlags);
            if (part.Marks && state.MarkData != null) state.Copy.SetVertexBufferData(state.MarkData, first, first, count, state.MarkStream, UploadFlags);
        }

        void UploadWhole(MeshState state)
        {
            Own(state);
            state.Dirty = false;
            state.Copy.SetVertices(state.V);
            if (state.N.Length == state.V.Length) state.Copy.SetNormals(state.N);
            if (state.MarkData != null) state.Copy.SetVertexBufferData(state.MarkData, 0, 0, state.MarkData.Length, state.MarkStream, UploadFlags);
            state.Copy.RecalculateBounds();
        }

        /// <summary>Runs every waiting crush and upload now (blocking): tests, a smoke's measurement, a replay.</summary>
        public void Flush()
        {
            for (int guard = 0; guard < 100000 && Busy; guard++)
            {
                try { job?.Wait(); } catch (AggregateException) { } // Pump logs it
                Pump(double.PositiveInfinity);
            }
        }

        /// <summary>Crushes at once and writes the struck meshes back (blocking). Null when nothing dents.</summary>
        public DentResult? Hit(DentHit hit)
        {
            Flush();
            int before = Hits;
            Start(hit);
            Flush();
            return Hits > before ? LastResult : null;
        }

        /// <summary>A crush through the queue, waiting frame by frame until it is uploaded.</summary>
        public IEnumerator HitOverFrames(DentHit hit, Action<DentResult?> done = null)
        {
            int before = Hits;
            Queue(hit);
            while (Busy)
            {
                Pump();
                yield return null;
            }
            done?.Invoke(Hits > before ? LastResult : null);
        }

        public void Reset()
        {
            try { job?.Wait(); } catch (AggregateException) { }
            job = null;
            backlog.Clear();
            staged.Clear();
            stagedFallback.Clear();
            workerStaged.Clear();
            workerFallback.Clear();
            stagedNext = 0;
            stagedOffset = 0;
            jobResult = null;
            Crumple.Reset();
            breaks.Clear();
            workerBreaks.Clear();
            if (brokenNames.Count > 0)
                foreach (Part part in parts)
                    if (part.Renderer != null && (part.Dent.Kind == DentMeshKind.Glass || part.Dent.Kind == DentMeshKind.Lamp))
                        part.Renderer.SetPropertyBlock(null, part.Sub);
            brokenNames.Clear();
            CrackedPanes = BrokenLamps = 0;
            foreach (MeshState state in meshes)
            {
                state.Filter.sharedMesh = state.Source;
                if (state.Copy != null) { if (Application.isPlaying) Object.Destroy(state.Copy); else Object.DestroyImmediate(state.Copy); }
                state.Copy = null;
                state.Stream = null;
                state.MarkData = null;
                state.V = state.N = null;
                state.Dirty = false;
            }
            foreach (Part part in parts) part.Uploaded = part.Dent.Version;
            MaxDisplacementM = 0;
            LastResult = null;
            if (prepared) Prepare();
        }
    }
}
