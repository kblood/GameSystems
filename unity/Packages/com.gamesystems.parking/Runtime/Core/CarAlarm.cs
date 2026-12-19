using System;

namespace GameSystems.Parking
{
    /// <summary>
    /// A parked car's alarm, the browser's (src/game/parking/index.js): once tripped it flashes the lamps every 0.34 s and
    /// sounds the horn every 0.62 s for <see cref="Seconds"/>, and stops a few seconds after someone drives the car (the thief
    /// pulls the fuse). The host reads <see cref="LampsOn"/> and <see cref="HornOn"/> every frame and <see cref="Pulsed"/> after
    /// each <see cref="Tick"/> for the start of a horn blast.
    /// </summary>
    public sealed class CarAlarm
    {
        public const double Seconds = 20, FlashSeconds = 0.34, HonkSeconds = 0.62, HornShare = 0.55, DrivenStop = 4;

        double since, flashAt, honkAt;

        public bool Active { get; private set; }
        /// <summary>Seconds left, 0 when quiet.</summary>
        public double Remaining { get; private set; }
        public bool LampsOn { get; private set; }
        /// <summary>The horn sounds now (each blast is <see cref="HornShare"/> of a honk period).</summary>
        public bool HornOn { get; private set; }
        /// <summary>True for the tick a horn blast began.</summary>
        public bool Pulsed { get; private set; }
        public int Pulses { get; private set; }
        /// <summary>Raised once when the alarm goes quiet (run out, stopped or driven off).</summary>
        public event Action Ended;

        /// <summary>Sets the alarm off (again from the start if it was going).</summary>
        public void Trip()
        {
            Active = true; Remaining = Seconds; since = 0; flashAt = 0; honkAt = 0; LampsOn = false; HornOn = false; Pulsed = false;
        }

        public void Stop()
        {
            if (!Active) return;
            Active = false; Remaining = 0; LampsOn = false; HornOn = false; Pulsed = false;
            Ended?.Invoke();
        }

        /// <summary>Advances by dt seconds; <paramref name="driven"/> is true while someone drives the car.</summary>
        public void Tick(double dt, bool driven)
        {
            Pulsed = false;
            if (!Active) return;
            since += Math.Max(0, dt);
            Remaining = Math.Max(0, Seconds - since);
            if (since >= Seconds || (driven && since > DrivenStop)) { Stop(); return; }
            while (since >= flashAt) { LampsOn = !LampsOn; flashAt += FlashSeconds; }
            if (since >= honkAt) { Pulsed = true; Pulses++; while (since >= honkAt) honkAt += HonkSeconds; }
            HornOn = (since % HonkSeconds) < HonkSeconds * HornShare;
        }
    }

    /// <summary>What pressing enter at a parked car does: open the door, or break the side window first.</summary>
    public enum EntryAction { Open, BreakWindow }

    /// <summary>
    /// The break-in at a locked car: the thief raises an elbow (<see cref="SmashAt"/>), the glass goes, he reaches in and
    /// opens the door (<see cref="Done"/>). The host breaks the glass, plays the sound, trips the alarm and reports the crime
    /// on <see cref="BreakInStep.Smash"/>, and gets in on <see cref="BreakInStep.Done"/>.
    /// </summary>
    public sealed class BreakIn
    {
        public const double SmashAt = 0.45, Done = 1.1;

        double t;
        bool smashed;

        public bool Running { get; private set; }
        public double Elapsed => t;

        public static EntryAction Decide(bool locked) => locked ? EntryAction.BreakWindow : EntryAction.Open;

        public void Begin() { Running = true; t = 0; smashed = false; }
        public void Cancel() { Running = false; }

        /// <summary>Advances by dt seconds and says what happened in this step (Smash and Done can not fall in one step: a step
        /// that crosses both reports Smash, the next Done).</summary>
        public BreakInStep Tick(double dt)
        {
            if (!Running) return BreakInStep.None;
            t += Math.Max(0, dt);
            if (!smashed && t >= SmashAt) { smashed = true; return BreakInStep.Smash; }
            if (smashed && t >= Done) { Running = false; return BreakInStep.Done; }
            return BreakInStep.None;
        }
    }

    public enum BreakInStep { None, Smash, Done }
}
