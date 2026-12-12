using System.Text.RegularExpressions;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// Which car materials take wear and crash marks (vehicle-materials wear.js): a body material named as paint, plastic, a skin,
    /// a bumper, a panel, a wrap, a livery or trim, and not a cavity, chassis, engine, lettering, plate, chrome, glass, lamp,
    /// interior, tyre or rubber one. The browser installs its paint program on these (paint-material.js) and gives every mesh they
    /// draw the `crumple` attribute the crumple's crash marks go into; plastic, cladding and trim are the plastic kind (they whiten
    /// and scuff, never gouge to primer or metal).
    /// </summary>
    public static class WearMaterial
    {
        const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Wear = new Regex("paint|plastic|skin|bumper|body|panel|wrap|livery|trim", Options);
        static readonly Regex NotWear = new Regex("cavity|chassis|engine|lettering|plate|reservoir|chrome|glass|lamp|light|interior|tyre|tire|rubber|carpet", Options);
        static readonly Regex Plastic = new Regex("plastic|cladding|trim", Options);

        /// <summary>wear.js isWearMaterial.</summary>
        public static bool Is(string name) => !string.IsNullOrEmpty(name) && Wear.IsMatch(name) && !NotWear.IsMatch(name);

        /// <summary>wear.js wearKind: true for the plastic kind (PAINT_KINDS.plastic), false for paint.</summary>
        public static bool IsPlastic(string name) => !string.IsNullOrEmpty(name) && Plastic.IsMatch(name);
    }
}
