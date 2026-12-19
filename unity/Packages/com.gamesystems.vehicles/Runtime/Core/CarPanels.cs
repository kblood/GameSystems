using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>What a car panel is (vehicle.json parts[].kind): it names the prompt and decides whether a lock holds it.</summary>
    public enum PanelKind { Door, Hood, Trunk, FuelFlap, Other }

    /// <summary>Why a panel did not move.</summary>
    public enum PanelRefusal { None, Moving, Locked }

    /// <summary>
    /// One panel a person on foot can open and close (vehicle.json parts: a door, the bonnet, the rear opening, the fuel flap):
    /// its node, kind, hinge (pivot and axis in the car frame, signed open angle in radians), opening time, whether the car's lock
    /// holds it, and where a person stands to work it (<see cref="Anchor"/>, car frame, on the ground). <see cref="Fraction"/>
    /// runs from 0 (shut) to 1 (open) towards <see cref="Target"/>.
    /// </summary>
    public sealed class CarPanel
    {
        public string Id, Node, Kind = "door", Side = "";
        public PanelKind Type = PanelKind.Door;
        public bool Lockable;
        public double OpenSeconds = 1, OpenAngle;
        public Vec3 Pivot, Axis = Vec3.Up, Anchor;
        public double Fraction, Target;

        /// <summary>Asked to be open (it may still be swinging).</summary>
        public bool Open => Target > 0.5;
        public bool Moving => Fraction != Target;
        /// <summary>The kind as the prompt says it: "door", "hood", "hatch", "fuel flap".</summary>
        public string Label => (Kind ?? "panel").Replace('_', ' ');
    }

    /// <summary>
    /// The panels of one car that a person on foot opens and closes with the interact key (OpenCity src/game/vehicles/index.js
    /// partTarget, setPanel and togglePart, catalog.js anchors; the vehicle core's setPart rate). Engine-free: the host keeps one
    /// set per car, steps it with the car's speed, turns each node by <see cref="CarPanel.Fraction"/> on its hinge and checks the
    /// line of sight to a panel's anchor itself.
    ///  - A panel opens or shuts only while the car stands (speed at most <see cref="StopSpeed"/>); a lockable one (doors, the
    ///    rear opening, the fuel flap) not while the car is locked. The bonnet has no lock.
    ///  - It swings at 1 / openSeconds of its travel per second.
    ///  - Driving off faster than <see cref="CloseSpeed"/> swings every open panel shut (<see cref="Step"/> counts them): doors are
    ///    shut while driving unless someone opened them, and one left open does not stay open at speed.
    ///  - The panel to work is the nearest whose anchor is within <see cref="Reach"/> of the feet: a door's is its seat's entry
    ///    point, the bonnet's 0.4 m ahead of the nose, the rear opening's 0.4 m behind the tail, a side flap's 0.4 m out from the
    ///    body by its hinge (catalog.js).
    /// </summary>
    public sealed class CarPanelSet
    {
        /// <summary>m/s: a panel opens or shuts only on a car at most this fast (interaction.js stopped).</summary>
        public const double StopSpeed = 0.5;
        /// <summary>m/s: faster than this every open panel swings shut.</summary>
        public const double CloseSpeed = 4.0;
        /// <summary>m: from the feet to a panel's anchor (index.js partTarget).</summary>
        public const double Reach = 1.65;
        /// <summary>m: a bonnet, rear opening or side flap's anchor stands this far out from the body (catalog.js).</summary>
        public const double AnchorOut = 0.4;

        public readonly List<CarPanel> Panels = new List<CarPanel>();

        /// <summary>Panels that shut themselves at speed since the set was made.</summary>
        public int Slammed { get; private set; }

        public CarPanel Find(string id)
        {
            foreach (CarPanel p in Panels) if (p.Id == id) return p;
            return null;
        }

        public CarPanel ByNode(string node)
        {
            foreach (CarPanel p in Panels) if (p.Node == node) return p;
            return null;
        }

        /// <summary>vehicle.json kind to <see cref="PanelKind"/>: hatch, tailgate and trunk are all the rear opening.</summary>
        public static PanelKind KindOf(string kind)
        {
            switch (kind)
            {
                case "door": return PanelKind.Door;
                case "hood": case "bonnet": return PanelKind.Hood;
                case "trunk": case "hatch": case "tailgate": case "boot": return PanelKind.Trunk;
                case "fuel_flap": return PanelKind.FuelFlap;
                default: return PanelKind.Other;
            }
        }

        /// <summary>
        /// Where a person stands to work a panel (catalog.js anchors), car frame (+Z forward, +Y up, ground y = 0):
        /// <paramref name="doorEntry"/> for a door (its seat's entry point), else by the side: front 0.4 m ahead of the nose (or of
        /// the hinge + 0.2), rear 0.4 m behind the tail (or the hinge - 0.2), left/right 0.4 m out from the body at the hinge.
        /// <paramref name="dimensions"/>: width, height, length (m).
        /// </summary>
        public static Vec3 AnchorFor(string side, Vec3 pivot, Vec3 dimensions, Vec3? doorEntry = null)
        {
            if (doorEntry.HasValue) return doorEntry.Value;
            double width = dimensions.X, length = dimensions.Z;
            switch (side)
            {
                case "front": return new Vec3(0, 0, Math.Max(length / 2, pivot.Z + 0.2) + AnchorOut);
                case "rear": return new Vec3(0, 0, Math.Min(-length / 2, pivot.Z - 0.2) - AnchorOut);
                default: return new Vec3(Math.Sign(pivot.X) * (width / 2 + AnchorOut), 0, pivot.Z);
            }
        }

        /// <summary>Adds a panel; its <see cref="CarPanel.Type"/> follows its kind and the open angle's time is at least 0.05 s.</summary>
        public CarPanel Add(CarPanel panel)
        {
            if (panel == null) throw new ArgumentNullException(nameof(panel));
            panel.Type = KindOf(panel.Kind);
            if (!(panel.OpenSeconds > 0.05)) panel.OpenSeconds = Math.Max(0.05, panel.OpenSeconds > 0 ? panel.OpenSeconds : 1);
            Panels.Add(panel);
            return panel;
        }

        /// <summary>Whether a panel may move now: the car stands and, for a lockable panel, is not locked.</summary>
        public static PanelRefusal May(CarPanel panel, double speed, bool locked)
        {
            if (Math.Abs(speed) > StopSpeed) return PanelRefusal.Moving;
            if (locked && panel.Lockable) return PanelRefusal.Locked;
            return PanelRefusal.None;
        }

        /// <summary>Opens a shut panel or shuts an open one (togglePart). Returns why not, or None when it moves.</summary>
        public PanelRefusal Toggle(CarPanel panel, double speed, bool locked) => Set(panel, !panel.Open, speed, locked);

        /// <summary>Asks a panel to open or shut (setPanel). Returns why not, or None.</summary>
        public PanelRefusal Set(CarPanel panel, bool open, double speed, bool locked)
        {
            if (panel == null) throw new ArgumentNullException(nameof(panel));
            PanelRefusal why = May(panel, speed, locked);
            if (why != PanelRefusal.None) return why;
            panel.Target = open ? 1 : 0;
            return PanelRefusal.None;
        }

        /// <summary>Puts a panel where it is at once (someone else drives the node: a seat's take, a blast).</summary>
        public static void Hold(CarPanel panel, double fraction)
        {
            double f = Math.Max(0, Math.Min(1, fraction));
            panel.Fraction = f;
            panel.Target = f;
        }

        /// <summary>
        /// One step of <paramref name="dt"/> seconds at the car's <paramref name="speed"/> (m/s): faster than <see cref="CloseSpeed"/>
        /// every open panel is asked to shut, then each swings towards its target at 1 / openSeconds per second. Returns how many
        /// panels shut themselves this step.
        /// </summary>
        public int Step(double dt, double speed)
        {
            int slammed = 0;
            bool fast = Math.Abs(speed) > CloseSpeed;
            foreach (CarPanel p in Panels)
            {
                if (fast && p.Target > 0)
                {
                    p.Target = 0;
                    slammed++;
                }
                if (dt <= 0 || p.Fraction == p.Target) continue;
                double rate = dt / Math.Max(0.05, p.OpenSeconds);
                p.Fraction = p.Fraction < p.Target ? Math.Min(p.Target, p.Fraction + rate) : Math.Max(p.Target, p.Fraction - rate);
            }
            Slammed += slammed;
            return slammed;
        }

        /// <summary>Any panel open or still swinging.</summary>
        public bool Busy
        {
            get
            {
                foreach (CarPanel p in Panels) if (p.Fraction > 0 || p.Target > 0) return true;
                return false;
            }
        }

        /// <summary>
        /// The nearest panel whose anchor is within <paramref name="reach"/> (3D) of <paramref name="from"/> (both in the car
        /// frame), among those <paramref name="usable"/> passes (null: all), with its distance; -1 when none.
        /// </summary>
        public int Nearest(Vec3 from, double reach, Func<CarPanel, bool> usable, out double distance)
        {
            int best = -1;
            distance = double.PositiveInfinity;
            for (int i = 0; i < Panels.Count; i++)
            {
                CarPanel p = Panels[i];
                double d = (p.Anchor - from).Norm();
                if (d > reach || d >= distance) continue;
                if (usable != null && !usable(p)) continue;
                best = i;
                distance = d;
            }
            return best;
        }

        /// <summary>The prompt's verb and noun: "Open door", "Close hood", "Open fuel flap".</summary>
        public static string Action(CarPanel panel) => (panel.Open ? "Close " : "Open ") + panel.Label;

        /// <summary>The refusal as the player reads it (index.js togglePart).</summary>
        public static string Message(PanelRefusal why) =>
            why == PanelRefusal.Locked ? "That panel is locked." : why == PanelRefusal.Moving ? "Stop the vehicle to open it." : "";
    }
}
