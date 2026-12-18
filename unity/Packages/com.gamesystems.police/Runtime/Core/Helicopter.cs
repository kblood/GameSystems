using System;

namespace GameSystems.Police
{
    /// <summary>
    /// The police helicopter (0.6.0): called at <see cref="FromStars"/> stars, it comes in from <see cref="ArriveFrom"/> m off, circles
    /// where the police believe the suspect is at <see cref="Altitude"/> m and holds its spotlight there; with nobody's eyes on him the
    /// beam sweeps round that place. Below <see cref="StaysToStars"/> stars for <see cref="LeaveAfter"/> s it flies off. Metres, seconds,
    /// the traffic frame (yaw: forward = (sin, cos)).
    /// </summary>
    public static class HeliRules
    {
        public const int FromStars = 5, StaysToStars = 4;
        public const double Altitude = 46, Cruise = 26, Accel = 7, Orbit = 24, OrbitRate = 0.11, ArriveFrom = 260, LeaveAfter = 8, GoneAt = 420;
        /// <summary>The beam's spot on the ground: its radius (m), how fast it moves (m/s), and the sweep round a place nobody sees him at.</summary>
        public const double BeamRadius = 5.5, BeamSlew = 16, SweepRadius = 10, SweepRate = 0.75;
        /// <summary>Within this of the believed position (m) the helicopter orbits; farther it flies straight there.</summary>
        public const double OrbitFrom = 70;
    }

    public enum HeliPhase { Arriving, Overhead, Leaving, Gone }

    /// <summary>
    /// The helicopter's flight and its spotlight (0.6.0), engine-free: <see cref="Step"/> it each frame with where the police believe the
    /// suspect is and whether one of them has him in sight; the host draws it at (<see cref="X"/>, <see cref="Z"/>) at
    /// <see cref="HeliRules.Altitude"/> over the ground there, aims the light at the beam's spot and asks <see cref="InBeam"/>.
    /// </summary>
    public sealed class HeliPilot
    {
        public double X, Z, VX, VZ, Yaw;
        public double BeamX, BeamZ;
        public HeliPhase Phase = HeliPhase.Arriving;
        /// <summary>The beam is sweeping (nobody sees the suspect).</summary>
        public bool Sweeping { get; private set; }
        double orbit, sweep, lowSince = double.NaN, leaveX, leaveZ;

        /// <summary>A helicopter <see cref="HeliRules.ArriveFrom"/> m from the target, on the bearing <paramref name="bearing"/> (radians).</summary>
        public static HeliPilot Arrive(double targetX, double targetZ, double bearing)
        {
            var h = new HeliPilot
            {
                X = targetX + Math.Sin(bearing) * HeliRules.ArriveFrom, Z = targetZ + Math.Cos(bearing) * HeliRules.ArriveFrom,
                orbit = bearing,
            };
            h.Yaw = Math.Atan2(targetX - h.X, targetZ - h.Z);
            h.BeamX = h.X; h.BeamZ = h.Z;
            return h;
        }

        public double Speed => Math.Sqrt(VX * VX + VZ * VZ);

