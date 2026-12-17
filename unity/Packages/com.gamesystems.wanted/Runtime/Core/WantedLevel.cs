using System;
using System.Collections.Generic;

namespace GameSystems.Wanted
{
    /// <summary>
    /// A witness's call in three stages (0.2.0), seconds each: reacting to the crime (startled, a few steps away, down if a gun is
    /// out), taking the phone out and dialling, then talking. The report goes through at the end of the talk. All zero but the talk
    /// is the browser's instant call (no stages to stop).
    /// </summary>
    public readonly struct CallTimeline
    {
        public readonly double React, Dial, Talk;
        public CallTimeline(double react, double dial, double talk)
        {
            React = Math.Max(0, react); Dial = Math.Max(0, dial); Talk = Math.Max(0, talk);
        }
        /// <summary>From the crime to the report going through (s).</summary>
        public double Total => React + Dial + Talk;
        /// <summary>A call that goes through after <paramref name="delay"/> s with no stages before it.</summary>
        public static CallTimeline Instant(double delay) => new CallTimeline(0, 0, double.IsNaN(delay) ? 1.5 : delay);
        public override string ToString() => $"react {React:0.00} + dial {Dial:0.00} + talk {Talk:0.00} s";
    }

    /// <summary>Where a call is: the witness still reacting (no phone yet: losing sight of the player ends it), dialling, talking.</summary>
    public enum CallStage { Reacting, Dialing, Talking }

    /// <summary>Why a call was stopped before it went through.</summary>
    public enum CallStop
    {
        /// <summary>The player threatened the caller (a gun pointed at them, or up close): they drop the phone.</summary>
        Threatened,
        /// <summary>The caller was hit, knocked down or killed.</summary>
        Hit,
        /// <summary>The caller lost sight of the player before the phone came out.</summary>
        LostSight,
        /// <summary>The host's own reason (the caller went away, a mission ended).</summary>
        Other,
    }

    /// <summary>A call being made now (see <see cref="WantedLevel.Calls"/>).</summary>
    public readonly struct CallInfo
    {
        public readonly Witness Witness;
        public readonly string Kind;
        /// <summary>The crime's place.</summary>
        public readonly WantedPoint Position;
        /// <summary>Host times: the crime, the phone out, the talk begun, the report through.</summary>
        public readonly double Start, PhoneAt, TalkAt, DoneAt;
        /// <summary>Another call about the same crime got through first: this one only adds a little heat.</summary>
        public readonly bool FollowUp;
        public CallInfo(Witness witness, string kind, WantedPoint position, double start, double phoneAt, double talkAt, double doneAt, bool followUp)
        {
            Witness = witness; Kind = kind; Position = position; Start = start; PhoneAt = phoneAt; TalkAt = talkAt; DoneAt = doneAt; FollowUp = followUp;
        }
        public CallStage Stage(double now) => now < PhoneAt ? CallStage.Reacting : now < TalkAt ? CallStage.Dialing : CallStage.Talking;
        /// <summary>0 at the crime, 1 when the report goes through.</summary>
        public double Progress(double now) => DoneAt > Start ? Math.Min(1, Math.Max(0, (now - Start) / (DoneAt - Start))) : 1;
    }

