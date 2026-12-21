using System;

namespace GameSystems.Police
{
    /// <summary>
    /// An officer on foot in a fight or an arrest: the numbers of the OpenCity browser build's guard brain
    /// (src/vendor/extensions/ai/guard.js GUARD_DEFAULTS, the officers of src/game/city/pedestrians.js) plus the stance by stars, the
    /// warning before shots and the handcuffing a suspect can break free of (not in the browser, whose busts are instant).
    /// Distances in metres, times in seconds, angles in degrees.
    /// </summary>
    public static class OfficerRules
    {
        /// <summary>guard.js: seconds from first sight to the draw, and the aim held before the first shot.</summary>
        public const double ReactionDelay = 0.38, Telegraph = 0.6;
        /// <summary>guard.js shotInterval and the magazine / reload of the service pistol.</summary>
        public const double ShotInterval = 0.55, Reload = 2.4;
        public const int Magazine = 12;
        /// <summary>pedestrians.js: an officer's sight (guard.js has 23 for a guard).</summary>
        public const double SightRange = 47;
        /// <summary>guard.js spread: base + per metre + target motion (capped at <see cref="MotionCap"/> m/s) + suppression, tightening
        /// with shots fired at the same target to <see cref="SettleMin"/>.</summary>
        public const double BaseSpread = 1.0, SpreadPerMeter = 0.16, MotionSpread = 2.0, MotionCap = 4, SuppressionSpread = 4,
            SettleMin = 0.8, SettlePerShot = 0.07;
        /// <summary>A police round's share of the weapon's damage at that range, on the player: the browser's 8 per pistol hit from a
        /// 38-damage pistol. Keeps a fight with two officers survivable for a few seconds.</summary>
        public const double PlayerShare = 0.21;
        /// <summary>An officer's health (guard.js health).</summary>
        public const double Health = 100;
        /// <summary>From this many stars the officers carry shotguns too (every other one), fire on sight and take cover.</summary>
        public const int ShotgunStars = 3, FireOnSightStars = 3;
        /// <summary>The first "Police! Stop!" this near, again every <see cref="BarkEvery"/> s while it goes unheeded.</summary>
        public const double ShoutRange = 30, BarkEvery = 4.5;
        /// <summary>At two stars an officer stops this near with his pistol on the suspect and orders him down; he fires after
        /// <see cref="WarnSeconds"/> s of an order the suspect ignores (still armed, or running), at once at a threat.</summary>
        public const double OrderRange = 12, WarnSeconds = 5;
        /// <summary>Running (m/s) counts as fleeing an order; in a car faster than <see cref="CarFleeSpeed"/> too.</summary>
        public const double FleeSpeed = 2.6, CarFleeSpeed = 3;
        /// <summary>At fire-on-sight an officer holds this near (and looks for cover within <see cref="CoverSearch"/>).</summary>
        public const double EngageRange = 20, CoverSearch = 14;
        /// <summary>The player counts as fighting this long after he fired or struck: no cuffs on a fighting suspect.</summary>
        public const double FightingGrace = 1.5;
        /// <summary>An officer grabs the suspect this near (the cuffing starts).</summary>
        public const double GrabRange = 1.25;
        /// <summary>The cuffing: this long; each press of the struggle key fills <see cref="MashStep"/> of the bar, which drains
        /// <see cref="MashDecay"/> a second. Six presses a second break free even when the first comes 0.6 s into it (a player's
        /// reaction to the prompt); four a second do not. A broken-free officer is down this long. (0.7.3: 3 s, was 2.5 s, which
        /// asked for five a second from the first frame.)</summary>
        public const double CuffSeconds = 3.0, MashStep = 0.14, MashDecay = 0.3, ShoveSeconds = 2.2;
        /// <summary>A cuffing step counts at most this long (s): a frame that hitches (a stall, a loading spike) does not eat the
        /// struggle's time, so the presses a second it takes do not depend on the frame rate.</summary>
        public const double CuffMaxStep = 0.1;

        /// <summary>guard.js spread (degrees) at <paramref name="distance"/> on a target moving at <paramref name="targetSpeed"/>,
        /// under <paramref name="suppression"/> (0..1), after <paramref name="shots"/> shots at the same target.</summary>
        public static double Spread(double distance, double targetSpeed, double suppression = 0, int shots = 0)
        {
            double raw = BaseSpread + SpreadPerMeter * Math.Max(0, distance) + MotionSpread * Math.Min(Math.Abs(targetSpeed), MotionCap)
                + SuppressionSpread * Math.Max(0, Math.Min(1, suppression));
            return raw * Math.Max(SettleMin, 1 - SettlePerShot * Math.Max(0, shots));
        }

