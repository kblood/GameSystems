using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// One pedestrian slot (pedestrians.js actor + its ai agent), civilian state only. Slots are reused: every recycle is a new
    /// person (<see cref="Generation"/> + 1, a new look). Positions are the JS frame (metres, y up, right-handed).
    /// </summary>
    public sealed class CrowdActor
    {
        public readonly string Id;
        /// <summary>The slot index (agent.index): pace, follower, phone and direction rules read it.</summary>
        public readonly int Index;
        public readonly int CastIndex;
        /// <summary>Officer / fare / suspect slots: never seeded by the civilian crowd.</summary>
        public readonly bool Reserved;
        public readonly CrowdRng Rng;

        // agent.position and agent.intent
        public double X, Y, Z;
        public double VelX, VelZ, IntentSpeed, Face;
        public bool IntentMoving;
        public bool Dead;

        // the walk
        public WalkLink Edge;
        public WalkNode Goal;
        public WalkNode Destination;
        public readonly List<WalkLink> Route = new List<WalkLink>();
        public readonly List<WalkLink> Escape = new List<WalkLink>();
        /// <summary>A point to walk to before joining the line (a plaza spot's nearest line point).</summary>
        public bool HasEntry;
        public double EntryX, EntryY, EntryZ;
        /// <summary>When the walker set out for its entry onto a line it reached a corner for (max: an entry it spawned with).</summary>
        public double EntrySince = double.MaxValue;
        /// <summary>The crossing being walked (the link's crossing id), or null.</summary>
        public string Crossing;
        public double? CrossingWait;

        /// <summary>
        /// With bodies (<see cref="BodyOptions"/>): a spot the walker stands in (or walks to) instead of its corner: waiting for a
        /// crossing beside its mouth, standing aside at a destination, or queueing (<see cref="Bodies.WaitSpot"/>, ...).
        /// </summary>
        public bool HasSpot;
        public int SpotKind;
        public double SpotX, SpotZ, SpotYaw;
        /// <summary>With bodies: seconds the walker has been held up by others (steps cut short or not taken).</summary>
        public double BodyBlocked;
        /// <summary>
        /// With bodies: the eased steering offset (separation, sidesteps), and the side (+1: the heading's (z, -x)) the walker passes
        /// someone on, kept until <see cref="PassUntil"/> so a sidestep or a slide round a body never flips from tick to tick.
        /// </summary>
        public double SteerX, SteerZ;
        public int PassSide;
        public double PassUntil;

        public double Pace = 1;
        public double Yaw;
        public bool Expired = true;
        public int Generation;
        public bool Visible;
        /// <summary>Inside the draw radius but left out because the tier's cap was full (see CrowdOptions.InView).</summary>
        public bool OverCap;
        /// <summary>Not visible or not in view (visibleAt): simulated at the far rate and never jaywalks.</summary>
        public bool HiddenSimulated;
        public bool Protected;
        public string Fixture;
        /// <summary>The person's look (recoloured on every recycle; appearance.js via pedestrians.js lookFor).</summary>
        public Look Look;
        /// <summary>The ambient conversation this person is in, or null.</summary>
        public Conversation Conversation;

        public string Mode = "wander";
        public string Activity = "idle";
        public double ActivityUntil, IdleUntil;
        public double FleeUntil, ReportUntil, FightUntil;
        public bool HasPanicSource;
        public double PanicX, PanicY, PanicZ;

        // V2 social nudges (pedestrians.js `social`)
        public bool HasSocial;
        public double Hurry = 1, HurryUntil;
        public bool HasLook;
        public double LookX, LookZ, LookUntil;
        public double Talk, TalkUntil;

        // scheduling and telemetry
        public double NextMove;
        public double? LastMove;
        public bool TravelAttempted;
        public double GroundSpeed, DistanceTravelled, LackProgress;

        /// <summary>Render interpolation (pedestrians.js sample / present): the root glides from SampleFrom to the position.</summary>
        public bool HasSample;
        public double SampleX, SampleY, SampleZ, SampleStart, SampleDuration;
        public double RootX, RootY, RootZ;

        /// <summary>Flat distance to the observer at the last LOD pass, and the rank in it (0 nearest).</summary>
        public double Distance;
        public int DistanceRank = -1;

        // NeighbourGrid bookkeeping
        internal int Rank, CellX, CellZ;
        internal bool InGrid;

        public CrowdActor(string id, int index, int castIndex, bool reserved, CrowdRng rng)
        {
            Id = id; Index = index; CastIndex = castIndex; Reserved = reserved; Rng = rng;
        }

        /// <summary>JS truthiness of <c>actor.crossing</c>.</summary>
        public bool OnCrossing => !string.IsNullOrEmpty(Crossing);

        /// <summary>present(actor, now): the drawn root position between the last two simulated positions.</summary>
        public void Present(double now)
        {
            if (!HasSample) return;
            double t = SampleDuration > 0 ? (now - SampleStart) / SampleDuration : 1;
            if (double.IsNaN(t)) t = 1;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            RootX = SampleX + (X - SampleX) * t;
            RootY = SampleY + (Y - SampleY) * t;
            RootZ = SampleZ + (Z - SampleZ) * t;
        }

        public override string ToString() => $"{Id}#{Generation} {Mode} ({X:F2}, {Z:F2})";
    }
}
