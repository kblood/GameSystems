using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>A uniform grid of items with ids (8 m cells, integer keys); results are sorted by (distance, id).</summary>
    public sealed class ItemGrid<T> where T : class
    {
        readonly double cell;
        readonly Func<T, string> idOf;
        readonly Dictionary<long, List<T>> cells = new Dictionary<long, List<T>>();
        readonly Dictionary<T, List<long>> where = new Dictionary<T, List<long>>();
        readonly HashSet<T> seen = new HashSet<T>();
        readonly Comparison<T> byId;

        public ItemGrid(double cellSize, Func<T, string> id) { cell = cellSize; idOf = id; byId = (a, b) => string.CompareOrdinal(idOf(a), idOf(b)); }

        int I(double v) => (int)Math.Floor(v / cell);

        public int Count => where.Count;

        public void Add(T item, double minX, double minZ, double maxX, double maxZ)
        {
            var keys = new List<long>();
            for (int ix = I(minX); ix <= I(maxX); ix++)
                for (int iz = I(minZ); iz <= I(maxZ); iz++)
                {
                    long k = BoxIndex.Key(ix, iz);
                    if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<T>();
                    l.Add(item);
                    keys.Add(k);
                }
            where[item] = keys;
        }

        public void Remove(T item)
        {
            if (!where.TryGetValue(item, out var keys)) return;
            foreach (long k in keys)
            {
                var l = cells[k];
                l.Remove(item);
                if (l.Count == 0) cells.Remove(k);
            }
            where.Remove(item);
        }

        /// <summary>Items whose cells overlap the square around (x, z), each once, sorted by id (or unsorted for any-of tests).</summary>
        public void Near(double x, double z, double r, List<T> into, bool sorted = true)
        {
            into.Clear();
            int x0 = I(x - r), x1 = I(x + r), z0 = I(z - r), z1 = I(z + r);
            bool single = x0 == x1 && z0 == z1;
            if (!single) seen.Clear();
            for (int ix = x0; ix <= x1; ix++)
                for (int iz = z0; iz <= z1; iz++)
                {
                    if (!cells.TryGetValue(BoxIndex.Key(ix, iz), out var l)) continue;
                    if (single) into.AddRange(l);
                    else foreach (var it in l) if (seen.Add(it)) into.Add(it);
                }
            if (sorted) into.Sort(byId);
        }
    }

    public enum CompromiseReason { Invalidated, Smashed, CarMoved, CarDropped, TileUnloaded, Destroyed }

    /// <summary>cover:compromised — slots that stopped being cover and the owners that held them (both sorted).</summary>
    public sealed class CoverCompromised
    {
        public string[] SlotIds;
        public string[] Owners;
        public CompromiseReason Reason;
        public string SourceId;
    }

    /// <summary>
    /// Tiles, attached cars, invalidation and events (COVER_PLAN §3.1 store.js + spatial.js + dynamic-grid.js). Holds the
    /// reservations, so dropping cover releases its holders. Iteration is always by sorted id.
    /// </summary>
    public sealed class CoverStore : ICoverGeometry
    {
        public readonly CoverConfig Config;
        public readonly Reservations Reservations;

        readonly SortedDictionary<string, (CoverTile tile, List<CoverSource> sources)> tiles = new SortedDictionary<string, (CoverTile, List<CoverSource>)>(StringComparer.Ordinal);
        readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        readonly Dictionary<string, Rail> rails = new Dictionary<string, Rail>(StringComparer.Ordinal);
        readonly ItemGrid<Slot> slotGrid;
        readonly ItemGrid<Rail> railGrid;
        readonly ItemGrid<CoverSource> sourceGrid;
        readonly HashSet<string> invalidSources = new HashSet<string>(StringComparer.Ordinal);
        readonly SortedDictionary<string, CarEntry> cars = new SortedDictionary<string, CarEntry>(StringComparer.Ordinal);
        readonly List<CoverCompromised> events = new List<CoverCompromised>();

        /// <summary>Roads closed by a roadblock: slots flagged onRoad inside them are allowed.</summary>
        public Func<double, double, bool> RoadClosed;

        public sealed class CarEntry
        {
            public string Id, Owner, Kind;
            public VehicleShape Shape;
            public CarPose Pose, AttachPose;
            public CarCoverResult Cover;
            public double SlowFor;
            public bool Attached;
        }

        public CoverStore(CoverConfig cfg)
        {
            Config = cfg ?? new CoverConfig();
            Reservations = new Reservations(Config);
            double c = Config.generation.cell;
            slotGrid = new ItemGrid<Slot>(c, s => s.Id);
            railGrid = new ItemGrid<Rail>(c, r => r.Id);
            sourceGrid = new ItemGrid<CoverSource>(c, s => s.Id);
        }

        public IEnumerable<string> TileIds => tiles.Keys;
        public int SlotCount => slots.Count;
        public int RailCount => rails.Count;

        public void AddTile(CoverTile tile, IEnumerable<CoverSource> ownSources)
        {
            if (tiles.ContainsKey(tile.Id)) RemoveTile(tile.Id);
            var src = CoverSources.Sorted(ownSources ?? Array.Empty<CoverSource>());
            tiles[tile.Id] = (tile, src);
            foreach (var s in src) AddSource(s);
            foreach (var r in tile.Rails) AddRail(r);
            foreach (var s in tile.Slots) AddSlot(s);
        }

        public void RemoveTile(string id)
        {
            if (!tiles.TryGetValue(id, out var t)) return;
            Drop(t.tile.Slots, CompromiseReason.TileUnloaded, null);
            foreach (var r in t.tile.Rails) { railGrid.Remove(r); rails.Remove(r.Id); }
            foreach (var s in t.sources) sourceGrid.Remove(s);
            tiles.Remove(id);
        }

        void AddSource(CoverSource s) =>
            sourceGrid.Add(s, s.Box.Cx - s.Box.ExtentX, s.Box.Cz - s.Box.ExtentZ, s.Box.Cx + s.Box.ExtentX, s.Box.Cz + s.Box.ExtentZ);

        void AddRail(Rail r)
        {
            rails[r.Id] = r;
            railGrid.Add(r, Math.Min(r.Ax, r.Bx), Math.Min(r.Az, r.Bz), Math.Max(r.Ax, r.Bx), Math.Max(r.Az, r.Bz));
        }

        void AddSlot(Slot s)
        {
            slots[s.Id] = s;
            slotGrid.Add(s, s.X, s.Z, s.X, s.Z);
        }

        public Slot Slot(string id) => id != null && slots.TryGetValue(id, out var s) ? s : null;
        public Rail Rail(string id) => id != null && rails.TryGetValue(id, out var r) ? r : null;

        /// <summary>A slot is valid while it is loaded and none of its sources has been invalidated.</summary>
        public bool Valid(string slotId)
        {
            var s = Slot(slotId);
            if (s == null) return false;
            if (invalidSources.Contains(s.SourceId)) return false;
            var r = Rail(s.RailId);
            if (r != null) foreach (var id in r.SourceIds) if (invalidSources.Contains(id)) return false;
            return true;
        }

        public bool RailValid(Rail r)
        {
            if (r == null || !rails.ContainsKey(r.Id)) return false;
            foreach (var id in r.SourceIds) if (invalidSources.Contains(id)) return false;
            return true;
        }

        /// <summary>Marks a source gone (a smashed crate, a burnt car): its slots become invalid and their holders are released.</summary>
        public void InvalidateSource(string sourceId, CompromiseReason reason)
        {
            if (!invalidSources.Add(sourceId)) return;
            var hit = new List<Slot>();
            foreach (var t in tiles.Values)
                foreach (var s in t.tile.Slots)
                {
                    if (s.SourceId == sourceId) { hit.Add(s); continue; }
                    var r = Rail(s.RailId);
                    if (r != null && Array.IndexOf(r.SourceIds, sourceId) >= 0) hit.Add(s);
                }
            Emit(hit, reason, sourceId, release: true);
        }

        void Drop(List<Slot> list, CompromiseReason reason, string sourceId)
        {
            Emit(list, reason, sourceId, release: true);
            foreach (var s in list) { slotGrid.Remove(s); slots.Remove(s.Id); }
        }

        void Emit(List<Slot> list, CompromiseReason reason, string sourceId, bool release)
        {
            if (list.Count == 0) return;
            var ids = new List<string>();
            var owners = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var s in list)
            {
                ids.Add(s.Id);
                string o = Reservations.OwnerOf(s.Id);
                if (o != null) { owners.Add(o); if (release) Reservations.Release(o); }
            }
            ids.Sort(StringComparer.Ordinal);
            events.Add(new CoverCompromised { SlotIds = ids.ToArray(), Owners = new List<string>(owners).ToArray(), Reason = reason, SourceId = sourceId });
        }

        /// <summary>Returns and clears the cover:compromised events since the last call.</summary>
        public List<CoverCompromised> DrainEvents()
        {
            var l = new List<CoverCompromised>(events);
            events.Clear();
            return l;
        }

        // ---- cars --------------------------------------------------------------------------------------------------------

        /// <summary>Attaches a car as dynamic cover now (a stopped cruiser or roadblock car, a parked car).</summary>
        public CarEntry AttachCar(string carId, VehicleShape shape, CarPose pose, string kind = "parked", string owner = null)
        {
            if (cars.TryGetValue(carId, out var old) && old.Attached) DetachCar(carId, CompromiseReason.CarDropped);
            var e = new CarEntry { Id = carId, Shape = shape, Pose = pose, AttachPose = pose, Kind = kind, Owner = owner ?? carId };
            cars[carId] = e;
            Attach(e);
            return e;
        }

        void Attach(CarEntry e)
        {
            e.Cover = CarCover.Build(e.Id, e.Shape, e.Pose, Config, this, e.Owner);
            foreach (var s in e.Cover.Sources) AddSource(s);
            foreach (var r in e.Cover.Rails) AddRail(r);
            foreach (var s in e.Cover.Slots) AddSlot(s);
            e.Attached = true;
        }

        void Unattach(CarEntry e)
        {
            foreach (var s in e.Cover.Sources) sourceGrid.Remove(s);
            foreach (var r in e.Cover.Rails) { railGrid.Remove(r); rails.Remove(r.Id); }
            foreach (var s in e.Cover.Slots) { slotGrid.Remove(s); slots.Remove(s.Id); }
            e.Attached = false;
        }

        public void DetachCar(string carId, CompromiseReason reason)
        {
            if (!cars.TryGetValue(carId, out var e)) return;
            if (e.Attached)
            {
                Emit(e.Cover.Slots, reason, "car:" + carId, release: true);
                Unattach(e);
            }
            cars.Remove(carId);
        }

        /// <summary>
        /// Feeds a car's pose and speed once per AI tick. A car below restSpeed for restTime attaches; an attached car that
        /// goes faster than dropSpeed or ends more than dropMove from where it attached is dropped (cover:compromised); one
        /// that moved more than remaskMove is rebuilt in place with the same slot ids and reservations.
        /// </summary>
        public void UpdateCar(string carId, VehicleShape shape, CarPose pose, double speed, double dt, string kind = "traffic", string owner = null)
        {
            var v = Config.sources.vehicle;
            if (!cars.TryGetValue(carId, out var e))
            {
                e = new CarEntry { Id = carId, Shape = shape, Pose = pose, Kind = kind, Owner = owner ?? carId };
                cars[carId] = e;
            }
            if (!e.Attached)
            {
                e.Pose = pose;
                e.SlowFor = speed < v.restSpeed ? e.SlowFor + dt : 0;
                if (e.SlowFor >= v.restTime) { e.AttachPose = pose; Attach(e); }
                return;
            }
            double moved = CoverMath.Len(pose.X - e.AttachPose.X, pose.Z - e.AttachPose.Z);
            if (speed > v.dropSpeed || moved > v.dropMove)
            {
                Emit(e.Cover.Slots, CompromiseReason.CarDropped, "car:" + carId, release: true);
                Unattach(e);
                e.SlowFor = 0;
                e.Pose = pose;
                return;
            }
            if (CoverMath.Len(pose.X - e.Pose.X, pose.Z - e.Pose.Z) > v.remaskMove)
            {
                Unattach(e);
                e.Pose = pose;
                Attach(e);
            }
        }

        public CarEntry Car(string id) => cars.TryGetValue(id, out var e) ? e : null;

        // ---- queries -----------------------------------------------------------------------------------------------------

        public void SourcesNear(double x, double z, double radius, List<CoverSource> into) => SourcesNear(x, z, radius, into, true);

        /// <summary>Sources near (x, z); <paramref name="sorted"/> false skips the id sort for any-of tests (the answer cannot depend on order).</summary>
        public void SourcesNear(double x, double z, double radius, List<CoverSource> into, bool sorted)
        {
            sourceGrid.Near(x, z, radius, into, sorted);
            if (invalidSources.Count == 0) return;
            for (int i = into.Count - 1; i >= 0; i--) if (invalidSources.Contains(into[i].Id)) into.RemoveAt(i);
        }

        /// <summary>Valid slots within <paramref name="radius"/> of (x, z), sorted by (distance, id).</summary>
        public void SlotsNear(double x, double z, double radius, List<Slot> into)
        {
            slotGrid.Near(x, z, radius, into);
            var keyed = new List<(double d, Slot s)>();
            foreach (var s in into)
            {
                double d = CoverMath.Len(s.X - x, s.Z - z);
                if (d <= radius && Valid(s.Id)) keyed.Add((d, s));
            }
            keyed.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : string.CompareOrdinal(a.s.Id, b.s.Id));
            into.Clear();
            foreach (var k in keyed) into.Add(k.s);
        }

        /// <summary>Valid rails passing within <paramref name="radius"/> of (x, z), sorted by (distance, id).</summary>
        public void RailsNear(double x, double z, double radius, List<Rail> into)
        {
            railGrid.Near(x, z, radius, into);
            var keyed = new List<(double d, Rail r)>();
            foreach (var r in into)
            {
                if (!RailValid(r)) continue;
                r.PointAt(r.Project(x, z), out double px, out double pz);
                double d = CoverMath.Len(px - x, pz - z);
                if (d <= radius) keyed.Add((d, r));
            }
            keyed.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : string.CompareOrdinal(a.r.Id, b.r.Id));
            into.Clear();
            foreach (var k in keyed) into.Add(k.r);
        }

        [ThreadStatic] static List<CoverSource> segScratch;

        /// <summary>The cover part of losBlocked: does any attached car or loaded source stop the segment a→b?</summary>
        public bool SegmentBlocked(double ax, double ay, double az, double bx, double by, double bz, bool carsOnly = false)
        {
            segScratch ??= new List<CoverSource>();
            double mx = (ax + bx) / 2, mz = (az + bz) / 2, r = CoverMath.Len(bx - ax, bz - az) / 2 + 0.01;
            SourcesNear(mx, mz, r, segScratch, false);
            foreach (var s in segScratch)
            {
                if (!s.StopsBullets || (carsOnly && !s.Dynamic)) continue;
                if (CoverMath.SegmentBlocked(ax, ay, az, bx, by, bz, s.Box, s.Y0, s.Y1)) return true;
            }
            return false;
        }

        /// <summary>True when a capsule of the given radius at (x, z) overlaps a source that blocks standing (for player vaults and dashes).</summary>
        public bool Obstructed(double x, double z, double floorY, double radius)
        {
            segScratch ??= new List<CoverSource>();
            SourcesNear(x, z, radius, segScratch, false);
            var h = Config.heights;
            foreach (var s in segScratch)
            {
                if (s.Use == CoverUse.None || s.Y0 >= floorY + h.capsuleHeight || s.Y1 <= floorY + h.stepHeight) continue;
                if (CoverMath.Inside(x, z, s.Box, radius)) return true;
            }
            return false;
        }

        /// <summary>True when the capsule path a→b is clear of sources that block standing (inflated by the capsule radius).</summary>
        public bool PathClear(double ax, double az, double bx, double bz, double floorY)
        {
            segScratch ??= new List<CoverSource>();
            var h = Config.heights;
            double mx = (ax + bx) / 2, mz = (az + bz) / 2, r = CoverMath.Len(bx - ax, bz - az) / 2 + h.capsuleRadius;
            SourcesNear(mx, mz, r, segScratch, false);
            foreach (var s in segScratch)
            {
                if (s.Use == CoverUse.None || s.Y0 >= floorY + h.capsuleHeight || s.Y1 <= floorY + h.stepHeight) continue;
                if (CoverMath.ClipSegment(ax, az, bx, bz, s.Box.Inflated(h.capsuleRadius), out _, out _)) return false;
            }
            return true;
        }
    }
}