        /// <summary>The stance an officer takes at <paramref name="stars"/> (a force that saw an officer attacked is hostile).</summary>
        public static OfficerStance StanceAt(int stars, bool hostile) =>
            hostile || stars >= FireOnSightStars ? OfficerStance.Engage : stars >= 2 ? OfficerStance.Warn : OfficerStance.Arrest;

        /// <summary>The weapon of the <paramref name="index"/>-th officer out at <paramref name="stars"/>.</summary>
        public static OfficerWeapon WeaponAt(int stars, int index) => stars >= ShotgunStars && index % 2 == 1 ? OfficerWeapon.Shotgun : OfficerWeapon.Pistol;
    }

    /// <summary>One star: walk up and arrest, no shots. Two: gun drawn, an order, shots at a threat or after the warning. Three and
    /// more, or after an attack on the police: fire on sight.</summary>
    public enum OfficerStance { Arrest, Warn, Engage }

    public enum OfficerWeapon { Pistol, Shotgun }

    /// <summary>What an officer knows of the suspect this frame (the host's senses).</summary>
    public struct OfficerSense
    {
        public double Now;
        public int Stars;
        /// <summary>The force saw an officer attacked or aimed at.</summary>
        public bool Hostile;
        public double Distance;
        /// <summary>A clear line of sight within <see cref="OfficerRules.SightRange"/>.</summary>
        public bool Sees;
        /// <summary>A gun out, aimed, fired or struck with within <see cref="OfficerRules.FightingGrace"/>.</summary>
        public bool Armed, Aiming, Fighting;
        public bool Driving;
        /// <summary>The suspect's speed (m/s).</summary>
        public double Speed;
        /// <summary>0.8.0: he stands with his hands up, giving himself up. At any stars no shot is fired and he is walked up to and
        /// cuffed, at gunpoint from two stars. The host clears it when he moves off or takes a gun out.</summary>
        public bool Surrendering;
    }

    /// <summary>What an officer does this frame.</summary>
    public struct OfficerIntent
    {
        public OfficerStance Stance;
        /// <summary>Close in, stopping this far short of the suspect (0: right up to him).</summary>
        public bool Move;
        public double StopAt;
        /// <summary>The gun is out; on the suspect; a shot goes now.</summary>
        public bool Drawn, Aim, Fire;
        /// <summary>Within reach of a suspect who can be cuffed: the host starts the cuffing.</summary>
        public bool Grab;
        /// <summary>Hold behind cover (fire on sight).</summary>
        public bool Cover;
        /// <summary>A line to shout now (null: none).</summary>
        public string Bark;
    }

    /// <summary>
    /// One officer's fight-or-arrest brain. The host feeds <see cref="Think"/> his senses each frame and does what comes back (move,
    /// draw, aim, fire with <see cref="OfficerRules.Spread"/>, grab, shout). Fires only at <see cref="OfficerStance.Warn"/> or
    /// <see cref="OfficerStance.Engage"/>, never at one star unless the force turned hostile.
    /// </summary>
    public sealed class OfficerBrain
    {
        double seenSince = double.NaN, warnedSince = double.NaN, nextShot = double.NegativeInfinity, lastBark = double.NegativeInfinity;
        OfficerStance lastStance = (OfficerStance)(-1);
        int rounds = OfficerRules.Magazine;
        double reloadedAt = double.NegativeInfinity;

        public OfficerWeapon Weapon { get; set; }
        /// <summary>Shots fired at the current target (settles the spread).</summary>
        public int Shots { get; private set; }
        /// <summary>Since when the order to drop it stands (NaN: none).</summary>
        public double WarnedSince => warnedSince;
        public bool Reloading(double now) => now < reloadedAt;

