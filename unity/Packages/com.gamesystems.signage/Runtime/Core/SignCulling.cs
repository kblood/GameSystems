using System;

namespace GameSystems.Signage
{
    /// <summary>
    /// How far away lettering is drawn, per quality tier (MINIMAL, LOW, MEDIUM, HIGH): 40, 70, 110 and 160 m for lettering with a
    /// 0.45 m cap height (a shop fascia), scaled with the cap height between 0.6 and 1.5 times (small lettering goes sooner, a
    /// station's band later), never past 40 m on MINIMAL. A sign shown at the range is hidden again only past 8 % beyond it, so one
    /// standing at the edge does not flicker.
    /// </summary>
    public static class SignCulling
    {
        public static readonly string[] Tiers = { "MINIMAL", "LOW", "MEDIUM", "HIGH" };
        public static readonly double[] Base = { 40, 70, 110, 160 };
        public const double ReferenceCap = 0.45;
        public const double Hysteresis = 0.08;
        public const double MinimalCeiling = 40;

        /// <summary>The tier's index in <see cref="Tiers"/>, case ignored; an unknown name is HIGH.</summary>
        public static int TierIndex(string tier)
        {
            for (int i = 0; i < Tiers.Length; i++)
                if (string.Equals(Tiers[i], tier, StringComparison.OrdinalIgnoreCase)) return i;
            return Tiers.Length - 1;
        }

        /// <summary>The draw range (m) of lettering with cap height <paramref name="cap"/> on the tier at <paramref name="tier"/>.</summary>
        public static double Range(int tier, double cap)
        {
            tier = Math.Max(0, Math.Min(Tiers.Length - 1, tier));
            double scale = Math.Max(0.6, Math.Min(1.5, cap / ReferenceCap));
            double r = Base[tier] * scale;
            return tier == 0 ? Math.Min(r, MinimalCeiling) : r;
        }

        /// <summary>Whether a sign at <paramref name="distance"/> is drawn, given whether it was and its range.</summary>
        public static bool Visible(bool was, double distance, double range) =>
            was ? distance <= range * (1 + Hysteresis) : distance <= range;
    }

    /// <summary>
    /// Which ink reads on a board colour: dark on light boards, light otherwise. The split is at a relative luminance of 0.3, a
    /// little above where black and white contrast equally (0.18), so mid-tone boards keep the light lettering shop signs usually have.
    /// </summary>
    public static class SignInk
    {
        public static bool Dark(int rgb)
        {
            double r = Lin(((rgb >> 16) & 255) / 255.0), g = Lin(((rgb >> 8) & 255) / 255.0), b = Lin((rgb & 255) / 255.0);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.3;
        }

        /// <summary>Parses "#rrggbb" (the # optional).</summary>
        public static int Rgb(string hex)
        {
            if (hex == null) throw new ArgumentNullException(nameof(hex));
            string h = hex.StartsWith("#", StringComparison.Ordinal) ? hex.Substring(1) : hex;
            if (h.Length != 6) throw new FormatException($"sign colour '{hex}' is not #rrggbb");
            return Convert.ToInt32(h, 16);
        }

        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
