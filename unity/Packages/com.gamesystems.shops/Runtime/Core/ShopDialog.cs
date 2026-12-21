using System;
using System.Collections.Generic;

namespace GameSystems.Shops
{
    /// <summary>One row of a shop, ATM or garage dialog: what it is, what it costs and whether it can be had now.</summary>
    public sealed class ShopItem
    {
        /// <summary>The row's id (the host's: "repair", "paint-dune", "first-aid").</summary>
        public string Id;
        public string Label;
        /// <summary>A line under the label ("Restores body, engine and tyres"), or null.</summary>
        public string Note;
        /// <summary>The price in whole dollars (0: free).</summary>
        public int Price;
        /// <summary>Why the row cannot be had now ("Not with the cops watching", "Health is full"), or null when it can.</summary>
        public string Refusal;
        /// <summary>A colour swatch for the row as a CSS hex ("#b49565"), or null.</summary>
        public string Swatch;
        /// <summary>The row closes the dialog (Leave); it has no price and no confirm step.</summary>
        public bool Leave;
        /// <summary>The row pays the player <see cref="Price"/> (selling a car to a dealer): never "Can't afford", shown as "+$180".</summary>
        public bool Payout;

        public ShopItem() { }

        public ShopItem(string id, string label, int price, string note = null, string refusal = null, string swatch = null)
        {
            Id = id; Label = label; Price = price; Note = note; Refusal = refusal; Swatch = swatch;
        }

        /// <summary>The Leave row every dialog ends with.</summary>
        public static ShopItem LeaveRow(string label = "Leave") => new ShopItem { Id = ShopDialog.LeaveId, Label = label, Leave = true };

        /// <summary>A row that pays the player <paramref name="price"/> (a sale) instead of costing it.</summary>
        public static ShopItem PayoutRow(string id, string label, int price, string note = null, string refusal = null) =>
            new ShopItem(id, label, price, note, refusal) { Payout = true };
    }

    /// <summary>Where a dialog is: choosing a row, asked to confirm one, or shut.</summary>
    public enum ShopPhase { Browsing, Confirming, Closed }

    /// <summary>What a key or a click did.</summary>
    public enum ShopResult
    {
        None,
        /// <summary>The selection moved.</summary>
        Moved,
        /// <summary>A row was chosen: the confirm step is up.</summary>
        Confirm,
        /// <summary>The purchase went through (<see cref="ShopDialog.Bought"/>).</summary>
        Bought,
        /// <summary>The row cannot be had (refused, can't afford, or the host's purchase said no): <see cref="ShopDialog.Message"/> says why.</summary>
        Refused,
        /// <summary>The confirm step was backed out of.</summary>
        Cancelled,
        /// <summary>The dialog shut (Leave, or Back while choosing).</summary>
        Closed,
    }

    /// <summary>
    /// The state of an interaction dialog (a shop counter, an ATM, a garage bay): a title, rows with prices, a selection that the
    /// keys, the d-pad or the mouse move over every row (a row the player cannot afford or cannot have now is still shown and
    /// selectable, dimmed, with the reason), a confirm step before money changes hands, and a close action (Back while choosing, or
    /// the Leave row). Engine free: the host draws it and turns keys into <see cref="Move"/>, <see cref="Accept"/>, <see cref="Back"/>
    /// and <see cref="Point"/>; the purchase itself is the host's (<see cref="Purchase"/>: take the money, do the thing).
    /// </summary>
    public sealed class ShopDialog
    {
        public const string LeaveId = "leave";
        public const string NoCash = "Can't afford";

        public string Title { get; }
        public string Subtitle { get; set; }
        public IReadOnlyList<ShopItem> Items => items;
        public int Index { get; private set; }
        public ShopItem Selected => Index >= 0 && Index < items.Count ? items[Index] : null;
        public ShopPhase Phase { get; private set; } = ShopPhase.Browsing;
        public bool Open => Phase != ShopPhase.Closed;
        /// <summary>The last refusal or receipt ("Not enough cash", "Repaired for $90"), or "".</summary>
        public string Message { get; private set; } = "";
        /// <summary>Whether <see cref="Message"/> is a refusal (else a receipt).</summary>
        public bool MessageIsRefusal { get; private set; }
        /// <summary>The last row bought (null before one).</summary>
        public ShopItem Bought { get; private set; }
        public int Purchases { get; private set; }

        /// <summary>The player's cash now.</summary>
        public Func<int> Cash;
        /// <summary>The purchase of a confirmed row: null when it went through (the host took the money), else why not.</summary>
        public Func<ShopItem, string> Purchase;

        readonly List<ShopItem> items = new List<ShopItem>();