        public OfficerIntent Think(in OfficerSense s)
        {
            var stance = OfficerRules.StanceAt(s.Stars, s.Hostile);
            var it = new OfficerIntent { Stance = stance, Move = true };
            if (stance != lastStance) { lastStance = stance; lastBark = double.NegativeInfinity; if (stance != OfficerStance.Warn) warnedSince = double.NaN; }
            if (!s.Sees) { seenSince = double.NaN; Shots = 0; }
            else if (double.IsNaN(seenSince)) seenSince = s.Now;
            bool ready = s.Sees && s.Now - seenSince >= OfficerRules.ReactionDelay;
            bool cuffable = !s.Fighting && !(s.Armed && s.Aiming) && (!s.Driving || Math.Abs(s.Speed) < PoliceRules.ArrestSpeed);
            if (s.Surrendering && cuffable && !s.Armed) return Accept(s, it, ready);
            bool shoot = false;
            switch (stance)
            {
                case OfficerStance.Arrest:
                    it.StopAt = 0;
                    if (s.Sees && s.Distance < OfficerRules.ShoutRange) it.Bark = Bark(s.Now, s.Driving ? PoliceBarks.PullOver : PoliceBarks.Stop);
                    break;
                case OfficerStance.Warn:
                {
                    it.Drawn = ready || !double.IsNaN(warnedSince);
                    bool threat = s.Armed && (s.Aiming || s.Fighting);
                    bool fleeing = s.Driving ? Math.Abs(s.Speed) > OfficerRules.CarFleeSpeed : s.Speed > OfficerRules.FleeSpeed;
                    if (ready && s.Distance <= OfficerRules.ShoutRange && double.IsNaN(warnedSince)) warnedSince = s.Now;
                    bool warned = !double.IsNaN(warnedSince) && s.Now - warnedSince >= OfficerRules.WarnSeconds;
                    // a compliant suspect (no gun, standing) is walked up to and cuffed at gunpoint; an armed one is held at range
                    it.StopAt = s.Armed ? OfficerRules.OrderRange : 0;
                    it.Aim = it.Drawn && s.Sees;
                    if (s.Sees && s.Distance < OfficerRules.ShoutRange)
                        it.Bark = Bark(s.Now, s.Armed ? PoliceBarks.DropIt : s.Driving ? PoliceBarks.OutOfTheCar : PoliceBarks.Ground);
                    shoot = it.Aim && (threat || fleeing && (s.Driving || warned) || warned && s.Armed);
                    break;
                }
                default:
                {
                    // an unarmed suspect who has stopped fighting is still cuffed when close; anyone else is shot at on sight
                    bool calm = cuffable && !s.Armed;
                    it.Drawn = ready || Shots > 0;
                    it.Aim = it.Drawn && s.Sees;
                    it.StopAt = s.Sees && !calm ? OfficerRules.EngageRange : 0;
                    it.Cover = s.Sees && !calm && s.Distance <= OfficerRules.EngageRange + OfficerRules.CoverSearch;
                    if (s.Sees && s.Distance < OfficerRules.ShoutRange) it.Bark = Bark(s.Now, calm ? PoliceBarks.Ground : PoliceBarks.OpenFire);
                    shoot = it.Aim && (!calm || s.Distance > OfficerRules.OrderRange);
                    break;
                }
            }
            it.Grab = cuffable && s.Distance <= OfficerRules.GrabRange && !(stance != OfficerStance.Arrest && s.Armed);
            if (it.Grab) { it.Move = false; shoot = false; }
            if (it.Move && it.StopAt > 0 && s.Sees && s.Distance <= it.StopAt) it.Move = false;
            if (shoot && s.Now - seenSince >= OfficerRules.ReactionDelay + OfficerRules.Telegraph && s.Now >= nextShot && s.Now >= reloadedAt)
            {
                it.Fire = true;
                Shots++;
                nextShot = s.Now + (Weapon == OfficerWeapon.Shotgun ? OfficerRules.ShotInterval * 2 : OfficerRules.ShotInterval);
                if (--rounds <= 0) { rounds = OfficerRules.Magazine; reloadedAt = s.Now + OfficerRules.Reload; }
            }
            if (it.Fire || it.Aim) it.Move = it.Move && !it.Fire && s.Distance > it.StopAt;
            return it;
        }

        /// <summary>He gives himself up: the gun stays on him from two stars, no shot goes, and he is walked up to and cuffed. What he
        /// was warned about before is forgotten, so breaking off starts a fresh order.</summary>
        OfficerIntent Accept(in OfficerSense s, OfficerIntent it, bool ready)
        {
            it.StopAt = 0;
            it.Drawn = it.Stance != OfficerStance.Arrest && (ready || Shots > 0 || !double.IsNaN(warnedSince));
            it.Aim = it.Drawn && s.Sees;
            it.Grab = s.Distance <= OfficerRules.GrabRange;
            it.Move = !it.Grab;
            if (s.Sees && s.Distance < OfficerRules.ShoutRange) it.Bark = Bark(s.Now, PoliceBarks.HandsUp);
            warnedSince = double.NaN;
            Shots = 0;
            // breaking off is met by the reaction and the held aim again, not by a shot on the spot
            if (s.Sees) seenSince = Math.Max(seenSince, s.Now - OfficerRules.ReactionDelay);
            return it;
        }

