using System;
using System.Collections.Generic;

namespace GameSystems.Wanted
{
    /// <summary>Someone who can report a crime: a person of the host's crowd, an officer, an alarm.</summary>
    public readonly struct Witness
    {
        /// <summary>The host's id for them (a crowd slot, an officer id, "victim:..."); null is no witness.</summary>
        public readonly string Id;
        /// <summary>Seconds from the crime to the call (see <see cref="WitnessRules"/>).</summary>
        public readonly double Delay;
        /// <summary>An officer, a police car or an alarm: always valid when the call goes through.</summary>
        public readonly bool Official;
        /// <summary>False: they saw it but will not call (the host's own reason).</summary>
        public readonly bool CanReport;
        /// <summary>The host's own value, back in <see cref="WantedLevel.ReportPending"/> and its witness check (a crowd generation...).</summary>
        public readonly object Tag;

        public Witness(string id, double delay, bool official = false, bool canReport = true, object tag = null)
        {
            Id = id; Delay = delay; Official = official; CanReport = canReport; Tag = tag;
        }

        public override string ToString() => $"{Id} in {Delay:0.00} s{(Official ? " (official)" : "")}";
    }

    /// <summary>Someone of the police who can see the player: a car, an officer on foot, a helicopter.</summary>
    public readonly struct WantedUnit
    {
        public readonly string Id;
        public readonly WantedPoint Position;
        /// <summary>How far they recognise the player (m, before the range scale); 0 takes the browser's 44.</summary>
        public readonly double Range;
        /// <summary>From the air: it never recognises a changed car up close.</summary>
        public readonly bool Air;
        public readonly object Tag;

        public WantedUnit(string id, WantedPoint position, double range = 0, bool air = false, object tag = null)
        {
            Id = id; Position = position; Range = range; Air = air; Tag = tag;
        }
    }

    /// <summary>What the host sees of the player for one <see cref="WantedLevel.Tick"/>.</summary>
    public sealed class WantedObservation
    {
        /// <summary>Whether <see cref="Position"/> is known (without it nothing is searched for or sighted).</summary>
        public bool HasPosition;
        public WantedPoint Position;
        /// <summary>The vehicle the player is in, null on foot.</summary>
        public VehicleDescription Vehicle;
        /// <summary>Which way the player goes (radians, the host's convention), null when standing.</summary>
        public double? Heading;
        /// <summary>The police who may see the player (none yet: nobody sights the player after a report).</summary>
        public IReadOnlyList<WantedUnit> Units;
        /// <summary>Whether a unit has a line of sight to a point; null: nobody sees anything.</summary>
        public Func<WantedUnit, WantedPoint, bool> Visible;
        /// <summary>Whether a witness can still call when their delay is up (alive, still the same person); null: everyone can.</summary>
        public Func<Witness, bool> ValidWitness;
    }

    /// <summary>The wanted state: clear, searched for, in pursuit (seen or just reported), cooling down (lost).</summary>
    public enum WantedState { Clear, Search, Pursuit, Cooling }

    /// <summary>A report that went through.</summary>
    public readonly struct WantedReport
    {
        public readonly string Kind;
        public readonly Witness Witness;
        public readonly double Heat, Time;
        public readonly WantedPoint Position;
        public readonly VehicleDescription Description;
        public readonly double? Heading;
        public WantedReport(string kind, Witness witness, double heat, double time, WantedPoint position, VehicleDescription description, double? heading)
        {
            Kind = kind; Witness = witness; Heat = heat; Time = time; Position = position; Description = description; Heading = heading;
        }
    }

    /// <summary>
    /// The player's wanted level, ported from the OpenCity browser build (src/systems/wanted/index.js createWantedSystem):
    ///  - A crime with a witness (<see cref="Crime"/>) is pending until the witness's delay is up; then, if the witness can still call,
    ///    its heat is added (capped at 230), the place, the vehicle described and its heading become the last sighting. Only the first
    ///    witness who can report a crime is taken; one pending report per crime kind and witness (gunshots: one in all), 24 at most.
    ///  - Stars come from heat (20, 52, 94, 146, 205). With a star the player is in pursuit for 2 s after each report, or while a
    ///    police unit recognises them (same car, or the unit saw them a moment ago, or within 7 m on the ground) within its range and
    ///    sight; else searched for round the last sighting; once outside the escape radius (56 m times the range scale) and unseen
    ///    for 12 s the heat cools at 20 a second (twice as fast in a car other than the one reported, which also shrinks the
    ///    search). At 0 stars everything is forgotten and the player has escaped.
    /// Times are the host's seconds (game time, any origin). Events fire inside <see cref="Crime"/> and <see cref="Tick"/>.
    /// </summary>
    public sealed class WantedLevel
    {
        public const double DefaultQuietSeconds = 12, DefaultEscapeRange = 56, DefaultCoolRate = 20, DefaultUnitRange = 44;
        /// <summary>A report puts the player in pursuit for this long (s).</summary>
        public const double ReportPursuit = 2;
        /// <summary>A unit that saw the player within this (s) still knows them in another car.</summary>
        public const double ContinuousSight = .8;
        /// <summary>A unit on the ground this close (m) knows the player in any car.</summary>
        public const double CloseRecognition = 7;
        public const int MaxPending = 24;

