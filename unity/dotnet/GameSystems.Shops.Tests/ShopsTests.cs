using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Shops.Tests
{
    public class ShopDialogTests
    {
        static ShopDialog Dialog(int cash, List<string> bought, params ShopItem[] rows)
        {
            int wallet = cash;
            return new ShopDialog("TEST", rows, () => wallet, item =>
            {
                if (wallet < item.Price) return "Not enough cash";
                wallet -= item.Price;
                bought.Add(item.Id);
                return null;
            });
        }

        [Test]
        public void EveryDialogEndsWithLeaveAndMovesRoundTheEnds()
        {
            var d = Dialog(100, new List<string>(), new ShopItem("a", "A", 10), new ShopItem("b", "B", 20));
            Assert.That(d.Items.Select(i => i.Id), Is.EqualTo(new[] { "a", "b", ShopDialog.LeaveId }));
            Assert.That(d.Selected.Id, Is.EqualTo("a"));
            d.Move(-1);
            Assert.That(d.Selected.Id, Is.EqualTo(ShopDialog.LeaveId));
            d.Move(1);
            Assert.That(d.Selected.Id, Is.EqualTo("a"));
            Assert.That(d.Point(1), Is.EqualTo(ShopResult.Moved));
            Assert.That(d.Selected.Id, Is.EqualTo("b"));
        }

        [Test]
        public void ABuyIsChosenThenConfirmedAndPaid()
        {
            var bought = new List<string>();
            var d = Dialog(100, bought, new ShopItem("a", "Repair", 90));
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Confirm));
            Assert.That(d.Phase, Is.EqualTo(ShopPhase.Confirming));
            Assert.That(d.Question, Is.EqualTo("Repair for $90?"));
            Assert.That(d.Move(1), Is.EqualTo(ShopResult.None), "the selection holds while confirming");
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Bought));
            Assert.That(bought, Is.EqualTo(new[] { "a" }));
            Assert.That(d.Bought.Id, Is.EqualTo("a"));
            Assert.That(d.Phase, Is.EqualTo(ShopPhase.Browsing));
            Assert.That(d.Message, Is.EqualTo("Repair · $90"));
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Refused), "$10 left: the second repair is not affordable");
            Assert.That(d.Message, Is.EqualTo(ShopDialog.NoCash));
        }

        [Test]
        public void CantAffordAndRefusedRowsAreSelectableButNeverConfirmed()
        {
            var bought = new List<string>();
            var d = Dialog(50, bought, new ShopItem("dear", "Dear", 60), new ShopItem("no", "No", 5, refusal: "Not with the cops watching"));
            Assert.That(d.Affordable(d.Items[0]), Is.False);
            Assert.That(d.Why(d.Items[0]), Is.EqualTo(ShopDialog.NoCash));
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Refused));
            Assert.That(d.Phase, Is.EqualTo(ShopPhase.Browsing));
            d.Move(1);
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Refused));
            Assert.That(d.Message, Is.EqualTo("Not with the cops watching"));
            Assert.That(d.MessageIsRefusal);
            Assert.That(bought, Is.Empty);
        }

        [Test]
        public void BackLeavesTheConfirmStepThenTheDialog()
        {
            var d = Dialog(100, new List<string>(), new ShopItem("a", "A", 10));
            d.Accept();
            Assert.That(d.Back(), Is.EqualTo(ShopResult.Cancelled));
            Assert.That(d.Phase, Is.EqualTo(ShopPhase.Browsing));
            Assert.That(d.Back(), Is.EqualTo(ShopResult.Closed));
            Assert.That(d.Open, Is.False);
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.None));
        }

        [Test]
        public void TheLeaveRowClosesAndTheHostsRefusalIsShown()
        {
            var d = new ShopDialog("T", new[] { new ShopItem("a", "A", 10) }, () => 100, _ => "Stop in the bay");
            d.Accept();
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Refused));
            Assert.That(d.Message, Is.EqualTo("Stop in the bay"));
            d.Move(1);
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Closed));
        }

        [Test]
        public void ARefreshKeepsTheSelectionAndDropsAConfirmThatIsNoLongerPossible()
        {
            int cash = 100;
            var d = new ShopDialog("T", new[] { new ShopItem("a", "A", 10), new ShopItem("b", "B", 20) }, () => cash, _ => null);
            d.Move(1);
            d.Accept();
            d.Refresh(new[] { new ShopItem("a", "A", 10), new ShopItem("b", "B", 20, refusal: "Gone") });
            Assert.That(d.Selected.Id, Is.EqualTo("b"));
            Assert.That(d.Phase, Is.EqualTo(ShopPhase.Browsing));
        }
    }

    public class ServiceRulesTests
    {
        [Test]
        public void TheGarageRefusesOnlyAWantedPlayerAnOfficerSees()
        {
            Assert.That(GarageRules.Refuses(2, true), Is.True);
            Assert.That(GarageRules.Refuses(2, false), Is.False);
            Assert.That(GarageRules.Refuses(0, true), Is.False, "nobody cares about a car that is not wanted");
            Assert.That(GarageRules.ResprayClearsWanted(3, false), Is.True);
            Assert.That(GarageRules.ResprayClearsWanted(3, true), Is.False);
            Assert.That(GarageRules.ResprayClearsWanted(0, false), Is.False);
        }

        [Test]
        public void TheGarageRowsAreTheRepairThenAColourEach()
        {
            var rows = GarageRules.Rows(true, false, true, "#b49565", 2, false);
            Assert.That(rows.Count, Is.EqualTo(1 + GarageRules.Paints.Length));
            Assert.That(rows[0].Id, Is.EqualTo(GarageRules.RepairId));
            Assert.That(rows[0].Price, Is.EqualTo(90));
            Assert.That(rows[0].Refusal, Is.Null);
            Assert.That(rows.Skip(1).All(r => r.Price == 120 && r.Swatch != null));
            Assert.That(rows.Single(r => r.Id == "paint-dune").Refusal, Is.EqualTo(GarageRules.SameColour));
            Assert.That(rows.Single(r => r.Id == "paint-slate").Note, Does.Contain("loses the police"));
            Assert.That(GarageRules.PaintOf("paint-sea-glass")?.Hex, Is.EqualTo("#34776d"));
            Assert.That(GarageRules.PaintOf("repair"), Is.Null);
        }

        [Test]
        public void SeenOrWreckedOrUndamagedTheGarageSaysWhy()
        {
            Assert.That(GarageRules.Rows(true, false, true, null, 1, true).All(r => r.Refusal == GarageRules.CopsWatching));
            Assert.That(GarageRules.Rows(true, true, true, null, 0, false).All(r => r.Refusal == GarageRules.Wreck));
            Assert.That(GarageRules.Rows(false, false, true, null, 0, false).All(r => r.Refusal == GarageRules.NoCar));
            var clean = GarageRules.Rows(true, false, false, "#000000", 0, false);
            Assert.That(clean[0].Refusal, Is.EqualTo(GarageRules.NothingToFix));
            Assert.That(clean.Skip(1).All(r => r.Refusal == null), "a respray is had even with nothing to fix");
        }

        [Test]
        public void TheCounterSellsFirstAidAndAVestAndShutsWhileWanted()
        {
            var rows = CounterRules.Rows(40, 100, 0, 40);
            Assert.That(rows.Select(r => (r.Id, r.Price)), Is.EqualTo(new[] { ("first-aid", 25), ("vest", 60) }));
            Assert.That(rows.All(r => r.Refusal == null));
            var full = CounterRules.Rows(100, 100, 40, 40);
            Assert.That(full[0].Refusal, Is.EqualTo(CounterRules.HealthFull));
            Assert.That(full[1].Refusal, Is.EqualTo(CounterRules.ArmourFull));
            Assert.That(CounterRules.Shut(1), Is.True);
            Assert.That(CounterRules.Shut(0), Is.False);
        }

        [Test]
        public void TheGarageDialogTakesTheMoneyOnlyOnConfirm()
        {
            int cash = 100;
            var d = new ShopDialog("SLANT MOTOR WORKS", GarageRules.Rows(true, false, true, "#396c6b", 0, false), () => cash,
                item => { cash -= item.Price; return null; });
            d.Move(1); // the first respray: $120, $100 in the wallet
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Refused));
            Assert.That(cash, Is.EqualTo(100));
            d.Move(-1);
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Confirm));
            Assert.That(cash, Is.EqualTo(100), "nothing taken before the confirm");
            Assert.That(d.Accept(), Is.EqualTo(ShopResult.Bought));
            Assert.That(cash, Is.EqualTo(10));
        }
    }
}
