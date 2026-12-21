namespace GameSystems.Phone
{
    /// <summary>What the player is in the middle of, for whether a phone may be up.</summary>
    public struct PhoneFacts
    {
        /// <summary>The game is still loading, a save is being put back, or a cutscene or fade has the screen.</summary>
        public bool Loading;
        /// <summary>A menu, a map or a shop dialog is up; something else has the player's controls.</summary>
        public bool Screen, Held;
        /// <summary>Down or dead; being cuffed or arrested.</summary>
        public bool Down, Arrest;
        /// <summary>Getting in or out of, on or off a vehicle; breaking into one or pulling its driver out.</summary>
        public bool Entering;
        /// <summary>Aiming, firing or drawing a weapon.</summary>
        public bool Armed;
    }

    public static class PhoneRules
    {
        /// <summary>Why the phone cannot be up now, or null: it neither opens nor stays open then. A weapon in the hand only shuts an
        /// open phone (<paramref name="opening"/> false); on opening the host puts the weapon away.</summary>
        public static string Blocked(in PhoneFacts f, bool opening)
        {
            if (f.Loading) return "loading";
            if (f.Down) return "down";
            if (f.Arrest) return "arrest";
            if (f.Screen) return "screen";
            if (f.Entering) return "entering";
            if (f.Held) return "held";
            return !opening && f.Armed ? "armed" : null;
        }
    }
}
