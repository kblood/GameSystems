using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// Whether walkers may step onto a crossing now (life.js canCross): at a signal, only on the walk interval (asking for one when
    /// refused); otherwise, or when <paramref name="jaywalk"/>, only with no car in the junction.
    /// </summary>
    public interface ICrossingGate
    {
        bool CanCross(string crossing, bool jaywalk);
    }

    /// <summary>
    /// A gate that also knows which way the walker steps out (the crossing's direction, To - From): a junction whose crossings walk
    /// beside the parallel car green asks only the head of that crossing. The crowd asks this overload when the gate has it.
    /// </summary>
    public interface ICrossingGateDirected : ICrossingGate
    {
        bool CanCross(string crossing, double dirX, double dirZ, bool jaywalk);
    }

    /// <summary>The crowd part of a tier (combat/quality.js COMBAT_QUALITY): people, simulation near radius, draw radius, update rate.</summary>
    public sealed class CrowdQuality
    {
        public double People, Near, Far, Hz;
        public string Name;

        public CrowdQuality(string name, double people, double near, double far, double hz)
        {
            Name = name; People = people; Near = near; Far = far; Hz = hz;
        }

        /// <summary>The browser build's tiers (COMBAT_QUALITY people / near / far / hz).</summary>
        public static CrowdQuality BrowserHigh => new CrowdQuality("HIGH", 56, 24, 130, 24);
        public static CrowdQuality BrowserMedium => new CrowdQuality("MEDIUM", 36, 18, 106, 16);
        public static CrowdQuality BrowserLow => new CrowdQuality("LOW", 18, 13, 72, 12);
        public static CrowdQuality BrowserMinimal => new CrowdQuality("MINIMAL", 8, 9, 48, 8);
    }

    /// <summary>A plaza fixture: a bench seat or a talk spot (pedestrians.js plazaSpots).</summary>
    public struct PlazaSpot
    {
        public double X, Z, Yaw;
        public string Mode;
        public PlazaSpot(double x, double z, string mode, double yaw) { X = x; Z = z; Mode = mode; Yaw = yaw; }
    }

    public sealed class CrowdOptions
    {
        /// <summary>city.seed: the slot generators (seed + 19 i), the shared one (seed + 153) and the looks.</summary>
        public double Seed = 1;
        /// <summary>Ambient (civilian) slots. The browser has 60; four reserved slots sit at indices 8..11.</summary>
        public int Ambient = 60;
        /// <summary>The player's spawn (the slots' initial position is the nearest walk point).</summary>
        public double OriginX, OriginZ;
        public List<PlazaSpot> PlazaSpots = new List<PlazaSpot>();
        public DistrictMap Districts;
        public ICrossingGate Crossings;
        public IObstacleQuery Obstacles;
        /// <summary>visibleAt(position): in view of the camera. Null: everything is in view.</summary>
        public Func<double, double, double, bool> VisibleAt;
        /// <summary>
        /// What the player sees now (C#-only; null: the browser's rules). With it a change of density (the hour, the weather, a
        /// district) never shows: a new person appears only where this is false, a person in view is neither expired nor hidden to
        /// come down to the cap (they go once out of view, tried twice a second), and one the cap hid does not appear while in
        /// view. A tier change still trims at once.
        /// </summary>
        public Func<double, double, double, bool> InView;
        /// <summary>city.isLoaded(position). Null: everything is loaded.</summary>
        public Func<double, double, double, bool> Eligible;
        /// <summary>
        /// Extra spawn test (not in the browser, which may spawn a walker inside a prop): a new person only appears where this
        /// holds, e.g. outside every solid. Read once, at construction. Null: anywhere eligible.
        /// </summary>
        public Func<double, double, double, bool> SpawnClear;
        /// <summary>Spawns per population tick (2 Hz). The browser makes one; a crowd of hundreds needs more to keep up with a moving player.</summary>
        public int RefillPerTick = 1;
        /// <summary>Seed the whole tier on a tier change while active (the browser seeds only at start or while paused).</summary>
        public bool SeedOnTierChange;
        /// <summary>
        /// A teleport (a respawn, a fast travel): when the observer moves more than this many metres between two ticks, the
        /// people left outside far are gone and the tier is seeded around the new spot as at start, instead of refilling from the
        /// far ring a few spawns a tick (a Unity crowd of 1860 would take 40 s). 0: never (the browser).
        /// </summary>
        public double ReseedJump;
        /// <summary>
        /// Spread each new person's first step over their update period (by slot), so the people on the 5 and 10 Hz bands do not
        /// all step on the same tick. The browser steps them together, which costs nothing at 60 people but makes every fifth tick
        /// of a crowd of thousands several times dearer than the rest.
        /// </summary>
        public bool StaggerMoves;
        /// <summary>
        /// Glide every walker at its own speed on a host whose frames are long next to the update period (C#-only; off: the
        /// browser's timing). The browser moves a person at the first update at least 1 / hz - 2 ms after their last move and
        /// glides the drawn root there in at most 1 / hz. At 50 fps and 24 Hz the updates come 38 or 57 ms apart, so a near
        /// person skipped every update that came early and moved 57, 75 or 94 ms apart; each glide ran at up to twice their
        /// speed and then stood still until the next move. With this on, a person moves at every update they are due within
        /// half an update period of, and each glide takes as long as the longest gap the host's frame time allows before the
        /// next move: the drawn root moves at the person's own speed, about that long behind them.
        /// </summary>
        public bool SmoothGlide;
        /// <summary>Ambient conversations started at once (0: none; the browser's social layer: 1 / 1 / 2 / 3 by tier).</summary>
        public int Conversations;
        /// <summary>Walkers with bodies (<see cref="BodyOptions"/>); null: points, as in the browser.</summary>
        public BodyOptions Bodies;
    }

    /// <summary>Counters for telemetry and the acceptance checks (pedestrians.js debug stats, population stats).</summary>
    public sealed class CrowdStats
    {
        public int Records, Statistical, Recycled, Crossings, StallEvents, DestinationsReached, Jaywalks, Expired, Seeded, Conversations, Reseeds;
        /// <summary>Short lines passed by walkers held up on their way onto them (<see cref="BodyOptions.PassShort"/>).</summary>
        public int ShortPasses;
        /// <summary>With bodies: walkers that gave up on a way blocked for good (a jam on a narrow path) and turned back.</summary>
        public int TurnBacks;
        /// <summary>With bodies: steps aside out of the player's way (<see cref="Bodies.YieldToPlayer"/>), and walker pairs found
        /// closer than two capsule radii after a tick and parted (<see cref="Bodies.Untangle"/>; 0 when every step was legal).</summary>
        public long PlayerYields, Untangled;
        public double HiddenDistance;
        public long Moves, Ticks;
    }

    /// <summary>
    /// The civilian crowd: pedestrians.js (seedTier, trimTier, chooseLOD, nextLink, move, the update loop and prepare) with the
    /// population system's refill (population/index.js) on the two-job slice of the simulation scheduler (scheduler/index.js) they
    /// run on. Fights, police, scripts, reactions, rides and bodies stay in the game; this is the walk.
    /// <para>Drive it with <see cref="Tick"/> once per frame (prepare, then the scheduler). JS frame, seconds.</para>
    /// </summary>
    public sealed class CrowdSim
    {
        public const int AmbientCasts = 8;
        public const int ReservedSlots = 4;
        public const double StallSeconds = 3;

        public readonly WalkGraph Graph;
        public readonly CrowdOptions Options;
        public readonly List<CrowdActor> Actors = new List<CrowdActor>();
        public readonly List<CrowdActor> Ambient = new List<CrowdActor>();
        /// <summary>The LOD pass's visible people, nearest first.</summary>
        public readonly List<CrowdActor> Visible = new List<CrowdActor>();
        /// <summary>The LOD pass's simulated people (steer.agents), nearest first.</summary>
        public readonly List<CrowdActor> Simulated = new List<CrowdActor>();
        public readonly CrowdStats Stats = new CrowdStats();
        public readonly NeighbourGrid Neighbours = new NeighbourGrid();
        /// <summary>The body rules (<see cref="CrowdOptions.Bodies"/>), or null.</summary>
        public readonly Bodies Body;

        public event Action<CrowdActor> Recycled;
        public event Action<CrowdActor> Expired;
        public event Action<CrowdActor, string> Jaywalked;

        private readonly Func<double> random;
        private readonly CrowdRng shared;
        private readonly List<(WalkLink edge, double offset, double speed)> records = new List<(WalkLink, double, double)>();
        private CrowdQuality quality, seededQuality;
        private double density = 1, rain;
        private bool hasContext, contextActive, contextRefresh;
        private double contextNow, ox, oy, oz;
        private double prevX = double.PositiveInfinity, prevY = double.PositiveInfinity, prevZ = double.PositiveInfinity;
        /// <summary>The host's frame time (s, smoothed over Tick calls) and the last Tick's time: <see cref="CrowdOptions.SmoothGlide"/>.</summary>
        private double frameDt, lastTick = double.NaN;
        private bool needsTrim, moving;
        private double nextJaywalk = 45;
        private readonly Job populationJob = new Job(), pedestrianJob = new Job();
        private readonly List<CrowdActor> live = new List<CrowdActor>();
        private LodKey[] sorted = new LodKey[64];
        private double[] ambientDistance = new double[0];

        /// <summary>A live person by distance; the order (slot index) breaks ties as the JS's stable sort of the slots does.</summary>
        private struct LodKey : IComparable<LodKey>
        {
            public double Distance;
            public int Order;
            public CrowdActor Actor;
            public int CompareTo(LodKey other) => Distance < other.Distance ? -1 : Distance > other.Distance ? 1 : Order.CompareTo(other.Order);
        }
        private readonly ConversationDirector conversations;
        private readonly Func<double, double, double, bool> spawnEligible;
        private readonly SpawnField spawnField = new SpawnField();

        private sealed class Job { public double Next = double.NegativeInfinity; public double? Last; public double Hz; }

        public CrowdSim(WalkGraph graph, CrowdOptions options)
        {
            Graph = graph;
            Options = options ?? new CrowdOptions();
            if (Options.Ambient < AmbientCasts) throw new ArgumentOutOfRangeException(nameof(options), "at least 8 ambient slots");
            shared = CrowdRng.Create(Options.Seed + 153);
            random = shared.Next;
            foreach (var (edge, i) in Indexed(graph.Walks))
                if (i % 3 == 0) records.Add((edge, random() * edge.Length, 0.8 + random() * 0.6));
            Stats.Records = records.Count;
            WalkHit initial = graph.Nearest(Options.OriginX, Options.OriginZ);
            int total = Options.Ambient + ReservedSlots;
            for (int i = 0; i < total; i++)
            {
                bool reserved = i >= AmbientCasts && i < AmbientCasts + ReservedSlots;
                int castIndex = reserved ? i : i % AmbientCasts;
                var actor = new CrowdActor($"pedestrian-{i + 1}", i, castIndex, reserved, CrowdRng.Create(JsMath.ToUint32(Options.Seed + i * 19)))
                {
                    X = initial.X, Y = initial.Y, Z = initial.Z, Edge = initial.Edge,
                };
                actor.Look = Looks.LookFor(actor.Id, 0, Looks.PedestrianCast[castIndex], Options.Seed);
                Actors.Add(actor);
                if (!reserved) Ambient.Add(actor);
            }
            var eligible = Options.Eligible;
            var clear = Options.SpawnClear;
            spawnEligible = clear == null ? eligible : eligible == null ? clear : (x, y, z) => eligible(x, y, z) && clear(x, y, z);
            conversations = new ConversationDirector(this, CrowdRng.Create(JsMath.ToUint32(Options.Seed) ^ 0x50c1a1u));
            if (Options.Bodies != null) Body = new Bodies(this, Options.Bodies);
        }

        /// <summary>
        /// Where the player stands and how it moves (with bodies: walkers steer round it, never step into it, and are shouldered
        /// aside by it). Without bodies the browser's walkers ignore the player and this does nothing.
        /// </summary>
        public void SetPlayer(bool active, double x, double z, double vx = 0, double vz = 0)
        {
            if (Body == null) return;
            Body.PlayerActive = active; Body.PlayerX = x; Body.PlayerZ = z; Body.PlayerVX = vx; Body.PlayerVZ = vz;
        }

        private static IEnumerable<(T, int)> Indexed<T>(List<T> list) { for (int i = 0; i < list.Count; i++) yield return (list[i], i); }

        public CrowdQuality Quality => quality;
        public double Density => density;
        public double Now => contextNow;
        public double ObserverX => ox;
        public double ObserverZ => oz;
        /// <summary>Math.round(quality.people * density).</summary>
        public int PeopleCap => quality == null ? 0 : (int)JsMath.Round(quality.People * density);
        public int Live { get { int n = 0; foreach (var a in Ambient) if (!a.Expired) n++; return n; } }

        /// <summary>setQuality: the next prepare trims and (at start, paused, or with <see cref="CrowdOptions.SeedOnTierChange"/>) seeds.</summary>
        public void SetQuality(CrowdQuality next)
        {
            quality = next;
            if (hasContext) contextRefresh = true;
            pedestrianJob.Next = double.NegativeInfinity;
        }

        /// <summary>One frame: prepare(now, observer, active, density, rain), then the scheduler's tick of the population and pedestrian jobs.</summary>
        public void Tick(double now, double x, double y, double z, bool active, double nextDensity = 1, double wetness = 0)
        {
            Prepare(now, x, y, z, active, nextDensity, wetness);
            Stats.Ticks++;
            double gap = now - lastTick;
            if (gap > 0 && gap < 0.25) frameDt = frameDt > 0 ? frameDt + (gap - frameDt) * 0.1 : gap;
            lastTick = now;
            populationJob.Hz = active ? 2 : 0;
            double dx = x - prevX, dy = y - prevY, dz = z - prevZ;
            pedestrianJob.Hz = hasContext && (contextActive || dx * dx + dy * dy + dz * dz > 0.16 || contextRefresh) ? quality.Hz : 0;
            Job first = null, second = null;
            foreach (var job in new[] { populationJob, pedestrianJob })
            {
                if (!(job.Hz > 0)) { job.Last = null; job.Next = double.NegativeInfinity; continue; }
                if (now + 1e-8 >= job.Next)
                {
                    // due.sort((a, b) => a.job.next - b.job.next): stable, NaN (both -Infinity) keeps the registration order.
                    if (first == null) first = job;
                    else if (job.Next < first.Next) { second = first; first = job; }
                    else second = job;
                }
            }
            if (first != null) Run(first, now);
            if (second != null) Run(second, now);
        }

        private void Run(Job job, double now)
        {
            double period = 1 / job.Hz;
            double dt = job.Last == null ? 0 : JsMath.Min(0.25, JsMath.Max(0, now - job.Last.Value));
            job.Last = now;
            job.Next = JsMath.Max(now, job.Next + period);
            if (job.Next <= now + 1e-8) job.Next = now + period;
            if (job == populationJob) UpdatePopulation(dt, now);
            else UpdatePedestrians(dt, now);
        }

        private void Prepare(double now, double x, double y, double z, bool active, double nextDensity, double wetness)
        {
            rain = wetness;
            if (Options.Districts != null) nextDensity *= Options.Districts.DensityAt(x, z);
            bool changed = (int)JsMath.Round(quality.People * nextDensity) != PeopleCap;
            bool jumped = hasContext && seededQuality != null && Options.ReseedJump > 0 && WalkGraph.Flat(x, z, ox, oz) > Options.ReseedJump;
            density = nextDensity;
            contextRefresh = contextRefresh || !hasContext || contextActive != active;
            hasContext = true;
            contextNow = now; ox = x; oy = y; oz = z; contextActive = active;
            if (jumped) LeaveBehind(now);
            if (Options.InView == null || seededQuality != quality || jumped)
            {
                if (changed || needsTrim || seededQuality != quality) TrimTier(now, false);
            }
            else if (changed || needsTrim)
            {
                needsTrim = true;
                if (now >= trimAt) { trimAt = now + TrimEvery; TrimTier(now, true); }
            }
            if (seededQuality != quality || jumped)
            {
                if (seededQuality == null || !active || Options.SeedOnTierChange || jumped) SeedTier(now);
                seededQuality = quality;
            }
        }

        /// <summary>
        /// After a teleport (<see cref="CrowdOptions.ReseedJump"/>): everyone left outside far is gone, so the seeding that follows
        /// has their slots, and the people step and are ranked on this tick. Kept: the dead and whoever a story holds (protected,
        /// fleeing, fighting, reporting). A walker on a crossing goes too: the population job keeps one till the far kerb so that
        /// nobody vanishes from a zebra in view, but out there nobody sees it.
        /// </summary>
        private void LeaveBehind(double now)
        {
            foreach (var actor in Ambient)
            {
                if (actor.Expired || actor.Dead || actor.Protected || actor.ReportUntil > now || actor.FleeUntil > now || actor.FightUntil > now) continue;
                if (WalkGraph.Flat(actor.X, actor.Z, ox, oz) >= quality.Far + 0.75) Expire(actor);
            }
            Stats.Reseeds++;
            pedestrianJob.Next = double.NegativeInfinity;
        }

        // ---- slots ---------------------------------------------------------------------------------------------------------------------

        private void Plan(CrowdActor actor)
        {
            Population.Itinerary(actor.Goal, actor.Edge.From, actor.Rng.Next, hasContext, ox, oz, quality.Far - 3, actor.Route);
            actor.Destination = actor.Route.Count > 0 ? actor.Route[actor.Route.Count - 1].To : actor.Goal;
        }

        /// <summary>recycle(actor, position, edge, entry): a new person in the slot, standing at the position on the edge.</summary>
        public void Recycle(CrowdActor actor, double x, double y, double z, WalkLink edge, bool hasEntry = false, double ex = 0, double ey = 0, double ez = 0)
        {
            EndConversation(actor);
            Neighbours.Remove(actor);
            actor.X = x; actor.Y = y; actor.Z = z;
            actor.Dead = false;
            double yaw = Math.Atan2(edge.To.X - edge.From.X, edge.To.Z - edge.From.Z);
            actor.VelX = 0; actor.VelZ = 0; actor.IntentMoving = false; actor.IntentSpeed = 0; actor.Face = yaw;
            actor.Edge = edge; actor.Goal = edge.To;
            actor.HasEntry = hasEntry; actor.EntryX = ex; actor.EntryY = ey; actor.EntryZ = ez; actor.EntrySince = double.MaxValue;
            actor.Yaw = yaw; actor.Expired = false;
            actor.FleeUntil = 0; actor.Pace = 1.08 + 0.13 * (actor.Index % 3);
            actor.HasSocial = false; actor.Hurry = 1; actor.HurryUntil = 0; actor.HasLook = false; actor.LookUntil = 0; actor.Talk = 0; actor.TalkUntil = 0;
            actor.Activity = "idle"; actor.ActivityUntil = 0; actor.CrossingWait = null; actor.NextMove = 0; actor.LastMove = null; actor.IdleUntil = 0;
            actor.Mode = "wander"; actor.Protected = false; actor.Crossing = null; actor.Fixture = null; actor.ReportUntil = 0; actor.FightUntil = 0;
            actor.HasPanicSource = false; actor.Escape.Clear(); actor.HasSample = false;
            actor.TravelAttempted = false; actor.GroundSpeed = 0; actor.DistanceTravelled = 0; actor.LackProgress = 0;
            actor.HasSpot = false; actor.SpotKind = 0; actor.BodyBlocked = 0; actor.OverCap = false;
            actor.SteerX = 0; actor.SteerZ = 0; actor.PassSide = 0; actor.PassUntil = 0;
            if (Body?.Options.GroundAt != null) actor.Y = y = Body.Options.GroundAt(x, y, z);
            actor.Generation++;
            actor.Look = Looks.LookFor(actor.Id, actor.Generation, Looks.PedestrianCast[actor.CastIndex], Options.Seed);
            Plan(actor);
            actor.RootX = x; actor.RootY = y; actor.RootZ = z;
            Recycled?.Invoke(actor);
        }

        /// <summary>expire(actor): the slot is free; the person is gone.</summary>
        public void Expire(CrowdActor actor)
        {
            EndConversation(actor);
            actor.Expired = true;
            actor.Visible = false;
            actor.Protected = false;
            actor.Crossing = null;
            Neighbours.Remove(actor);
            Stats.Expired++;
            Expired?.Invoke(actor);
        }

        /// <summary>With <see cref="CrowdOptions.InView"/>, how long (s) between two tries to bring the crowd down to its cap.</summary>
        private const double TrimEvery = 0.5;
        private double trimAt = double.NegativeInfinity;

        private void TrimTier(double now, bool spareSeen)
        {
            live.Clear();
            foreach (var actor in Ambient) if (!actor.Expired) live.Add(actor);
            JsMath.StableSort(live, (a, b) => JsMath.SortSign(WalkGraph.Flat(b.X, b.Z, ox, oz) - WalkGraph.Flat(a.X, a.Z, ox, oz)));
            int excess = live.Count - PeopleCap;
            foreach (var actor in live)
            {
                if (excess <= 0) break;
                if (!actor.Dead && !Population.PinnedPerson(actor, now) && !(spareSeen && actor.Visible && Options.InView(actor.X, actor.Y, actor.Z)))
                {
                    Expire(actor);
                    excess--;
                }
            }
            needsTrim = excess > 0;
        }

        private void SeedTier(double now)
        {
            var occupied = new List<CrowdActor>();
            foreach (var actor in Actors) if (!actor.Expired) occupied.Add(actor);
            int civilians = 0;
            foreach (var actor in occupied) if (!actor.Reserved) civilians++;
            int remaining = PeopleCap - civilians;
            CrowdActor leader = null;
            if (remaining > 0) spawnField.Build(occupied, ox, oz, quality.Far - 2);
            foreach (var slot in Ambient)
            {
                if (remaining <= 0) break;
                if (!slot.Expired) continue;
                int activityIndex = slot.Index == AmbientCasts - 1 ? 0 : slot.Index - AmbientCasts - ReservedSlots + 1;
                bool hasSpot = quality.People >= 24 && activityIndex >= 0 && activityIndex < Options.PlazaSpots.Count;
                if (hasSpot)
                {
                    var spot = Options.PlazaSpots[activityIndex];
                    if (WalkGraph.Flat(spot.X, spot.Z, ox, oz) < quality.Near + 4)
                    {
                        WalkHit hit = Graph.Nearest(spot.X, spot.Z);
                        Recycle(slot, spot.X, Graph.Curb, spot.Z, hit.Edge, true, hit.X, hit.Y, hit.Z);
                        slot.Activity = spot.Mode; slot.Mode = spot.Mode; slot.ActivityUntil = now + 18; slot.Yaw = spot.Yaw;
                        occupied.Add(slot);
                        spawnField.Add(slot);
                        remaining--;
                        Stats.Seeded++;
                        continue;
                    }
                }
                if (leader != null && slot.Index % 5 == 4 && quality.People >= 12)
                {
                    WalkLink edge = leader.Edge;
                    double t = 0.85 / edge.Length;
                    double px = leader.X - (edge.To.X - edge.From.X) * t, py = leader.Y, pz = leader.Z - (edge.To.Z - edge.From.Z) * t;
                    // occupied.every(actor => actor === leader || flatDistance(actor.agent.position, point) > 1.4)
                    bool clear = !spawnField.AnyWithin(px, pz, 1.4, leader);
                    if (WalkGraph.Flat(leader.X, leader.Z, edge.From.X, edge.From.Z) > 1.75 && WalkGraph.Flat(px, pz, ox, oz) < quality.Far - 2 && clear &&
                        (Options.SpawnClear == null || Options.SpawnClear(px, py, pz)))
                    {
                        WalkNode goal = leader.Goal;
                        Recycle(slot, px, py, pz, edge);
                        slot.Goal = goal;
                        slot.Route.Clear(); slot.Route.AddRange(leader.Route);
                        slot.Destination = leader.Destination;
                        slot.Pace = leader.Pace;
                        occupied.Add(slot);
                        spawnField.Add(slot);
                        remaining--;
                        Stats.Seeded++;
                        continue;
                    }
                }
                SpawnPick? spawn = spawnField.Select(Graph.Walks, 4.5, quality.Near * 0.58, null, spawnEligible, random);
                if (spawn == null) break;
                WalkLink chosen = slot.Index % 2 != 0 ? spawn.Value.Edge.Twin : spawn.Value.Edge;
                Recycle(slot, spawn.Value.X, spawn.Value.Y, spawn.Value.Z, chosen);
                occupied.Add(slot);
                spawnField.Add(slot);
                leader = slot;
                if (quality.People >= 12 && slot.Index % 7 == 5 && !slot.HasEntry)
                {
                    slot.Activity = "phone";
                    slot.ActivityUntil = now + 5 + slot.Rng.Next() * 4;
                }
                remaining--;
                Stats.Seeded++;
            }
        }

        // ---- the population system (2 Hz) ---------------------------------------------------------------------------------------------

        private void UpdatePopulation(double dt, double now)
        {
            int statistical = 0;
            for (int i = 0; i < records.Count; i++)
            {
                var (edge, offset, speed) = records[i];
                offset = (offset + speed * dt) % edge.Length;
                records[i] = (edge, offset, speed);
                double t = offset / edge.Length;
                double px = edge.From.X + (edge.To.X - edge.From.X) * t, pz = edge.From.Z + (edge.To.Z - edge.From.Z) * t;
                if (WalkGraph.Flat(px, pz, ox, oz) > quality.Far + 8) statistical++;
            }
            Stats.Statistical = statistical;
            // The JS's one spawn: live = actors.filter(!expired); stop when as many as people stand inside far; the slot is the first
            // recyclable one of live (when live is full) or of all actors; selectPersonSpawn(graph.walks, live, observer, ...). More
            // spawns a tick (RefillPerTick) repeat it; positions only change by those recycles, so the counts, distances and the
            // spawn field are kept up to date instead of rebuilt.
            int people = PeopleCap, liveCount = 0, inside = 0;
            if (ambientDistance.Length < Ambient.Count) ambientDistance = new double[Ambient.Count];
            for (int i = 0; i < Ambient.Count; i++)
            {
                var actor = Ambient[i];
                if (actor.Expired) continue;
                liveCount++;
                double d = ambientDistance[i] = WalkGraph.Flat(actor.X, actor.Z, ox, oz);
                if (d < quality.Far) inside++;
            }
            bool built = false;
            for (int spawnIndex = 0; spawnIndex < Math.Max(1, Options.RefillPerTick); spawnIndex++)
            {
                if (inside >= people) return;
                bool fromLive = liveCount >= people;
                int slotIndex = -1;
                for (int i = 0; i < Ambient.Count; i++)
                {
                    var actor = Ambient[i];
                    if (fromLive && actor.Expired) continue;
                    // recyclablePerson(actor, observer, far, now)
                    if (!Population.PinnedPerson(actor, now) && (actor.Expired || !actor.Dead && ambientDistance[i] >= quality.Far + 0.75)) { slotIndex = i; break; }
                }
                if (slotIndex < 0) return;
                if (!built)
                {
                    live.Clear();
                    foreach (var actor in Ambient) if (!actor.Expired) live.Add(actor);
                    spawnField.Build(live, ox, oz, quality.Far - 1);
                    built = true;
                }
                SpawnPick? spawn = spawnField.Select(Graph.Walks, JsMath.Max(10, quality.Far * 0.45), quality.Far * 0.65, Options.InView ?? Options.VisibleAt, spawnEligible, random);
                if (spawn == null) return;
                var slot = Ambient[slotIndex];
                if (slot.Expired) liveCount++;
                Recycle(slot, spawn.Value.X, spawn.Value.Y, spawn.Value.Z, spawn.Value.Edge);
                spawnField.Add(slot);
                // A recyclable person stood outside far (or was gone), so the new one only adds.
                if ((ambientDistance[slotIndex] = WalkGraph.Flat(slot.X, slot.Z, ox, oz)) < quality.Far) inside++;
                Stats.Recycled++;
            }
        }

        // ---- the pedestrian system (quality.hz, per-person bands) ---------------------------------------------------------------------

        private void ChooseLOD(double now)
        {
            if (sorted.Length < Actors.Count) sorted = new LodKey[Actors.Count];
            int count = 0;
            for (int i = 0; i < Actors.Count; i++)
            {
                var actor = Actors[i];
                if (!actor.Expired) sorted[count++] = new LodKey { Distance = WalkGraph.Flat(actor.X, actor.Z, ox, oz), Order = i, Actor = actor };
            }
            Array.Sort(sorted, 0, count);
            Visible.Clear();
            Simulated.Clear();
            int civilians = 0, cap = PeopleCap, rank = 0;
            for (int k = 0; k < count; k++)
            {
                var actor = sorted[k].Actor;
                double distance = sorted[k].Distance;
                bool loaded = Options.Eligible == null || Options.Eligible(actor.X, actor.Y, actor.Z);
                if (!loaded && !Population.PinnedPerson(actor, now) && !actor.Reserved) { Expire(actor); continue; }
                bool inside = loaded && distance < quality.Far, shown = civilians < cap;
                if (inside && !actor.Protected && Options.InView != null && actor.Visible != shown && (actor.Visible || actor.OverCap)
                    && Options.InView(actor.X, actor.Y, actor.Z)) shown = actor.Visible;
                actor.Visible = inside && (actor.Protected || shown);
                actor.OverCap = inside && !actor.Visible;
                if (actor.Visible && !actor.Protected) civilians++;
                actor.Distance = distance;
                actor.DistanceRank = rank++;
                actor.HiddenSimulated = !actor.Visible || Options.VisibleAt != null && !Options.VisibleAt(actor.X, actor.Y, actor.Z);
                if (loaded && !actor.Dead) Simulated.Add(actor);
                if (actor.Visible) Visible.Add(actor);
            }
            Neighbours.Reset(Simulated);
        }

        private void UpdatePedestrians(double dt, double now)
        {
            prevX = ox; prevY = oy; prevZ = oz;
            ChooseLOD(now);
            contextRefresh = false;
            moving = contextActive && Simulated.Count > 0;
            foreach (var actor in Simulated)
            {
                double distance = WalkGraph.Flat(actor.X, actor.Z, ox, oz);
                double hz = actor.HiddenSimulated ? 5 : distance <= quality.Near ? quality.Hz : distance <= quality.Far ? JsMath.Min(quality.Hz, 10) : 5;
                if (actor.NextMove > now + 1e-8) continue;
                double elapsed = dt != 0 && !double.IsNaN(dt) ? JsMath.Min(0.35, now - (actor.LastMove ?? now - dt)) : 0;
                bool first = actor.LastMove == null;
                actor.LastMove = now;
                actor.NextMove = now + 1 / hz - (Options.SmoothGlide ? 0.5 / quality.Hz : 0.002);
                if (first && Options.StaggerMoves) actor.NextMove = now + 1 / hz * (actor.Index * 0.6180339887498949 % 1) - 0.002;
                double bx = actor.X, bz = actor.Z;
                actor.Present(now);
                bool attempted = elapsed > 0 && moving && (Body != null ? MoveBody(actor, elapsed, now) : Move(actor, elapsed, now));
                if (attempted) Neighbours.Moved(actor);
                if (Body != null && moving)
                {
                    if (Body.YieldToPlayer(actor, elapsed)) Stats.PlayerYields++;
                    Body.Shove(actor);
                }
                actor.TravelAttempted = attempted;
                Stats.Moves++;
                SidewalkMotion.PedestrianMotion(bx, bz, actor.X, actor.Z, elapsed, actor.Yaw, out double speed, out bool motionMoving, out double yaw);
                // With bodies a shove, a nudge or a shuffle into place does not turn the walker round.
                if (Body != null && speed < Body.Options.TurnSpeed) yaw = actor.Yaw;
                actor.Yaw = yaw;
                actor.GroundSpeed = speed;
                actor.DistanceTravelled += elapsed * speed;
                bool civilian = !actor.Reserved && actor.Fixture == null;
                if (civilian && actor.HiddenSimulated) Stats.HiddenDistance += elapsed * speed;
                actor.IntentSpeed = speed; actor.IntentMoving = motionMoving; actor.Face = yaw;
                if (attempted && speed < 0.08)
                {
                    if (civilian && actor.LackProgress < StallSeconds && actor.LackProgress + elapsed >= StallSeconds) Stats.StallEvents++;
                    actor.LackProgress += elapsed;
                }
                else actor.LackProgress = 0;
                if (moving && elapsed != 0)
                {
                    actor.HasSample = true;
                    actor.SampleX = actor.RootX; actor.SampleY = actor.RootY; actor.SampleZ = actor.RootZ;
                    actor.SampleStart = now;
                    // Smooth: as long as the longest wait for the next move (a person due every update waits an update period
                    // and up to a frame; a slower one its own period and up to half an update more), so one glide hands over to
                    // the next at the same speed (each starts where the last had got to).
                    actor.SampleDuration = Options.SmoothGlide
                        ? (hz >= quality.Hz ? 1 / quality.Hz : 1 / hz + 0.5 / quality.Hz) + frameDt
                        : JsMath.Min(elapsed, 1 / hz);
                }
                else
                {
                    actor.HasSample = false;
                    actor.RootX = actor.X; actor.RootY = actor.Y; actor.RootZ = actor.Z;
                }
            }
            if (Body != null && moving) Stats.Untangled += Body.Untangle(Simulated, quality.Near);
            if (Options.Conversations > 0) conversations.Step(now);
        }

        private WalkLink NextLink(CrowdActor actor, bool panic, double now)
        {
            WalkNode corner = actor.Goal;
            if (panic)
            {
                if (actor.Escape.Count > 0 && actor.Escape[0].From == corner) return actor.Escape[0];
                WalkLink best = null;
                foreach (var link in corner.Links)
                {
                    if (link.IsCrossing) continue;
                    if (best == null || WalkGraph.Flat(link.To.X, link.To.Z, actor.PanicX, actor.PanicZ) > WalkGraph.Flat(best.To.X, best.To.Z, actor.PanicX, actor.PanicZ)) best = link;
                }
                return best;
            }
            if (actor.Route.Count > 0 && actor.Route[0].From == corner) return actor.Route[0];
            if (actor.Destination == corner)
            {
                if (actor.IdleUntil == 0 || double.IsNaN(actor.IdleUntil))
                {
                    bool civilian = !actor.Reserved && actor.Fixture == null;
                    if (civilian) Stats.DestinationsReached++;
                    double roll = civilian ? actor.Rng.Next() : 1;
                    actor.Activity = quality.People >= 24 && roll < 0.08 ? "hail" : roll < 0.38 ? "phone" : "idle";
                    actor.IdleUntil = now + (actor.Activity == "hail" ? 3 : actor.Activity == "phone" ? 4 + actor.Rng.Next() * 5 : 0.6);
                }
                if (actor.IdleUntil > now) return null;
            }
            actor.IdleUntil = 0;
            actor.Activity = "idle";
            Plan(actor);
            return actor.Route.Count > 0 ? actor.Route[0] : null;
        }

        private bool Blocked(double ax, double ay, double az, double bx, double by, double bz) =>
            Options.Obstacles != null && Options.Obstacles.Blocked(ax, ay, az, bx, by, bz);

        private bool CanCross(WalkLink link, bool jaywalk)
        {
            var gate = Options.Crossings;
            if (gate == null) return true;
            if (gate is ICrossingGateDirected directed) return directed.CanCross(link.Crossing, link.To.X - link.From.X, link.To.Z - link.From.Z, jaywalk);
            return gate.CanCross(link.Crossing, jaywalk);
        }

        /// <summary>move(actor, dt, now): one walking step for a civilian. Returns whether the person tried to travel.</summary>
        private bool Move(CrowdActor actor, double dt, double now)
        {
            if (!actor.Edge.IsCrossing && actor.ReportUntil > now && actor.ReportUntil - now < 0.55)
            {
                actor.Mode = "report";
                return false;
            }
            if (actor.FightUntil > now)
            {
                actor.Mode = "fight";
                return false;
            }
            bool panic = actor.FleeUntil > now;
            if (!panic && actor.ActivityUntil > now && actor.ReportUntil <= now)
            {
                actor.Mode = actor.Activity;
                return false;
            }
            if (actor.HasEntry)
            {
                if (WalkGraph.Flat(actor.X, actor.Z, actor.EntryX, actor.EntryZ) > 0.06)
                {
                    actor.Mode = panic ? "flee" : "wander";
                    Steering.PushToward(actor, Neighbours, actor.EntryX, actor.EntryZ, panic ? 3.35 : 1.2);
                    Steering.StepBody(actor, JsMath.Min(dt, WalkGraph.Flat(actor.X, actor.Z, actor.EntryX, actor.EntryZ) / JsMath.Max(0.01, actor.IntentSpeed)));
                    return true;
                }
                actor.HasEntry = false;
            }
            if (WalkGraph.Flat(actor.X, actor.Z, actor.Goal.X, actor.Goal.Z) < 0.04)
            {
                if (actor.OnCrossing)
                {
                    Stats.Crossings++;
                    actor.Crossing = null;
                }
                WalkLink link = NextLink(actor, panic, now);
                if (link == null)
                {
                    actor.Mode = actor.Activity ?? "idle";
                    return false;
                }
                if (link.IsCrossing && !CanCross(link, false))
                {
                    actor.CrossingWait ??= now;
                    bool jaywalk = quality.People >= 24 && now >= nextJaywalk && now - actor.CrossingWait.Value > 5 &&
                        actor.Fixture == null && !actor.Reserved && !actor.HiddenSimulated && CanCross(link, true);
                    if (!jaywalk)
                    {
                        actor.Mode = "wait-crossing";
                        return false;
                    }
                    nextJaywalk = now + 55;
                    Stats.Jaywalks++;
                    Jaywalked?.Invoke(actor, link.Crossing);
                }
                actor.CrossingWait = null;
                if (actor.Route.Count > 0 && actor.Route[0] == link) actor.Route.RemoveAt(0);
                if (actor.Escape.Count > 0 && actor.Escape[0] == link) actor.Escape.RemoveAt(0);
                actor.Edge = link;
                actor.Crossing = link.Crossing;
                actor.Goal = link.To;
            }
            WalkNode goal = actor.Goal;
            WalkLink edge = actor.Edge;
            bool hiding = panic && actor.FleeUntil - now < 1.4 && !actor.OnCrossing;
            if (hiding)
            {
                actor.Mode = "cower";
                return false;
            }
            actor.Mode = panic ? "flee" : actor.OnCrossing ? "cross" : actor.ReportUntil > now ? "report" : "wander";
            double hurry = actor.HasSocial && actor.HurryUntil > now ? actor.Hurry : 1;
            double speed = panic ? 3.35 : actor.OnCrossing ? 2.2 : actor.Pace * hurry * (1 + 0.18 * rain);
            Steering.PushToward(actor, Neighbours, goal.X, goal.Z, speed);
            double vx = actor.VelX, vz = actor.VelZ;
            SidewalkMotion.ApproachCorner(actor.X, actor.Z, ref vx, ref vz, goal.X, goal.Z, dt, speed);
            SidewalkMotion.KeepWalkProgress(actor.X, actor.Z, ref vx, ref vz, edge, speed);
            SidewalkMotion.StepSidewalk(actor.X, actor.Z, vx, vz, dt, edge, out double nx, out double ny, out double nz);
            if (WalkGraph.Flat(actor.X, actor.Z, nx, nz) > 1e-6)
            {
                double kneeY = actor.Y + 0.65;
                if (!Blocked(actor.X, kneeY, actor.Z, nx, ny + 0.65, nz)) { actor.X = nx; actor.Y = ny; actor.Z = nz; }
                else
                {
                    // SMOKE-FIX (pedestrians.js): avoidance pushed the walker off its line into a solid beside it; step back toward
                    // the line at walking pace. A solid on the line itself still stops the walker (and counts as a stall).
                    double ux = (edge.To.X - edge.From.X) / edge.Length, uz = (edge.To.Z - edge.From.Z) / edge.Length;
                    double lateral = (actor.Z - edge.From.Z) * ux - (actor.X - edge.From.X) * uz;
                    double shift = JsMath.Sign(lateral) * JsMath.Min(Math.Abs(lateral), speed * dt);
                    double backX = actor.X + uz * shift, backY = actor.Y, backZ = actor.Z - ux * shift;
                    if (Math.Abs(shift) > 1e-6 && !Blocked(actor.X, kneeY, actor.Z, backX, backY + 0.65, backZ)) { actor.X = backX; actor.Y = backY; actor.Z = backZ; }
                }
            }
            return true;
        }

        /// <summary>
        /// <see cref="Move"/> with bodies (<see cref="BodyOptions"/>): the same walk, but every step made legal, arrival within
        /// <see cref="BodyOptions.Reach"/> of a corner, waiting for a crossing in a spot beside its mouth (taken on the approach),
        /// a long stand at a destination aside from the line, a queue when every spot is taken, and a crossing walked at
        /// <see cref="BodyOptions.CrossPace"/> times the walker's pace.
        /// </summary>
        private bool MoveBody(CrowdActor actor, double dt, double now)
        {
            var body = Body;
            var o = body.Options;
            body.Now = now; body.Dt = dt;
            if (!actor.Edge.IsCrossing && actor.ReportUntil > now && actor.ReportUntil - now < 0.55)
            {
                actor.Mode = "report";
                return false;
            }
            if (actor.FightUntil > now)
            {
                actor.Mode = "fight";
                return false;
            }
            bool panic = actor.FleeUntil > now;
            if (panic && actor.HasSpot) Bodies.Leave(actor);
            if (!panic && actor.ActivityUntil > now && actor.ReportUntil <= now)
            {
                actor.Mode = actor.Activity;
                return false;
            }
            bool passing = false;
            if (actor.HasEntry)
            {
                double d = WalkGraph.Flat(actor.X, actor.Z, actor.EntryX, actor.EntryZ);
                // On the way until on the strip (or at the entry, and a nudge onto the strip is free).
                double sx = actor.X, sy = actor.Y, sz = actor.Z;
                bool onStrip = !body.ClampStrip(actor.Edge, ref sx, ref sy, ref sz);
                if (!onStrip && (d > 0.06 || !body.Nudge(actor, sx, sz)) && !(passing = PassShort(actor, panic, now)))
                {
                    actor.Mode = panic ? "flee" : "wander";
                    body.PushToward(actor, actor.EntryX, actor.EntryZ, panic ? 3.35 : JsMath.Max(1.2, actor.Pace));
                    double step = JsMath.Min(dt, d / JsMath.Max(0.01, actor.IntentSpeed));
                    Advance(actor, null, actor.X + actor.VelX * step, actor.Y, actor.Z + actor.VelZ * step, dt, actor.Edge);
                    return true;
                }
                actor.HasEntry = false;
            }
            WalkNode corner = actor.Goal;
            double toCorner = WalkGraph.Flat(actor.X, actor.Z, corner.X, corner.Z);
            WalkLink ahead = actor.Route.Count > 0 && actor.Route[0].From == corner ? actor.Route[0] : null;
            if (!panic && !actor.HasSpot && !actor.OnCrossing && ahead != null && ahead.IsCrossing && toCorner < 2.5 && !CanCross(ahead, false))
            {
                actor.CrossingWait ??= now;
                if (!body.TakeWaitSpot(actor, ahead) && actor.BodyBlocked > 0.5 && toCorner < 1.6)
                    body.Queue(actor, Math.Atan2(ahead.To.X - ahead.From.X, ahead.To.Z - ahead.From.Z));
            }
            // Arrived: at the corner, in a spot, or held up close to it by the people already there.
            if (passing || toCorner < o.Reach || actor.HasSpot || actor.BodyBlocked > 0.25 && toCorner < 1.5 && (!actor.OnCrossing || body.Walkable(actor.X, actor.Y, actor.Z)))
            {
                if (actor.OnCrossing)
                {
                    Stats.Crossings++;
                    actor.Crossing = null;
                }
                WalkLink link = NextLink(actor, panic, now);
                if (link == null)
                {
                    actor.Mode = actor.Activity ?? "idle";
                    if (!actor.HasSpot && actor.IdleUntil - now > 1.5) body.TakeAsideSpot(actor, actor.Goal);
                    return actor.HasSpot && body.GoToSpot(actor, dt, actor.Pace);
                }
                if (link.IsCrossing && !CanCross(link, false))
                {
                    actor.CrossingWait ??= now;
                    bool jaywalk = quality.People >= 24 && now >= nextJaywalk && now - actor.CrossingWait.Value > 5 &&
                        actor.Fixture == null && !actor.Reserved && !actor.HiddenSimulated && CanCross(link, true);
                    if (!jaywalk)
                    {
                        actor.Mode = "wait-crossing";
                        if (!actor.HasSpot && !body.TakeWaitSpot(actor, link))
                            body.Queue(actor, Math.Atan2(link.To.X - link.From.X, link.To.Z - link.From.Z));
                        return body.GoToSpot(actor, dt, actor.Pace);
                    }
                    nextJaywalk = now + 55;
                    Stats.Jaywalks++;
                    Jaywalked?.Invoke(actor, link.Crossing);
                }
                actor.CrossingWait = null;
                Bodies.Leave(actor);
                if (actor.Route.Count > 0 && actor.Route[0] == link) actor.Route.RemoveAt(0);
                if (actor.Escape.Count > 0 && actor.Escape[0] == link) actor.Escape.RemoveAt(0);
                actor.Edge = link;
                actor.Crossing = link.Crossing;
                actor.Goal = link.To;
                {
                    // Off the new line's strip (a spot, a queue behind the corner, held up short of it): walk onto it first; a
                    // hair off it, step onto it.
                    double sx = actor.X, sy = actor.Y, sz = actor.Z;
                    bool off = body.ClampStrip(link, ref sx, ref sy, ref sz);
                    if (off && (WalkGraph.Flat(sx, sz, actor.X, actor.Z) > 0.02 || !body.Nudge(actor, sx, sz)))
                    {
                        // Onto the strip a little ahead of the nearest point of it, keeping that point's offset from the line (so a
                        // queue spreads onto the strip instead of meeting at one point of it).
                        double ux = (link.To.X - link.From.X) / link.Length, uz = (link.To.Z - link.From.Z) / link.Length;
                        double sAlong = (sx - link.From.X) * ux + (sz - link.From.Z) * uz, sLateral = (sz - link.From.Z) * ux - (sx - link.From.X) * uz;
                        double along = JsMath.Clamp(sAlong + 0.6, JsMath.Min(0.3, link.Length * 0.5), link.Length * 0.5);
                        double ex = link.From.X + ux * along - uz * sLateral, ey = link.From.Y, ez = link.From.Z + uz * along + ux * sLateral;
                        body.ClampStrip(link, ref ex, ref ey, ref ez);
                        actor.HasEntry = true; actor.EntrySince = now;
                        actor.EntryX = ex; actor.EntryY = link.From.Y; actor.EntryZ = ez;
                        actor.Mode = panic ? "flee" : "wander";
                        body.PushToward(actor, actor.EntryX, actor.EntryZ, panic ? 3.35 : JsMath.Max(1.2, actor.Pace));
                        Advance(actor, null, actor.X + actor.VelX * dt, actor.Y, actor.Z + actor.VelZ * dt, dt, link);
                        return true;
                    }
                }
            }
            // a walker just over a crossing turns back over it only when the crossing lets it (it was a step-out on red); it is on the crossing then
            if (actor.BodyBlocked > 2.5 && !actor.HasSpot && !actor.OnCrossing && !actor.HasEntry && actor.Fixture == null && (!actor.Edge.IsCrossing || CanCross(actor.Edge.Twin, false)))
            {
                // Held up for good (a jam on a narrow path): turn back and go another way.
                var back = actor.Edge.Twin;
                if (back.IsCrossing) actor.Crossing = back.Crossing;
                actor.Edge = back;
                actor.Goal = back.To;
                actor.Escape.Clear();
                actor.Route.Clear();
                actor.IdleUntil = 0;
                if (!panic) Plan(actor);
                actor.BodyBlocked = 0;
                Stats.TurnBacks++;
            }
            WalkNode goal = actor.Goal;
            WalkLink edge = actor.Edge;
            bool hiding = panic && actor.FleeUntil - now < 1.4 && !actor.OnCrossing;
            if (hiding)
            {
                actor.Mode = "cower";
                return false;
            }
            actor.Mode = panic ? "flee" : actor.OnCrossing ? "cross" : actor.ReportUntil > now ? "report" : "wander";
            double hurry = actor.HasSocial && actor.HurryUntil > now ? actor.Hurry : 1;
            double speed = panic ? 3.35 : actor.Pace * hurry * (actor.OnCrossing ? o.CrossPace : 1 + 0.18 * rain);
            double gx = goal.X, gz = goal.Z;
            if (actor.OnCrossing && o.CrossKeepRight > 0)
            {
                // Keep right across (two files, one each way), back to the line over the last two metres to the kerb.
                double ex = goal.X - edge.From.X, ez = goal.Z - edge.From.Z, len = JsMath.Max(1e-6, edge.Length);
                double keep = o.CrossKeepRight * JsMath.Clamp((toCorner - 0.5) / 2, 0, 1);
                gx += -ez / len * keep; gz += ex / len * keep;
            }
            body.PushToward(actor, gx, gz, speed, edge);
            double vx = actor.VelX, vz = actor.VelZ;
            SidewalkMotion.ApproachCorner(actor.X, actor.Z, ref vx, ref vz, goal.X, goal.Z, dt, speed);
            SidewalkMotion.KeepWalkProgress(actor.X, actor.Z, ref vx, ref vz, edge, speed);
            Advance(actor, edge, actor.X + vx * dt, actor.Y, actor.Z + vz * dt, dt);
            return true;
        }

        /// <summary>Takes the legal part of a step toward (nx, nz) (on <paramref name="strip"/>, or anywhere when null).</summary>
        private void Advance(CrowdActor actor, WalkLink strip, double nx, double ny, double nz, double dt, WalkLink corridor = null)
        {
            double wanted = WalkGraph.Flat(actor.X, actor.Z, nx, nz);
            if (strip != null) Body.ClampStrip(strip, ref nx, ref ny, ref nz);
            if (Body.Constrain(actor, strip, ref nx, ref ny, ref nz, corridor))
            {
                double got = WalkGraph.Flat(actor.X, actor.Z, nx, nz);
                actor.BodyBlocked = wanted > 1e-3 && got < wanted * 0.3 ? actor.BodyBlocked + dt : 0;
                actor.X = nx; actor.Y = ny; actor.Z = nz;
            }
            else if (wanted > 1e-3) actor.BodyBlocked += dt;
            if (actor.BodyBlocked > 0.5) Body.MakeWay(actor);
        }

        /// <summary>
        /// <see cref="BodyOptions.PassShort"/>: a walker held up <see cref="BodyOptions.PassShortAfter"/> s on its way onto a short
        /// line (not a crossing) whose route goes on at once from its far end (along a line, or over a crossing that lets it)
        /// passes it: it is taken as at that end, and makes for the line after it.
        /// </summary>
        private bool PassShort(CrowdActor actor, bool panic, double now)
        {
            var o = Body.Options;
            var edge = actor.Edge;
            if (o.PassShort <= 0 || panic || now - actor.EntrySince < o.PassShortAfter || edge.IsCrossing || edge.Length >= o.PassShort) return false;
            if (actor.Route.Count == 0 || actor.Route[0].From != edge.To || actor.Route[0].IsCrossing && !CanCross(actor.Route[0], false)) return false;
            Stats.ShortPasses++;
            return true;
        }

        // ---- the social layer's nudges (pedestrians.js `social`) -----------------------------------------------------------------------

        /// <summary>social.hold: stand still for <paramref name="seconds"/> (0 lets them walk on), facing a point, in <paramref name="mode"/>.</summary>
        public bool Hold(CrowdActor actor, double seconds, double now, bool face = false, double fx = 0, double fz = 0, string mode = "talk")
        {
            if (actor == null || actor.Dead || actor.Expired || actor.FleeUntil > now || actor.FightUntil > now) return false;
            actor.Activity = mode;
            actor.ActivityUntil = seconds > 0 ? now + seconds : 0;
            if (face) actor.Yaw = actor.Face = Math.Atan2(fx - actor.X, fz - actor.Z);
            pedestrianJob.Next = double.NegativeInfinity;
            return true;
        }

        /// <summary>social.look: turn the head toward a point until <paramref name="until"/>.</summary>
        public void LookAt(CrowdActor actor, double x, double z, double until)
        {
            actor.HasSocial = true;
            actor.HasLook = true; actor.LookX = x; actor.LookZ = z; actor.LookUntil = until;
        }

        /// <summary>social.talk: the talking gesture level until <paramref name="until"/>.</summary>
        public void TalkLevel(CrowdActor actor, double level, double until)
        {
            actor.HasSocial = true;
            actor.Talk = level; actor.TalkUntil = until;
        }

        /// <summary>social.hurry: walk faster by <paramref name="factor"/> until <paramref name="until"/> (and stop any activity).</summary>
        public void HurryUp(CrowdActor actor, double factor, double until)
        {
            actor.HasSocial = true;
            actor.Hurry = factor; actor.HurryUntil = until;
            actor.ActivityUntil = 0;
        }

        /// <summary>
        /// flee(actor, from, now): run along the sidewalks away from a danger for 5.2 s. The escape path is planned at once (the JS
        /// queues it on the scheduler's path budget, which drains in the same scheduler tick).
        /// </summary>
        public void Flee(CrowdActor actor, double fx, double fz, double now)
        {
            if (actor == null || actor.Dead || actor.Expired) return;
            actor.ActivityUntil = 0;
            EndConversation(actor);
            double fy = actor.Y;
            if (actor.FleeUntil <= now)
            {
                WalkNode target = actor.Goal;
                if (!actor.Edge.IsCrossing && (target.X - actor.X) * (actor.X - fx) + (target.Z - actor.Z) * (actor.Z - fz) < 0)
                {
                    actor.Edge = actor.Edge.Twin;
                    actor.Goal = actor.Edge.To;
                }
                WalkNode start = actor.Goal;
                actor.Escape.Clear();
                actor.Route.Clear();
                actor.Destination = null;
                actor.IdleUntil = 0;
                Population.EscapePath(start, fx, fz, actor.Escape);
            }
            actor.ActivityUntil = 0;
            actor.HasPanicSource = true; actor.PanicX = fx; actor.PanicY = fy; actor.PanicZ = fz;
            actor.FleeUntil = now + 5.2;
            Bodies.Leave(actor);
        }

        private void EndConversation(CrowdActor actor)
        {
            if (actor.Conversation != null) conversations.End(actor.Conversation, false);
        }

        /// <summary>The ambient conversations now running.</summary>
        public IReadOnlyList<Conversation> Talks => conversations.Active;
    }
}
