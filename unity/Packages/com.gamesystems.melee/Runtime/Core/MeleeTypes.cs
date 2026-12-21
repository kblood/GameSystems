using System;
using GameSystems.HitReact;

namespace GameSystems.Melee
{
    /// <summary>A fighter in a <see cref="MeleeArena"/>; stale once removed, also when the slot is used again.</summary>
    public readonly struct FighterId : IEquatable<FighterId>
    {
        internal readonly int Slot, Generation;
        internal FighterId(int slot, int generation) { Slot = slot; Generation = generation; }
        public static readonly FighterId None = default;
        public bool IsNone => Generation == 0;
        public bool Equals(FighterId o) => Slot == o.Slot && Generation == o.Generation;
        public override bool Equals(object o) => o is FighterId f && Equals(f);
        public override int GetHashCode() => Slot * 397 ^ Generation;
        public static bool operator ==(FighterId a, FighterId b) => a.Equals(b);
        public static bool operator !=(FighterId a, FighterId b) => !a.Equals(b);
        public override string ToString() => IsNone ? "none" : Slot + "#" + Generation;
    }

    /// <summary>A press, before it is a move.</summary>
    public enum MeleeInput { None, Light, Heavy, Butt, Dodge, Takedown }

    /// <summary>What a fighter is, given once at <see cref="MeleeArena.Add"/>.</summary>
    public sealed class FighterSetup
    {
        /// <summary>The host's own number for this person (walker slot, officer), handed back in views.</summary>
        public int Tag;
        /// <summary>People of one team are not locked on to by each other; 0 is no team.</summary>
        public int Team;
        /// <summary>Null: someone driven by <see cref="MeleeArena.Press"/> (the player) or a bystander who only gets hit.</summary>
        public BrainProfile Brain;
        public MoveSet Moves = MoveSet.Fists;
        /// <summary>Hit reaction numbers (default <see cref="MeleeReactions.Npc"/>).</summary>
        public HitReactConfig Reactions;
        /// <summary>The host's own reaction for this person: the arena hits it and reads it, the host updates and resets it.</summary>
        public HitReaction SharedReaction;
        /// <summary>The share of a blow's damage this fighter takes (the browser's player: 0.53).</summary>
        public double DamageTaken = 1;
        /// <summary>How long a blow that staggers or fells keeps this fighter from acting (s; the browser's player: 0.21).</summary>
        public double HitStun = 0.24;
        /// <summary>Striking an officer is marked on the assault event; this fighter's blows are reported as assaults (the player).</summary>
        public bool Police, ReportsAssaults;
        /// <summary>A blow goes at the locked target (the browser); false: along the yaw the host gives, so it can miss to the side.</summary>
        public bool SnapFacing = true;
        /// <summary>The host tests its own hit shapes and calls <see cref="MeleeArena.ReportContact"/>; the arena tests no reach or arc.</summary>
        public bool HostContacts;

        /// <summary>The player with the browser's numbers.</summary>
        public static FighterSetup Player(int tag = 0) => new FighterSetup
        {
            Tag = tag, Team = 1, Reactions = MeleeReactions.Player, DamageTaken = 0.53, HitStun = 0.21, ReportsAssaults = true,
        };
        /// <summary>Someone on the street; with no profile they never strike back.</summary>
        public static FighterSetup Civilian(int tag, BrainProfile brain = null) => new FighterSetup { Tag = tag, Brain = brain };
        public static FighterSetup Officer(int tag) => new FighterSetup { Tag = tag, Team = 2, Brain = BrainProfile.Police, Police = true };
    }

