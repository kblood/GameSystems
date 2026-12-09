namespace GameSystems.Core
{
    /// <summary>
    /// The mulberry32 generator the JS world generator uses (extensions/world-layout/geometry.js), bit for bit, so a
    /// seed gives the same sequence in the browser build and in Unity. NextDouble() is in [0, 1).
    /// </summary>
    public sealed class Mulberry32
    {
        int state;

        public Mulberry32(int seed) { state = seed; }

        public uint NextUInt()
        {
            unchecked
            {
                state += 0x6D2B79F5;
                uint s = (uint)state;
                uint t = (s ^ (s >> 15)) * (1u | s);
                t = (t + ((t ^ (t >> 7)) * (61u | t))) ^ t;
                return t ^ (t >> 14);
            }
        }

        public double NextDouble() => NextUInt() / 4294967296.0;
    }
}
