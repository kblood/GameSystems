using System;

namespace GameSystems.Vehicles
{
    /// <summary>Where a round struck a car: the engine bay (the front quarter), the fuel tank (the low rear quarter) or the rest.</summary>
    public enum HitSpot { Body, Engine, Tank }

    /// <summary>What one call to <see cref="CarBurn"/> set off (several at once are or-ed).</summary>
    [Flags]
    public enum BurnEvents
    {
        None = 0,
        /// <summary><see cref="CarBurn.Stage"/> changed.</summary>
        Stage = 1,
        /// <summary>The fuel tank was holed and leaks.</summary>
        Leak = 2,
        /// <summary>The car caught fire: the fuse to the explosion runs.</summary>
        Ignited = 4,
        /// <summary>The fuse ran out: the car blew up and is a wreck.</summary>
        Exploded = 8,
    }

    /// <summary>
    /// A car's damage stages over the kit's <see cref="DamageState"/> (vehicle-damage/index.js engineStage, its engine fire fuse and
    /// 'damage:wrecked'), for a host that shoots, crashes and blows cars up. The stages run one way:
    /// <list type="bullet">
    /// <item>Clean, then Light (white smoke) from 0.38 engine damage or below half health;</item>
    /// <item>Dark (black smoke, misfire and power loss: <see cref="VehicleDamage.EngineMisfire"/>, <see cref="VehicleDamage.EnginePowerScale"/>)
    /// from 0.55 engine damage, or once the health is gone (a dead engine: the car is shot dead, it rolls to a stop);</item>
    /// <item>Fire from 0.72 engine damage, a holed tank hit again while it leaks, or a blast close by; the fuse
    /// (<see cref="FireFuseSeconds"/>) then runs;</item>
    /// <item>Wreck: the fuse ran out and the car exploded. A wreck takes no more damage, has no engine and is never driven again; the
    /// host may take it away once it has been a wreck for <see cref="WreckSeconds"/> and nobody sees it.</item>
    /// </list>
    /// Damage once the health is gone (rounds into a dead car) goes into the engine, so a car shot long enough always burns.
    /// Engine free; the host feeds it hits (<see cref="Hit"/>), blasts (<see cref="Blast"/>) and time (<see cref="Update"/>), and the
    /// crash damage the vehicle rig adds to the same <see cref="State"/> is seen on the next call.
    /// </summary>
    [Serializable]
    public sealed class CarBurn
    {
        /// <summary>The fuse from fire to explosion (s): the browser's 3.2 s engine fire fuse, plus the time a driver needs to get out.</summary>
        public const double FireFuseSeconds = 5;
        /// <summary>A holed tank runs dry after this long (s) unless it caught fire first.</summary>
        public const double LeakSeconds = 12;
        /// <summary>Below this health a car smokes (Light at least).</summary>
        public const double SmokesBelow = 0.5;
        /// <summary>Engine damage from which the car burns (VehicleDamage.Stage's fire threshold).</summary>
        public const double FireAt = 0.72;
        /// <summary>A blast with at least this falloff at the car sets it on fire.</summary>
        public const double BlastIgnites = 0.45;
        /// <summary>A wreck may be taken away after this long (s), when out of sight.</summary>
        public const double WreckSeconds = 60;
        /// <summary>A burning car loses this much health a second (it is a smoking shell well before the explosion).</summary>
        public const double BurnPerSecond = 0.08;

        public readonly DamageState State;
        public EngineStage Stage { get; private set; } = EngineStage.Clean;
        public bool Leaking { get; private set; }
        public bool Burning { get; private set; }
        public bool Exploded { get; private set; }
        /// <summary>The fuse left while burning (s).</summary>
        public double FuseLeft { get; private set; }
        /// <summary>Fuel left in a leaking tank (s).</summary>
        public double LeakLeft { get; private set; }
        /// <summary>How long the car has been a wreck (s).</summary>
        public double WreckAge { get; private set; }
        public int Hits { get; private set; }
        public int TankHits { get; private set; }

        public CarBurn(DamageState state = null) => State = state ?? new DamageState();

        /// <summary>The engine runs no more: the health is gone or the car is a wreck.</summary>
        public bool EngineDead => Exploded || State.Health <= 0;

        /// <summary>A wreck is never driven.</summary>
        public bool Drivable => !Exploded;

        /// <summary>Smoke shows (white from Light, black from Dark; a burning car smokes black over its flames).</summary>
        public bool Smoking => Stage != EngineStage.Clean && Stage != EngineStage.Wreck;

        /// <summary>The engine's power at a tick: none when dead, else the kit's power loss times its misfire.</summary>
        public double PowerScale(long tick, string id) =>
            EngineDead ? 0 : VehicleDamage.EnginePowerScale(State) * VehicleDamage.EngineMisfire(State.Engine, tick, id ?? "");

        /// <summary>A wreck old enough and out of sight may go.</summary>
        public bool CanDespawn(bool seen) => Exploded && WreckAge >= WreckSeconds && !seen;

        /// <summary>
        /// The struck spot of a model-frame point relative to the chassis centre (x right, y up, z forward, as <see cref="VehicleDamage.Zone"/>):
        /// the front quarter is the engine, the low rear quarter the tank.
        /// </summary>
        public static HitSpot SpotOf(Vec3 localPoint, Vec3 size)
        {
            double along = size.Z > 0 ? localPoint.Z / size.Z : 0;
            if (along >= 0.25) return HitSpot.Engine;
            if (along <= -0.25 && localPoint.Y <= 0.05 * size.Y) return HitSpot.Tank;
            return HitSpot.Body;
        }

