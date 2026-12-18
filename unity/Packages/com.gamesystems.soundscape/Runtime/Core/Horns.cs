using System;

namespace GameSystems.Soundscape
{
    /// <summary>A car class's horn: which recording (the host's clip name), its playback rate and gain.</summary>
    public sealed class HornProfile
    {
        public readonly string Class, Voice;
        public readonly double Pitch, Gain;

        public HornProfile(string carClass, string voice, double pitch, double gain)
        {
            Class = carClass; Voice = voice; Pitch = pitch; Gain = gain;
        }
    }

    /// <summary>
    /// A horn per car class (lane audio-mix, OpenCityUnity BACKLOG 33): a hatch beeps high, a coupe has a dual-tone horn, an SUV
    /// a deeper one, a van or truck the deepest; anything else gets the sedan's. The class is the car id's last word
    /// ("mote_hatch" is a hatch). Voices name the host's recordings: "high", "dual", "deep".
    /// </summary>
    public static class Horns
    {
        public static readonly HornProfile[] Known =
        {
            new HornProfile("hatch", "high", 1.0, 0.85),
            new HornProfile("coupe", "dual", 1.0, 0.9),
            new HornProfile("sedan", "dual", 0.94, 0.9),
            new HornProfile("suv", "deep", 1.0, 1.0),
            new HornProfile("van", "deep", 0.9, 1.0),
            new HornProfile("truck", "deep", 0.82, 1.0),
        };

        /// <summary>The class of a car id: its last "_" word ("halden_suv" is "suv"), lower case.</summary>
        public static string ClassOf(string carId)
        {
            if (string.IsNullOrEmpty(carId)) return "sedan";
            int cut = carId.LastIndexOf('_');
            return (cut >= 0 ? carId.Substring(cut + 1) : carId).ToLowerInvariant();
        }

        public static HornProfile For(string carId)
        {
            string c = ClassOf(carId);
            foreach (var h in Known) if (h.Class == c) return h;
            foreach (var h in Known) if (h.Class == "sedan") return h;
            throw new InvalidOperationException("no sedan horn");
        }
    }

    /// <summary>
    /// The horn's level while a key is held: up in <see cref="AttackS"/>, held as long as the key is, then down in
    /// <see cref="ReleaseS"/>; a tap still sounds for <see cref="MinimumS"/> so it is heard as a beep, not a click.
    /// </summary>
    public sealed class HornEnvelope
    {
        public const double AttackS = 0.012, ReleaseS = 0.09, MinimumS = 0.14;

        public double Level { get; private set; }
        /// <summary>How long the current blast has sounded (s); 0 when silent.</summary>
        public double Held { get; private set; }
        /// <summary>Blasts started so far.</summary>
        public int Blasts { get; private set; }
        public bool Sounding => Level > 0;

        /// <summary>Advances by <paramref name="dt"/> s with the key down or up; returns the level (0..1).</summary>
        public double Step(bool pressed, double dt)
        {
            if (!(dt > 0)) dt = 0;
            if (pressed && Level <= 0 && Held <= 0) Blasts++;
            bool on = pressed || (Held > 0 && Held < MinimumS);
            if (on)
            {
                Held += dt;
                Level = Math.Min(1, Level + dt / AttackS);
            }
            else
            {
                Level = Math.Max(0, Level - dt / ReleaseS);
                if (Level <= 0) Held = 0;
            }
            return Level;
        }

        public void Stop() { Level = 0; Held = 0; }
    }
}