        /// <summary>
        /// One step of <paramref name="dt"/> at host time <paramref name="now"/>: <paramref name="stars"/>, the believed position
        /// (<paramref name="hasTarget"/> false: none), and whether an officer, a unit or the helicopter itself sees him now.
        /// </summary>
        public void Step(double dt, double now, int stars, bool hasTarget, double tx, double tz, bool seen)
        {
            if (Phase == HeliPhase.Gone || dt <= 0) return;
            if (Phase != HeliPhase.Leaving)
            {
                if (stars < HeliRules.StaysToStars || !hasTarget)
                {
                    if (double.IsNaN(lowSince)) lowSince = now;
                    if (now - lowSince >= HeliRules.LeaveAfter) Leave();
                }
                else lowSince = double.NaN;
            }
            double gx, gz;
            if (Phase == HeliPhase.Leaving) { gx = leaveX; gz = leaveZ; }
            else if (!hasTarget) { gx = X; gz = Z; }
            else
            {
                double d = Dist(X, Z, tx, tz);
                if (d > HeliRules.OrbitFrom) { gx = tx; gz = tz; }
                else
                {
                    if (Phase == HeliPhase.Arriving) Phase = HeliPhase.Overhead;
                    orbit += HeliRules.OrbitRate * dt;
                    gx = tx + Math.Sin(orbit) * HeliRules.Orbit;
                    gz = tz + Math.Cos(orbit) * HeliRules.Orbit;
                }
            }
            // fly toward the goal: the wanted velocity there, reached at no more than Accel
            double ex = gx - X, ez = gz - Z, dist = Math.Sqrt(ex * ex + ez * ez);
            double want = Math.Min(HeliRules.Cruise, dist * 0.6);
            double wx = dist > 1e-6 ? ex / dist * want : 0, wz = dist > 1e-6 ? ez / dist * want : 0;
            double ax = wx - VX, az = wz - VZ, a = Math.Sqrt(ax * ax + az * az), cap = HeliRules.Accel * dt;
            if (a > cap) { ax *= cap / a; az *= cap / a; }
            VX += ax; VZ += az;
            X += VX * dt; Z += VZ * dt;
            // nose into the flight, or toward the target while it hovers
            double face = Speed > 3 ? Math.Atan2(VX, VZ) : hasTarget ? Math.Atan2(tx - X, tz - Z) : Yaw;
            double turn = Math.Atan2(Math.Sin(face - Yaw), Math.Cos(face - Yaw));
            Yaw += Math.Max(-1.2 * dt, Math.Min(1.2 * dt, turn));
            // the beam: on him while seen, sweeping round the believed place while not, under the helicopter while it leaves
            double bx, bz;
            Sweeping = !seen && hasTarget && Phase != HeliPhase.Leaving;
            if (Phase == HeliPhase.Leaving || !hasTarget) { bx = X; bz = Z; }
            else if (Sweeping)
            {
                sweep += HeliRules.SweepRate * dt;
                bx = tx + Math.Sin(sweep) * HeliRules.SweepRadius;
                bz = tz + Math.Cos(sweep * 0.73) * HeliRules.SweepRadius;
            }
            else { bx = tx; bz = tz; }
            double bdx = bx - BeamX, bdz = bz - BeamZ, bd = Math.Sqrt(bdx * bdx + bdz * bdz), slew = HeliRules.BeamSlew * dt * (Phase == HeliPhase.Arriving ? 2 : 1);
            if (bd > slew) { BeamX += bdx / bd * slew; BeamZ += bdz / bd * slew; }
            else { BeamX = bx; BeamZ = bz; }
            if (Phase == HeliPhase.Leaving && Dist(X, Z, leaveX, leaveZ) < 40) Phase = HeliPhase.Gone;
        }

        /// <summary>Off it goes, away from where it is circling.</summary>
        public void Leave()
        {
            if (Phase == HeliPhase.Leaving || Phase == HeliPhase.Gone) return;
            Phase = HeliPhase.Leaving;
            double ax = Math.Sin(orbit), az = Math.Cos(orbit);
            leaveX = X + ax * HeliRules.GoneAt;
            leaveZ = Z + az * HeliRules.GoneAt;
        }

        /// <summary>A point on the ground (x, z) is in the beam's spot (beyond the light's reach of <paramref name="reach"/> m: never).</summary>
        public bool InBeam(double x, double z, double reach = 160)
        {
            if (Phase == HeliPhase.Gone || Phase == HeliPhase.Leaving) return false;
            if (Dist(X, Z, BeamX, BeamZ) > reach) return false;
            return Dist(x, z, BeamX, BeamZ) <= HeliRules.BeamRadius;
        }

        static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
    }
}
