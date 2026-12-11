using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// The crumple deformer (<see cref="Crumple"/>, a port of vehicle-damage/crumple.js) on a Unity car model. Every submesh under
    /// the model root is one deformable part, as each glTF primitive is one three.js mesh in the browser: it is classified by the
    /// names from its node up to the root and its material (<see cref="CrumpleMath.Classify"/>), and its vertices are handed to the
    /// deformer in the JS model frame (x mirrored, triangle winding restored). A hit takes a world contact point, an outward
    /// normal and the crash's delta-v; the struck meshes are written back to per-instance copies of the Unity meshes.
    /// Meshes must be readable.
    /// </summary>
    public sealed class DentBinding
    {
        sealed class Part
        {
            public MeshFilter Filter;
            public Mesh Mesh;            // per-instance copy once written
            public int First, Count;     // vertex range of the submesh in the Unity mesh
            public DentMesh Dent;
            public Matrix4x4 ToModel, ToNode; // Unity node space <-> Unity model space
        }

        readonly Transform root;
        readonly List<Part> parts = new List<Part>();
        readonly Dictionary<MeshFilter, Mesh> owned = new Dictionary<MeshFilter, Mesh>();
        readonly Dictionary<Mesh, (Vector3[] v, Vector3[] n)> buffers = new Dictionary<Mesh, (Vector3[], Vector3[])>();

        public Crumple Crumple { get; }
        /// <summary>Largest distance any deformable vertex has moved from its rest place (m, model frame).</summary>
        public double MaxDisplacementM { get; private set; }
        public int DeformableVertices { get; }
        public int Parts => parts.Count;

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
                Matrix4x4 toModel = modelRoot.worldToLocalMatrix * filter.transform.localToWorldMatrix;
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
                    var p = new float[count * 3];
                    var n = normals.Length == vertices.Length ? new float[count * 3] : null;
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
                    var index = new int[tri.Length];
                    for (int i = 0; i + 2 < tri.Length; i += 3)
                    {
                        // the mirror flipped the winding on import: swap two corners back
                        index[i] = tri[i] - first; index[i + 1] = tri[i + 2] - first; index[i + 2] = tri[i + 1] - first;
                    }
                    var dent = new DentMesh(names[0], kind.Value, p, n, index);
                    dents.Add(dent);
                    parts.Add(new Part { Filter = filter, Mesh = mesh, First = first, Count = count, Dent = dent, ToModel = toModel, ToNode = toModel.inverse });
                    DeformableVertices += count;
                }
            }
            Crumple = new Crumple(dents, tier, curve);
        }

        /// <summary>A world point and outward world normal in the JS model frame.</summary>
        public (Vec3 point, Vec3 normal) ToModel(Vector3 worldPoint, Vector3 worldNormal)
        {
            Vector3 p = root.InverseTransformPoint(worldPoint);
            Vector3 n = root.InverseTransformDirection(worldNormal).normalized;
            return (new Vec3(-p.x, p.y, p.z), new Vec3(-n.x, n.y, n.z));
        }

        /// <summary>Crushes at once and writes the struck meshes back. Null when nothing dents.</summary>
        public DentResult? Hit(DentHit hit)
        {
            DentResult? result = Crumple.Hit(hit);
            if (result.HasValue) WriteBack();
            return result;
        }

        /// <summary>The same crush spread over frames (one struck mesh a step); the meshes are written when it ends.</summary>
        public IEnumerator HitOverFrames(DentHit hit, System.Action<DentResult?> done = null)
        {
            IEnumerator steps = Crumple.HitSteps(hit, out DentResult[] result);
            if (steps == null) { done?.Invoke(null); yield break; }
            while (steps.MoveNext()) yield return null;
            WriteBack();
            done?.Invoke(result[0]);
        }

        public void Reset()
        {
            Crumple.Reset();
            foreach (var pair in owned) pair.Key.sharedMesh = pair.Value;
            owned.Clear();
            buffers.Clear();
            foreach (Part part in parts) part.Mesh = part.Filter.sharedMesh;
            MaxDisplacementM = 0;
        }

        void WriteBack()
        {
            var touched = new HashSet<Mesh>();
            foreach (Part part in parts)
            {
                DentMesh d = part.Dent;
                if (!d.Owned && d.Offset.Equals(Vec3.Zero)) continue;
                if (!owned.ContainsKey(part.Filter))
                {
                    Mesh copy = Object.Instantiate(part.Filter.sharedMesh);
                    copy.name = part.Filter.sharedMesh.name;
                    copy.MarkDynamic();
                    owned[part.Filter] = part.Filter.sharedMesh;
                    part.Filter.sharedMesh = copy;
                    foreach (Part other in parts) if (other.Filter == part.Filter) other.Mesh = copy;
                }
                Mesh mesh = part.Mesh;
                if (!buffers.TryGetValue(mesh, out var buffer)) buffers[mesh] = buffer = (mesh.vertices, mesh.normals);
                float[] p = d.Positions, n = d.Normals, rest = d.RestPositions;
                Vector3 offset = new Vector3((float)-d.Offset.X, (float)d.Offset.Y, (float)d.Offset.Z);
                for (int i = 0; i < part.Count; i++)
                {
                    var model = new Vector3(-p[i * 3], p[i * 3 + 1], p[i * 3 + 2]) + offset;
                    buffer.v[part.First + i] = part.ToNode.MultiplyPoint3x4(model);
                    double dx = p[i * 3] - rest[i * 3] + d.Offset.X, dy = p[i * 3 + 1] - rest[i * 3 + 1] + d.Offset.Y, dz = p[i * 3 + 2] - rest[i * 3 + 2] + d.Offset.Z;
                    double moved = System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (moved > MaxDisplacementM) MaxDisplacementM = moved;
                    if (n != null && buffer.n.Length == buffer.v.Length)
                        buffer.n[part.First + i] = part.ToNode.MultiplyVector(new Vector3(-n[i * 3], n[i * 3 + 1], n[i * 3 + 2])).normalized;
                }
                touched.Add(mesh);
            }
            foreach (Mesh mesh in touched)
            {
                var buffer = buffers[mesh];
                mesh.vertices = buffer.v;
                if (buffer.n.Length == buffer.v.Length) mesh.normals = buffer.n;
                mesh.RecalculateBounds();
            }
        }
    }
}
