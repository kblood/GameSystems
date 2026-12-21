using System;
using System.Collections.Generic;

namespace GameSystems.Phone
{
    /// <summary>One row of a phone page: something to open, do or read.</summary>
    public sealed class PhoneRow
    {
        public string Id, Label;
        /// <summary>Short text on the right ("$680", "3 new") and the line under the label.</summary>
        public string Value, Note;
        /// <summary>Why the row cannot be used now (it stays selectable and says so), or null.</summary>
        public string Why;
        /// <summary>The page this row opens; null: the host acts on it (<see cref="PhoneResult.Chosen"/>).</summary>
        public string Page;
        /// <summary>A yes/no question asked before the row acts, or null.</summary>
        public string Ask;
        /// <summary>The host's own mark for drawing (a state, a colour).</summary>
        public string Tone;

        public PhoneRow(string id, string label) { Id = id; Label = label; }
    }

    /// <summary>A page as the host builds it, afresh whenever it is shown or refreshed.</summary>
    public sealed class PhonePage
    {
        public string Title = "";
        /// <summary>A paragraph above the rows (a contact's words), or null.</summary>
        public string Text;
        /// <summary>What a page without rows says.</summary>
        public string Empty = "Nothing here";
        public readonly List<PhoneRow> Rows = new List<PhoneRow>();
    }

    public enum PhoneKey { Up, Down, Open, Back }

    public enum PhoneResult
    {
        None,
        /// <summary>The selection moved, a page opened, the last page came back, a question was asked or answered with no.</summary>
        Moved, Opened, Returned, Asked, Declined,
        /// <summary>The host is to do <see cref="PhoneMenu.Chosen"/>; the row cannot be used (<see cref="PhoneMenu.Message"/> says why).</summary>
        Chosen, Refused,
        /// <summary>Back on the first page: the phone shuts.</summary>
        Closed,
    }

    /// <summary>
    /// The phone's pages. The host gives a builder that makes a page from its id; the menu keeps which page is up, the way back,
    /// the selected row (by id, so it stays on its row when others come, go or change places), the question before a row that has one
    /// and one line of feedback. Four keys work it: up, down, open and back.
    /// </summary>
    public sealed class PhoneMenu
    {
        public const string Home = "home";

        readonly Func<string, PhonePage> build;
        readonly List<(string page, string row)> back = new List<(string, string)>();
        string selected;

        public bool Open { get; private set; }
        public string PageId { get; private set; } = Home;
        public PhonePage Page { get; private set; } = new PhonePage();
        public int Index { get; private set; }
        public PhoneRow Selected => Index >= 0 && Index < Page.Rows.Count ? Page.Rows[Index] : null;
        /// <summary>How many pages back leads through before the phone shuts.</summary>
        public int Depth => back.Count;
        /// <summary>The question of the selected row while it waits for a yes (open) or a no (back), or null.</summary>
        public string Question { get; private set; }
        string asking;
        /// <summary>The row the last <see cref="PhoneResult.Chosen"/> was for.</summary>
        public PhoneRow Chosen { get; private set; }
        /// <summary>The line of feedback, "" when none; it goes with the next key.</summary>
        public string Message { get; private set; } = "";
        public bool MessageBad { get; private set; }

        public PhoneMenu(Func<string, PhonePage> build) { this.build = build ?? throw new ArgumentNullException(nameof(build)); }

        /// <summary>Brings the phone up on its first page, or on <paramref name="page"/> with the first page behind it.</summary>
        public void Show(string page = Home)
        {
            Open = true;
            back.Clear();
            Clear();
            if (page != Home) back.Add((Home, null));
            Turn(page, null);
        }

        public void Close()
        {
            Open = false;
            back.Clear();
            Clear();
        }

        /// <summary>Opens <paramref name="page"/> over the one showing.</summary>
        public void Go(string page)
        {
            if (!Open) { Show(page); return; }
            back.Add((PageId, selected));
            Clear();
            Turn(page, null);
        }

        /// <summary>Back to the page before; false on the first one.</summary>
        public bool Return()
        {
            if (back.Count == 0) return false;
            var last = back[back.Count - 1];
            back.RemoveAt(back.Count - 1);
            Clear();
            Turn(last.page, last.row);
            return true;
        }

        /// <summary>Back to the first page.</summary>
        public void GoHome()
        {
            back.Clear();
            Clear();
            Turn(Home, null);
        }

        /// <summary>A line of feedback until the next key.</summary>
        public void Say(string text, bool bad = false) { Message = text ?? ""; MessageBad = bad && Message.Length > 0; }

        void Clear() { Question = null; asking = null; Message = ""; MessageBad = false; }

        void Turn(string page, string row)
        {
            PageId = page;
            selected = row;
            Index = 0;
            Refresh();
        }

        /// <summary>Builds the page again from the game's state. The selection stays on its row; when that row went, on the one now in
        /// its place. A question whose row went, or can no longer be used, is dropped.</summary>
        public void Refresh()
        {
            Page = build(PageId) ?? new PhonePage();
            int at = selected == null ? -1 : Page.Rows.FindIndex(r => r.Id == selected);
            Index = at >= 0 ? at : Math.Max(0, Math.Min(Index, Page.Rows.Count - 1));
            selected = Selected?.Id;
            if (asking != null && (asking != selected || Selected.Why != null)) { asking = null; Question = null; }
        }

        /// <summary>Puts the selection on row <paramref name="id"/>; false when the page has none such.</summary>
        public bool Select(string id)
        {
            int at = Page.Rows.FindIndex(r => r.Id == id);
            if (at < 0) return false;
            Index = at;
            selected = id;
            if (asking != id) { asking = null; Question = null; }
            return true;
        }

        public PhoneResult Press(PhoneKey key)
        {
            if (!Open) return PhoneResult.None;
            Refresh(); // the key acts on what is so now, not on what was drawn last
            Message = "";
            MessageBad = false;
            if (asking != null)
            {
                bool yes = key == PhoneKey.Open;
                if (!yes && key != PhoneKey.Back) return PhoneResult.None;
                asking = null;
                Question = null;
                if (!yes) return PhoneResult.Declined;
                Chosen = Selected;
                return PhoneResult.Chosen;
            }
            switch (key)
            {
                case PhoneKey.Up: return Move(-1);
                case PhoneKey.Down: return Move(1);
                case PhoneKey.Back:
                    if (Return()) return PhoneResult.Returned;
                    Close();
                    return PhoneResult.Closed;
            }
            var row = Selected;
            if (row == null) return PhoneResult.None;
            if (row.Why != null) { Say(row.Why, true); return PhoneResult.Refused; }
            if (row.Page != null) { Go(row.Page); return PhoneResult.Opened; }
            if (row.Ask != null) { asking = row.Id; Question = row.Ask; return PhoneResult.Asked; }
            Chosen = row;
            return PhoneResult.Chosen;
        }

        PhoneResult Move(int by)
        {
            int n = Page.Rows.Count;
            if (n < 2) return PhoneResult.None;
            Index = (Index + by + n) % n;
            selected = Selected.Id;
            return PhoneResult.Moved;
        }
    }
}
