using System;
using System.Collections.Generic;

namespace GameSystems.Shops
{
    /// <summary>What the dealer sees of a car driven onto the lot to sell.</summary>
    public struct SaleFacts
    {
        /// <summary>A police car: the dealer will not touch it.</summary>
        public bool Police;
        /// <summary>Not a car the lot takes (a mission's car, a bike).</summary>
        public bool NotACar;
        /// <summary>A wreck, burnt out or burning: scrap, not a sale.</summary>
        public bool Wrecked;
        /// <summary>Stars, or a call to the police under way: the dealer deals with nobody the police want.</summary>
        public bool Wanted;
        /// <summary>The player owns it (he bought or stored it); otherwise it has no papers and sells for <see cref="DealerRules.StolenShare"/>.</summary>
        public bool Owned;
        /// <summary>0 (as new) to 1 (barely runs): see <see cref="DealerRules.Wear"/>.</summary>
        public double Wear;
    }

    /// <summary>
    /// A used-car lot (OpenCityUnity BACKLOG 69): it sells used cars at the host's list prices and buys cars driven onto it. A car
    /// sells for <see cref="SellShare"/> of its list price, less its wear (never under <see cref="MinCondition"/> of it), and a car
    /// with no papers (one the player stole) for <see cref="StolenShare"/> of that; rounded down to $5, at least <see cref="MinSale"/>.
    /// The dealer will not touch a police car, scrap, or anything while the player is wanted, and sells nothing to a wanted man.
    /// The list prices are the host's (model id to dollars, <see cref="ListPrice"/>), so a new model is priced without a code change.
    /// </summary>
    public static class DealerRules
    {
        public const double SellShare = 0.6, StolenShare = 0.5, MinCondition = 0.15;
        public const int MinSale = 10, Rounding = 5;
        /// <summary>A model missing from the host's table is listed at this.</summary>
        public const int DefaultPrice = 400;

        public const string PoliceRefusal = "Not touching a police car", WantedRefusal = "Not while the police want you",
            WreckRefusal = "Scrap, not a sale", NotACarRefusal = "Not this one", SoldOut = "Sold · more stock soon",
            NoCar = "Drive a car onto the lot";
        public const string StolenNote = "No papers · half price", OwnedNote = "Your car";

        /// <summary>The list price of <paramref name="model"/> in <paramref name="prices"/>, else <see cref="DefaultPrice"/>.</summary>
        public static int ListPrice(IReadOnlyDictionary<string, int> prices, string model)
        {
            if (prices != null && model != null && prices.TryGetValue(model, out int p) && p > 0) return p;
            return DefaultPrice;
        }

        /// <summary>
        /// A car's wear from its damage: the body's lost health, the engine's damage and the worst zone's crush count most, each bad
        /// tyre a little; 0 for a car as new, 1 at the most.
        /// </summary>
        public static double Wear(double health, double engine, double crush, int badTyres)
        {
            double lost = 1 - Clamp01(health);
            double w = lost * 0.6 + Clamp01(engine) * 0.3 + Clamp01(crush) * 0.3 + Math.Max(0, badTyres) * 0.06;
            return Clamp01(w);
        }

        /// <summary>How much of the price a car of <paramref name="wear"/> keeps: 1 - wear, at least <see cref="MinCondition"/>.</summary>
        public static double Condition(double wear) => Math.Max(MinCondition, 1 - Clamp01(wear));

        /// <summary>What the dealer pays for a car of list price <paramref name="listPrice"/>, its <paramref name="wear"/>, owned or not.</summary>
        public static int SellPrice(int listPrice, double wear, bool owned)
        {
            double p = Math.Max(0, listPrice) * SellShare * Condition(wear) * (owned ? 1 : StolenShare);
            int dollars = (int)Math.Floor(p / Rounding) * Rounding;
            return Math.Max(MinSale, dollars);
        }

        /// <summary>Why the dealer will not buy the car (null: he will). A police car first, then not a car, scrap, the police.</summary>
        public static string SaleRefusal(SaleFacts facts)
        {
            if (facts.Police) return PoliceRefusal;
            if (facts.NotACar) return NotACarRefusal;
            if (facts.Wrecked) return WreckRefusal;
            if (facts.Wanted) return WantedRefusal;
            return null;
        }

        /// <summary>Why a car on display cannot be bought (null: it can): sold already, or the police want the player.</summary>
        public static string BuyRefusal(bool inStock, bool wanted)
        {
            if (!inStock) return SoldOut;
            if (wanted) return WantedRefusal;
            return null;
        }

        /// <summary>The sale's row: "+$X" (a payout), a note saying whose it is, the refusal when there is one.</summary>
        public static ShopItem SaleRow(string id, string label, int listPrice, SaleFacts facts)
        {
            string why = SaleRefusal(facts);
            int price = why == null ? SellPrice(listPrice, facts.Wear, facts.Owned) : 0;
            string condition = "Condition " + Math.Round(Condition(facts.Wear) * 100).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
            return ShopItem.PayoutRow(id, label, price, (facts.Owned ? OwnedNote : StolenNote) + " · " + condition, why);
        }

        static double Clamp01(double v) => double.IsNaN(v) ? 0 : v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
