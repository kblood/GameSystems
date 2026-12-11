using System;

namespace GameSystems.Vehicles
{
    /// <summary>A box of the chassis collider: full size and centre offset from the centre of mass (body frame, metres).</summary>
    public struct ChassisBox
    {
        public Vec3 Size, Offset;
        public ChassisBox(Vec3 size, Vec3 offset) { Size = size; Offset = offset; }
        public double Volume => Size.X * Size.Y * Size.Z;
    }

    /// <summary>
    /// The chassis body of extensions/vehicle-dynamics createBody: two boxes in the frame of the centre of mass (the body origin is
    /// the model root + rotate(q, CenterM)): the cabin box, raised by the clearance so the tyres can climb a grade break, and the belly
    /// box under it, as long as part of the wheelbase. <see cref="Inertia"/> gives the body's inertia tensor about the centre of mass
    /// for a mass spread evenly through both boxes (what a physics engine derives from the shapes when the mass is set).
    /// </summary>
    public static class ChassisShape
    {
        public static ChassisBox[] Boxes(DynamicsTuning t)
        {
            double width = t.ChassisSizeM.X, height = t.ChassisSizeM.Y, length = t.ChassisSizeM.Z;
            Vec3 offset = t.ChassisOffsetM - t.CenterM;
            double clearance = height * t.ChassisClearance;
            double belly = height * t.ChassisBelly;
            return new[]
            {
                new ChassisBox(new Vec3(width, height - clearance, length), offset + new Vec3(0, clearance / 2, 0)),
                new ChassisBox(new Vec3(width, belly, Math.Min(t.WheelbaseM * t.ChassisBellyLength, length)),
                    offset + new Vec3(0, clearance - (height + belly) / 2, 0)),
            };
        }

        /// <summary>
        /// Inertia tensor (kg m^2) about the centre of mass, as the symmetric matrix entries xx, yy, zz, xy, xz, yz (the products of
        /// inertia carry their sign: I_ab = -sum m a b). Each box contributes its own tensor plus the parallel-axis shift.
        /// </summary>
        public static (double xx, double yy, double zz, double xy, double xz, double yz) Inertia(DynamicsTuning t, double massKg)
        {
            ChassisBox[] boxes = Boxes(t);
            double volume = 0;
            foreach (ChassisBox b in boxes) volume += b.Volume;
            double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
            foreach (ChassisBox b in boxes)
            {
                double m = massKg * b.Volume / volume;
                double sx = b.Size.X, sy = b.Size.Y, sz = b.Size.Z, ox = b.Offset.X, oy = b.Offset.Y, oz = b.Offset.Z;
                xx += m * (sy * sy + sz * sz) / 12 + m * (oy * oy + oz * oz);
                yy += m * (sx * sx + sz * sz) / 12 + m * (ox * ox + oz * oz);
                zz += m * (sx * sx + sy * sy) / 12 + m * (ox * ox + oy * oy);
                xy -= m * ox * oy;
                xz -= m * ox * oz;
                yz -= m * oy * oz;
            }
            return (xx, yy, zz, xy, xz, yz);
        }

        /// <summary>
        /// Principal moments and the rotation of the principal axes for a chassis that is symmetric left to right (no x products):
        /// the yz block is diagonalised by a turn of <c>angle</c> radians about x. Returns (Ixx, Iyy', Izz', angle).
        /// </summary>
        public static (double x, double y, double z, double angle) Principal(DynamicsTuning t, double massKg)
        {
            var I = Inertia(t, massKg);
            double angle = 0.5 * Math.Atan2(2 * I.yz, I.yy - I.zz);
            double c = Math.Cos(angle), s = Math.Sin(angle);
            double y = c * c * I.yy + 2 * s * c * I.yz + s * s * I.zz;
            double z = s * s * I.yy - 2 * s * c * I.yz + c * c * I.zz;
            return (I.xx, y, z, angle);
        }
    }
}