        public readonly double QuietSeconds, EscapeRange, CoolRate, RangeScale;

        sealed class Pending
        {
            public string Key, Kind;
            public WantedPoint Position;
            public Witness Witness;
            public double At;
            public VehicleDescription Vehicle;
            public double? Heading;
        }

        readonly List<Pending> pending = new List<Pending>();
        double time, heat, lastContact = double.NegativeInfinity, lastCrime = double.NegativeInfinity, lastObservedAt = double.NegativeInfinity;
        WantedPoint lastSeen;
        bool hasLastSeen;
        WantedState state = WantedState.Clear;
        int reported, escaped, previousStars;
        VehicleDescription description;
        bool changedDescription;
        double searchRadius;
        double? heading;
        string lastObserver;

        /// <param name="rangeScale">Stretches the escape radius and the units' sight for a city whose blocks are bigger than the
        /// browser's 48 m ones (its real city uses 2.2).</param>
        public WantedLevel(double quietSeconds = DefaultQuietSeconds, double escapeRange = DefaultEscapeRange, double coolRate = DefaultCoolRate, double rangeScale = 1)
        {
            if (!(rangeScale > 0)) throw new ArgumentOutOfRangeException(nameof(rangeScale), "the range scale must be positive");
            QuietSeconds = quietSeconds;
            EscapeRange = escapeRange * rangeScale;
            CoolRate = coolRate;
            RangeScale = rangeScale;
        }

        // ---- events -------------------------------------------------------------------------------------------------------------

        /// <summary>A witness took a crime in and will call at the given time (the host shows them on the phone).</summary>
        public event Action<Witness, double> ReportPending;
        /// <summary>A report went through.</summary>
        public event Action<WantedReport> Reported;
        /// <summary>The stars changed (stars, heat).</summary>
        public event Action<int, double> StarsChanged;
        public event Action<WantedState> StateChanged;
        /// <summary>A new description of the suspect's vehicle went out (null: on foot), with the heading.</summary>
        public event Action<VehicleDescription, double?> DescriptionChanged;
        /// <summary>The player's vehicle stopped (true) or started again (false) matching the description out.</summary>
        public event Action<bool> DescriptionBroken;
        /// <summary>The stars went to zero: the player got away.</summary>
        public event Action Escaped;

        // ---- state --------------------------------------------------------------------------------------------------------------

        public int Stars => Crimes.Stars(heat);
        public double Heat => heat;
        public WantedState State => state;
        /// <summary>A star or a report on its way: the host steps <see cref="Tick"/> only while this holds, if it likes.</summary>
        public bool Active => heat >= Crimes.StarThresholds[0] || pending.Count > 0;
        /// <summary>Reports still waiting on their witness's call.</summary>
        public int PendingCount => pending.Count;
        /// <summary>The stars once every pending report goes through (what the HUD flashes toward).</summary>
        public int PendingStars
        {
            get
            {
                double h = heat;
                foreach (var p in pending) h += Crimes.HeatOf(p.Kind);
                return Crimes.Stars(Math.Min(Crimes.MaxHeat, h));
            }
        }
        /// <summary>Where the player was last reported or seen; false when nobody is after them.</summary>
        public bool TryLastSeen(out WantedPoint at) { at = lastSeen; return hasLastSeen; }
        public WantedPoint? LastSeen => hasLastSeen ? lastSeen : (WantedPoint?)null;
        /// <summary>The heading at the last sighting (radians, the host's convention), null when unknown.</summary>
        public double? Heading => heading;
        /// <summary>The vehicle the police are looking for while wanted (null on foot or with no star).</summary>
        public VehicleDescription Description => heat >= Crimes.StarThresholds[0] ? description : null;
        /// <summary>The player is in another car than the one described and no unit sees them: "Description broken".</summary>
        public bool ChangedDescription => changedDescription;
        /// <summary>The search circle's radius round <see cref="LastSeen"/> while searched for (m), else 0.</summary>
        public double SearchRadius => state == WantedState.Search ? searchRadius : 0;
        /// <summary>When the player was last reported or seen (host seconds); -infinity before.</summary>
        public double LastContact => lastContact;
        /// <summary>The time of the last <see cref="Tick"/>.</summary>
        public double Time => time;
        public int ReportedCount => reported;
        public int EscapedCount => escaped;