    /// <summary>Someone who can report a crime: a person of the host's crowd, an officer, an alarm.</summary>
    public readonly struct Witness
    {
        /// <summary>The host's id for them (a crowd slot, an officer id, "victim:..."); null is no witness.</summary>
        public readonly string Id;
        /// <summary>Seconds from the crime to the call going through (see <see cref="WitnessRules"/>): <see cref="Call"/>'s total.</summary>
        public readonly double Delay;
        /// <summary>The call's stages (an instant call: the whole delay talking).</summary>
        public readonly CallTimeline Call;
        /// <summary>An officer, a police car or an alarm: always valid when the call goes through.</summary>
        public readonly bool Official;
        /// <summary>False: they saw it but will not call (the host's own reason).</summary>
        public readonly bool CanReport;
        /// <summary>The host's own value, back in <see cref="WantedLevel.ReportPending"/> and its witness check (a crowd generation...).</summary>
        public readonly object Tag;

        public Witness(string id, double delay, bool official = false, bool canReport = true, object tag = null)
            : this(id, CallTimeline.Instant(delay), official, canReport, tag) { }

        /// <summary>A witness whose call goes in stages (<see cref="WitnessRules.Staged"/>).</summary>
        public Witness(string id, CallTimeline call, bool official = false, bool canReport = true, object tag = null)
        {
            Id = id; Call = call; Delay = call.Total; Official = official; CanReport = canReport; Tag = tag;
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
        /// <summary>Whether a witness still reacting (no phone out yet) sees the player; one who has not for
        /// <see cref="WitnessRules.SightGrace"/> makes no call. Null: they always do. Asked only of calls in that stage.</summary>
        public Func<Witness, bool> WitnessSees;
        /// <summary>0.4.0: what the player wears now (an outfit id the host chooses; null: unknown). Part of the description.</summary>
        public string Look;
    }

    /// <summary>The wanted state: clear, searched for, in pursuit (seen or just reported), cooling down (lost).</summary>
    public enum WantedState
    {
        Clear, Search, Pursuit, Cooling,
        /// <summary>0.4.0, knowledge mode: a crime was reported and the police go to where it was; nobody has seen the suspect since.</summary>
        Reported,
    }

    /// <summary>A report that went through.</summary>
    public readonly struct WantedReport
    {
        public readonly string Kind;
        public readonly Witness Witness;
        public readonly double Heat, Time;
        public readonly WantedPoint Position;
        public readonly VehicleDescription Description;
        public readonly double? Heading;
        /// <summary>Another witness of the same crime had got through already: this call only added <see cref="WantedLevel.FollowUpShare"/> of its heat.</summary>
        public readonly bool FollowUp;
        /// <summary>0.4.0: what the witness said the suspect wore (null: they did not see him, or the host does not say).</summary>
        public readonly string Look;
        public WantedReport(string kind, Witness witness, double heat, double time, WantedPoint position, VehicleDescription description, double? heading, bool followUp = false, string look = null)
        {
            Kind = kind; Witness = witness; Heat = heat; Time = time; Position = position; Description = description; Heading = heading; FollowUp = followUp; Look = look;
        }
    }

    /// <summary>
    /// The player's wanted level, ported from the OpenCity browser build (src/systems/wanted/index.js createWantedSystem):
    ///  - A crime with a witness (<see cref="Crime"/>) is pending until the witness's delay is up; then, if the witness can still call,
    ///    its heat is added (capped at 230), the place, the vehicle described and its heading become the last sighting. The first
    ///    <see cref="MaxCallers"/> witnesses who can report a crime call it in (the browser: one); the first call through counts,
    ///    the later ones add <see cref="FollowUpShare"/> of the heat. One pending report per crime kind and witness (gunshots: one
    ///    crime in all), 24 at most.
    ///  - Calls go in stages (0.2.0, <see cref="CallTimeline"/>): a host stops one with <see cref="Cancel"/> (the caller threatened or
    ///    hit) and a caller still reacting who loses sight of the player makes none (<see cref="WantedObservation.WitnessSees"/>).
    ///    A call that went through is never taken back, and an official one cannot be stopped.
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
        /// <summary>A later call about a crime another witness already reported adds this share of its heat.</summary>
        public const double FollowUpShare = 0.15;

        public readonly double QuietSeconds, EscapeRange, CoolRate, RangeScale;
        /// <summary>How many witnesses of one crime call it in (1: the browser's first one only).</summary>
        public int MaxCallers { get; set; } = 1;

        sealed class Group
        {
            public string Kind;
            public bool Reported;
        }

        sealed class Pending
        {
            public string Key, Kind;
            public Group Group;
            public WantedPoint Position;
            public Witness Witness;
            public double Start, PhoneAt, TalkAt, At, Unseen;
            public VehicleDescription Vehicle;
            public double? Heading;
            public string Look;
            public bool Described;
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

        /// <summary>A witness took a crime in and their call will go through at the given time (the host shows them reacting, then on
        /// the phone: their <see cref="Witness.Call"/> has the stages).</summary>
        public event Action<Witness, double> ReportPending;
        /// <summary>A call was stopped before it went through (who, the crime's kind, why).</summary>
        public event Action<Witness, string, CallStop> CallStopped;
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
        /// <summary>The stars once every pending report goes through (what the HUD flashes toward; a crime counts once however many call it in).</summary>
        public int PendingStars
        {
            get
            {
                double h = heat;
                for (int i = 0; i < pending.Count; i++)
                {
                    var g = pending[i].Group;
                    bool first = true;
                    for (int j = 0; j < i && first; j++) if (pending[j].Group == g) first = false;
                    if (first) h += Crimes.HeatOf(g.Kind) * (g.Reported ? FollowUpShare : 1);
                }
                return Crimes.Stars(Math.Min(Crimes.MaxHeat, h));
            }
        }
        /// <summary>Calls stopped so far (threatened, hit, lost sight...).</summary>
        public int StoppedCount { get; private set; }

        /// <summary>The calls being made at the last <see cref="Tick"/>'s time, in the order they were taken (official ones too).</summary>
        public void Calls(List<CallInfo> into)
        {
            foreach (var p in pending)
                into.Add(new CallInfo(p.Witness, p.Kind, p.Position, p.Start, p.PhoneAt, p.TalkAt, p.At, p.Group.Reported));
        }

        /// <summary>Whether <paramref name="witnessId"/> is making a call now, and which (the first if several).</summary>
        public bool TryCall(string witnessId, out CallInfo call)
        {
            foreach (var p in pending)
                if (p.Witness.Id == witnessId)
                {
                    call = new CallInfo(p.Witness, p.Kind, p.Position, p.Start, p.PhoneAt, p.TalkAt, p.At, p.Group.Reported);
                    return true;
                }
            call = default;
            return false;
        }

        /// <summary>
        /// Stops every call <paramref name="witnessId"/> is making (not an official one; one that went through is gone already) for
        /// <paramref name="reason"/>. True when one was stopped. Other witnesses of the same crime still call.
        /// </summary>
        public bool Cancel(string witnessId, CallStop reason)
        {
            if (witnessId == null) return false;
            bool any = false;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (p.Witness.Id != witnessId || p.Witness.Official) continue;
                pending.RemoveAt(i);
                any = true;
                StoppedCount++;
                CallStopped?.Invoke(p.Witness, p.Kind, reason);
            }
            return any;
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
        public double SearchRadius => Knowledge ? (state == WantedState.Search || state == WantedState.Reported ? AreaRadius : 0) : state == WantedState.Search ? searchRadius : 0;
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
            => Crime(kind, position, witnesses, at, vehicle, heading, null, true);

        /// <summary>
        /// 0.4.0: <see cref="Crime(string, WantedPoint, IReadOnlyList{Witness}, double, VehicleDescription, double?)"/> with what the suspect
        /// wore (<paramref name="look"/>, null unknown) and whether the witnesses saw him at all (<paramref name="described"/> false: only the
        /// victim fall, so the report says nothing of him: in knowledge mode neither his car nor his clothes become known).
        /// </summary>
        public bool Crime(string kind, WantedPoint position, IReadOnlyList<Witness> witnesses, double at, VehicleDescription vehicle, double? heading, string look, bool described)
        {
            if (Crimes.HeatOf(kind) <= 0 || witnesses == null) return false;
            if (kind == Crimes.Gunshot) foreach (var p in pending) if (p.Kind == Crimes.Gunshot) return false;
            Group group = null;
            int callers = 0, max = Math.Max(1, MaxCallers);
            foreach (var witness in witnesses)
            {
                if (callers >= max || pending.Count >= MaxPending) break;
                if (witness.Id == null || !witness.CanReport) continue;
                string key = kind + ":" + witness.Id;
                bool doubled = false;
                foreach (var p in pending) if (p.Key == key) { doubled = true; break; }
                // the first witness who can report decides, as in the browser: one already calling this in means no new report
                if (doubled) { if (callers == 0) return false; continue; }
                var call = witness.Call;
                double start = at, phone = start + call.React, talk = phone + call.Dial, done = talk + call.Talk;
                group ??= new Group { Kind = kind };
                pending.Add(new Pending { Key = key, Kind = kind, Group = group, Position = position, Witness = witness, Start = start, PhoneAt = phone, TalkAt = talk, At = done, Vehicle = vehicle, Heading = heading, Look = look, Described = described });
                callers++;
                ReportPending?.Invoke(witness, done);
            }
            return callers > 0;
        }

        /// <summary>
        /// 0.3.0: a crime an officer saw happen to him (resisting arrest, an assault on him): no call, the heat of
        /// <paramref name="kind"/> goes on at once, at least up to <paramref name="atLeastStars"/> stars, and the place is a sighting
        /// (the officer is right there). The stars and the state follow at the next <see cref="Tick"/>. Returns the heat now.
        /// </summary>
        public double Witnessed(string kind, WantedPoint position, double at, int atLeastStars = 0, string officer = "officer")
        {
            double add = Crimes.HeatOf(kind);
            if (add <= 0) return heat;
            bool firstReport = heat < Crimes.StarThresholds[0];
            heat = Math.Min(Crimes.MaxHeat, heat + add);
            if (atLeastStars > 0) heat = Math.Max(heat, Crimes.StarThresholds[Math.Min(atLeastStars, Crimes.MaxStars) - 1]);
            reported++;
            lastCrime = at;
            if (Knowledge) Identify(officer, position, observedVehicle, observedLook, heading, at, true, firstReport);
            else Sighting(position, description, heading, officer, at, firstReport);
            Reported?.Invoke(new WantedReport(kind, new Witness(officer, 0, official: true), heat, at, lastSeen, description, heading, false, look));
            return heat;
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

        // ---- 0.4.0: what the police know (knowledge mode) ------------------------------------------------------------------------

        /// <summary>The area round the last lead starts at this radius (m, times the range scale), grows this much a second unseen, to at most this.</summary>
        public const double AreaStart = 40, AreaGrowth = 0.6, AreaMax = 100;
        /// <summary>The area's centre drifts along the last known heading at this speed (m/s, times the range scale), at most this share of the radius.</summary>
        public const double AreaDrift = 2.5, AreaDriftShare = 0.45;
        /// <summary>An identification is current for this long after the host last reported it (s).</summary>
        public const double IdentifiedHold = 0.35;
        /// <summary>With no unit on the scene the report turns into a search after this long (s).</summary>
        public const double ReportedSeconds = 30;
        /// <summary>Searched for this long (s, times the quiet time) in a description that no longer matches, the trail goes cold even
        /// inside the area. 0.4.1: the clock runs from the start of the search (a unit on the scene, the report gone stale, the
        /// suspect lost from sight, a new lead), not from the report, so the stars do not go before anyone has looked.</summary>
        public const double BrokenQuietFactor = 1.5;

        /// <summary>
        /// 0.4.0 knowledge mode (off: the browser's rules above). What the police know drives the state: a report sends them to where the
        /// crime was (<see cref="WantedState.Reported"/>); only the host's perception identifies the suspect (<see cref="Identify"/>, called
        /// every step an officer keeps him identified: <see cref="WantedState.Pursuit"/>); unseen, the police search the wanted area (a circle
        /// round the last lead that grows slowly and drifts along his last heading: <see cref="WantedState.Search"/>); outside it and unseen
        /// for the quiet time the stars cool (<see cref="WantedState.Cooling"/>). The description has two parts: the car (its model and
        /// paint) and the clothes (<see cref="WantedObservation.Look"/>); in a car he matches by the car, on foot by his clothes
        /// (<see cref="Matches"/>). A car or clothes changed while nobody identifies him break the description; seen doing it, the new car
        /// or clothes become the description. No unit recognises him by range alone: <see cref="WantedObservation.Units"/> is not read.
        /// </summary>
        public bool Knowledge { get; set; }

        string look, observedLook;
        VehicleDescription observedVehicle;
        bool areaKnown;
        WantedPoint areaOrigin;
        double identifiedAt = double.NegativeInfinity, lastLead = double.NegativeInfinity, reportedAt = double.NegativeInfinity, onScene = double.NegativeInfinity;
        double searchSince = double.NegativeInfinity;
        double areaRadius;
        string identifiedBy;

        /// <summary>What the police know the suspect wears (null: unknown).</summary>
        public string Look => heat >= Crimes.StarThresholds[0] ? look : null;
        /// <summary>An officer identifies the suspect now (knowledge mode).</summary>
        public bool Identified => Knowledge && time - identifiedAt <= IdentifiedHold;
        /// <summary>Who identified him last, and when (host seconds).</summary>
        public string IdentifiedBy => identifiedBy;
        public double IdentifiedAt => identifiedAt;
        /// <summary>The last lead: a sighting, a report or a noise heard (host seconds).</summary>
        public double LastLead => lastLead;
        /// <summary>The wanted area's radius (m), 0 with no area.</summary>
        public double AreaRadius => areaKnown && heat >= Crimes.StarThresholds[0] ? areaRadius : 0;
        /// <summary>The wanted area's centre (the last lead drifted along the last heading), null with no area.</summary>
        public WantedPoint? AreaCentre => areaKnown && heat >= Crimes.StarThresholds[0] ? Centre(time) : (WantedPoint?)null;

        /// <summary>Whether <paramref name="p"/> lies in the wanted area.</summary>
        public bool InArea(WantedPoint p) => AreaCentre is WantedPoint c && WantedPoint.Flat(c, p) <= areaRadius;

        WantedPoint Centre(double now)
        {
            if (!heading.HasValue || double.IsNegativeInfinity(lastLead)) return areaOrigin;
            double r = Radius(now);
            double d = Math.Min(AreaDrift * RangeScale * Math.Max(0, now - lastLead), AreaDriftShare * r);
            return new WantedPoint(areaOrigin.X + Math.Sin(heading.Value) * d, areaOrigin.Y, areaOrigin.Z + Math.Cos(heading.Value) * d);
        }

        double Radius(double now) => Math.Min(AreaMax, AreaStart + AreaGrowth * Math.Max(0, now - lastLead)) * RangeScale;

        /// <summary>
        /// Whether someone in <paramref name="vehicle"/> (null on foot) wearing <paramref name="wears"/> matches the description: in a car the
        /// car must be the one described, on foot the clothes. Nothing known matches nothing.
        /// </summary>
        public bool Matches(VehicleDescription vehicle, string wears)
        {
            if (heat < Crimes.StarThresholds[0]) return false;
            if (vehicle != null) return VehicleDescription.Matches(description, vehicle);
            return look != null && wears == look;
        }

        /// <summary>
        /// An officer (<paramref name="observer"/>) identifies the suspect at <paramref name="position"/> now: the police know where he is
        /// (pursuit), the area is centred on him, and the description takes what is seen: the car he is in, and with
        /// <paramref name="seesLook"/> (on foot, or close) his clothes. Call every step the identification holds.
        /// </summary>
        public void Identify(string observer, WantedPoint position, VehicleDescription vehicle, string wears, double? direction, double now, bool seesLook = true)
            => Identify(observer, position, vehicle, wears, direction, now, seesLook, false);

        void Identify(string observer, WantedPoint position, VehicleDescription vehicle, string wears, double? direction, double now, bool seesLook, bool firstReport)
        {
            if (heat < Crimes.StarThresholds[0] && !firstReport) return;
            identifiedAt = now;
            identifiedBy = observer;
            Lead(position, vehicle ?? description, seesLook && wears != null ? wears : look, direction, observer, now, firstReport, report: false);
            if (changedDescription) { changedDescription = false; DescriptionBroken?.Invoke(false); }
            SetState(WantedState.Pursuit);
        }

        /// <summary>A noise the police heard at <paramref name="at"/> while he is wanted and not seen (a shot, a crash): the area moves there.</summary>
        public void Heard(WantedPoint at, double now)
        {
            if (!Knowledge || heat < Crimes.StarThresholds[0] || Identified) return;
            Lead(at, description, look, null, "heard", now, false, report: false);
        }

        /// <summary>A unit got to the reported place: from now on the police search (knowledge mode).</summary>
        public void OnScene(double now)
        {
            if (state == WantedState.Reported) onScene = now;
        }

        /// <summary>The last lead moves to <paramref name="position"/>: the area recentres and starts small again.</summary>
        void Lead(WantedPoint position, VehicleDescription vehicle, string wears, double? direction, string through, double now, bool firstReport, bool report)
        {
            lastSeen = position;
            hasLastSeen = true;
            lastContact = now;
            lastLead = now;
            heading = direction;
            lastObserver = through;
            lastObservedAt = now;
            areaOrigin = position;
            areaKnown = true;
            areaRadius = Radius(now);
            if (report) reportedAt = now;
            bool changed = !SameCar(description, vehicle);
            description = vehicle;
            if (wears != null) look = wears;
            if ((changed || firstReport) && heat >= Crimes.StarThresholds[0]) DescriptionChanged?.Invoke(description, heading);
        }

        static bool SameCar(VehicleDescription a, VehicleDescription b) => a == null ? b == null : VehicleDescription.Matches(a, b);

        void Know(double now, double dt, WantedObservation seen)
        {
            observedVehicle = seen.Vehicle;
            observedLook = seen.Look;
            bool contact = now - identifiedAt <= IdentifiedHold;
            areaRadius = Radius(now);
            bool matches = Matches(seen.Vehicle, seen.Look);
            bool known = description != null || look != null;
            bool broken = !contact && known && !matches;
            if (broken != changedDescription)
            {
                changedDescription = broken;
                DescriptionBroken?.Invoke(broken);
            }
            if (contact) { SetState(WantedState.Pursuit); return; }
            double unseen = now - lastLead;
            bool outside = WantedPoint.Flat(seen.Position, Centre(now)) > areaRadius;
            bool reported = reportedAt >= identifiedAt && onScene < reportedAt && now - reportedAt < ReportedSeconds;
            if (reported) searchSince = double.PositiveInfinity;
            else if (state == WantedState.Reported || state == WantedState.Pursuit || searchSince < lastLead || double.IsPositiveInfinity(searchSince)) searchSince = now;
            bool lost = unseen >= QuietSeconds && (outside || changedDescription && now - searchSince >= QuietSeconds * BrokenQuietFactor);
            if (lost)
            {
                SetState(WantedState.Cooling);
                heat = Math.Max(0, heat - CoolRate * (changedDescription ? 2 : 1) * dt);
            }
            else SetState(reported ? WantedState.Reported : WantedState.Search);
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
                if (now < report.At)
                {
                    // still reacting, no phone out: out of their sight long enough, they make no call
                    if (now < report.PhoneAt && !report.Witness.Official && seen?.WitnessSees != null)
                    {
                        report.Unseen = seen.WitnessSees(report.Witness) ? 0 : report.Unseen + dt;
                        if (report.Unseen >= WitnessRules.SightGrace)
                        {
                            pending.RemoveAt(i);
                            StoppedCount++;
                            CallStopped?.Invoke(report.Witness, report.Kind, CallStop.LostSight);
                            continue;
                        }
                    }
                    i++;
                    continue;
                }
                pending.RemoveAt(i);
                if (!report.Witness.Official && seen?.ValidWitness != null && !seen.ValidWitness(report.Witness)) continue;
                bool followUp = report.Group.Reported;
                report.Group.Reported = true;
                bool firstReport = heat < Crimes.StarThresholds[0];
                heat = Math.Min(Crimes.MaxHeat, heat + Crimes.HeatOf(report.Kind) * (followUp ? FollowUpShare : 1));
                reported++;
                if (!followUp)
                {
                    lastCrime = now;
                    if (Knowledge) Lead(report.Position, report.Described ? report.Vehicle : description, report.Described ? report.Look : null, report.Described ? report.Heading : null, report.Witness.Id, now, firstReport, report: true);
                    else Sighting(report.Position, report.Vehicle, report.Heading, report.Witness.Id, now, firstReport);
                }
                Reported?.Invoke(new WantedReport(report.Kind, report.Witness, heat, now, lastSeen, description, heading, followUp, report.Described ? report.Look : null));
            }
            if (Knowledge) { if (heat >= Crimes.StarThresholds[0] && seen != null && seen.HasPosition) Know(now, dt, seen); }
            else if (heat >= Crimes.StarThresholds[0] && seen != null && seen.HasPosition)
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
            look = null;
            areaKnown = false;
            identifiedAt = lastLead = reportedAt = onScene = searchSince = double.NegativeInfinity;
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
