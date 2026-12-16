using System;
using System.Collections.Generic;

namespace GameSystems.Weapons
{
    /// <summary>A gunshot's layer mix (catalog soundProfiles; the manifest's sounds.mix): gain per layer, jitter, far band-pass.</summary>
    public sealed class GunshotProfile
    {
        public double Crack = 1, Body = 0.85, Mech = 0.3, Tail = 0.55, Pitch = 0.04, Gain = 0.08, FarPop = 1400;
        /// <summary>A plain pistol (gunshot-audio mix.js DEFAULT_PROFILE), for a weapon without a mix.</summary>
        public static readonly GunshotProfile Default = new GunshotProfile();

        internal static GunshotProfile Read(Dictionary<string, object> m) => new GunshotProfile
        {
            Crack = WeaponManifest.Num(m, "crack", 1), Body = WeaponManifest.Num(m, "body", 0.85), Mech = WeaponManifest.Num(m, "mech", 0.3),
            Tail = WeaponManifest.Num(m, "tail", 0.55), Pitch = WeaponManifest.Num(m, "pitch", 0.04), Gain = WeaponManifest.Num(m, "gain", 0.08),
            FarPop = WeaponManifest.Num(m, "farPop", 1400),
        };
    }

    /// <summary>Per quality tier: concurrent dry shots and tails (the oldest gives way), and whether the mechanics play.</summary>
    public readonly struct GunshotLimits
    {
        public readonly int Shots, Tails;
        /// <summary>Mechanics for every shot, or only the listener's own (<see cref="MechOwnOnly"/>), or none.</summary>
        public readonly bool Mech, MechOwnOnly, NearFilter;
        public GunshotLimits(int shots, int tails, bool mech, bool mechOwnOnly, bool nearFilter)
        { Shots = shots; Tails = tails; Mech = mech; MechOwnOnly = mechOwnOnly; NearFilter = nearFilter; }

        /// <summary>mix.js TIER_LIMITS by the host's tier name (MINIMAL, LOW, MEDIUM/mid, HIGH; any case).</summary>
        public static GunshotLimits For(string tier)
        {
            switch ((tier ?? "").ToLowerInvariant())
            {
                case "minimal": return new GunshotLimits(4, 2, false, false, false);
                case "low": return new GunshotLimits(6, 3, true, true, false);
                case "high": return new GunshotLimits(16, 6, true, false, true);
                default: return new GunshotLimits(10, 4, true, false, true);
            }
        }
    }

    /// <summary>One shot as heard: layer gains, the filter, the delay. Null from <see cref="GunshotMix.Shot"/> when out of earshot.</summary>
    public sealed class GunshotHeard
    {
        public double Distance, Delay, Crack, Body, Mech, Tail, TailCutoff, TailRate = 1;
        public bool Far, Pan;
        /// <summary>The dry layers' filter: none, a low-pass (air absorption) or the far band-pass, at <see cref="FilterHz"/>.</summary>
        public GunshotFilter Filter;
        public double FilterHz;
    }

    public enum GunshotFilter { None, LowPass, BandPass }

    /// <summary>
    /// Mixing rules for a layered gunshot, a port of GameSystems extensions/gunshot-audio/mix.js (no audio engine here; the host
    /// plays the layers of audio/gunshots: crack, body, mech by mechanism, tail by environment). Distances are in units of the
    /// weapon's loudness radius L (metres): the dry layers fall as 1 / (1 + d / 0.12 L), the tail five times slower; air
    /// absorption is a low-pass at 20 kHz * exp(-d / 2.2 L); beyond 4 L only a band-passed crack and the tail are left; nothing
    /// beyond 10 L (fading from 7 L); sound arrives d / 343 s late (at most 1.5 s).
    /// </summary>
    public static class GunshotMix
    {
        public const double SpeedOfSound = 343;
        public static readonly string[] Layers = { "crack", "body", "mech", "tail" };

        static double Clamp(double x, double lo, double hi) => Math.Min(hi, Math.Max(lo, x));

        /// <summary>
        /// The mix of one shot heard at <paramref name="distance"/> metres. <paramref name="own"/>: the listener fired it (no delay,
        /// no panning, full mechanics). <paramref name="tailGain"/>: the environment's tail gain (street 1).
        /// </summary>
        public static GunshotHeard Shot(double distance, double loudness, GunshotProfile profile, GunshotLimits limits, bool own,
            bool occluded = false, string mechanism = "slide", double tailGain = 1)
        {
            var p = profile ?? GunshotProfile.Default;
            double L = Math.Max(4, loudness > 0 ? loudness : 35);
            double d = own ? 0 : Math.Max(0, distance);
            double audible = L * 10;
            if (d >= audible) return null;
            double edge = d > audible * 0.7 ? 1 - (d - audible * 0.7) / (audible * 0.3) : 1;
            double r0 = L * 0.12;
            double dry = edge / (1 + d / r0);
            double wet = edge / (1 + d / (r0 * 5));
            bool far = d > L * 4;
            double cutoff = Clamp(20000 * Math.Exp(-d / (L * 2.2)), 600, 20000);
            if (occluded) { dry *= 0.4; cutoff = Math.Min(cutoff, 900); }
            double bodyKeep = Clamp(1 - (d - L * 1.5) / (L * 2.5), 0.25, 1);
            bool mechOn = mechanism != null && mechanism != "none" && limits.Mech && (!limits.MechOwnOnly || own);
            const double mechReach = 14;
            var heard = new GunshotHeard
            {
                Distance = d,
                Far = far,
                Delay = own ? 0 : Math.Min(1.5, d / SpeedOfSound),
                Crack = p.Crack * dry * (far ? 1.6 : 1),
                Body = far ? 0 : p.Body * dry * bodyKeep,
                Mech = mechOn && d < mechReach ? p.Mech * (own ? 1 : 0.7 * (1 - d / mechReach)) : 0,
                Tail = p.Tail * tailGain * wet * (occluded ? 0.8 : 1),
                TailCutoff = Clamp(cutoff * 0.55, 450, 7000),
                TailRate = far ? 0.92 : 1,
                Pan = !own,
            };
            if (far) { heard.Filter = GunshotFilter.BandPass; heard.FilterHz = p.FarPop; }
            else if (cutoff < 19000 && (limits.NearFilter || occluded || d > L * 1.5)) { heard.Filter = GunshotFilter.LowPass; heard.FilterHz = cutoff; }
            return heard;
        }

        /// <summary>Playback rate and gain multipliers for one layer within the profile's jitter (two uniform numbers in [0, 1)).</summary>
        public static void Jitter(GunshotProfile profile, double r1, double r2, out double rate, out double gain)
        {
            var p = profile ?? GunshotProfile.Default;
            rate = 1 + (r1 * 2 - 1) * p.Pitch;
            gain = 1 + (r2 * 2 - 1) * p.Gain;
        }

        /// <summary>A take index in [0, takes) other than <paramref name="last"/> (back-to-back shots never repeat a sample).</summary>
        public static int PickTake(int takes, int last, double random)
        {
            if (takes <= 1) return 0;
            int next = (int)Math.Floor(random * (takes - 1));
            if (next >= takes - 1) next = takes - 2;
            return last >= 0 && next >= last ? next + 1 : next;
        }

        /// <summary>The layer file's name in audio/gunshots without the extension: crack_pistol_01, mech_slide_02, tail_street_03.</summary>
        public static string FileName(string layer, string bank, int take) => $"{layer}_{bank}_{take + 1:00}";
    }
}
