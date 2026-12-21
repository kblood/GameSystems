using System.Collections.Generic;
using System.Linq;
using GameSystems.Garages;
using GameSystems.Saves;
using NUnit.Framework;

namespace GameSystems.Garages.Tests
{
    public class OwnedCarsTests
    {
        static OwnedCars Make() => new OwnedCars(new[] { new GarageSpec("wren", "Wren Flat Garage", 2), new GarageSpec("dock", "Dock Lock-up", 1) });
        static readonly SavedPlace BayA = new SavedPlace(10, 0, 20, 1.5), BayB = new SavedPlace(13, 0, 20, 1.5), Street = new SavedPlace(-40, 0.2, 75, 0.25), Lot = new SavedPlace(300, 0, 300, 0);
        static Dictionary<string, double> Dents(double body, double engine) => new Dictionary<string, double> { ["body"] = body, ["engine"] = engine };

        [Test]
        public void AStoredCarIsOwnedWithItsModelPaintDamageGarageAndBay()
        {
            var o = Make();
            Assert.IsNull(o.StoreRefusal("wren", null, default));
            var car = o.Store("wren", null, "mote_hatch", "#396c6b", Dents(0.25, 0.1), BayA);
            Assert.AreEqual("car-1", car.Id);
            Assert.AreEqual(CarWhere.Garage, car.Where);
            Assert.AreEqual("wren", car.Garage); Assert.AreEqual(1, car.Bay);
            Assert.AreEqual("mote_hatch", car.Model); Assert.AreEqual("#396c6b", car.Paint);
            Assert.AreEqual(0.25, car.Damage["body"]); Assert.AreEqual(0.1, car.Damage["engine"]);
            Assert.AreEqual(1, o.Used("wren")); Assert.AreEqual(2, o.FreeBay("wren"));
        }

        [Test]
        public void EachGarageHoldsItsCapacityThenRefuses()
        {
            var o = Make();
            o.Store("wren", null, "mote_hatch", null, null, BayA);
            o.Store("wren", null, "vireo_coupe", null, null, BayB);
            Assert.AreEqual(0, o.FreeBay("wren"));
            Assert.AreEqual(OwnedCars.FullRefusal, o.StoreRefusal("wren", null, default));
            Assert.IsNull(o.Store("wren", null, "third", null, null, BayA), "a full garage stores nothing");
            Assert.IsNull(o.StoreRefusal("dock", null, default));
            o.Store("dock", null, "third", null, null, BayA);
            Assert.AreEqual(OwnedCars.FullRefusal, o.StoreRefusal("dock", null, default));
            Assert.AreEqual(3, o.Cars.Count);
        }

        [Test]
        public void AnOwnedCarBackInItsOwnGarageKeepsItsBayEvenWhenTheOtherIsTaken()
        {
            var o = Make();
            var a = o.Store("wren", null, "mote_hatch", null, null, BayA);
            o.Store("wren", null, "vireo_coupe", null, null, BayB);
            Assert.IsNull(o.StoreRefusal("wren", a.Id, default), "his own car in his own full garage is no refusal");
            var again = o.Store("wren", a.Id, "mote_hatch", "#ffffff", Dents(0.5, 0), BayA);
            Assert.AreSame(a, again); Assert.AreEqual(1, again.Bay); Assert.AreEqual("#ffffff", again.Paint); Assert.AreEqual(0.5, again.Damage["body"]);
            Assert.AreEqual(2, o.Cars.Count);
        }

        [Test]
        public void AnOwnedCarMovesFromOneGarageToAnother()
        {
            var o = Make();
            var a = o.Store("wren", null, "mote_hatch", null, null, BayA);
            o.Leave(a.Id, Street);
            Assert.AreEqual(0, o.Used("wren"));
            var b = o.Store("dock", a.Id, "mote_hatch", null, null, BayB);
            Assert.AreSame(a, b); Assert.AreEqual("dock", b.Garage); Assert.AreEqual(1, b.Bay);
            Assert.AreEqual(1, o.Cars.Count);
        }

        [Test]
        public void PoliceCarsAreNeverKeptAndThatComesFirst()
        {
            var o = Make();
            Assert.AreEqual("They'd find it here", o.StoreRefusal("wren", null, new StoreFacts { Police = true }));
            Assert.AreEqual(OwnedCars.PoliceRefusal, o.StoreRefusal("wren", null, new StoreFacts { Police = true, Wanted = true, Wrecked = true }));
            o.Store("dock", null, "a", null, null, BayA);
            Assert.AreEqual(OwnedCars.PoliceRefusal, o.StoreRefusal("dock", null, new StoreFacts { Police = true }), "police before full");
        }

