using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GameSystems.Saves
{
    /// <summary>What reading a slot found.</summary>
    public enum SaveStatus
    {
        /// <summary>A save of this version, read.</summary>
        Ok,
        /// <summary>No file: an empty slot.</summary>
        Missing,
        /// <summary>A file that is not a save (cut short, edited, not JSON).</summary>
        Corrupt,
        /// <summary>A save of another file version (<see cref="SaveVersionException"/>); not read, not migrated.</summary>
        OtherVersion,
    }

    /// <summary>One slot as a menu lists it: its id, what was found and, when it was read, the save.</summary>
    public readonly struct SaveSlot
    {
        public readonly string Id;
        public readonly SaveStatus Status;
        /// <summary>The save (null unless <see cref="Status"/> is <see cref="SaveStatus.Ok"/>).</summary>
        public readonly SaveGame Save;
        /// <summary>Why it could not be read (null when it was, or the slot is empty).</summary>
        public readonly string Problem;

        public SaveSlot(string id, SaveStatus status, SaveGame save, string problem)
        {
            Id = id; Status = status; Save = save; Problem = problem;
        }

        public bool Ok => Status == SaveStatus.Ok;
        public bool Empty => Status == SaveStatus.Missing;
        public bool IsAuto => Id == SaveStore.Auto;

        /// <summary>"Autosave", "Slot 1"...</summary>
        public string Title => SaveStore.TitleOf(Id);
    }

    /// <summary>
    /// The save files of one game in one folder: an autosave (missions passed, the quick-save key) and three slots, each
    /// "&lt;id&gt;.json". A write goes to a temporary file first and then takes the slot's name, so a crash mid-write leaves the
    /// old save. Reading never throws for a bad file: a missing, corrupt or other-version file comes back as a
    /// <see cref="SaveSlot"/> with its <see cref="SaveStatus"/> and why. Plain System.IO; the host picks the folder
    /// (Unity: under Application.persistentDataPath).
    /// </summary>
    public sealed class SaveStore
    {
        public const string Auto = "auto";
        /// <summary>Every slot, the autosave first.</summary>
        public static readonly string[] Slots = { Auto, "slot1", "slot2", "slot3" };
        /// <summary>The slots a player saves into from a menu (not the autosave).</summary>
        public static readonly string[] ManualSlots = { "slot1", "slot2", "slot3" };
        public const string Extension = ".json";

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public string Folder { get; }

        public SaveStore(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("a save folder is needed", nameof(folder));
            Folder = folder;
        }

        public static bool IsSlot(string id) => Array.IndexOf(Slots, id) >= 0;

        public static string TitleOf(string id) => id == Auto ? "Autosave" : id != null && id.StartsWith("slot", StringComparison.Ordinal) ? "Slot " + id.Substring(4) : id;

        public string PathOf(string slot)
        {
            if (!IsSlot(slot)) throw new ArgumentOutOfRangeException(nameof(slot), slot, "not a save slot");
            return Path.Combine(Folder, slot + Extension);
        }

        /// <summary>Writes <paramref name="save"/> to <paramref name="slot"/> (the folder is made if need be). Throws on an I/O
        /// failure, so the host can say the save failed.</summary>
        public void Write(string slot, SaveGame save)
        {
            if (save == null) throw new ArgumentNullException(nameof(save));
            string path = PathOf(slot);
            Directory.CreateDirectory(Folder);
            string temp = path + ".tmp";
            File.WriteAllText(temp, save.ToJson(), Utf8);
            if (File.Exists(path))
            {
                try { File.Replace(temp, path, null); return; }
                catch (PlatformNotSupportedException) { }
                catch (IOException) { }
                File.Delete(path);
            }
            File.Move(temp, path);
        }

        /// <summary>Reads <paramref name="slot"/>; never throws for what is (or is not) in the file.</summary>
        public SaveSlot Read(string slot)
        {
            string path = PathOf(slot);
            if (!File.Exists(path)) return new SaveSlot(slot, SaveStatus.Missing, null, null);
            string text;
            try { text = File.ReadAllText(path, Utf8); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new SaveSlot(slot, SaveStatus.Corrupt, null, "cannot be read: " + e.Message); }
            try { return new SaveSlot(slot, SaveStatus.Ok, SaveGame.FromJson(text), null); }
            catch (SaveVersionException e) { return new SaveSlot(slot, SaveStatus.OtherVersion, null, e.Message); }
            catch (FormatException e) { return new SaveSlot(slot, SaveStatus.Corrupt, null, e.Message); }
        }

        /// <summary>Every slot in <see cref="Slots"/> order, read.</summary>
        public List<SaveSlot> List()
        {
            var all = new List<SaveSlot>(Slots.Length);
            foreach (string id in Slots) all.Add(Read(id));
            return all;
        }

        /// <summary>The most recent readable save (Continue), or false when there is none. Ties go to the earlier slot.</summary>
        public bool Latest(out SaveSlot latest)
        {
            latest = default;
            bool found = false;
            foreach (var slot in List())
            {
                if (!slot.Ok) continue;
                if (found && slot.Save.SavedUtc <= latest.Save.SavedUtc) continue;
                latest = slot;
                found = true;
            }
            return found;
        }

        /// <summary>Removes a slot's file; false when there was none.</summary>
        public bool Delete(string slot)
        {
            string path = PathOf(slot);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
    }
}