        // ---- crimes -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A crime of <paramref name="kind"/> at <paramref name="position"/> at time <paramref name="at"/>, seen by
        /// <paramref name="witnesses"/> (officers first, then people nearest first: the first one who can report is taken). False
        /// when the kind is unknown, nobody can report it, the same report is already pending or 24 are.
        /// </summary>
        public bool Crime(string kind, WantedPoint position, IReadOnlyList<Witness> witnesses, double at, VehicleDescription vehicle = null, double? heading = null)
        {
            if (Crimes.HeatOf(kind) <= 0 || witnesses == null) return false;
            Witness witness = default;
            bool found = false;
            foreach (var w in witnesses)
                if (w.Id != null && w.CanReport) { witness = w; found = true; break; }
            if (!found) return false;
            string key = kind == Crimes.Gunshot ? kind : kind + ":" + witness.Id;
            if (pending.Count >= MaxPending) return false;
            foreach (var p in pending) if (p.Key == key) return false;
            double delay = Math.Max(0, double.IsNaN(witness.Delay) ? 1.5 : witness.Delay);
            pending.Add(new Pending { Key = key, Kind = kind, Position = position, Witness = witness, At = at + delay, Vehicle = vehicle, Heading = heading });
            ReportPending?.Invoke(witness, at + delay);
            return true;
        }

        void Sighting(WantedPoint position, VehicleDescription vehicle, double? direction, string through, double now, bool firstReport = false)
        {
            lastSeen = position;
            hasLastSeen = true;
            lastContact = now;
            heading = direction;
            lastObserver = through;
            lastObservedAt = now;
            bool changed = vehicle != null ? !VehicleDescription.Matches(description, vehicle) : description != null;
            description = vehicle;
            if ((changed || firstReport) && heat >= Crimes.StarThresholds[0]) DescriptionChanged?.Invoke(description, heading);
        }

        void SetState(WantedState next)
        {
            if (state == next) return;
            state = next;
            StateChanged?.Invoke(state);
        }

        static readonly WantedUnit[] NoUnits = new WantedUnit[0];

        /// <summary>One step at host time <paramref name="now"/>: pending calls go through, the police sight the player or search, the heat cools.</summary>
        public void Tick(double now, WantedObservation seen = null)
        {
            double dt = Math.Min(1, Math.Max(0, now - time));
            time = now;
            for (int i = 0; i < pending.Count;)
            {
                var report = pending[i];
                if (now < report.At) { i++; continue; }
                pending.RemoveAt(i);
                if (!report.Witness.Official && seen?.ValidWitness != null && !seen.ValidWitness(report.Witness)) continue;
                bool firstReport = heat < Crimes.StarThresholds[0];
                heat = Math.Min(Crimes.MaxHeat, heat + Crimes.HeatOf(report.Kind));
                lastCrime = now;
                Sighting(report.Position, report.Vehicle, report.Heading, report.Witness.Id, now, firstReport);
                reported++;
                Reported?.Invoke(new WantedReport(report.Kind, report.Witness, heat, now, lastSeen, description, heading));
            }
            if (heat >= Crimes.StarThresholds[0] && seen != null && seen.HasPosition)
            {
                var position = seen.Position;
                var current = seen.Vehicle;
                bool mismatch = description != null ? !VehicleDescription.Matches(description, current) : current != null;
                WantedUnit contact = default;
                bool hasContact = false;
                foreach (var unit in seen.Units ?? NoUnits)
                {
                    double distance = WantedPoint.Flat(unit.Position, position);
                    bool continuous = unit.Id != null && unit.Id == lastObserver && now - lastObservedAt < ContinuousSight;
                    bool recognizes = !mismatch || continuous || !unit.Air && distance < CloseRecognition;
                    double range = (unit.Range > 0 ? unit.Range : DefaultUnitRange) * RangeScale;
                    if (recognizes && distance < range && seen.Visible != null && seen.Visible(unit, position)) { contact = unit; hasContact = true; break; }
                }
                if (hasContact) Sighting(position, current, seen.Heading, contact.Id, now);
                bool changed = description != null && current != null && mismatch && !hasContact;
                if (changed != changedDescription)
                {
                    changedDescription = changed;
                    DescriptionBroken?.Invoke(changed);
                }
                var search = SearchStatus.Of(lastSeen, position, now - lastContact, EscapeRange, QuietSeconds, changedDescription);
                searchRadius = search.Radius;
                if (hasContact || !changedDescription && now - lastCrime < ReportPursuit) SetState(WantedState.Pursuit);
                else if (search.Lost)
                {
                    SetState(WantedState.Cooling);
                    heat = Math.Max(0, heat - CoolRate * (changedDescription ? 2 : 1) * dt);
                }
                else SetState(WantedState.Search);
            }
            int stars = Crimes.Stars(heat);
            if (stars != previousStars)
            {
                previousStars = stars;
                StarsChanged?.Invoke(stars, heat);
            }
            if (stars == 0 && state != WantedState.Clear)
            {
                heat = 0;
                Forget();
                escaped++;
                SetState(WantedState.Clear);
                Escaped?.Invoke();
            }
        }

        void Forget()
        {
            hasLastSeen = false;
            lastSeen = default;
            description = null;
            changedDescription = false;
            heading = null;
            lastObserver = null;
            lastObservedAt = double.NegativeInfinity;
        }

        /// <summary>Everything forgotten at once (a respawn, a bribe, a mission's end): no heat, no pending calls.</summary>
        public void Clear()
        {
            pending.Clear();
            heat = 0;
            previousStars = 0;
            Forget();
            lastContact = lastCrime = double.NegativeInfinity;
            SetState(WantedState.Clear);
            StarsChanged?.Invoke(0, 0);
        }
    }
}
