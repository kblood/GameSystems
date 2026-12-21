using System.Collections.Generic;
using NUnit.Framework;

namespace GameSystems.Shops.Tests
{
    public class DealerRulesTests
    {
        static readonly Dictionary<string, int> Prices = new Dictionary<string, int> { ["mote_hatch"] = 240, ["vireo_coupe"] = 560 };

        [Test]
        public void ListPricesComeFromTheHostsTableElseTheDefault()
        {
            Assert.That(DealerRules.ListPrice(Prices, "mote_hatch"), Is.EqualTo(240));
            Assert.That(DealerRules.ListPrice(Prices, "new_model"), Is.EqualTo(DealerRules.DefaultPrice));
            Assert.That(DealerRules.ListPrice(null, "mote_hatch"), Is.EqualTo(DealerRules.DefaultPrice));
        }

        [Test]
        public void ASaleIsAShareOfTheListPriceLessWearAndHalvedWithoutPapers()
        {
            Assert.That(DealerRules.SellPrice(240, 0, true), Is.EqualTo(140), "240 x 0.6 = 144, down to $5");
            Assert.That(DealerRules.SellPrice(240, 0, false), Is.EqualTo(70), "stolen: half");
            Assert.That(DealerRules.SellPrice(240, 0.5, true), Is.EqualTo(70));
            Assert.That(DealerRules.SellPrice(240, 1, true), Is.EqualTo(20), "a wreck of a car keeps 15%");
            Assert.That(DealerRules.SellPrice(20, 1, false), Is.EqualTo(DealerRules.MinSale));
            Assert.That(DealerRules.SellPrice(560, 0.2, true), Is.GreaterThan(DealerRules.SellPrice(240, 0.2, true)), "a dearer model sells for more");
        }

        [Test]
        public void WearGrowsWithEveryKindOfDamage()
        {
            Assert.That(DealerRules.Wear(1, 0, 0, 0), Is.EqualTo(0));
            double a = DealerRules.Wear(0.8, 0, 0, 0), b = DealerRules.Wear(0.8, 0.3, 0, 0), c = DealerRules.Wear(0.8, 0.3, 0.5, 0), d = DealerRules.Wear(0.8, 0.3, 0.5, 2);
            Assert.That(a, Is.GreaterThan(0));
            Assert.That(b, Is.GreaterThan(a));
            Assert.That(c, Is.GreaterThan(b));
            Assert.That(d, Is.GreaterThan(c));
            Assert.That(DealerRules.Wear(0, 1, 1, 4), Is.EqualTo(1));
            Assert.That(DealerRules.Wear(double.NaN, -1, 2, -3), Is.InRange(0, 1));
        }

        [Test]
        public void TheDealerRefusesPoliceCarsScrapAndWantedMenInThatOrder()
        {
            Assert.That(DealerRules.SaleRefusal(new SaleFacts { Owned = true }), Is.Null);
            Assert.That(DealerRules.SaleRefusal(new SaleFacts()), Is.Null, "a stolen car is bought, cheaper");
            Assert.That(DealerRules.SaleRefusal(new SaleFacts { Police = true, Wanted = true, Wrecked = true }), Is.EqualTo(DealerRules.PoliceRefusal));
            Assert.That(DealerRules.SaleRefusal(new SaleFacts { NotACar = true, Wanted = true }), Is.EqualTo(DealerRules.NotACarRefusal));
            Assert.That(DealerRules.SaleRefusal(new SaleFacts { Wrecked = true, Wanted = true }), Is.EqualTo(DealerRules.WreckRefusal));
            Assert.That(DealerRules.SaleRefusal(new SaleFacts { Wanted = true }), Is.EqualTo(DealerRules.WantedRefusal));
            Assert.That(DealerRules.BuyRefusal(true, false), Is.Null);
            Assert.That(DealerRules.BuyRefusal(true, true), Is.EqualTo(DealerRules.WantedRefusal));
            Assert.That(DealerRules.BuyRefusal(false, true), Is.EqualTo(DealerRules.SoldOut));
        }

        [Test]
        public void ASaleRowPaysTheSellerEvenWithAnEmptyWallet()
        {
            int cash = 0;
            var row = DealerRules.SaleRow("sell", "Sell Mote", 240, new SaleFacts { Owned = false, Wear = 0 });
            Assert.That(row.Payout, Is.True);
            Assert.That(row.Price, Is.EqualTo(70));
            Assert.That(row.Note, Does.StartWith(DealerRules.StolenNote));
            Assert.That(ShopDialog.PriceText(row), Is.EqualTo("+$70"));
            var d = new ShopDialog("LOT", new[] { row }, () => cash, item => { cash += item.Price; return null; });
            Assert.That(d.Why(row), Is.Null, "a payout is never 'Can't afford'");
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Confirm));
            Assert.That(d.Question, Is.EqualTo("Sell Mote for $70?"));
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Bought));
            Assert.That(cash, Is.EqualTo(70));
            Assert.That(d.Message, Is.EqualTo("Sell Mote · +$70"));
            var refused = DealerRules.SaleRow("sell", "Sell Mote", 240, new SaleFacts { Owned = true, Wanted = true });
            Assert.That(refused.Refusal, Is.EqualTo(DealerRules.WantedRefusal));
            Assert.That(refused.Price, Is.EqualTo(0));
        }
    }
}
