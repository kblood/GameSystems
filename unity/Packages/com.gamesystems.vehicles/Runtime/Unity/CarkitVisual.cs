using System.Collections.Generic;
using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// Lamp channels of a car (extensions/vehicle/visuals.js lampState), and (0.10.0) the daytime running lamps, which the
    /// browser's lampState has no channel for: Lamp_DRL_* strips glow while the engine runs.
    /// </summary>
    public struct LampChannels
    {
        public bool Head, Tail, Brake, Reverse, Left, Right, Drl;

        /// <summary>lampState: head and tail follow the lights, brake the brake pedal, reverse the gear, indicators flash.</summary>
        public static LampChannels From(bool lights, double brake, int gear, bool left, bool right, double indicatorPhase) =>
            new LampChannels
            {
                Head = lights, Tail = lights, Brake = brake > 0, Reverse = gear == -1,
                Left = left && indicatorPhase < 0.5, Right = right && indicatorPhase < 0.5,
            };

        /// <summary>As <see cref="From(bool,double,int,bool,bool,double)"/>, with the daytime running lamps lit while
        /// <paramref name="running"/> (the engine runs, lights on or off).</summary>
        public static LampChannels From(bool lights, double brake, int gear, bool left, bool right, double indicatorPhase, bool running)
        {
            var c = From(lights, brake, gear, left, right, indicatorPhase);
            c.Drl = running;
            return c;
        }

        /// <summary>
        /// The channel a lamp node's kind (Lamp_&lt;kind&gt;_&lt;side&gt;) belongs to: 0 head, 1 tail, 2 brake, 3 reverse, 4 left and
        /// 5 right indicator, 6 daytime running; -1 for none. TailLid (the boot-lid half of a split tail lamp, visuals.js
        /// VEHICLE_LAMPS_OPTIONAL) is the tail's; DRL is its own.
        /// </summary>
        public static int ChannelOf(string kind, string side) =>
            kind == "Head" ? 0 : kind == "Tail" || kind == "TailLid" ? 1 : kind == "Brake" ? 2 : kind == "Reverse" ? 3
            : kind == "Indicator" ? (side.EndsWith("L") ? 4 : 5) : kind == "DRL" ? 6 : -1;

        /// <summary>The lit channels as a bit mask (bit n is channel n of <see cref="ChannelOf"/>).</summary>
        public int Mask => (Head ? 1 : 0) | (Tail ? 2 : 0) | (Brake ? 4 : 0) | (Reverse ? 8 : 0) | (Left ? 16 : 0) | (Right ? 32 : 0) | (Drl ? 64 : 0);
    }

    /// <summary>
    /// The moving parts of a GameSystems carkit model (export/vehicles: nodes Steer_FL..RR holding Wheel_FL..RR, lamp meshes
    /// Lamp_Head_L, Lamp_Tail_R, Lamp_Brake_L, Lamp_Reverse_R, Lamp_Indicator_FL..RR, and where a model has them the boot-lid
    /// tail lamps Lamp_TailLid_L/R and the daytime running lamps Lamp_DRL_L/R): wheel spin, steer and suspension travel
    /// (extensions/vehicle/visuals.js update) and the lamp emission per channel (3 when lit, 0 when dark, as the browser's
    /// emissiveIntensity). A lamp material carries its lamp colour in _EmissionColor (intensity 1); each lit submesh gets
    /// colour x intensity through a per-material property block, so the shared materials stay batched. A lamp material with no
    /// emission colour glows in its base colour (visuals.js: a black emissive copies the colour). Lamp materials outside the
    /// channel nodes (lens trim baked into the body, hatch or door meshes) stay dark, as the browser's emissive strength 0
    /// leaves them. The paint (materials "Paint", or the legacy "Paint_DeepPetrol_MetallicClearcoat") takes the car's own
    /// colour through the same property blocks (visuals.js setPaintTint).
    /// </summary>
    public sealed class CarkitVisual
    {
        public const float LitIntensity = 3f;
        static readonly string[] Wheels = { "FL", "FR", "RL", "RR" };
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor"), BaseColorId = Shader.PropertyToID("_BaseColor");
        /// <summary>vehicle-render batches.js PAINT_MATERIALS.</summary>
        public static readonly string[] PaintMaterials = { "Paint", "Paint_DeepPetrol_MetallicClearcoat" };

        struct WheelNodes { public Transform Steer, Wheel; public Vector3 SteerRest; public Quaternion SteerRot, WheelRot; }

        struct Lamp
        {
            public Renderer Renderer;
            public int Material;
            public Color Emission;
            public int Channel; // LampChannels.ChannelOf: 0 head 1 tail 2 brake 3 reverse 4 left 5 right 6 daytime running
        }

        readonly WheelNodes[] wheels = new WheelNodes[4];
        readonly List<Lamp> lamps = new List<Lamp>();
        readonly List<(Renderer renderer, int material, Color own)> paint = new List<(Renderer, int, Color)>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        int litMask = -1;

        public int LampCount => lamps.Count;
        /// <summary>Lamp material slots outside the channel nodes, held dark.</summary>
        public int DarkLampCount { get; }
        public int PaintCount => paint.Count;
        public bool HasWheels { get; }
        /// <summary>Lamp node transforms by kind (head/tail/brake/reverse/indicator, and taillid/drl where the model has them), for
        /// placing light sources.</summary>
        public readonly Dictionary<string, List<Transform>> LampNodes = new Dictionary<string, List<Transform>>();

        public CarkitVisual(Transform modelRoot)
        {
            var all = modelRoot.GetComponentsInChildren<Transform>(true);
            bool any = false;
            for (int i = 0; i < 4; i++)
            {
                Transform steer = Find(all, "Steer_" + Wheels[i]), wheel = Find(all, "Wheel_" + Wheels[i]);
                if (steer == null) continue;
                any = true;
                wheels[i] = new WheelNodes
                {
                    Steer = steer, Wheel = wheel, SteerRest = steer.localPosition, SteerRot = steer.localRotation,
                    WheelRot = wheel != null ? wheel.localRotation : Quaternion.identity,
                };
            }
            HasWheels = any;
            foreach (Transform t in all)
            {
                if (!t.name.StartsWith("Lamp_")) continue;
                string[] parts = t.name.Split('_');
                if (parts.Length < 2) continue;
                string kind = parts[1];
                string side = parts.Length > 2 ? parts[2] : "";
                int channel = LampChannels.ChannelOf(kind, side);
                if (channel < 0) continue;
                string key = kind.ToLowerInvariant();
                if (!LampNodes.TryGetValue(key, out var list)) LampNodes[key] = list = new List<Transform>();
                list.Add(t);
                foreach (var renderer in t.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] mats = renderer.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null || !mats[m].name.StartsWith("Lamp_") || !mats[m].HasProperty(EmissionId)) continue;
                        Color emission = mats[m].GetColor(EmissionId);
                        if (emission.maxColorComponent <= 0f && mats[m].HasProperty(BaseColorId))
                        {
                            Color own = mats[m].GetColor(BaseColorId);
                            emission = new Color(own.r, own.g, own.b, 1f);
                        }
                        lamps.Add(new Lamp { Renderer = renderer, Material = m, Emission = emission, Channel = channel });
                    }
                }
            }
            var lit = new HashSet<(Renderer, int)>();
            foreach (Lamp lamp in lamps) lit.Add((lamp.Renderer, lamp.Material));
            int dark = 0;
            foreach (var renderer in modelRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = renderer.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    string name = mats[m].name;
                    if (System.Array.IndexOf(PaintMaterials, name) >= 0 && mats[m].HasProperty(BaseColorId))
                        paint.Add((renderer, m, mats[m].GetColor(BaseColorId)));
                    if (!name.StartsWith("Lamp_") || !mats[m].HasProperty(EmissionId) || lit.Contains((renderer, m))) continue;
                    renderer.GetPropertyBlock(block, m);
                    block.SetColor(EmissionId, Color.black);
                    renderer.SetPropertyBlock(block, m);
                    dark++;
                }
            }
            DarkLampCount = dark;
            SetLamps(default);
        }

        /// <summary>The car's paint colour (gamma space, as Material.SetColor takes it), or null for the model's own.</summary>
        public void SetPaint(Color? tint)
        {
            foreach (var (renderer, m, own) in paint)
            {
                renderer.GetPropertyBlock(block, m);
                Color c = tint ?? own;
                block.SetColor(BaseColorId, new Color(c.r, c.g, c.b, own.a));
                renderer.SetPropertyBlock(block, m);
            }
        }

        static Transform Find(Transform[] all, string name)
        {
            foreach (Transform t in all) if (t.name == name) return t;
            return null;
        }

        /// <summary>
        /// Wheels from the solver: spin (rad about the axle), steer (rad, JS sign: + is left), and each wheel's suspension
        /// compression less the static sag, as the browser offsets the steer node.
        /// </summary>
        public void PoseWheels(double wheelAngle, double steerRad, IReadOnlyList<WheelSample> samples, double staticSagM)
        {
            Quaternion spin = Quaternion.AngleAxis((float)(wheelAngle * Mathf.Rad2Deg), Vector3.right);
            // a turn about y in the JS frame is the opposite turn in Unity's
            Quaternion steer = Quaternion.AngleAxis((float)(-steerRad * Mathf.Rad2Deg), Vector3.up);
            for (int i = 0; i < 4; i++)
            {
                WheelNodes w = wheels[i];
                if (w.Steer == null) continue;
                if (w.Wheel != null) w.Wheel.localRotation = w.WheelRot * spin;
                w.Steer.localRotation = i < 2 ? w.SteerRot * steer : w.SteerRot;
                double offset = samples != null && i < samples.Count && samples[i] != null ? samples[i].CompressionM - staticSagM : 0;
                w.Steer.localPosition = w.SteerRest + new Vector3(0, (float)offset, 0);
            }
        }

        readonly HashSet<(Renderer, int)> broken = new HashSet<(Renderer, int)>();

        /// <summary>Lamp slots broken by a crash (DentBinding.Broken): held dark whatever the channels say.</summary>
        public int BrokenLampCount => broken.Count;

        /// <summary>
        /// A lamp the crush broke (crumple.js onBreak; visuals.js paints it #262626 with no emission): it stays dark from now on.
        /// Slots that are not lamp channels are ignored (the break paint already darkened them).
        /// </summary>
        public void BreakLamp(Renderer renderer, int material)
        {
            bool known = false;
            foreach (Lamp lamp in lamps) if (lamp.Renderer == renderer && lamp.Material == material) { known = true; break; }
            if (!known || !broken.Add((renderer, material))) return;
            renderer.GetPropertyBlock(block, material);
            block.SetColor(EmissionId, Color.black);
            renderer.SetPropertyBlock(block, material);
        }

        /// <summary>Every broken lamp lit again (the car was repaired; the host restores the paint).</summary>
        public void RepairLamps()
        {
            broken.Clear();
            litMask = -1;
        }

        public void SetLamps(LampChannels c)
        {
            int mask = c.Mask;
            if (mask == litMask) return;
            litMask = mask;
            foreach (Lamp lamp in lamps)
            {
                bool on = (mask & (1 << lamp.Channel)) != 0 && !broken.Contains((lamp.Renderer, lamp.Material));
                lamp.Renderer.GetPropertyBlock(block, lamp.Material);
                // intensity on the linear colour (SetColor takes gamma-space colours: 3 x a gamma colour would be 3^2.2 x in linear)
                block.SetColor(EmissionId, on ? (lamp.Emission.linear * LitIntensity).gamma : Color.black);
                lamp.Renderer.SetPropertyBlock(block, lamp.Material);
            }
        }
    }
}