        string Bark(double now, string line)
        {
            if (now - lastBark < OfficerRules.BarkEvery) return null;
            lastBark = now;
            return line;
        }
    }

    public enum CuffResult { None, Busted, BrokeFree }

    /// <summary>
    /// The handcuffing: <see cref="OfficerRules.CuffSeconds"/> long; the suspect mashes the struggle key (<see cref="Press"/>) to fill a
    /// bar that drains; full, he breaks free; still short at the end, he is busted.
    /// </summary>
    public sealed class CuffAttempt
    {
        public double Elapsed { get; private set; }
        public double Progress { get; private set; }
        public int Presses { get; private set; }
        public CuffResult Result { get; private set; }
        public bool Done => Result != CuffResult.None;
        /// <summary>The cuffing's own progress (0..1), for the bar's other half.</summary>
        public double Cuffed => Math.Min(1, Elapsed / OfficerRules.CuffSeconds);

        public void Press()
        {
            if (Done) return;
            Presses++;
            Progress = Math.Min(1, Progress + OfficerRules.MashStep);
            if (Progress >= 1) Result = CuffResult.BrokeFree;
        }

        /// <summary><paramref name="count"/> presses at once: all those since the last step (a host counting key events, not
        /// frames, so two presses inside one slow frame both count).</summary>
        public void Press(int count)
        {
            for (int i = 0; i < count && !Done; i++) Press();
        }

        /// <summary>The time on: <paramref name="dt"/> s, at most <see cref="OfficerRules.CuffMaxStep"/> of it.</summary>
        public CuffResult Step(double dt)
        {
            if (Done || !(dt > 0)) return Result;
            dt = Math.Min(dt, OfficerRules.CuffMaxStep);
            Elapsed += dt;
            Progress = Math.Max(0, Progress - OfficerRules.MashDecay * dt);
            if (Elapsed >= OfficerRules.CuffSeconds) Result = CuffResult.Busted;
            return Result;
        }
    }

    /// <summary>The officers' lines and the dispatcher's (original text).</summary>
    public static class PoliceBarks
    {
        public const string Stop = "Police! Stop!", PullOver = "Police! Pull over!", OutOfTheCar = "Out of the car! Hands where I can see them!",
            DropIt = "Drop it! Drop the weapon!", Ground = "Get on the ground!", HandsUp = "Don't move! Keep those hands up!", OpenFire = "Shots fired! Take him down!",
            Cuffing = "Hands behind your back!", Resisting = "He's resisting!", OfficerDown = "Officer down!", Hit = "I'm hit!";

        /// <summary>The scanner line as the response grows to <paramref name="stars"/>, when the host cannot say what raised it. 0.5.0: it
        /// claims nothing that may not have happened (three stars said "shots fired" after a suspect only broke free of the cuffs).</summary>
        public static string Radio(int stars) => stars switch
        {
            <= 1 => "Dispatch: units respond, suspect on foot.",
            2 => "Dispatch: suspect considered dangerous, approach with caution.",
            3 => "Dispatch: suspect still at large, all units respond.",
            4 => "Dispatch: officer needs assistance, lethal force authorised.",
            _ => "Dispatch: all units, all units, suspect is extremely dangerous.",
        };

        /// <summary>
        /// 0.5.0: the scanner line for the crime that raised the response to <paramref name="stars"/>; <paramref name="crime"/> is the
        /// wanted kit's crime kind (GameSystems.Wanted.Crimes: "resistingArrest", "gunshot", "killing", "policeAssault", "carjack",
        /// "menacing", "vandalism", ...). A kind it has no line for, or null, is <see cref="Radio(int)"/>.
        /// </summary>
        public static string Radio(int stars, string crime)
        {
            switch (crime)
            {
                case "resistingArrest":
                    return stars >= 4 ? "Dispatch: suspect fought off an arresting officer and is fleeing, all units respond."
                        : "Dispatch: suspect resisting arrest, fleeing on foot, units pursue.";
                case "gunshot":
                    return stars >= 3 ? "Dispatch: shots fired, all units respond." : "Dispatch: shots fired in the area, approach with caution.";
                case "killing":
                    return "Dispatch: shots fired, person down, all units respond.";
                case "policeAssault":
                    return stars >= 4 ? Radio(4) : "Dispatch: officer under fire, all units respond.";
                case "carjack":
                    return "Dispatch: carjacking reported, units respond.";
                case "menacing":
                    return "Dispatch: armed suspect threatening people, approach with caution.";
                case "vandalism":
                    return "Dispatch: vandalism reported, units respond.";
                default:
                    return Radio(stars);
            }
        }
    }
}
