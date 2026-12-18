namespace GameSystems.Saves
{
    /// <summary>What the player is doing when he asks to save, as the host sees it.</summary>
    public struct SaveFacts
    {
        /// <summary>Stars, or a call to the police under way.</summary>
        public bool Wanted;
        /// <summary>A mission is running (a failed one waiting for a retry included).</summary>
        public bool InMission;
        /// <summary>Down, being arrested, a fade or a load under way, a menu up: the game is not in play.</summary>
        public bool Busy;
    }

    /// <summary>
    /// When a save is refused. A quick-save (and a save from the pause menu) is not allowed while wanted or during a mission,
    /// as a GTA safehouse would not let him: a load gives back neither, so it would be a free escape. A load is refused only
    /// while the game is busy. The autosave of a passed mission is the director's own and is not checked here.
    /// </summary>
    public static class SaveRules
    {
        public const string WantedRefusal = "Can't save while wanted", MissionRefusal = "Can't save during a mission", BusyRefusal = "Can't save now";

        /// <summary>Null when a save may be made now, else the line the HUD shows.</summary>
        public static string SaveRefusal(SaveFacts facts)
        {
            if (facts.Busy) return BusyRefusal;
            if (facts.Wanted) return WantedRefusal;
            if (facts.InMission) return MissionRefusal;
            return null;
        }

        /// <summary>Null when a load may start now, else why not.</summary>
        public static string LoadRefusal(SaveFacts facts) => facts.Busy ? "Can't load now" : null;
    }
}
