using UnityEngine;
using UnityEngine.Rendering;

namespace GameSystems.Weather.Unity
{
    /// <summary>
    /// The rain streaks of extensions/weather/three-precip.js for URP, drawn by SG_Precipitation (Shaders/GSPrecipitation.hlsl):
    /// a fixed set of thin camera-facing quads that the vertex shader drops through a box round the camera (38 x 26 x 38 m by
    /// default), wrapping each streak back to the top, leaning with the wind and the camera's own motion. Nothing moves on the
    /// CPU: one draw a frame and six globals. The streak count is the weather budget for the tier (<see cref="WeatherBudget"/>:
    /// none on minimal, 520 on low, 1100 on mid, 2000 on high) scaled by the rain's intensity as the browser does
    /// (<see cref="WeatherBudget.PrecipitationCount"/>).
    /// Use: one material made from SG_Precipitation (transparent, drawn after the scene), one layer, then once a frame after the
    /// weather stepped <c>layer.Update(camera, tier, night, weather, Time.time, Time.deltaTime)</c>.
    /// </summary>
    public sealed class PrecipitationLayer
    {
        /// <summary>three-precip.js's rain box (VOLUME).</summary>
        public static readonly Vector3 DefaultVolume = new Vector3(38f, 26f, 38f);
        /// <summary>three-precip.js's rain colour (#c4d4e2), linear.</summary>
        public static readonly Color DefaultColour = new Color(0.552f, 0.658f, 0.761f);

        /// <summary>The box the streaks fall through (m), centred <see cref="Lift"/> above the camera. Read when the mesh is built.</summary>
        public Vector3 Volume = DefaultVolume;
        /// <summary>The box centre's height over the camera (three-precip.js: a quarter of the box's height, m).</summary>
        public float Lift = 6.5f;
        /// <summary>The fall speed (m/s), the streak length (m) and the drop width (m).</summary>
        public float Fall = 11f, Streak = 1.1f, Width = 0.03f;
        /// <summary>The distance from the lens at which a streak is fully in (m); it starts fading in at a third of it.</summary>
        public float NearFade = 6f;
        /// <summary>The share of the camera's motion that leans the streaks (three-precip.js: 0.55) and of the wind that carries them (0.5).</summary>
        public float CameraLean = 0.55f, WindShare = 0.5f;
        /// <summary>The streak colour (linear) and a brightness gain on it (1: the browser's own).</summary>
        public Color Colour = DefaultColour;
        public float Gain = 1f;
        /// <summary>
        /// True when the host's world is the JS world mirrored in x (GameSystems.Core JsFrame: Unity x = -JS x), so the weather
        /// core's wind, which is in the JS frame, is mirrored too.
        /// </summary>
        public bool MirrorX;

        static readonly int PrecipId = Shader.PropertyToID("_GS_Precip"), CentreId = Shader.PropertyToID("_GS_PrecipCentre"),
            DirId = Shader.PropertyToID("_GS_PrecipDir"), VelId = Shader.PropertyToID("_GS_PrecipVel"),
            ColourId = Shader.PropertyToID("_GS_PrecipColour"), VolumeId = Shader.PropertyToID("_GS_PrecipVolume");

        readonly Transform root;
        readonly MeshFilter filter;
        readonly MeshRenderer renderer;
        int capacity = -1;
        Vector3 builtVolume;
        float builtLift = float.NaN, builtStreak = float.NaN;
        Vector3 lastCam;
        bool haveLast;

        /// <summary>The streaks drawn in the last frame (0 when the renderer is off).</summary>
        public int Drawn { get; private set; }

        /// <summary>The layer's object (a child of <paramref name="parent"/>); it follows the camera.</summary>
        public Transform Root => root;

        public PrecipitationLayer(Material material, Transform parent, string name = "precipitation")
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            filter = go.AddComponent<MeshFilter>();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.enabled = false;
            root = go.transform;
        }

        /// <summary>The rain budget of a tier index (0 minimal .. 3 high; out-of-range indices clamp).</summary>
        public static int BudgetForTier(int tier) =>
            WeatherBudget.ForTier(WeatherBudget.Tiers[Mathf.Clamp(tier, 0, WeatherBudget.Tiers.Length - 1)]).Rain;

        /// <summary>Once a frame, after the weather stepped: the count, the fall and the light the streaks take from the weather core.</summary>
        public void Update(Camera camera, int tier, float night, WeatherSystem weather, float time, float deltaTime)
        {
            float rain = weather != null ? (float)weather.RainIntensity : 0f;
            var wind = weather != null ? new Vector2((float)weather.WindX, (float)weather.WindZ) : Vector2.zero;
            Update(camera, BudgetForTier(tier), rain, wind, night, time, deltaTime);
        }