        /// <summary>
        /// A round (or anything else with no delta-v) of <paramref name="amount"/> damage (a gun's vehicle damage; 1 is a whole car) at a
        /// model-frame point relative to the chassis centre. A wreck takes nothing.
        /// </summary>
        public BurnEvents Hit(double amount, Vec3 localPoint, Vec3 size)
        {
            if (Exploded || !(amount > 0)) return BurnEvents.None;
            Hits++;
            HitSpot spot = SpotOf(localPoint, size);
            BurnEvents events = BurnEvents.None;
            amount = Math.Min(1, amount);
            if (State.Health > 0) VehicleDamage.Accumulate(State, amount, localPoint, null, size);
            else State.Engine = Math.Min(1, State.Engine + amount);
            if (spot == HitSpot.Tank)
            {
                TankHits++;
                if (Leaking) events |= Ignite();
                else if (!Burning)
                {
                    Leaking = true;
                    LeakLeft = LeakSeconds;
                    events |= BurnEvents.Leak;
                }
            }
            return events | Refresh();
        }

        /// <summary>A blast reached the car with <paramref name="falloff"/> (0..1, <see cref="BlastFalloff"/>): health and engine damage,
        /// and fire from <see cref="BlastIgnites"/>.</summary>
        public BurnEvents Blast(double falloff)
        {
            if (Exploded || !(falloff > 0)) return BurnEvents.None;
            falloff = Math.Min(1, falloff);
            State.Health = Math.Max(0, State.Health - falloff * 1.2);
            State.Engine = Math.Min(1, State.Engine + falloff * 0.9);
            BurnEvents events = falloff >= BlastIgnites ? Ignite() : BurnEvents.None;
            return events | Refresh();
        }

        /// <summary>Sets the car on fire (nothing when it burns already or is a wreck).</summary>
        public BurnEvents Ignite()
        {
            if (Burning || Exploded) return BurnEvents.None;
            Burning = true;
            Leaking = false;
            FuseLeft = FireFuseSeconds;
            State.Engine = Math.Max(State.Engine, FireAt);
            return BurnEvents.Ignited | Refresh();
        }

        /// <summary><paramref name="dt"/> seconds on: the leak runs dry, the fire burns the fuse down and the car explodes.</summary>
        public BurnEvents Update(double dt)
        {
            if (!(dt > 0)) return Refresh();
            if (Exploded)
            {
                WreckAge += dt;
                return BurnEvents.None;
            }
            if (Leaking)
            {
                LeakLeft -= dt;
                if (LeakLeft <= 0) { Leaking = false; LeakLeft = 0; }
            }
            if (Burning)
            {
                FuseLeft -= dt;
                State.Health = Math.Max(0, State.Health - BurnPerSecond * dt);
                if (FuseLeft <= 0) return Explode();
            }
            return Refresh();
        }

        /// <summary>Blows the car up now (the fuse ran out, or the host decides so): a wreck, once.</summary>
        public BurnEvents Explode()
        {
            if (Exploded) return BurnEvents.None;
            Exploded = true;
            Burning = false;
            Leaking = false;
            FuseLeft = 0;
            State.Health = 0;
            State.Engine = 1;
            return BurnEvents.Exploded | Refresh();
        }

        /// <summary>
        /// 0.7.1: a garage's repair: the state as new (<see cref="DamageState.Repair"/>), no smoke, leak or fire, the stage back to
        /// Clean (the one way the stages go back). A wreck cannot be repaired: false, and nothing changes.
        /// </summary>
        public bool Repair()
        {
            if (Exploded) return false;
            State.Repair();
            Burning = false;
            Leaking = false;
            FuseLeft = 0;
            LeakLeft = 0;
            Stage = EngineStage.Clean;
            return true;
        }

        /// <summary>The stage from the state now (and fire once the engine damage reaches <see cref="FireAt"/>).</summary>
        BurnEvents Refresh()
        {
            BurnEvents events = BurnEvents.None;
            if (!Exploded && !Burning && State.Engine >= FireAt) events |= Ignite();
            EngineStage stage;
            if (Exploded) stage = EngineStage.Wreck;
            else if (Burning) stage = EngineStage.Fire;
            else
            {
                stage = VehicleDamage.Stage(State.Engine, false, Stage);
                if (stage > EngineStage.Dark) stage = EngineStage.Dark;
                if (State.Health <= 0 && stage < EngineStage.Dark) stage = EngineStage.Dark;
                else if (State.Health < SmokesBelow && stage < EngineStage.Light) stage = EngineStage.Light;
                if (stage < Stage) stage = Stage; // the stages only go one way
            }
            if (stage != Stage)
            {
                Stage = stage;
                events |= BurnEvents.Stage;
            }
            return events;
        }

        // ---- the blast ----

        /// <summary>A car's explosion: full strength within <see cref="BlastCore"/> m, nothing past <see cref="BlastRadius"/> m.</summary>
        public const double BlastRadius = 10, BlastCore = 1.5;

        /// <summary>
        /// The share of a blast (0..1) at <paramref name="distance"/> m: 1 within the core, then the square of the linear fall to 0 at the
        /// radius (an inverse-square-like drop that ends at a hard edge).
        /// </summary>
        public static double BlastFalloff(double distance, double radius = BlastRadius, double core = BlastCore)
        {
            if (!(distance > core)) return 1;
            if (distance >= radius || radius <= core) return 0;
            double k = 1 - (distance - core) / (radius - core);
            return k * k;
        }
    }
}
