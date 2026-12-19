using System;
using System.Collections.Generic;

namespace GameSystems.Vehicles
{
    /// <summary>A seat as someone on foot meets it: its id, whether it is the driver's, its entry point (world), and whether
    /// someone sits in it or it is out of use.</summary>
    public struct SeatSpot
    {
        public string Id;
        public bool Driver;
        public Vec3 Entry;
        public bool Taken;
        /// <summary>The host has the data to seat someone here (anchors, takes).</summary>
        public bool Usable;
    }

    /// <summary>One way out of a tipped car: the side's outward normal (world) and where a person lands beside it (world, at the
    /// height of the car's centre: the host finds the ground under it).</summary>
    public struct EscapeSide
    {
        public int Side;
        public Vec3 Normal;
        public Vec3 Landing;
        /// <summary>How much the side faces up (the normal's y).</summary>
        public double Up;
    }

    /// <summary>
    /// Picking a seat and a way out (OpenCity src/game/vehicles/index.js nearby with ride, interaction.js toggle and
    /// escapeAnchors), engine-free.
    ///  - <see cref="ByDistance"/>: the free seats within reach of the feet, nearest first; for a ride (Shift+F) every seat but the
    ///    driver's, the rear ones included. The host takes the first with a clear line to it.
    ///  - A car whose up axis has y below <see cref="UprightY"/> is tipped: no door take plays, the occupant climbs out of the side
    ///    that faces most upwards (<see cref="EscapeOrder"/>) and drops to the ground beside it (<see cref="Landing"/>). A side
    ///    that faces the ground is never a way out.
    ///  - <see cref="Shift"/>: a seat that has no take of its own borrows the take of the seat in front of it on the same side,
    ///    moved by the door's offset while the hands are on the door and by the seat's offset once seated.
    /// </summary>
    public static class CarSeats
    {
        /// <summary>The up axis's y below which a car is tipped (interaction.js upY &lt; 0.75).</summary>
        public const double UprightY = 0.75;
        /// <summary>A side whose normal has y below this faces the ground (the car lies on it).</summary>
        public const double GroundFacing = -0.5;
        /// <summary>A side whose normal is this close to straight up has no horizontal way out of its own: the drop goes towards
        /// the roof.</summary>
        public const double FlatBelow = 0.35;
        /// <summary>m: the landing stands this far out from the car's footprint.</summary>
        public const double LandingOut = 0.5;

        public static bool Tipped(double upY) => upY < UprightY;

        /// <summary>
        /// The seats free and usable within <paramref name="range"/> (3D) of <paramref name="from"/>, nearest first, into
        /// <paramref name="order"/> (cleared). <paramref name="ride"/>: never the driver's seat.
        /// </summary>
        public static void ByDistance(IReadOnlyList<SeatSpot> seats, Vec3 from, double range, bool ride, List<int> order)
        {
            if (order == null) throw new ArgumentNullException(nameof(order));
            order.Clear();
            if (seats == null) return;
            var dist = new List<double>();
            for (int i = 0; i < seats.Count; i++)
            {
                SeatSpot s = seats[i];
                if (!s.Usable || s.Taken || (ride && s.Driver)) continue;
                double d = (s.Entry - from).Norm();
                if (d > range) continue;
                int at = 0;
                while (at < dist.Count && dist[at] <= d) at++;
                dist.Insert(at, d);
                order.Insert(at, i);
            }
        }

        /// <summary>The nearest free seat that <paramref name="clear"/> passes (null: any), or -1.</summary>
        public static int Nearest(IReadOnlyList<SeatSpot> seats, Vec3 from, double range, bool ride, Func<int, bool> clear = null)
        {
            var order = new List<int>();
            ByDistance(seats, from, range, ride, order);
            foreach (int i in order) if (clear == null || clear(i)) return i;
            return -1;
        }

