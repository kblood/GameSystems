using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>What a damage part is (vehicle-render rig.js): it decides the crush limits and what a break looks like.</summary>
    public enum DamagePartKind { Wheel, Panel, Glass, Light }

    /// <summary>A part's state, weakest first (vehicle-damage visuals.js MODE_RANK: open and cracked rank the same).</summary>
    public enum DamagePartMode { None = 0, Open = 1, Cracked = 2, Detached = 3 }

    /// <summary>
    /// One named part that pops open, cracks or falls off (vehicle-render rig.js descriptors): the node, the damage zones it
    /// reads (the worst counts), its hinge (model-frame axis and angle, radians, JS frame) and the zone-damage fractions that
    /// open and detach it.
    /// </summary>
    public sealed class DamagePart
    {
        public string Node;
        public DamageZone[] Zones = new DamageZone[0];
        public Vec3? Axis;
        public double Angle;
        public DamagePartKind Kind;
        public double Open = double.PositiveInfinity, Detach = double.PositiveInfinity;
        /// <summary>A wheel's label (FL, FR, RL, RR); wheels only detach with their tyre.</summary>
        public string Wheel;
        /// <summary>Crush (m) overrides for <see cref="DamageParts.CrushMode"/>; NaN keeps the kind's limits.</summary>
        public double CrushOpen = double.NaN, CrushDetach = double.NaN;
    }

    /// <summary>
    /// The optional damage parts on top of the generic crumple (GameSystems vehicle-render rig.js partRig and vehicle-damage
    /// visuals.js crushMode/strongerMode, deformation.js partDamage): bumpers that sag then fall off, doors, bonnet and the rear
    /// opening that pop open then tear off, panes that crack then shatter, lamps that fall out. A part takes the stronger of what
    /// its zone damage and the crush round its centre call for, and never goes back. Engine-free: the host finds the nodes,
    /// reads <see cref="Crumple.CrushAt"/> at their centres and shows the modes (a hinge turn, a hidden node, a cracked tint).
    /// </summary>
    public static class DamageParts
    {
        public static readonly string[] WheelLabels = { "FL", "FR", "RL", "RR" };

        /// <summary>The side zone of a wheel label (L: left, R: right).</summary>
        public static DamageZone SideOf(string label) => label.EndsWith("L", StringComparison.Ordinal) ? DamageZone.Left : DamageZone.Right;

        static DamagePart Panel(string node, DamageZone zone, Vec3 axis, double angle) =>
            new DamagePart { Node = node, Zones = new[] { zone }, Axis = axis, Angle = angle, Kind = DamagePartKind.Panel, Open = 0.30, Detach = 0.79 };

        /// <summary>
        /// rig.js partRig: the parts of a four-wheeled body. <paramref name="doors"/> are wheel labels (FL is Door_FL),
        /// <paramref name="rear"/> the rear load opening's node, <paramref name="panes"/> and <paramref name="lamps"/> node names
        /// with their zones.
        /// </summary>
        public static List<DamagePart> Rig(IEnumerable<string> doors, string rear, IEnumerable<(string node, DamageZone[] zones)> panes,
            IEnumerable<(string node, DamageZone[] zones)> lamps)
        {
            var parts = new List<DamagePart>();
            foreach (string wheel in WheelLabels) parts.Add(new DamagePart { Node = "Wheel_" + wheel, Wheel = wheel, Kind = DamagePartKind.Wheel });
            // bumpers pivot at their mount centre: they sag (tilt about x) once loose, then fall off
            parts.Add(new DamagePart { Node = "Bumper_Front", Zones = new[] { DamageZone.Front }, Axis = new Vec3(1, 0, 0), Angle = 0.16, Kind = DamagePartKind.Panel, Open = 0.32, Detach = 0.62 });
            parts.Add(new DamagePart { Node = "Bumper_Rear", Zones = new[] { DamageZone.Rear }, Axis = new Vec3(1, 0, 0), Angle = -0.16, Kind = DamagePartKind.Panel, Open = 0.32, Detach = 0.62 });
            foreach (string door in doors)
                parts.Add(Panel("Door_" + door, SideOf(door), new Vec3(0, 1, 0), door.EndsWith("L", StringComparison.Ordinal) ? 0.75 : -0.75));
            parts.Add(Panel("Hood", DamageZone.Front, new Vec3(1, 0, 0), -0.55));
            parts.Add(Panel(rear, DamageZone.Rear, new Vec3(1, 0, 0), 0.60));
            foreach (var (node, zones) in panes)
                parts.Add(new DamagePart { Node = node, Zones = zones, Kind = DamagePartKind.Glass, Open = 0.26, Detach = 0.58 });
            foreach (var (node, zones) in lamps)
                parts.Add(new DamagePart { Node = node, Zones = zones, Kind = DamagePartKind.Light, Detach = 0.44 });
            return parts;
        }

        /// <summary>deformation.js partDamage: the mode a zone damage amount (0..1) calls for.</summary>
        public static DamagePartMode ZoneMode(DamagePart part, double amount)
        {
            if (amount >= part.Detach) return DamagePartMode.Detached;
            if (amount >= part.Open) return part.Kind == DamagePartKind.Glass ? DamagePartMode.Cracked : DamagePartMode.Open;
            return DamagePartMode.None;
        }

        /// <summary>
        /// visuals.js crushMode: the mode a crush (m) round the part calls for. Parts hinged on a vertical axis (doors, mirrors)
        /// jam rather than swing open, so they need a far deeper crush; glass cracks at 3.5 cm and shatters at 17; a lamp falls
        /// out at 12; a part whose rig says it never detaches keeps that.
        /// </summary>
        public static DamagePartMode CrushMode(DamagePart part, double crush)
        {
            if (!(crush > 0)) return DamagePartMode.None;
            bool vertical = part.Axis.HasValue && Math.Abs(part.Axis.Value.Y) > 0.5;
            double open, detach;
            if (part.Kind == DamagePartKind.Glass) { open = 0.035; detach = 0.17; }
            else if (part.Kind == DamagePartKind.Light) { open = double.PositiveInfinity; detach = 0.12; }
            else if (vertical) { open = 0.36; detach = double.PositiveInfinity; }
            else { open = 0.08; detach = 0.3; }
            if (!double.IsNaN(part.CrushOpen)) open = part.CrushOpen;
            detach = double.IsPositiveInfinity(part.Detach) ? double.PositiveInfinity : !double.IsNaN(part.CrushDetach) ? part.CrushDetach : detach;
            if (crush >= detach) return DamagePartMode.Detached;
            if (crush >= open) return part.Kind == DamagePartKind.Glass ? DamagePartMode.Cracked : DamagePartMode.Open;
            return DamagePartMode.None;
        }

        static int Rank(DamagePartMode mode) => mode == DamagePartMode.Detached ? 2 : mode == DamagePartMode.None ? 0 : 1;

        /// <summary>visuals.js strongerMode: <paramref name="b"/> only when it ranks above <paramref name="a"/>.</summary>
        public static DamagePartMode Stronger(DamagePartMode a, DamagePartMode b) => Rank(b) > Rank(a) ? b : a;

        /// <summary>
        /// visuals.js sync for one part: the mode its zones' worst damage and the crush at its centre call for (wheels: detached
        /// only with their tyre), or None when neither calls for one.
        /// </summary>
        public static DamagePartMode Mode(DamagePart part, double[] zones, double crushAtCentre, bool tyreDetached = false)
        {
            if (part.Kind == DamagePartKind.Wheel) return tyreDetached ? DamagePartMode.Detached : DamagePartMode.None;
            double amount = 0;
            foreach (DamageZone zone in part.Zones) amount = Math.Max(amount, zones != null && (int)zone < zones.Length ? zones[(int)zone] : 0);
            return Stronger(ZoneMode(part, amount), CrushMode(part, crushAtCentre));
        }
    }
}
