using System;

namespace GameSystems.Signage
{
    /// <summary>
    /// A sign board in the city's frame (JS frame of GameSystems: x east, y up, z south; yaw about +y, forward (sin yaw, cos yaw)):
    /// a box with its centre, size and yaw. Its depth axis is (sin yaw, 0, cos yaw), its width axis (cos yaw, 0, -sin yaw).
    /// </summary>
    public struct SignBoard
    {
        public double X, Y, Z, Width, Height, Depth, Yaw;

        public SignBoard(double x, double y, double z, double width, double height, double depth, double yaw)
        {
            X = x; Y = y; Z = z; Width = width; Height = height; Depth = depth; Yaw = yaw;
        }
    }

    /// <summary>
    /// The face of a board that carries the lettering, in the city's frame: its centre (lifted a little off the board), the
    /// outward normal, the reader's right along the face (for a reader in front, looking at it), and the face's size. A point of
    /// the lettering at (u right, v up) metres from the face centre is at Centre + u * Right + v * Up.
    /// </summary>
    public struct SignFace
    {
        public double X, Y, Z;
        /// <summary>The outward normal (unit, horizontal).</summary>
        public double NormalX, NormalZ;
        /// <summary>The reader's right along the face (unit, horizontal): (NormalZ, 0, -NormalX) in a right-handed y-up frame.</summary>
        public double RightX, RightZ;
        public double Width, Height;

        /// <summary>The yaw of the outward normal (the yaw a reader in front faces is this plus pi).</summary>
        public double Yaw => Math.Atan2(NormalX, NormalZ);

        /// <summary>The city-frame point at (u, v) metres on the face.</summary>
        public void Point(double u, double v, out double x, out double y, out double z)
        {
            x = X + u * RightX;
            y = Y + v;
            z = Z + u * RightZ;
        }
    }

    /// <summary>
    /// Where lettering goes on a board, from the data. A board's yaw does not say which of its two big faces faces the street
    /// (exporters write a band at yaw 0 that faces -z), so the lettered face is the one away from a point inside the building or lot
    /// the board belongs to.
    /// </summary>
    public static class SignPlacement
    {
        /// <summary>Default lift of the lettering off the board face (m): enough against z-fighting at 150 m, too small to see.</summary>
        public const double Lift = 0.012;

        /// <summary>
        /// The face of <paramref name="board"/> away from (<paramref name="insideX"/>, <paramref name="insideZ"/>). When that point
        /// is level with the board (on its plane), the +depth face is taken.
        /// </summary>
        public static SignFace Face(SignBoard board, double insideX, double insideZ, double lift = Lift)
        {
            double dx = Math.Sin(board.Yaw), dz = Math.Cos(board.Yaw);
            double away = (board.X - insideX) * dx + (board.Z - insideZ) * dz;
            double s = away < 0 ? -1 : 1;
            return Outward(board, s * dx, s * dz, lift);
        }

        /// <summary>
        /// The face of <paramref name="board"/> whose outward normal is nearest to the yaw <paramref name="towardYaw"/> (for boards
        /// placed in code, where the facing is known: a dealer's lot sign facing the street).
        /// </summary>
        public static SignFace FaceToward(SignBoard board, double towardYaw, double lift = Lift)
        {
            double dx = Math.Sin(board.Yaw), dz = Math.Cos(board.Yaw);
            double s = dx * Math.Sin(towardYaw) + dz * Math.Cos(towardYaw) < 0 ? -1 : 1;
            return Outward(board, s * dx, s * dz, lift);
        }

        /// <summary>
        /// The four side faces of a box (a band round a booth), each lettered: +depth, +width, -depth, -width, in that order. A side
        /// face's width is the box's width or depth.
        /// </summary>
        public static SignFace[] Sides(SignBoard box, double lift = Lift)
        {
            double dx = Math.Sin(box.Yaw), dz = Math.Cos(box.Yaw);
            double wx = Math.Cos(box.Yaw), wz = -Math.Sin(box.Yaw);
            var faces = new SignFace[4];
            faces[0] = Outward(box, dx, dz, lift);
            faces[1] = Side(box, wx, wz, box.Width / 2, box.Depth, lift);
            faces[2] = Outward(box, -dx, -dz, lift);
            faces[3] = Side(box, -wx, -wz, box.Width / 2, box.Depth, lift);
            return faces;
        }

        static SignFace Outward(SignBoard b, double nx, double nz, double lift) => Side(b, nx, nz, b.Depth / 2, b.Width, lift);

        static SignFace Side(SignBoard b, double nx, double nz, double half, double width, double lift) => new SignFace
        {
            X = b.X + nx * (half + lift),
            Y = b.Y,
            Z = b.Z + nz * (half + lift),
            NormalX = nx,
            NormalZ = nz,
            RightX = nz,
            RightZ = -nx,
            Width = width,
            Height = b.Height,
        };
    }
}