        public ShopDialog(string title, IEnumerable<ShopItem> rows, Func<int> cash, Func<ShopItem, string> purchase, bool leaveRow = true)
        {
            Title = title ?? "";
            Cash = cash;
            Purchase = purchase;
            if (rows != null) foreach (var r in rows) if (r != null) items.Add(r);
            if (leaveRow && !items.Exists(i => i.Leave)) items.Add(ShopItem.LeaveRow());
            Index = items.Count > 0 ? 0 : -1;
        }

        /// <summary>The rows anew (the host's state changed: a price, a refusal); the selection stays on the same id if it can.</summary>
        public void Refresh(IEnumerable<ShopItem> rows, bool leaveRow = true)
        {
            string keep = Selected?.Id;
            items.Clear();
            if (rows != null) foreach (var r in rows) if (r != null) items.Add(r);
            if (leaveRow && !items.Exists(i => i.Leave)) items.Add(ShopItem.LeaveRow());
            Index = keep != null ? items.FindIndex(i => i.Id == keep) : -1;
            if (Index < 0) Index = items.Count > 0 ? 0 : -1;
            if (Phase == ShopPhase.Confirming && (Selected == null || Why(Selected) != null)) Phase = ShopPhase.Browsing;
        }

        public bool Affordable(ShopItem item) => item != null && (item.Leave || item.Payout || item.Price <= 0 || Cash == null || Cash() >= item.Price);

        /// <summary>Why <paramref name="item"/> cannot be bought now (its refusal, or <see cref="NoCash"/>), null when it can.</summary>
        public string Why(ShopItem item)
        {
            if (item == null) return "";
            if (item.Leave) return null;
            if (!string.IsNullOrEmpty(item.Refusal)) return item.Refusal;
            return Affordable(item) ? null : NoCash;
        }

        /// <summary>The row's price as the dialog shows it ("$120", "Free", "+$180" for a payout, "" for Leave).</summary>
        public static string PriceText(ShopItem item) => item == null || item.Leave ? "" : item.Payout ? (item.Price > 0 ? "+" + Dollars(item.Price) : "Nothing") : item.Price <= 0 ? "Free" : Dollars(item.Price);

        public static string Dollars(int amount) => "$" + amount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The confirm step's question ("Respray Dune for $120?").</summary>
        public string Question => Selected == null ? "" : Selected.Label + (Selected.Price > 0 ? " for " + Dollars(Selected.Price) : "") + "?";

        /// <summary>Up (-1) or down (+1), round the ends. Nothing while confirming.</summary>
        public ShopResult Move(int by)
        {
            if (Phase != ShopPhase.Browsing || items.Count == 0 || by == 0) return ShopResult.None;
            Index = ((Index < 0 ? 0 : Index) + Math.Sign(by) + items.Count) % items.Count;
            Message = "";
            return ShopResult.Moved;
        }

        /// <summary>Selects row <paramref name="index"/> (the mouse over it). Nothing while confirming.</summary>
        public ShopResult Point(int index)
        {
            if (Phase != ShopPhase.Browsing || index < 0 || index >= items.Count || index == Index) return ShopResult.None;
            Index = index;
            Message = "";
            return ShopResult.Moved;
        }

        /// <summary>
        /// Enter / A / a click: while choosing, the Leave row shuts the dialog, a row that cannot be had is refused with the reason,
        /// any other asks to confirm; while confirming, the purchase (the money checked again first).
        /// </summary>
        public ShopResult Accept()
        {
            var item = Selected;
            if (Phase == ShopPhase.Closed || item == null) return ShopResult.None;
            if (Phase == ShopPhase.Browsing)
            {
                if (item.Leave) return Close();
                string why = Why(item);
                if (why != null) return Refuse(why);
                Phase = ShopPhase.Confirming;
                Message = "";
                return ShopResult.Confirm;
            }
            Phase = ShopPhase.Browsing;
            string refusal = Why(item);
            if (refusal == null && Purchase != null) refusal = Purchase(item);
            if (refusal != null) return Refuse(refusal);
            Bought = item;
            Purchases++;
            Message = item.Price > 0 ? item.Label + " · " + (item.Payout ? "+" : "") + Dollars(item.Price) : item.Label;
            MessageIsRefusal = false;
            return ShopResult.Bought;
        }

        /// <summary>Esc / B: out of the confirm step, else the dialog shuts.</summary>
        public ShopResult Back()
        {
            if (Phase == ShopPhase.Confirming) { Phase = ShopPhase.Browsing; Message = ""; return ShopResult.Cancelled; }
            if (Phase == ShopPhase.Browsing) return Close();
            return ShopResult.None;
        }

        /// <summary>Shuts the dialog (the host walked or drove away, or Leave).</summary>
        public ShopResult Close()
        {
            if (Phase == ShopPhase.Closed) return ShopResult.None;
            Phase = ShopPhase.Closed;
            return ShopResult.Closed;
        }

        ShopResult Refuse(string why)
        {
            Message = why;
            MessageIsRefusal = true;
            return ShopResult.Refused;
        }
    }
}