    public enum MeleeEventKind
    {
        /// <summary>A blow starts (whoosh, animation); Target is whom it is meant for, or none.</summary>
        Swing,
        DodgeStarted,
        /// <summary>Paired animation: Source finishes Target.</summary>
        TakedownStarted,
        /// <summary>A blow or takedown lands: take Damage from Target's health.</summary>
        Hit,
        /// <summary>It met the guard: a little damage still gets through.</summary>
        Blocked,
        /// <summary>It broke the guard: Damage is taken and Target is staggered.</summary>
        GuardBroken,
        /// <summary>Target sidestepped it.</summary>
        Evaded,
        /// <summary>It met the world: Surface is the host's code, X Y Z the place.</summary>
        Surface,
        /// <summary>Source's body changed: staggered, down, getting up, standing again.</summary>
        Staggered, KnockedDown, GettingUp, Recovered,
        /// <summary>Source pressed for a move there is no stamina for.</summary>
        Exhausted,
        /// <summary>For witnesses and the wanted level: Source assaulted Target (at most every AssaultEvery seconds per victim).</summary>
        Assault,
        /// <summary>An NPC (Source) starts or stops fighting Target.</summary>
        Engaged, Disengaged,
    }

    /// <summary>Something that happened; plain data in a reused buffer.</summary>
    public struct MeleeEvent
    {
        public MeleeEventKind Kind;
        /// <summary>The arena's clock (s).</summary>
        public double Time;
        public FighterId Source, Target;
        /// <summary>The move; null for body states and engagements.</summary>
        public MeleeMove Move;
        /// <summary>The source's set: its AnimClass and Weapon pick the clip and the sound.</summary>
        public MoveSet Moves;
        public double Damage, Impulse;
        /// <summary>Where it touched, and the level direction of the blow.</summary>
        public double X, Y, Z, DirX, DirZ;
        /// <summary>Surface: the host's code from <see cref="IMeleeWorld.Blocked"/>.</summary>
        public int Surface;
        /// <summary>DodgeStarted: +1 right, -1 left.</summary>
        public int Side;
        /// <summary>Assault: the victim is an officer; the victim struck first a short while ago.</summary>
        public bool OnPolice, SelfDefence;
    }

    /// <summary>Where a ray met the world.</summary>
    public struct MeleeSurfaceHit
    {
        public double X, Y, Z;
        /// <summary>The host's own surface code (concrete, metal, glass, ...).</summary>
        public int Surface;
    }

    /// <summary>The host's world. Rays see walls, vehicles and street furniture, never people. Must not allocate.</summary>
    public interface IMeleeWorld
    {
        bool Blocked(double ax, double ay, double az, double bx, double by, double bz, out MeleeSurfaceHit hit);
        /// <summary>There is walkable ground at this place (the browser: a ray from 0.32 m above to 0.23 m below, normal y above 0.64).</summary>
        bool CanStand(double x, double y, double z);
    }

    /// <summary>What the host draws and moves a fighter by, this frame.</summary>
    public struct MeleeView
    {
        public int Tag;
        public MeleeMove Move;
        public MoveSet Moves;
        public double MoveTime;
        public int MoveSide, MoveSerial;
        public MovePhase Phase;
        public double Stamina;
        /// <summary>Ready: the fists stay up a moment after a blow or a guard, or while fighting.</summary>
        public bool Guarding, Ready, Staggered;
        public BodyState Body;
        /// <summary>Progress 0..1 of the fall and of getting up.</summary>
        public double Fall, GetUp;
        /// <summary>The soft lock, or whom an NPC fights.</summary>
        public FighterId Target;
        /// <summary>An NPC with leave to strike; one with a fight on (waiting for room when not <see cref="Fighting"/>).</summary>
        public bool HasTurn, Engaged, Fighting;
        /// <summary>Turn the body here when <see cref="HasFace"/>.</summary>
        public bool HasFace;
        public double FaceYaw;
        /// <summary>The walk or sidestep wanted (m/s) in the frame of <see cref="FaceYaw"/>: + is forward and right.</summary>
        public double Forward, Side;
        /// <summary>During a ground takedown the attacker's body belongs here (feet, world).</summary>
        public bool HasAnchor;
        public double AnchorX, AnchorZ;
        /// <summary>Cap walking while a blow or the guard is up; no walking at all.</summary>
        public bool Slowed, Immobile;
    }
}