        [Test]
        public void WrecksChasesBikesAndStrangeGaragesAreRefused()
        {
            var o = Make();
            Assert.AreEqual(OwnedCars.WreckRefusal, o.StoreRefusal("wren", null, new StoreFacts { Wrecked = true }));
            Assert.AreEqual(OwnedCars.WantedRefusal, o.StoreRefusal("wren", null, new StoreFacts { Wanted = true }));
            Assert.AreEqual(OwnedCars.NotACarRefusal, o.StoreRefusal("wren", null, new StoreFacts { NotACar = true }));
            Assert.AreEqual(OwnedCars.UnknownRefusal, o.StoreRefusal("nowhere", null, default));
            Assert.IsNull(o.Store("nowhere", null, "a", null, null, BayA));
        }

        [Test]
        public void ALeftCarIsRememberedWhereItStandsAndComesBackWhenNear()
        {
            var o = Make();
            var a = o.Store("wren", null, "mote_hatch", null, Dents(0.1, 0), BayA);
            Assert.IsTrue(o.Leave(a.Id, Street, Dents(0.3, 0.2)));
            Assert.AreEqual(CarWhere.Street, a.Where); Assert.IsNull(a.Garage); Assert.AreEqual(0, a.Bay);
            Assert.AreEqual(-40, a.Place.X); Assert.AreEqual(75, a.Place.Z); Assert.AreEqual(0.3, a.Damage["body"]);
            Assert.IsTrue(OwnedCars.ShouldSpawn(a, 100, live: false));
            Assert.IsFalse(OwnedCars.ShouldSpawn(a, 100, live: true), "already there");
            Assert.IsFalse(OwnedCars.ShouldSpawn(a, OwnedCars.SpawnRadius + 1, live: false), "too far");
            Assert.IsFalse(OwnedCars.ShouldDespawn(a, OwnedCars.SpawnRadius + 20, live: true, driven: false), "hysteresis");
            Assert.IsTrue(OwnedCars.ShouldDespawn(a, OwnedCars.DespawnRadius + 1, live: true, driven: false));
            Assert.IsFalse(OwnedCars.ShouldDespawn(a, OwnedCars.DespawnRadius + 1, live: true, driven: true), "never the one he drives");
            Assert.IsFalse(o.Leave("car-99", Street), "not his");
        }

        [Test]
        public void ADestroyedCarIsGoneAndATowedOneWaitsAtTheLotForTheFee()
        {
            var o = Make();
            var a = o.Store("wren", null, "mote_hatch", null, null, BayA);
            var b = o.Store("wren", null, "vireo_coupe", null, null, BayB);
            Assert.IsFalse(o.Towed(a.Id, Lot), "a garage car is not towed");
            o.Leave(a.Id, Street);
            o.Leave(b.Id, Street);
            Assert.IsTrue(o.Destroyed(b.Id));
            Assert.IsNull(o.Find(b.Id));
            Assert.IsFalse(OwnedCars.ShouldSpawn(b, 1, false) && o.Find(b.Id) != null);
            Assert.IsTrue(o.Towed(a.Id, Lot));
            Assert.AreEqual(CarWhere.Impound, a.Where);
            Assert.IsFalse(OwnedCars.ShouldSpawn(a, 1, live: false), "a towed car does not come back on its own");
            Assert.AreEqual(new[] { a }, o.Impounded().ToArray());
            Assert.AreEqual(150, OwnedCars.ImpoundFee);
            Assert.AreEqual("$150 to get it back", OwnedCars.FetchRefusal(a, 149));
            Assert.IsNull(OwnedCars.FetchRefusal(a, 150));
            Assert.IsTrue(o.Fetched(a.Id, Lot));
            Assert.AreEqual(CarWhere.Street, a.Where);
            Assert.IsNotNull(OwnedCars.FetchRefusal(a, 1000), "fetched already");
        }

        [Test]
        public void TowedWhenLeftInALaneOrDuringAChase()
        {
            Assert.IsTrue(OwnedCars.TowOnDespawn(inTrafficLane: true, leftWhileWanted: false));
            Assert.IsTrue(OwnedCars.TowOnDespawn(inTrafficLane: false, leftWhileWanted: true));
            Assert.IsFalse(OwnedCars.TowOnDespawn(inTrafficLane: false, leftWhileWanted: false));
        }

        [Test]
        public void RevisionMovesOnEveryChange()
        {
            var o = Make();
            int r = o.Revision;
            var a = o.Store("wren", null, "m", null, null, BayA); Assert.Greater(o.Revision, r); r = o.Revision;
            o.Leave(a.Id, Street); Assert.Greater(o.Revision, r); r = o.Revision;
            o.Towed(a.Id, Lot); Assert.Greater(o.Revision, r); r = o.Revision;
            o.Fetched(a.Id, Street); Assert.Greater(o.Revision, r); r = o.Revision;
            o.Destroyed(a.Id); Assert.Greater(o.Revision, r); r = o.Revision;
            o.FromSaved(null); Assert.Greater(o.Revision, r);
        }

