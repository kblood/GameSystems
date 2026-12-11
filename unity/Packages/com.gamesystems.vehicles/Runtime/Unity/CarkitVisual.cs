using System.Collections.Generic;
using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>Lamp channels of a car (extensions/vehicle/visuals.js lampState).</summary>
    public struct LampChannels
    {
        public bool Head, Tail, Brake, Reverse, Left, Right;

        /// <summary>lampState: head and tail follow the lights, brake the brake pedal, reverse the gear, indicators flash.</summary>
        public static LampChannels From(bool lights, double brake, int gear, bool left, bool right, double indicatorPhase) =>
            new LampChannels
            {
                Head = lights, Tail = lights, Brake = brake > 0, Reverse = gear == -1,
                Left = left && indicatorPhase < 0.5, Right = right && indicatorPhase < 0.5,
            };
    }

    /// <summary>
    /// The moving parts of a GameSystems carkit model (export/vehicles: nodes Steer_FL..RR holding Wheel_FL..RR, lamp meshes
    /// Lamp_Head_L, Lamp_Tail_R, Lamp_Brake_L, Lamp_Reverse_R, Lamp_Indicator_FL..RR): wheel spin, steer and suspension travel
    /// (extensions/vehicle/visuals.js update) and the lamp emission per channel (3 when lit, 0 when dark, as the browser's
    /// emissiveIntensity). A lamp material carries its lamp colour in _EmissionColor (intensity 1); each lit submesh gets
    /// colour x intensity through a per-material property block, so the shared materials stay batched.
    /// </summary>
    public sealed class CarkitVisual
    {
        public const float LitIntensity = 3f;
        static readonly string[] Wheels = { "FL", "FR", "RL", "RR" };
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        struct WheelNodes { public Transform Steer, Wheel; public Vector3 SteerRest; public Quaternion SteerRot, WheelRot; }

        struct Lamp
        {
            public Renderer Renderer;
            public int Material;
            public Color Emission;
            public int Channel; // 0 head 1 tail 2 brake 3 reverse 4 left 5 right
        }

        readonly WheelNodes[] wheels = new WheelNodes[4];
        readonly List<Lamp> lamps = new List<Lamp>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        int litMask = -1;

        public int LampCount => lamps.Count;
        public bool HasWheels { get; }
        /// <summary>Lamp node transforms by channel name (head/tail/brake/reverse), for placing light sources.</summary>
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
                int channel = kind == "Head" ? 0 : kind == "Tail" ? 1 : kind == "Brake" ? 2 : kind == "Reverse" ? 3
                    : kind == "Indicator" ? (side.EndsWith("L") ? 4 : 5) : -1;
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
                        lamps.Add(new Lamp { Renderer = renderer, Material = m, Emission = mats[m].GetColor(EmissionId), Channel = channel });
                    }
                }
            }
            SetLamps(default);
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

        public void SetLamps(LampChannels c)
        {
            int mask = (c.Head ? 1 : 0) | (c.Tail ? 2 : 0) | (c.Brake ? 4 : 0) | (c.Reverse ? 8 : 0) | (c.Left ? 16 : 0) | (c.Right ? 32 : 0);
            if (mask == litMask) return;
            litMask = mask;
            foreach (Lamp lamp in lamps)
            {
                bool on = (mask & (1 << lamp.Channel)) != 0;
                lamp.Renderer.GetPropertyBlock(block, lamp.Material);
                block.SetColor(EmissionId, on ? lamp.Emission * LitIntensity : Color.black);
                lamp.Renderer.SetPropertyBlock(block, lamp.Material);
            }
        }
    }
}
