using System.Collections.Generic;

namespace GameSystems.Phone
{
    public sealed class PhoneMessage
    {
        public string From, Text;
        /// <summary>When it came, as the host shows it ("14:05").</summary>
        public string At;
        public bool Read;
    }

    /// <summary>The messages the player got, newest first; the oldest go beyond <see cref="Limit"/>.</summary>
    public sealed class PhoneInbox
    {
        readonly List<PhoneMessage> messages = new List<PhoneMessage>();
        public readonly int Limit;
        public IReadOnlyList<PhoneMessage> Messages => messages;

        public PhoneInbox(int limit = 12) { Limit = limit < 1 ? 1 : limit; }

        public int Unread
        {
            get
            {
                int n = 0;
                foreach (var m in messages) if (!m.Read) n++;
                return n;
            }
        }

        /// <summary>A new message; an empty one, or the same words again from the same sender on top, is not added.</summary>
        public bool Add(string from, string text, string at = null)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (messages.Count > 0 && messages[0].From == from && messages[0].Text == text) return false;
            messages.Insert(0, new PhoneMessage { From = from ?? "", Text = text, At = at });
            if (messages.Count > Limit) messages.RemoveRange(Limit, messages.Count - Limit);
            return true;
        }

        public void ReadAll() { foreach (var m in messages) m.Read = true; }

        public void Clear() => messages.Clear();
    }
}
