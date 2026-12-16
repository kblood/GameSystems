using System;
using System.Collections.Generic;

namespace GameSystems.Weapons
{
    /// <summary>
    /// The player's weapon slots, GTA style: slot keys 1..N each hold one weapon id (or nothing), slot 0 is holstered (empty
    /// hands). Holstered by default. A slot key draws its weapon; pressed again it holsters. The wheel (or a pad's d-pad) steps
    /// round the ring holstered, 1, 2, ... N, skipping empty slots. <see cref="DrawLast"/> takes out the weapon last held (slot 1
    /// before anything was), for an aim press with empty hands. Engine-free; the host shows the model and reads the input.
    /// </summary>
    public sealed class WeaponSlots
    {
        readonly string[] ids;

        /// <summary>The selected slot, 0 when holstered.</summary>
        public int Selected { get; private set; }
        /// <summary>The slot last drawn (1 before any).</summary>
        public int Last { get; private set; } = 1;
        /// <summary>Counts every change of <see cref="Selected"/>, so a host sees a switch it did not make.</summary>
        public int Changes { get; private set; }
        public int Count => ids.Length;
        public bool Holstered => Selected == 0;
        /// <summary>The weapon in hand, null when holstered.</summary>
        public string Current => Selected == 0 ? null : ids[Selected - 1];

        /// <summary>Slots 1..N with these weapon ids (null or empty: an empty slot).</summary>
        public WeaponSlots(IEnumerable<string> slotIds)
        {
            if (slotIds == null) throw new ArgumentNullException(nameof(slotIds));
            var list = new List<string>();
            foreach (var id in slotIds) list.Add(string.IsNullOrEmpty(id) ? null : id);
            ids = list.ToArray();
        }

        /// <summary>The weapon in slot <paramref name="slot"/> (1..N), null when empty or out of range.</summary>
        public string At(int slot) => slot >= 1 && slot <= ids.Length ? ids[slot - 1] : null;

        /// <summary>The slot holding <paramref name="id"/>, 0 when none does.</summary>
        public int SlotOf(string id)
        {
            for (int i = 0; i < ids.Length; i++) if (id != null && ids[i] == id) return i + 1;
            return 0;
        }

        /// <summary>Puts <paramref name="id"/> in <paramref name="slot"/> (null empties it; the weapon in hand is holstered if it goes).</summary>
        public void Set(int slot, string id)
        {
            if (slot < 1 || slot > ids.Length) throw new ArgumentOutOfRangeException(nameof(slot));
            ids[slot - 1] = string.IsNullOrEmpty(id) ? null : id;
            if (Selected == slot && ids[slot - 1] == null) Change(0);
        }

        /// <summary>A slot key: draws that slot's weapon, or holsters it when it is already in hand. False for an empty or unknown slot.</summary>
        public bool Press(int slot)
        {
            if (At(slot) == null) return false;
            Change(Selected == slot ? 0 : slot);
            return true;
        }

        /// <summary>Draws slot <paramref name="slot"/> (0 holsters); false for an empty or unknown slot.</summary>
        public bool Select(int slot)
        {
            if (slot != 0 && At(slot) == null) return false;
            Change(slot);
            return true;
        }

        public void Holster() => Change(0);

        /// <summary>Holstered: draws the weapon last held (or the first filled slot). True when a weapon is in hand afterwards.</summary>
        public bool DrawLast()
        {
            if (!Holstered) return true;
            if (At(Last) != null) { Change(Last); return true; }
            return Step(1) != 0;
        }

        /// <summary>One step round the ring holstered, 1..N (<paramref name="direction"/> +1 next, -1 previous), skipping empty slots.
        /// Returns the slot now selected.</summary>
        public int Step(int direction)
        {
            int ring = ids.Length + 1, at = Selected;
            int d = direction >= 0 ? 1 : -1;
            for (int i = 0; i < ring; i++)
            {
                at = ((at + d) % ring + ring) % ring;
                if (at == 0 || ids[at - 1] != null) { Change(at); return at; }
            }
            return Selected;
        }

        void Change(int slot)
        {
            if (slot == Selected) return;
            Selected = slot;
            if (slot != 0) Last = slot;
            Changes++;
        }
    }
}