        /// <summary>
        /// Once a frame: <paramref name="budget"/> streaks at full rain, <paramref name="intensity"/> the rain 0..1,
        /// <paramref name="wind"/> the wind's x and z in the weather core's frame (m/s), <paramref name="night"/> 0 day .. 1 night.
        /// </summary>
        public void Update(Camera camera, int budget, float intensity, Vector2 wind, float night, float time, float deltaTime)
        {
            int count = camera != null ? WeatherBudget.PrecipitationCount(budget, intensity) : 0;
            Drawn = count;
            bool on = count > 0;
            if (renderer.enabled != on) renderer.enabled = on;
            if (!on) { haveLast = false; return; }
            if (budget != capacity || Volume != builtVolume || Lift != builtLift || Streak != builtStreak)
            {
                var old = filter.sharedMesh;
                if (old != null) { if (Application.isPlaying) Object.Destroy(old); else Object.DestroyImmediate(old); }
                capacity = budget; builtVolume = Volume; builtLift = Lift; builtStreak = Streak;
                filter.sharedMesh = Build(capacity, Volume, Lift, Streak);
            }

            var cam = camera.transform.position;
            // The camera's motion leans the streaks; a floating-origin shift or a cut is not motion.
            var camVel = Vector3.zero;
            if (haveLast && deltaTime > 1e-4f)
            {
                camVel = (cam - lastCam) / deltaTime;
                if (camVel.magnitude > 60f) camVel = Vector3.zero;
            }
            lastCam = cam;
            haveLast = true;
            root.SetPositionAndRotation(cam, Quaternion.identity);

            float rain = Mathf.Min(1f, Mathf.Max(0f, intensity) / 0.9f);
            var vel = new Vector3((MirrorX ? -wind.x : wind.x) * WindShare, -Fall, wind.y * WindShare);
            var dir = vel - camVel * CameraLean;
            // A fast car never lays the rain flat.
            dir.y = Mathf.Min(dir.y, -Fall * 0.6f);
            dir.Normalize();
            float light = Mathf.Clamp(0.22f + 0.78f * (1f - night), 0.04f, 1f);
            float alpha = (0.5f + 0.4f * rain) * (0.55f + 0.45f * light);
            float pixel = 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, camera.pixelHeight);
            Shader.SetGlobalVector(PrecipId, new Vector4((float)count / capacity, time % 3600f, alpha, pixel));
            Shader.SetGlobalVector(CentreId, cam + new Vector3(0f, Lift, 0f));
            Shader.SetGlobalVector(DirId, new Vector4(dir.x, dir.y, dir.z, Streak * (0.8f + 0.4f * rain)));
            Shader.SetGlobalVector(VelId, new Vector4(vel.x, vel.y, vel.z, Width));
            Shader.SetGlobalVector(VolumeId, new Vector4(Volume.x, Volume.y, Volume.z, NearFade));
            // Linear colour as a vector (SetGlobalColor would linearise it again).
            var colour = Colour * ((0.25f + 0.75f * light) * Gain);
            Shader.SetGlobalVector(ColourId, new Vector4(colour.r, colour.g, colour.b, 1f));
        }

        /// <summary>
        /// The streak quads: uv0 the corner (x across -0.5..0.5, y along 0 head .. 1 tail, z the streak's index share, which
        /// the shader compares with the drawn share), uv1 four seeds 0..1 (the place in the box and the streak's own size and
        /// speed). The mesh stays round the camera's transform, so its bounds are the box.
        /// </summary>
        public static Mesh Build(int capacity, Vector3 volume, float lift, float streak)
        {
            var rng = new System.Random(1704);
            var verts = new Vector3[capacity * 4];
            var corner = new Vector4[capacity * 4];
            var seed = new Vector4[capacity * 4];
            var tris = new int[capacity * 6];
            for (int i = 0; i < capacity; i++)
            {
                var s = new Vector4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                float share = (float)i / capacity;
                for (int c = 0; c < 4; c++)
                {
                    int v = i * 4 + c;
                    corner[v] = new Vector4((c & 1) == 0 ? -0.5f : 0.5f, c < 2 ? 0f : 1f, share, 0f);
                    seed[v] = s;
                }
                int t = i * 6, b = i * 4;
                tris[t] = b; tris[t + 1] = b + 2; tris[t + 2] = b + 1;
                tris[t + 3] = b + 1; tris[t + 4] = b + 2; tris[t + 5] = b + 3;
            }
            var mesh = new Mesh { name = "precipitation streaks" };
            mesh.indexFormat = capacity * 4 > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = verts;
            mesh.SetUVs(0, corner);
            mesh.SetUVs(1, seed);
            mesh.triangles = tris;
            mesh.bounds = new Bounds(new Vector3(0f, lift, 0f), volume + Vector3.one * (2f * streak * 1.5f));
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>The default box: <see cref="Build(int, Vector3, float, float)"/> with three-precip.js's rain.</summary>
        public static Mesh Build(int capacity) => Build(capacity, DefaultVolume, 6.5f, 1.1f);
    }
}
