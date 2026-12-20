namespace GameSystems.Smashables
{
    /// <summary>
    /// What a quality tier spends on smashed props. <see cref="LiveDebris"/> loose pieces move under physics at once (the oldest is put
    /// to rest when another breaks loose), <see cref="Pieces"/> pieces exist at all, moving or at rest (the oldest at rest, preferably
    /// one nobody sees, is taken back when another is needed: its prop stays gone until it resets). <see cref="Jets"/> hydrants spray at
    /// once with <see cref="JetParticles"/> particles each; a spilled bin scatters <see cref="SpillBits"/> bits. Props within
    /// <see cref="ArmMetres"/> of a moving car have a collider (the JS kit's arm radius), so the car is stopped by a slow bump or a solid
    /// prop. Unlike the JS kit, MINIMAL keeps a few loose pieces and a spray: they are the feature, kept cheap.
    /// </summary>
    public sealed class SmashTier
    {
        public readonly string Name;
        public readonly int LiveDebris, Pieces, Jets, JetParticles, SpillBits;
        public readonly double ArmMetres;
        /// <summary>Loose pieces cast shadows.</summary>
        public readonly bool Shadows;

        public SmashTier(string name, int liveDebris, int pieces, int jets, int jetParticles, int spillBits, double armMetres, bool shadows)
        {
            Name = name; LiveDebris = liveDebris; Pieces = pieces; Jets = jets; JetParticles = jetParticles; SpillBits = spillBits;
            ArmMetres = armMetres; Shadows = shadows;
        }

        public static readonly SmashTier High = new SmashTier("HIGH", 24, 36, 6, 60, 18, 16, true);
        public static readonly SmashTier Medium = new SmashTier("MEDIUM", 16, 26, 4, 40, 14, 14, true);
        public static readonly SmashTier Low = new SmashTier("LOW", 8, 14, 2, 28, 10, 12, false);
        public static readonly SmashTier Minimal = new SmashTier("MINIMAL", 3, 6, 1, 16, 6, 10, false);

        /// <summary>The tier by name (MEDIUM for anything else).</summary>
        public static SmashTier Of(string tier)
        {
            switch (tier)
            {
                case "HIGH": return High;
                case "LOW": return Low;
                case "MINIMAL": return Minimal;
                default: return Medium;
            }
        }
    }

    /// <summary>
    /// When a smashed prop is put back whole (its loose piece gone, its spray stopped): far from the camera and out of its sight for a
    /// while, never in the first seconds (the player looks back). Props are never saved; a tile that unloads puts its props back too.
    /// </summary>
    public static class SmashReset
    {
        /// <summary>Metres from the camera, seconds unseen, and the least time since the smash.</summary>
        public const double FarMetres = 60, UnseenSeconds = 2.5, MinSeconds = 8;

        /// <summary>
        /// Is a prop smashed <paramref name="age"/> s ago, unseen for <paramref name="unseen"/> s (the prop's place and its piece both),
        /// the nearer of them <paramref name="distance"/> m from the camera, due to be put back?
        /// </summary>
        public static bool Due(double age, double unseen, double distance) => age >= MinSeconds && unseen >= UnseenSeconds && distance >= FarMetres;
    }
}