        [Test]
        public void TwoGaragesWithOneIdAreAnError()
        {
            Assert.Throws<System.ArgumentException>(() => new OwnedCars(new[] { new GarageSpec("a", "A", 1), new GarageSpec("a", "B", 2) }));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new GarageSpec("a", "A", 0));
        }
    }

    public class OwnedCarsSaveTests
    {
        static OwnedCars Make() => new OwnedCars(new[] { new GarageSpec("wren", "Wren Flat Garage", 2), new GarageSpec("dock", "Dock Lock-up", 1) });

        [Test]
        public void TheListRoundTripsThroughASaveFile()
        {
            var o = Make();
            var a = o.Store("wren", null, "mote_hatch", "#396c6b", new Dictionary<string, double> { ["body"] = 0.25, ["tyre.fl"] = 1 }, new SavedPlace(10, 0.5, 20, 1.5));
            var b = o.Store("dock", null, "vireo_coupe", null, null, new SavedPlace(50, 0, 60, 0));
            o.Leave(b.Id, new SavedPlace(-40, 0.2, 75, 0.25));
            var c = o.Store("dock", null, "brick_van", "#222222", null, new SavedPlace(50, 0, 60, 0));
            o.Leave(c.Id, new SavedPlace(1, 0, 2, 0));
            o.Towed(c.Id, new SavedPlace(300, 0, 300, 0));

            var save = new SaveGame { Player = new SavedPlace(0, 0, 0, 0), Health = 100 };
            save.Cars.Add(new SavedCar { Model = "last", Place = new SavedPlace(5, 0, 5, 0) });
            save.Cars.AddRange(o.ToSaved());
            var back = SaveGame.FromJson(save.ToJson());

            var p = Make();
            p.FromSaved(back.Cars);
            Assert.AreEqual(3, p.Cars.Count, "the last-driven car is not his");
            var a2 = p.Find(a.Id);
            Assert.AreEqual(CarWhere.Garage, a2.Where); Assert.AreEqual("wren", a2.Garage); Assert.AreEqual(1, a2.Bay);
            Assert.AreEqual("#396c6b", a2.Paint); Assert.AreEqual(0.25, a2.Damage["body"]); Assert.AreEqual(1, a2.Damage["tyre.fl"]);
            Assert.AreEqual(10, a2.Place.X); Assert.AreEqual(1.5, a2.Place.Yaw);
            var b2 = p.Find(b.Id);
            Assert.AreEqual(CarWhere.Street, b2.Where); Assert.AreEqual(-40, b2.Place.X); Assert.AreEqual(0.25, b2.Place.Yaw); Assert.IsNull(b2.Paint);
            Assert.AreEqual(CarWhere.Impound, p.Find(c.Id).Where);
            var d = p.Store("wren", null, "new", null, null, default);
            Assert.AreEqual("car-4", d.Id, "fresh ids carry on after the loaded ones");
        }

        [Test]
        public void AnOlderSaveWithoutTheNewFieldsReadsAsBefore()
        {
            const string old = "{\"schema\": \"gamesystems.save\", \"version\": 1, \"player\": {\"place\": {\"x\": 1, \"z\": 2}, \"health\": 80},"
                + " \"cars\": [{\"model\": \"mote_hatch\", \"paint\": \"#396c6b\", \"role\": \"last-driven\", \"place\": {\"x\": 3, \"z\": 4}},"
                + " {\"model\": \"vireo_coupe\", \"role\": \"owned\", \"place\": {\"x\": 5, \"z\": 6}}]}";
            var save = SaveGame.FromJson(old);
            Assert.AreEqual(2, save.Cars.Count);
            Assert.IsNull(save.Cars[0].Id); Assert.IsNull(save.Cars[0].Garage); Assert.AreEqual(0, save.Cars[0].Bay); Assert.IsFalse(save.Cars[0].Impounded); Assert.AreEqual(0, save.Cars[0].Damage.Count);
            var o = Make();
            o.FromSaved(save.Cars);
            Assert.AreEqual(1, o.Cars.Count);
            Assert.AreEqual("car-1", o.Cars[0].Id, "an owned car without an id gets one");
            Assert.AreEqual(CarWhere.Street, o.Cars[0].Where);
            StringAssert.DoesNotContain("\"garage\"", SaveGame.FromJson(old).ToJson(), "no new fields written when unset");
            StringAssert.DoesNotContain("\"damage\"", SaveGame.FromJson(old).ToJson());
        }

        [Test]
        public void MalformedNewFieldsReadAsUnset()
        {
            const string odd = "{\"schema\": \"gamesystems.save\", \"version\": 1, \"player\": {\"place\": {\"x\": 1, \"z\": 2}, \"health\": 80},"
                + " \"cars\": [{\"model\": \"m\", \"role\": \"owned\", \"id\": 7, \"garage\": \"wren\", \"bay\": \"one\", \"impounded\": \"yes\", \"damage\": [1, 2], \"place\": {\"x\": 3, \"z\": 4}},"
                + " {\"model\": \"n\", \"role\": \"owned\", \"garage\": \"wren\", \"bay\": 1, \"damage\": {\"body\": 0.5, \"engine\": \"bad\"}, \"place\": {\"x\": 5, \"z\": 6}}]}";
            var save = SaveGame.FromJson(odd);
            Assert.IsNull(save.Cars[0].Id); Assert.AreEqual(0, save.Cars[0].Bay); Assert.IsFalse(save.Cars[0].Impounded); Assert.AreEqual(0, save.Cars[0].Damage.Count);
            Assert.AreEqual(1, save.Cars[1].Damage.Count); Assert.AreEqual(0.5, save.Cars[1].Damage["body"]);
            var o = Make();
            o.FromSaved(save.Cars);
            Assert.AreEqual(2, o.Used("wren"), "bay 0 goes into a free bay, bay 1 is kept");
        }

        [Test]
        public void AGoneGarageOrAnOverfullOneLeavesTheCarOnTheStreet()
        {
            var cars = new List<SavedCar>
            {
                new SavedCar { Model = "a", Role = SavedCar.Owned, Id = "car-1", Garage = "dock", Bay = 1, Place = new SavedPlace(1, 0, 1, 0) },
                new SavedCar { Model = "b", Role = SavedCar.Owned, Id = "car-2", Garage = "dock", Bay = 1, Place = new SavedPlace(2, 0, 2, 0) },
                new SavedCar { Model = "c", Role = SavedCar.Owned, Id = "car-3", Garage = "razed", Bay = 1, Place = new SavedPlace(3, 0, 3, 0) },
                new SavedCar { Model = "d", Role = SavedCar.Owned, Id = "car-3", Place = new SavedPlace(4, 0, 4, 0) },
            };
            var o = Make();
            o.FromSaved(cars);
            Assert.AreEqual(CarWhere.Garage, o.Find("car-1").Where);
            Assert.AreEqual(CarWhere.Street, o.Find("car-2").Where, "the dock holds one");
            Assert.AreEqual(CarWhere.Street, o.Find("car-3").Where, "its garage is gone");
            Assert.AreEqual(4, o.Cars.Count);
            Assert.AreEqual(4, o.Cars.Select(c => c.Id).Distinct().Count(), "a repeated id gets a fresh one");
        }

        [Test]
        public void ABoughtCarIsHisOnTheStreetAndASoldOneIsGone()
        {
            var o = new OwnedCars(new[] { new GarageSpec("wren", "Wren Flat Garage", 2) });
            var Lot = new SavedPlace(300, 0, 300, 0);
            o.Store("wren", null, "mote_hatch", null, null, new SavedPlace(10, 0, 20, 1.5));
            int rev = o.Revision;
            var bought = o.Add("vireo_coupe", "#1f2326", new Dictionary<string, double> { ["body"] = 0.1 }, Lot);
            Assert.AreEqual("car-2", bought.Id);
            Assert.AreEqual(CarWhere.Street, bought.Where);
            Assert.AreEqual(Lot.X, bought.Place.X);
            Assert.AreEqual(0.1, bought.Damage["body"]);
            Assert.Greater(o.Revision, rev);
            Assert.IsTrue(OwnedCars.ShouldSpawn(bought, 10, false));
            var saved = o.ToSaved();
            var back = new OwnedCars(new[] { new GarageSpec("wren", "Wren Flat Garage", 2) });
            back.FromSaved(saved);
            Assert.AreEqual(CarWhere.Street, back.Find("car-2").Where, "kept by a save");
            Assert.IsTrue(o.Sold("car-2"));
            Assert.IsNull(o.Find("car-2"));
            Assert.IsFalse(o.Sold("car-2"));
            Assert.AreEqual("car-3", o.Add("mote_hatch", null, null, Lot).Id, "ids are not reused");
        }

        [Test]
        public void NonFiniteDamageIsNotWritten()
        {
            var save = new SaveGame { Player = new SavedPlace(0, 0, 0, 0), Health = 100 };
            var car = new SavedCar { Model = "m", Role = SavedCar.Owned, Place = new SavedPlace(1, 0, 1, 0) };
            car.Damage["body"] = double.NaN;
            car.Damage["engine"] = 0.5;
            save.Cars.Add(car);
            var back = SaveGame.FromJson(save.ToJson());
            Assert.AreEqual(1, back.Cars[0].Damage.Count);
            Assert.AreEqual(0.5, back.Cars[0].Damage["engine"]);
        }
    }
}
