using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>
    /// All cover numbers (COVER_PLAN §4.1). The C# field initialisers are the defaults; <c>Runtime/Data/cover.data.json</c>
    /// holds the same values as data (a test keeps them identical). Every value an open owner question (COVER_PLAN §14)
    /// decides is listed in <see cref="CoverQuestions"/> with the plan's recommended default.
    /// Cosine thresholds are literal constants (no trig in the core).
    /// </summary>
    public sealed class CoverConfig
    {
        public string schema = "gamesystems.cover.v1";

        public Dictionary<string, Posture> postures = new Dictionary<string, Posture>(StringComparer.Ordinal)
        {
            ["stand"] = new Posture { eye = 1.60, head = 1.70, chest = 1.20, damageMul = 1.0 },
            ["crouch"] = new Posture { eye = 1.05, head = 1.12, chest = 0.80, damageMul = 0.8 },
            ["low-hide"] = new Posture { eye = 0.85, head = 0.92, chest = 0.62, damageMul = 1.0 },
            ["high-hide"] = new Posture { eye = 1.60, head = 1.70, chest = 1.20, damageMul = 1.0 },
            ["pop"] = new Posture { eye = 1.50, head = 1.60, chest = 1.15, damageMul = 0.6 },
            ["lean"] = new Posture { eye = 1.55, head = 1.65, chest = 1.15, damageMul = 0.5, lateral = 0.42 },
            ["blind"] = new Posture { eye = 0.85, head = 0.92, chest = 0.62, damageMul = 0.15, handsAboveLip = 0.15 },
        };

        public Heights heights = new Heights();
        public Generation generation = new Generation();
        public Sources sources = new Sources();
        public Reservation reservation = new Reservation();
        public PlayerSettings player = new PlayerSettings();
        public CameraSettings camera = new CameraSettings();
        public NpcSettings npc = new NpcSettings();
        public Hud hud = new Hud();

        public Dictionary<string, TierSettings> tiers = new Dictionary<string, TierSettings>(StringComparer.Ordinal)
        {
            ["MINIMAL"] = new TierSettings { keepFraction = 0.375, k = 4, validateRays = 0, peekRays = 0, coverRaysPerTick = 0, ringFallback = false, replanS = 2.0, anim = "swap", handIK = false, tactics = new[] { "hold", "peek", "retreat", "flush" }, civiliansDuck = false, secondaryThreats = false, dashScanHz = 4 },
            ["LOW"] = new TierSettings { keepFraction = 0.5, k = 6, validateRays = 1, peekRays = 0, coverRaysPerTick = 2, ringFallback = false, replanS = 1.5, anim = "blend", handIK = false, tactics = new[] { "hold", "peek", "retreat", "flush", "bound" }, civiliansDuck = true, secondaryThreats = false, dashScanHz = 8 },
            ["MEDIUM"] = new TierSettings { keepFraction = 0.75, k = 8, validateRays = 4, peekRays = 0, coverRaysPerTick = 6, ringFallback = true, replanS = 1.0, anim = "additive", handIK = false, tactics = new[] { "hold", "peek", "retreat", "flush", "bound", "flank", "suppress" }, civiliansDuck = true, secondaryThreats = false, dashScanHz = 10 },
            ["HIGH"] = new TierSettings { keepFraction = 1.0, k = 12, validateRays = 4, peekRays = 1, coverRaysPerTick = 12, ringFallback = true, replanS = 0.7, anim = "additive", handIK = true, tactics = new[] { "hold", "peek", "retreat", "flush", "bound", "flank", "suppress", "perimeter" }, civiliansDuck = true, secondaryThreats = true, dashScanHz = 10 },
        };

        public static readonly string[] TierOrder = { "MINIMAL", "LOW", "MEDIUM", "HIGH" };

        public Posture Posture(string name) => postures.TryGetValue(name, out var p) ? p : throw new KeyNotFoundException($"cover: no posture '{name}'");

        public TierSettings Tier(string name) => tiers.TryGetValue(name, out var t) ? t : throw new KeyNotFoundException($"cover: no tier '{name}'");

        /// <summary>The keep fraction of a tier; lodDetail 'balanced' moves it down one tier step (COVER_PLAN §4.1).</summary>
        public double KeepFraction(string tier, bool balanced = false)
        {
            int i = Array.IndexOf(TierOrder, tier);
            if (i < 0) throw new KeyNotFoundException($"cover: no tier '{tier}'");
            if (balanced && i > 0) i--;
            return Tier(TierOrder[i]).keepFraction;
        }

        /// <summary>The lowest lip (above the slot floor) that hides a low-hide head with clearance: 0.92 + 0.10 = 1.02 m.</summary>
        public double LowLip => Posture("low-hide").head + heights.lipClearance;
        /// <summary>The lowest lip that hides a standing (high-hide) head with clearance: 1.70 + 0.10 = 1.80 m.</summary>
        public double HighLip => Posture("high-hide").head + heights.lipClearance;

        /// <summary>Loads a config: the defaults, then every key of <paramref name="json"/> on top (unknown keys throw).</summary>
        public static CoverConfig Load(string json)
        {
            var c = new CoverConfig();
            if (!string.IsNullOrEmpty(json)) CoverJson.Bind(c, CoverJson.Parse(json));
            if (c.schema != "gamesystems.cover.v1") throw new FormatException($"cover: schema '{c.schema}' is not gamesystems.cover.v1");
            return c;
        }
    }

    public sealed class Posture
    {
        public double eye, head, chest, damageMul = 1.0, lateral, handsAboveLip;
    }

    public sealed class Heights
    {
        public double ignoreBelow = 0.85, lipClearance = 0.10, lowMax = 1.35;
        /// <summary>Sources pitched more than this many radians (5°) are dropped. Radians, so no trig is needed.</summary>
        public double maxPitch = 0.08726646259971647;
        public double baseMaxAboveFloor = 0.30, poleMax = 0.45, vaultTop = 1.15, vaultDepth = 1.2;
        /// <summary>The player and NPC capsule (it stays standing height when crouched, COVER_PLAN §2).</summary>
        public double capsuleHeight = 1.76, capsuleRadius = 0.30;
        /// <summary>Boxes lower than this above the floor never block standing (kerbs).</summary>
        public double stepHeight = 0.30;
    }

    public sealed class Generation
    {
        public double wallOffset = 0.42, minRail = 0.8;
        public double panelMergeGap = 0.30, panelMergeCos = 0.9993908270190958, panelMergeHeight = 0.10, panelMergeOffset = 0.05;
        public double mergeCos = 0.9945218953682733, mergeGap = 0.30, mergeOffset = 0.15;
        public double clipInflate = 0.30, cornerProbe = 0.6, endInset = 0.30;
        public double slotSpacing = 1.5, highWallSlotEvery = 4.0;
        public double subCell = 24;
        /// <summary>Maximum NPC slots per 24 m sub-cell (corners and ends first, then props and cars, then low and high mid-rail).</summary>
        public int subCellCap = 160;
        public double maskRadius = 3.0;
        public MaskLevel maskLevel = new MaskLevel { range = 4, eye = 1.6 };
        public MaskLevel maskElevated = new MaskLevel { range = 12, eye = 2.6 };
        public double exactRange = 8, exactRise = 0.5;
        /// <summary>A slot's peek points exist for ends within this distance (the lean auto-slide reach).</summary>
        public double peekReach = 1.2;
        /// <summary>Spatial grid cell size (m).</summary>
        public double cell = 8;
    }

    public sealed class MaskLevel { public double range, eye; }

    public sealed class Sources
    {
        /// <summary>Use of a city box kind: "auto" (cover from its height), "conceal" (sight only), "blocker" (clips, never cover), "none".</summary>
        public string building = "auto", structure = "auto", shopSolid = "auto", highwayBarrier = "auto", wall = "auto";

        public Dictionary<string, string> props = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["crate_stack"] = "auto", ["barrier"] = "auto", ["dumpster"] = "auto", ["planter_tall"] = "auto", ["utility_box"] = "auto",
            ["bin"] = "conceal", ["bench"] = "none", ["fence"] = "conceal", ["hydrant"] = "none", ["lamp"] = "blocker",
            ["bollard"] = "blocker", ["signal"] = "blocker",
        };

        public VehicleSourceSettings vehicle = new VehicleSourceSettings();
    }

    public sealed class VehicleSourceSettings
    {
        /// <summary>Cars are cover and stop bullets (pending Q4; recommended yes on every tier).</summary>
        public bool blocksBullets = true;
        /// <summary>The cabin (glass) box stops bullets like the bullet trace does today (pending Q4; recommended yes for v1).</summary>
        public bool glassStopsBullets = true;
        public string[] templates = { "doorL", "doorR", "wheelFL", "wheelRL", "wheelFR", "wheelRR", "nose", "tail" };
        public double[] fallbackDims = { 1.85, 1.45, 4.5 };
        public double restSpeed = 0.3, restTime = 0.5, dropSpeed = 0.5, remaskMove = 0.3, dropMove = 2.5, engineBlockBonus = 0.15;
    }

    public sealed class Reservation
    {
        public double ttl = 8.0, neighbourRadius = 0.9, playerRadius = 1.2;
    }

    public sealed class PlayerSettings
    {
        /// <summary>"tap": a press enters and a press leaves; "hold": in cover while the button is held (pending Q2; recommended tap).</summary>
        public string entryMode = "tap";
        /// <summary>Enter low cover without a press when in combat and walking into it (pending Q3; recommended false).</summary>
        public bool autoCrouch = false;
        public double autoCrouchRadius = 0.8;
        public Abilities abilities = new Abilities();
        public Entry entry = new Entry();
        public Snap snap = new Snap();
        public Slide slide = new Slide();
        public Exit exit = new Exit();
        public Pop pop = new Pop();
        public Lean lean = new Lean();
        public Blind blind = new Blind();
        /// <summary>Firing reveals the player to NPC sight for this long (pending Q6).</summary>
        public double exposeAfterFireS = 1.5;
        public Dash dash = new Dash();
        public Vault vault = new Vault();
        public Wrap wrap = new Wrap();
        public double staggerS = 0.3;
    }

    /// <summary>Movement abilities in cover; rules never depend on tier (pending Q8; recommended all on, every tier).</summary>
    public sealed class Abilities { public bool dash = true, vault = true, wrap = true; }
    public sealed class Entry { public double radius = 2.0, coneCos = 0.7071067811865476, facingDot = -0.3, bufferS = 0.2; }
    public sealed class Snap { public double shortRange = 1.2, shortS = 0.18, longSpeed = 6.5, longMaxS = 0.35, slamSpeed = 4.5, slamPoseS = 0.12; }
    public sealed class Slide { public double low = 1.8, high = 2.2, accelS = 0.08, endStop = 0.25, edgeZone = 0.35; }
    public sealed class Exit { public double pull = 0.6, pullS = 0.2, exitS = 0.15, reentryS = 0.3; }
    public sealed class Pop { public double inS = 0.14, outS = 0.12, autoRaiseStep = 0.1, autoRaiseMax = 0.3; }
    public sealed class Lean { public double inS = 0.16, autoSlideToEdge = 1.2; }
    public sealed class Blind
    {
        public double spreadMul = 3.5, recoilMul = 1.5, holdS = 0.6;
        /// <summary>The hands stay exposed during blind fire (pending Q7; recommended yes, at the blind posture's 0.15 damage).</summary>
        public bool handsExposed = true;
    }
    public sealed class Dash { public double range = 10, coneCos = 0.9659258262890683, speed = 6.5, slideInLast = 1.2; }
    public sealed class Vault { public double durationS = 0.55; public int sweepSteps = 8; public double clearance = 0.05; }
    public sealed class Wrap { public double holdS = 0.3, durationS = 0.45; }

    public sealed class CameraSettings
    {
        public Framing low = new Framing { boom = 3.4, lift = -0.40, shoulder = 0.82 };
        public Framing high = new Framing { boom = 3.2, lift = 0.0, shoulder = 0.95, edgeShoulder = 1.15 };
        public Framing lean = new Framing { boom = 2.45, lift = 0.0, shoulder = 1.2 };
        public Framing pop = new Framing { boom = 2.45, lift = 0.0, shoulder = 0.82 };
        public double shoulderBlendS = 0.25, yawAssistDegPerS = 90, yawAssistIdleS = 0.5, dashFovKickDeg = 4;
    }

    public sealed class Framing { public double boom, lift, shoulder, edgeShoulder; }

    public sealed class NpcSettings
    {
        public double maxRadius = 14, retreatRadius = 18, minThreatDistance = 4, hysteresis = 0.15, recheckS = 0.5,
            validateEveryS = 1.0, threatMoveReplan = 2.5, civilianDuckRadius = 6, lowCoverEye = 0.85;
        /// <summary>A hidden player becomes a "player in cover" belief after this long (pending Q6).</summary>
        public double flushAfterS = 6;
        public double shotFiredGapS = 0.15;
        /// <summary>A slot is on the threat's far side when dot(normal, toThreat) is below this (cos 110°).</summary>
        public double coverSideDot = -0.34;
        public int gatherMax = 48;
        public double allyLineClear = 1.0, retreatExtra = 2.0;
        public double maxPathRatio = 1.8, pathSlack = 2.0, pathThreatClear = 3.0;
    }

    /// <summary>When the HUD shows a cover prompt (pending Q14; recommended: only in combat, within 2 m of a valid rail).</summary>
    public sealed class Hud
    {
        /// <summary>"combat" (wanted &gt; 0 or a firearm drawn), "always" or "never".</summary>
        public string promptPolicy = "combat";
        public double promptRadius = 2.0;
    }

    public sealed class TierSettings
    {
        public double keepFraction;
        public int k, validateRays, peekRays, coverRaysPerTick;
        public bool ringFallback;
        public double replanS;
        public string anim;
        public bool handIK;
        public string[] tactics;
        public bool civiliansDuck, secondaryThreats;
        public double dashScanHz;

        public bool Has(string tactic) => Array.IndexOf(tactics, tactic) >= 0;
    }
}
