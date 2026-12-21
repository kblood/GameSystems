using System;
using System.Collections.Generic;
using GameSystems.Saves;

namespace GameSystems.Garages
{
    /// <summary>A small player garage: its id, a name for the HUD and how many cars it holds (1 or 2 in OpenCity).</summary>
    public sealed class GarageSpec
    {
        public readonly string Id, Name;
        public readonly int Capacity;

        public GarageSpec(string id, string name, int capacity)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("a garage needs an id", nameof(id));
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "a garage holds at least one car");
            Id = id;
            Name = string.IsNullOrEmpty(name) ? id : name;
            Capacity = capacity;
        }
    }

    /// <summary>Where an owned car is: stored in a garage bay, left on the street, or towed to the impound lot.</summary>
    public enum CarWhere { Garage, Street, Impound }

    /// <summary>A car the player owns: what it is (model, paint, damage), and where it is (a garage bay, a street place or the
    /// impound lot). Places are the host's frame and mean nothing to the kit.</summary>
    public sealed class OwnedCar
    {
        public string Id, Model, Paint;
        /// <summary>Its damage as the host names it ("body", "engine", "tyre.fl"...); kept as it was when it was last stored or left.</summary>
        public readonly SortedDictionary<string, double> Damage = new SortedDictionary<string, double>(StringComparer.Ordinal);
        public CarWhere Where;
        /// <summary>In a garage: which, and its bay (1-based). Otherwise null and 0.</summary>
        public string Garage;
        public int Bay;
        /// <summary>Where it stands (street or impound lot; for a garage car the bay's place as the host last wrote it).</summary>
        public SavedPlace Place;

        public bool InGarage => Where == CarWhere.Garage;
        public bool OnStreet => Where == CarWhere.Street;
        public bool Impounded => Where == CarWhere.Impound;

        /// <summary>Copies <paramref name="damage"/> (null: none) over its damage.</summary>
        public void SetDamage(IEnumerable<KeyValuePair<string, double>> damage)
        {
            Damage.Clear();
            if (damage == null) return;
            foreach (var d in damage)
                if (!string.IsNullOrEmpty(d.Key) && !double.IsNaN(d.Value) && !double.IsInfinity(d.Value)) Damage[d.Key] = d.Value;
        }
    }

    /// <summary>What the host sees when the player drives into a garage bay.</summary>
    public struct StoreFacts
    {
        /// <summary>A police car (stolen): never kept.</summary>
        public bool Police;
        /// <summary>A wreck or burning: nothing to keep.</summary>
        public bool Wrecked;
        /// <summary>Stars, or a call to the police under way: the door does not close on a chase.</summary>
        public bool Wanted;
        /// <summary>Not a car the garage takes (a bike, a bus, a mission car).</summary>
        public bool NotACar;
    }

    /// <summary>
    /// The player's cars, GTA style and minimal (OpenCityUnity BACKLOG 28, 69): a car driven into a free bay of one of his
    /// garages is stored and his from then on (model, paint, damage, which garage and bay); one he drives out and leaves on the
    /// street is remembered where he left it and comes back there when he comes near (<see cref="ShouldSpawn"/>), unless it
    /// was destroyed (gone for good) or towed (it waits at the impound lot, fetched for <see cref="ImpoundFee"/>). A stolen police
    /// car is never kept ("They'd find it here"). A save keeps the list as <see cref="SavedCar"/>s with
    /// <see cref="SavedCar.Owned"/>; <see cref="FromSaved"/> tolerates a garage that is gone, a bay out of range and a full
    /// garage by leaving the car on the street where it stood.
    /// </summary>
    public sealed class OwnedCars
    {
        public const string PoliceRefusal = "They'd find it here", FullRefusal = "This garage is full", WreckRefusal = "Too wrecked to keep",
            WantedRefusal = "Lose the police first", NotACarRefusal = "Cars only", UnknownRefusal = "Not your garage";
        /// <summary>What fetching a towed car from the impound lot costs ($).</summary>
        public const int ImpoundFee = 150;
        /// <summary>A street car comes back within this of the player (m) and goes again past <see cref="DespawnRadius"/>.</summary>
        public const double SpawnRadius = 140, DespawnRadius = 190;

        readonly List<GarageSpec> garages = new List<GarageSpec>();
        readonly List<OwnedCar> cars = new List<OwnedCar>();
        int nextId = 1;

        public OwnedCars(IEnumerable<GarageSpec> specs)
        {
            if (specs == null) throw new ArgumentNullException(nameof(specs));
            foreach (var g in specs)
            {
                if (g == null) continue;
                if (Garage(g.Id) != null) throw new ArgumentException($"two garages are called '{g.Id}'", nameof(specs));
                garages.Add(g);
            }
        }

        public IReadOnlyList<GarageSpec> Garages => garages;
        public IReadOnlyList<OwnedCar> Cars => cars;
        /// <summary>Changed by every store, leave, tow, fetch, destroy or load (a HUD or map redraws when it moves).</summary>
        public int Revision { get; private set; }

        public GarageSpec Garage(string id)
        {
            foreach (var g in garages) if (g.Id == id) return g;
            return null;
        }

        public OwnedCar Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var c in cars) if (c.Id == id) return c;
            return null;
        }

        /// <summary>The car in <paramref name="garage"/>'s bay <paramref name="bay"/>, or null.</summary>
        public OwnedCar InBay(string garage, int bay)
        {
            foreach (var c in cars) if (c.InGarage && c.Garage == garage && c.Bay == bay) return c;
            return null;
        }

        /// <summary>The cars stored in <paramref name="garage"/>.</summary>
        public int Used(string garage)
        {
            int n = 0;
            foreach (var c in cars) if (c.InGarage && c.Garage == garage) n++;
            return n;
        }

        /// <summary>The first free bay of <paramref name="garage"/> (1-based), 0 when it is full or unknown.</summary>
        public int FreeBay(string garage)
        {
            var g = Garage(garage);
            if (g == null) return 0;
            for (int bay = 1; bay <= g.Capacity; bay++) if (InBay(garage, bay) == null) return bay;
            return 0;
        }

        /// <summary>
        /// Null when the car <paramref name="id"/> (null: a car he does not own yet) may be stored in <paramref name="garage"/>
        /// now, else the line the HUD shows. A police car is refused first, then a wreck, a chase, a full garage. A car he owns that
        /// already stands in that garage is never "full".
        /// </summary>
        public string StoreRefusal(string garage, string id, StoreFacts facts)
        {
            if (Garage(garage) == null) return UnknownRefusal;
            if (facts.Police) return PoliceRefusal;
            if (facts.NotACar) return NotACarRefusal;
            if (facts.Wrecked) return WreckRefusal;
            if (facts.Wanted) return WantedRefusal;
            var mine = Find(id);
            if (mine != null && mine.InGarage && mine.Garage == garage) return null;
            return FreeBay(garage) == 0 ? FullRefusal : null;
        }

        /// <summary>
        /// Stores a car in <paramref name="garage"/> (the caller checked <see cref="StoreRefusal"/>): the car <paramref name="id"/>
        /// he owns moves there (its bay kept if it is there already), or a new owned car with a fresh id. Its model, paint and
        /// damage are taken as they are now; <paramref name="place"/> is the bay's place. Null when the garage is full or unknown.
        /// </summary>
        public OwnedCar Store(string garage, string id, string model, string paint, IEnumerable<KeyValuePair<string, double>> damage, SavedPlace place)
        {
            if (string.IsNullOrEmpty(model)) throw new ArgumentException("a car needs a model", nameof(model));
            if (Garage(garage) == null) return null;
            var car = Find(id);
            int bay = car != null && car.InGarage && car.Garage == garage ? car.Bay : FreeBay(garage);
            if (bay == 0) return null;
            if (car == null)
            {
                car = new OwnedCar { Id = string.IsNullOrEmpty(id) || Find(id) != null ? NewId() : id };
                cars.Add(car);
            }
            car.Model = model;
            car.Paint = paint;
            car.SetDamage(damage);
            car.Where = CarWhere.Garage;
            car.Garage = garage;
            car.Bay = bay;
            car.Place = place;
            Revision++;
            return car;
        }

        /// <summary>
        /// A car he bought (a used-car lot): his from now on, standing on the street at <paramref name="place"/> with a fresh id,
        /// its model, paint and damage as given. It is then like any car he left in the street.
        /// </summary>
        public OwnedCar Add(string model, string paint, IEnumerable<KeyValuePair<string, double>> damage, SavedPlace place)
        {
            if (string.IsNullOrEmpty(model)) throw new ArgumentException("a car needs a model", nameof(model));
            var car = new OwnedCar { Id = NewId(), Model = model, Paint = paint, Where = CarWhere.Street, Place = place };
            car.SetDamage(damage);
            cars.Add(car);
            Revision++;
            return car;
        }

        /// <summary>He sold it: no longer his. False when he did not own it.</summary>
        public bool Sold(string id) => Destroyed(id);

        /// <summary>He drove <paramref name="id"/> off, or got out of it: it stands on the street at <paramref name="place"/>
        /// (its damage taken again when given). False when he does not own it.</summary>
        public bool Leave(string id, SavedPlace place, IEnumerable<KeyValuePair<string, double>> damage = null)
        {
            var car = Find(id);
            if (car == null) return false;
            car.Where = CarWhere.Street;
            car.Garage = null;
            car.Bay = 0;
            car.Place = place;
            if (damage != null) car.SetDamage(damage);
            Revision++;
            return true;
        }

        /// <summary>It burnt out, sank or was crushed: gone for good. False when he did not own it.</summary>
        public bool Destroyed(string id)
        {
            var car = Find(id);
            if (car == null) return false;
            cars.Remove(car);
            Revision++;
            return true;
        }

        /// <summary>Towed: it waits at the impound lot (<paramref name="lot"/>). Only a street car is towed.</summary>
        public bool Towed(string id, SavedPlace lot)
        {
            var car = Find(id);
            if (car == null || !car.OnStreet) return false;
            car.Where = CarWhere.Impound;
            car.Place = lot;
            Revision++;
            return true;
        }

        /// <summary>The towed cars, first towed first (fetched in that order).</summary>
        public IEnumerable<OwnedCar> Impounded()
        {
            foreach (var c in cars) if (c.Impounded) yield return c;
        }

        /// <summary>Null when <paramref name="id"/> can be fetched from the impound lot with <paramref name="cash"/>, else why not.</summary>
        public static string FetchRefusal(OwnedCar car, int cash)
        {
            if (car == null || !car.Impounded) return "Nothing of yours here";
            if (cash < ImpoundFee) return "$" + ImpoundFee + " to get it back";
            return null;
        }

        /// <summary>Fetched (the host took the fee): it stands on the street at <paramref name="place"/>, the lot's gate.</summary>
        public bool Fetched(string id, SavedPlace place)
        {
            var car = Find(id);
            if (car == null || !car.Impounded) return false;
            car.Where = CarWhere.Street;
            car.Place = place;
            Revision++;
            return true;
        }

        /// <summary>A street or garage car with no body in the world comes back once the player is within <see cref="SpawnRadius"/>.</summary>
        public static bool ShouldSpawn(OwnedCar car, double distance, bool live) => car != null && !live && (car.OnStreet || car.InGarage) && distance <= SpawnRadius;

        /// <summary>A street or garage car the player does not sit in is put away past <see cref="DespawnRadius"/> (it stays his
        /// and comes back where it stood): only the cars near him cost anything.</summary>
        public static bool ShouldDespawn(OwnedCar car, double distance, bool live, bool driven) => car != null && live && !driven && (car.OnStreet || car.InGarage) && distance > DespawnRadius;

        /// <summary>
        /// A street car put away out of range is towed when it was left where it blocks the traffic (in a lane) or while the
        /// police were after him (they find it); otherwise it waits where it stands.
        /// </summary>
        public static bool TowOnDespawn(bool inTrafficLane, bool leftWhileWanted) => inTrafficLane || leftWhileWanted;

        string NewId()
        {
            for (;;)
            {
                string id = "car-" + nextId++;
                if (Find(id) == null) return id;
            }
        }

        // ---- saves ----

        /// <summary>The owned cars as save entries (<see cref="SavedCar.Owned"/>).</summary>
        public List<SavedCar> ToSaved()
        {
            var list = new List<SavedCar>();
            foreach (var c in cars)
            {
                var s = new SavedCar
                {
                    Model = c.Model,
                    Paint = c.Paint,
                    Place = c.Place,
                    Role = SavedCar.Owned,
                    Id = c.Id,
                    Garage = c.InGarage ? c.Garage : null,
                    Bay = c.InGarage ? c.Bay : 0,
                    Impounded = c.Impounded,
                };
                foreach (var d in c.Damage) s.Damage[d.Key] = d.Value;
                list.Add(s);
            }
            return list;
        }

        /// <summary>
        /// Replaces the list with the owned entries of <paramref name="saved"/> (others, such as the last-driven car, are not
        /// his). A garage car whose garage is gone, whose bay is out of range or taken, goes into a free bay of the same garage,
        /// else stands on the street at its place. A car without an id, or with a repeated one, gets a fresh id.
        /// </summary>
        public void FromSaved(IEnumerable<SavedCar> saved)
        {
            cars.Clear();
            nextId = 1;
            Revision++;
            if (saved == null) return;
            var pending = new List<SavedCar>();
            foreach (var s in saved)
                if (s != null && s.Role == SavedCar.Owned && !string.IsNullOrEmpty(s.Model)) pending.Add(s);
            foreach (var s in pending)
            {
                int n = Numbered(s.Id);
                if (n >= nextId) nextId = n + 1;
            }
            foreach (var s in pending)
            {
                var car = new OwnedCar
                {
                    Id = string.IsNullOrEmpty(s.Id) || Find(s.Id) != null ? NewId() : s.Id,
                    Model = s.Model,
                    Paint = s.Paint,
                    Place = s.Place,
                    Where = s.Impounded ? CarWhere.Impound : CarWhere.Street,
                };
                car.SetDamage(s.Damage);
                if (!s.Impounded && !string.IsNullOrEmpty(s.Garage) && Garage(s.Garage) != null)
                {
                    var g = Garage(s.Garage);
                    int bay = s.Bay >= 1 && s.Bay <= g.Capacity && InBay(g.Id, s.Bay) == null ? s.Bay : FreeBay(g.Id);
                    if (bay > 0)
                    {
                        car.Where = CarWhere.Garage;
                        car.Garage = g.Id;
                        car.Bay = bay;
                    }
                }
                cars.Add(car);
            }
        }

        static int Numbered(string id)
        {
            if (id == null || !id.StartsWith("car-", StringComparison.Ordinal)) return 0;
            return int.TryParse(id.Substring(4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0;
        }
    }
}