        /// <summary>
        /// The ways out of a tipped car, most upward first. <paramref name="normals"/>: each side's outward normal in the world
        /// (unit); sides facing the ground (y &lt; <see cref="GroundFacing"/>) are left out. Equal sides keep their order.
        /// </summary>
        public static List<int> EscapeOrder(IReadOnlyList<Vec3> normals)
        {
            var order = new List<int>();
            if (normals == null) return order;
            for (int i = 0; i < normals.Count; i++)
            {
                double up = normals[i].Y;
                if (up < GroundFacing) continue;
                int at = 0;
                while (at < order.Count && normals[order[at]].Y >= up) at++;
                order.Insert(at, i);
            }
            return order;
        }

        /// <summary>
        /// Where someone climbing out of the side with outward normal <paramref name="normal"/> lands (world, at the centre's
        /// height): out from the car's centre along the side's horizontal direction, past the footprint by <see cref="LandingOut"/>.
        /// A side facing nearly straight up drops towards the roof (the car's <paramref name="up"/> axis laid flat).
        /// <paramref name="right"/>, <paramref name="up"/>, <paramref name="forward"/>: the car's axes in the world (unit);
        /// <paramref name="half"/>: its half width, height and length (m).
        /// </summary>
        public static Vec3 Landing(Vec3 centre, Vec3 right, Vec3 up, Vec3 forward, Vec3 half, Vec3 normal, double out_ = LandingOut)
        {
            Vec3 dir = Flat(normal);
            if (dir.Norm() < FlatBelow)
            {
                Vec3 roof = Flat(up);
                dir = roof.Norm() > 1e-6 ? roof : dir.Norm() > 1e-6 ? dir : Flat(right);
            }
            double n = dir.Norm();
            dir = n > 1e-9 ? dir * (1 / n) : new Vec3(1, 0, 0);
            // the box's reach along dir (its support distance)
            double reach = Math.Abs(Vec3.Dot(right, dir)) * half.X + Math.Abs(Vec3.Dot(up, dir)) * half.Y + Math.Abs(Vec3.Dot(forward, dir)) * half.Z;
            return new Vec3(centre.X + dir.X * (reach + out_), centre.Y, centre.Z + dir.Z * (reach + out_));
        }

        /// <summary>
        /// The ways out of a tipped car in order (<see cref="EscapeOrder"/> with each side's <see cref="Landing"/>).
        /// <paramref name="localNormals"/>: each side's outward normal in the car's frame (x right, y up, z forward).
        /// </summary>
        public static List<EscapeSide> Escapes(Vec3 centre, Vec3 right, Vec3 up, Vec3 forward, Vec3 half, IReadOnlyList<Vec3> localNormals)
        {
            var world = new List<Vec3>();
            foreach (Vec3 l in localNormals) world.Add(right * l.X + up * l.Y + forward * l.Z);
            var result = new List<EscapeSide>();
            foreach (int i in EscapeOrder(world))
                result.Add(new EscapeSide { Side = i, Normal = world[i], Up = world[i].Y, Landing = Landing(centre, right, up, forward, half, world[i]) });
            return result;
        }

        /// <summary>The four sides of a car in its frame (x right, z forward): left, right, front, rear.</summary>
        public static readonly Vec3[] BoxSides = { new Vec3(-1, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, 0, -1) };

        /// <summary>
        /// The offset (car frame) for a borrowed take at <paramref name="t"/>: <paramref name="door"/> (the door's offset from the
        /// take's own door) until <paramref name="from"/>, <paramref name="seat"/> (the seat's offset) after <paramref name="to"/>,
        /// smoothstepped between. For an exit pass the times the other way round (from &gt; to) to go from the seat to the door.
        /// </summary>
        public static Vec3 Shift(Vec3 door, Vec3 seat, double t, double from, double to)
        {
            double k = Smooth(from, to, t);
            return door + (seat - door) * k;
        }

        /// <summary>0 at a, 1 at b, smoothstep between (a &gt; b runs it backwards); a step at a when a == b.</summary>
        public static double Smooth(double a, double b, double t)
        {
            if (a == b) return t < a ? 0 : 1;
            double x = Math.Max(0, Math.Min(1, (t - a) / (b - a)));
            return x * x * (3 - 2 * x);
        }

        static Vec3 Flat(Vec3 v) => new Vec3(v.X, 0, v.Z);
    }
}
