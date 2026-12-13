using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// How a broken pane or lamp looks (vehicle-damage visuals.js paint): cracked glass takes the tint #b7c8cb at opacity 0.72,
    /// roughness 0.94 and the crack map (glass.js createCrackedGlassMap: a 64 x 64 star of white cracks on a faint blue film) where
    /// the mesh has texture coordinates; a broken lamp goes dark grey (#262626) with no glow. Applied through per-material
    /// property blocks, so the shared materials stay batched and untouched.
    /// </summary>
    public static class BreakPaint
    {
        public static readonly Color CrackedGlass = new Color(0xb7 / 255f, 0xc8 / 255f, 0xcb / 255f, 0.72f);
        public static readonly Color BrokenLamp = new Color(0x26 / 255f, 0x26 / 255f, 0x26 / 255f, 1f);
        /// <summary>URP Lit smoothness of cracked glass (1 - the browser's roughness 0.94).</summary>
        public const float CrackedSmoothness = 0.06f;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), SmoothnessId = Shader.PropertyToID("_Smoothness"),
            BaseMapId = Shader.PropertyToID("_BaseMap"), EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static Texture2D crackMap;

        /// <summary>glass.js createCrackedGlassMap, pixel for pixel (row 0 at the bottom, as a three.js DataTexture's).</summary>
        public static Texture2D CrackMap
        {
            get
            {
                if (crackMap != null) return crackMap;
                const int size = 64;
                var pixels = new Color32[size * size];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(182, 207, 219, 104);
                double cx = 31, cy = 29;
                var spokes = new (double x, double y)[10];
                for (int i = 0; i < 10; i++)
                {
                    double angle = i * System.Math.PI / 5 + System.Math.Sin(i * 19) * 0.18;
                    double length = 22 + (i * 17) % 18;
                    spokes[i] = (cx + System.Math.Cos(angle) * length, cy + System.Math.Sin(angle) * length);
                }
                var segments = new System.Collections.Generic.List<((double, double) a, (double, double) b)>();
                foreach (var end in spokes) segments.Add(((cx, cy), end));
                foreach (double fraction in new[] { 0.26, 0.49, 0.74 })
                {
                    var ring = new (double x, double y)[spokes.Length];
                    for (int i = 0; i < spokes.Length; i++)
                    {
                        double t = fraction + System.Math.Sin(i * 7) * 0.075;
                        ring[i] = (cx + (spokes[i].x - cx) * t, cy + (spokes[i].y - cy) * t);
                    }
                    for (int i = 0; i < ring.Length; i++)
                        if ((i + (int)System.Math.Floor(fraction * 10)) % 4 != 0) segments.Add((ring[i], ring[(i + 1) % ring.Length]));
                }
                foreach (var ((ax, ay), (bx, by)) in segments)
                {
                    int steps = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) * 2));
                    for (int i = 0; i <= steps; i++)
                    {
                        // Math.round of JS: halves round up
                        int x = (int)System.Math.Floor(ax + (bx - ax) * i / steps + 0.5);
                        int y = (int)System.Math.Floor(ay + (by - ay) * i / steps + 0.5);
                        if (x < 0 || y < 0 || x >= size || y >= size) continue;
                        pixels[y * size + x] = new Color32(245, 252, 255, 255);
                    }
                }
                crackMap = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
                {
                    name = "Cracked glass", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat,
                    hideFlags = HideFlags.DontSave,
                };
                crackMap.SetPixels32(pixels);
                crackMap.Apply(false, true);
                return crackMap;
            }
        }

        /// <summary>Cracks material slot <paramref name="sub"/> of <paramref name="renderer"/> (visuals.js paint with crack).</summary>
        public static void Crack(Renderer renderer, int sub)
        {
            if (renderer == null) return;
            renderer.GetPropertyBlock(block, sub);
            block.SetColor(BaseColorId, CrackedGlass);
            block.SetFloat(SmoothnessId, CrackedSmoothness);
            if (HasUv(renderer)) block.SetTexture(BaseMapId, CrackMap);
            renderer.SetPropertyBlock(block, sub);
        }

        /// <summary>Every material slot of <paramref name="renderer"/> cracked.</summary>
        public static void CrackAll(Renderer renderer)
        {
            if (renderer == null) return;
            int slots = Mathf.Max(1, renderer.sharedMaterials.Length);
            for (int s = 0; s < slots; s++) Crack(renderer, s);
        }

        /// <summary>A broken lamp: dark grey, no emission (visuals.js onBreak for a lamp).</summary>
        public static void Darken(Renderer renderer, int sub)
        {
            if (renderer == null) return;
            renderer.GetPropertyBlock(block, sub);
            Material m = sub < renderer.sharedMaterials.Length ? renderer.sharedMaterials[sub] : null;
            float alpha = m != null && m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId).a : 1f;
            block.SetColor(BaseColorId, new Color(BrokenLamp.r, BrokenLamp.g, BrokenLamp.b, alpha));
            block.SetColor(EmissionId, Color.black);
            renderer.SetPropertyBlock(block, sub);
        }

        static bool HasUv(Renderer renderer)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : (renderer as SkinnedMeshRenderer)?.sharedMesh;
            return mesh != null && mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0);
        }
    }
}
