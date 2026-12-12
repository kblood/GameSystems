using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameSystems.Vehicles.Unity
{
    /// <summary>
    /// Shows <see cref="DamageParts"/> on an imported carkit model (vehicle-damage visuals.js sync): a part that opens turns on
    /// its hinge (the node's own origin, the rig's JS-frame axis mirrored to Unity: (x, -y, -z), the same angle), a pane that
    /// cracks takes the browser's cracked tint (#b7c8cb, opacity 0.72, rough), a part that detaches is hidden with everything
    /// under it. Modes never go back until <see cref="Reset"/>. The crush at a part is read at its centre at rest (the browser's
    /// centreOf: the node's world box, in the model frame), so a bonnet or bumper the wall crushed by 30 cm falls off as it does
    /// in the browser instead of staying on as a crumpled slab. No debris yet: a detached part is hidden, not thrown.
    /// </summary>
    public sealed class DamagePartsBinding
    {
        sealed class Bound
        {
            public DamagePart Part;
            public Transform Node;
            public Quaternion Base;
            public Vec3? Centre;
            public DamagePartMode Mode;
            public Renderer[] Renderers;
        }

        public static readonly Color CrackedGlass = new Color(0xb7 / 255f, 0xc8 / 255f, 0xcb / 255f, 0.72f);
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), SmoothnessId = Shader.PropertyToID("_Smoothness");

        readonly Transform root;
        readonly List<Bound> bound = new List<Bound>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        /// <summary>The rig's parts that the model has a node for.</summary>
        public int Count => bound.Count;
        public int Opened { get; private set; }
        public int Cracked { get; private set; }
        public int Detached { get; private set; }

        public DamagePartsBinding(Transform modelRoot, IEnumerable<DamagePart> rig)
        {
            root = modelRoot;
            var byName = new Dictionary<string, Transform>();
            foreach (Transform t in modelRoot.GetComponentsInChildren<Transform>(true))
                if (!byName.ContainsKey(t.name)) byName.Add(t.name, t);
            foreach (DamagePart part in rig)
            {
                if (!byName.TryGetValue(part.Node, out Transform node) || node == modelRoot) continue;
                var renderers = node.GetComponentsInChildren<Renderer>(true);
                bound.Add(new Bound { Part = part, Node = node, Base = node.localRotation, Centre = CentreOf(renderers), Renderers = renderers });
            }
        }

        Vec3? CentreOf(Renderer[] renderers)
        {
            bool any = false;
            var box = new Bounds();
            foreach (Renderer r in renderers)
            {
                if (!any) { box = r.bounds; any = true; }
                else box.Encapsulate(r.bounds);
            }
            if (!any) return null;
            Vector3 c = root.InverseTransformPoint(box.center);
            return new Vec3(-c.x, c.y, c.z);
        }

        /// <summary>Each part's mode by node name (parts still whole are left out).</summary>
        public Dictionary<string, string> Modes()
        {
            var modes = new Dictionary<string, string>();
            foreach (Bound b in bound)
                if (b.Mode != DamagePartMode.None) modes[b.Part.Node] = b.Mode.ToString().ToLowerInvariant();
            return modes;
        }

        /// <summary>
        /// Brings every part up to what the zone damage (<see cref="DamageState.Zones"/>, 0..1) and the crush at its
        /// centre call for. Read the crush only while no crush runs on a worker (DentBinding.Busy false). Returns the parts
        /// that changed.
        /// </summary>
        public int Sync(double[] zones, Func<Vec3, double> crushAt, Func<string, bool> tyreDetached = null)
        {
            int changed = 0;
            foreach (Bound b in bound)
            {
                double crush = b.Centre.HasValue && crushAt != null ? crushAt(b.Centre.Value) : 0;
                bool tyre = b.Part.Wheel != null && tyreDetached != null && tyreDetached(b.Part.Wheel);
                DamagePartMode mode = DamageParts.Mode(b.Part, zones, crush, tyre);
                if (mode == DamagePartMode.None || b.Mode == DamagePartMode.Detached || mode == b.Mode) continue;
                b.Mode = mode;
                Show(b);
                changed++;
            }
            Count3();
            return changed;
        }

        void Show(Bound b)
        {
            switch (b.Mode)
            {
                case DamagePartMode.Open:
                    if (b.Part.Axis.HasValue)
                    {
                        Vec3 a = b.Part.Axis.Value;
                        var axis = new Vector3((float)a.X, -(float)a.Y, -(float)a.Z);
                        b.Node.localRotation = b.Base * Quaternion.AngleAxis((float)(b.Part.Angle * Mathf.Rad2Deg), axis.normalized);
                    }
                    break;
                case DamagePartMode.Cracked:
                    foreach (Renderer r in b.Renderers)
                    {
                        r.GetPropertyBlock(block);
                        block.SetColor(BaseColorId, CrackedGlass);
                        block.SetFloat(SmoothnessId, 0.06f);
                        r.SetPropertyBlock(block);
                    }
                    break;
                case DamagePartMode.Detached:
                    b.Node.gameObject.SetActive(false);
                    break;
            }
        }

        void Count3()
        {
            int open = 0, cracked = 0, detached = 0;
            foreach (Bound b in bound)
            {
                if (b.Mode == DamagePartMode.Open) open++;
                else if (b.Mode == DamagePartMode.Cracked) cracked++;
                else if (b.Mode == DamagePartMode.Detached) detached++;
            }
            Opened = open; Cracked = cracked; Detached = detached;
        }

        /// <summary>Every part back on, shut and whole.</summary>
        public void Reset()
        {
            foreach (Bound b in bound)
            {
                b.Node.localRotation = b.Base;
                if (!b.Node.gameObject.activeSelf) b.Node.gameObject.SetActive(true);
                if (b.Mode == DamagePartMode.Cracked)
                    foreach (Renderer r in b.Renderers) r.SetPropertyBlock(null);
                b.Mode = DamagePartMode.None;
            }
            Count3();
        }
    }
}
