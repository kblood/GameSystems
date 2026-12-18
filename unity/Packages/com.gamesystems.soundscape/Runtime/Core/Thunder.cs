using System;

namespace GameSystems.Soundscape
{
    /// <summary>How one lightning strike sounds where the listener is.</summary>
    public struct ThunderCue
    {
        /// <summary>From the flash to the first rumble (s): the distance at the speed of sound.</summary>
        public double DelayS;
        /// <summary>0..1.</summary>
        public double Gain;
        /// <summary>The air takes the crack out of far thunder: a low-pass cut-off (Hz).</summary>
        public double CutoffHz;
        /// <summary>Which recording (0 .. variants-1).</summary>
        public int Variant;
        /// <summary>Playback rate: far thunder a little slower and lower.</summary>
        public double Pitch;

        public override string ToString() => FormattableString.Invariant($"thunder in {DelayS:0.0} s, gain {Gain:0.00}, {CutoffHz:0} Hz, variant {Variant}, pitch {Pitch:0.00}");
    }

    /// <summary>
    /// Thunder for a strike (lane audio-mix, OpenCityUnity BACKLOG 34): a delay of distance / 343 m/s, a gain that falls with
    /// distance (a strike 9 km off is a faint rumble), a low-pass that closes from 9 kHz over a near strike to a few hundred Hz far
    /// off, and a recording picked by a seeded hash so a storm does not repeat one clip.
    /// </summary>
    public static class Thunder
    {
        public const double SpeedOfSound = 343;
        public const double NearCutoffHz = 9000, FarCutoffHz = 350;

        public static ThunderCue Plan(double distanceM, double intensity, int variants, uint seed)
        {
            double d = double.IsNaN(distanceM) || distanceM < 0 ? 0 : distanceM;
            double i = double.IsNaN(intensity) ? 0 : Math.Max(0, Math.Min(1, intensity));
            double fall = Math.Max(0.12, Math.Min(1, 1.1 - d / 9000));
            return new ThunderCue
            {
                DelayS = d / SpeedOfSound,
                Gain = Math.Max(0.1, i) * fall,
                CutoffHz = Math.Max(FarCutoffHz, Math.Min(NearCutoffHz, NearCutoffHz * Math.Exp(-d / 2500))),
                Variant = variants > 0 ? (int)(Hash(seed) % (uint)variants) : 0,
                Pitch = 1 - 0.12 * Math.Min(1, d / 8000),
            };
        }

        /// <summary>A 32-bit mix (lowbias32): neighbouring seeds pick unrelated variants.</summary>
        public static uint Hash(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352d;
            x ^= x >> 15; x *= 0x846ca68b;
            x ^= x >> 16;
            return x;
        }
    }
}
