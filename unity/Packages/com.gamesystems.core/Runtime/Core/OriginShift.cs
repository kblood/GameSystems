using System;

namespace GameSystems.Core
{
    /// <summary>
    /// Floating-origin bookkeeping in doubles (OpenCity Unity plan 3, Precision): world positions are kept as doubles,
    /// the engine sees them relative to an origin that jumps in whole cells (768 m by default) once the camera is more
    /// than half a cell plus a hysteresis margin from it.
    /// </summary>
    public sealed class OriginShift
    {
        public double CellSize { get; }
        public double Hysteresis { get; }
        public double OriginX { get; private set; }
        public double OriginZ { get; private set; }

        public OriginShift(double cellSize = 768.0, double hysteresis = 64.0)
        {
            if (!(cellSize > 0)) throw new ArgumentOutOfRangeException(nameof(cellSize));
            if (hysteresis < 0 || hysteresis >= cellSize / 2) throw new ArgumentOutOfRangeException(nameof(hysteresis));
            CellSize = cellSize;
            Hysteresis = hysteresis;
        }

        /// <summary>
        /// Given the camera's absolute position, moves the origin when needed. Returns true and the shift (new origin
        /// minus old) that every engine-space position must be moved by (subtract it) when the origin moved.
        /// </summary>
        public bool Update(double worldX, double worldZ, out double shiftX, out double shiftZ)
        {
            shiftX = shiftZ = 0;
            double limit = CellSize / 2 + Hysteresis;
            if (Math.Abs(worldX - OriginX) <= limit && Math.Abs(worldZ - OriginZ) <= limit) return false;
            double nx = Math.Round(worldX / CellSize) * CellSize;
            double nz = Math.Round(worldZ / CellSize) * CellSize;
            shiftX = nx - OriginX;
            shiftZ = nz - OriginZ;
            OriginX = nx;
            OriginZ = nz;
            return shiftX != 0 || shiftZ != 0;
        }

        public void ToLocal(double worldX, double worldZ, out float x, out float z)
        {
            x = (float)(worldX - OriginX);
            z = (float)(worldZ - OriginZ);
        }

        public void ToWorld(float x, float z, out double worldX, out double worldZ)
        {
            worldX = x + OriginX;
            worldZ = z + OriginZ;
        }
    }
}
