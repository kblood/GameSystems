using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    public enum CoverState { Free, Enter, Attached, Pop, Lean, Blind, Dash, Vault, Wrap, Exit, Stagger }

    /// <summary>One tick of player input, already resolved to world space (the key binding is the engine's job, question 1).</summary>
    public struct CoverIntents
    {
        /// <summary>The Cover action went down this tick.</summary>
        public bool CoverPressed;
        /// <summary>The Cover action is held (used by entryMode "hold").</summary>
        public bool CoverHeld;
        /// <summary>Camera-relative move intent in world xz, magnitude 0..1.</summary>
        public double MoveX, MoveZ;
        /// <summary>Camera forward in world xz (unit).</summary>
        public double CamX, CamZ;
        public bool Aim, Fire, Jump, Sprint;
        /// <summary>Wanted above 0 or a firearm drawn (HUD prompt policy and auto-crouch).</summary>
        public bool InCombat;
        /// <summary>Swimming, driving, riding, airborne, melee, ragdoll: cover is not available and any cover state exits.</summary>
        public bool Unavailable;
    }

    /// <summary>The reducer's whole state; plain data, so it can be saved, copied and replayed.</summary>
    public sealed class PlayerCoverState
    {
        public CoverState State = CoverState.Free;
        public string RailId, SlotId, LastRailId, TargetRailId;
        public double Now, T, Speed, X, Y, Z;
        public int Side = 1;
        public double Timer, Duration, PullTimer, BufferTimer, WrapHold, DashScanTimer, ReentryUntil = double.NegativeInfinity;
        public double FromX, FromZ, ToX, ToZ, TargetT;
        public double PopAmount, LeanAmount, AutoRaise;
        public double LastShotAt = double.NegativeInfinity, BlindUntil = double.NegativeInfinity;
        public string DashRailId;
        public double DashT;
    }

    /// <summary>What the engine reads each tick (COVER_PLAN §4.3 PlayerFrame).</summary>
    public sealed class PlayerFrame
    {
        public CoverState State;
        public string RailId, SlotId, PromptRailId, DashTargetRailId;
        public bool PromptConceal;
        public double T, AnchorX, AnchorY, AnchorZ, Tx, Tz, Nx, Nz, Lean, Pop;
        public string Posture = "stand";
        public int Side;
        public bool Crouch, AtEdge, AimBlocked;
        public Framing Camera;
        public double CameraShoulder;
        public string WeaponMode = "free";
        public double SpreadMul = 1, RecoilMul = 1;
        public ExposureResult Exposure;
        public readonly List<string> Events = new List<string>();
    }

    /// <summary>
    /// The player's cover controller (COVER_PLAN §6.2) as a pure reducer over fixed ticks: FREE → ENTER → ATTACHED ⇄
    /// POP | LEAN | BLIND, ATTACHED → DASH → ENTER, ATTACHED → VAULT → FREE, ATTACHED → WRAP → ATTACHED, ATTACHED → EXIT →
    /// FREE, any → STAGGER → FREE. Rail queries run only on a press, a buffered press, the dash scan (by tier rate), the
    /// HUD prompt (by policy) and a wrap; FREE without a press is one early return. Open-question choices (entry mode,
    /// auto-crouch, abilities, blind-fire exposure, prompt policy) come from config.
    /// </summary>
    public sealed class PlayerCoverController
    {
        readonly CoverStore store;
        readonly CoverConfig cfg;
        readonly TierSettings tier;
        readonly List<Rail> rails = new List<Rail>();
        readonly List<Slot> slots = new List<Slot>();
        public string Owner = "player";

        public PlayerCoverController(CoverStore store, string tierName = "HIGH")
        {
            this.store = store;
            cfg = store.Config;
            tier = cfg.Tier(tierName);
        }

        /// <summary>Advances one tick. (px, py, pz) is the player's floor position, (vx, vz) its velocity, both from physics.</summary>
        public PlayerFrame Step(PlayerCoverState s, in CoverIntents i, double px, double py, double pz, double vx, double vz, double dt)
        {
            s.Now += dt;
            var f = new PlayerFrame();
            var pl = cfg.player;
            if (s.State != CoverState.Free && i.Unavailable) { Leave(s, f, "blocked", stagger: false, immediate: true); }
            if (i.Fire) s.LastShotAt = s.Now;

            switch (s.State)
            {
                case CoverState.Free: StepFree(s, i, px, py, pz, vx, vz, dt, f); break;
                case CoverState.Enter: StepEnter(s, i, dt, f); break;
                case CoverState.Attached:
                case CoverState.Pop:
                case CoverState.Lean:
                case CoverState.Blind: StepAttached(s, i, dt, f); break;
                case CoverState.Dash: StepDash(s, i, dt, f); break;
                case CoverState.Vault: StepTimed(s, dt, f, CoverState.Free, "landed"); break;
                case CoverState.Wrap: StepTimed(s, dt, f, CoverState.Attached, "wrapped"); break;
                case CoverState.Exit: StepTimed(s, dt, f, CoverState.Free, "free"); break;
                case CoverState.Stagger: StepTimed(s, dt, f, CoverState.Free, "free"); break;
            }
            Fill(s, i, f, px, py, pz);
            return f;
        }

        // ---- FREE ------------------------------------------------------------------------------------------------------

        void StepFree(PlayerCoverState s, in CoverIntents i, double px, double py, double pz, double vx, double vz, double dt, PlayerFrame f)
        {
            var pl = cfg.player;
            if (i.Unavailable) { s.BufferTimer = 0; return; }
            bool press = i.CoverPressed;
            if (s.BufferTimer > 0) s.BufferTimer -= dt;
            bool auto = !press && pl.autoCrouch && i.InCombat;
            if (!press && s.BufferTimer <= 0 && !auto)
            {
                if (PromptOn(i)) Prompt(f, px, pz);
                return;
            }
            double dx = i.MoveX, dz = i.MoveZ, ml = CoverMath.Len(dx, dz);
            if (ml < 0.1) { dx = i.CamX; dz = i.CamZ; ml = CoverMath.Len(dx, dz); }
            if (ml > 0) { dx /= ml; dz /= ml; }
            var rail = FindRail(s, px, pz, dx, dz, auto ? pl.autoCrouchRadius : pl.entry.radius, auto);
            if (rail == null)
            {
                if (press)
                {
                    double speed = CoverMath.Len(vx, vz);
                    if (speed > 2.0) { s.BufferTimer = pl.entry.bufferS; f.Events.Add("buffered"); }
                    else f.Events.Add("nocover");
                }
                return;
            }
            s.BufferTimer = 0;
            BeginEnter(s, rail, px, py, pz, CoverMath.Len(vx, vz), f);
        }

        bool PromptOn(in CoverIntents i) =>
            cfg.hud.promptPolicy == "always" || (cfg.hud.promptPolicy == "combat" && i.InCombat);

        void Prompt(PlayerFrame f, double px, double pz)
        {
            store.RailsNear(px, pz, cfg.hud.promptRadius, rails);
            if (rails.Count == 0) return;
            f.PromptRailId = rails[0].Id;
            f.PromptConceal = rails[0].Cls == RailClass.Conceal;
        }

        /// <summary>The entry search (on a press, 0 rays): rails within reach and ±45° of the move (or camera) direction, facing the player; score = distance + 0.6 × angle.</summary>
        public Rail FindRail(PlayerCoverState s, double px, double pz, double dx, double dz, double radius, bool lowOnly = false)
        {
            var e = cfg.player.entry;
            store.RailsNear(px, pz, radius, rails);
            Rail best = null;
            double bestScore = double.PositiveInfinity;
            foreach (var r in rails)
            {
                if (r.Id == s.LastRailId && s.Now < s.ReentryUntil) continue;
                if (lowOnly && r.Cls != RailClass.Low) continue;
                if (dx * r.Nx + dz * r.Nz > e.facingDot) continue;
                double wx = r.Ax - r.Nx * cfg.generation.wallOffset, wz = r.Az - r.Nz * cfg.generation.wallOffset;
                if ((px - wx) * r.Nx + (pz - wz) * r.Nz <= 0) continue; // behind the wall
                double t = Clamp(r.Project(px, pz), Lo(r), Hi(r));
                r.PointAt(t, out double qx, out double qz);
                double tx = qx - px, tz = qz - pz, d = CoverMath.Len(tx, tz);
                if (d > radius) continue;
                double cos = d < 0.3 ? 1 : (tx * dx + tz * dz) / d;
                if (cos < e.coneCos) continue;
                // 0.6 × angle, with the angle approximated from its cosine (exact at 0 and at the 45° cone edge; no trig).
                double score = d + 0.6 * (1 - cos) * (0.7853981633974483 / (1 - e.coneCos));
                if (score < bestScore - 1e-12) { bestScore = score; best = r; }
            }
            return best;
        }

        void BeginEnter(PlayerCoverState s, Rail r, double px, double py, double pz, double speed, PlayerFrame f)
        {
            var sn = cfg.player.snap;
            s.RailId = r.Id;
            s.T = Clamp(r.Project(px, pz), Lo(r), Hi(r));
            r.PointAt(s.T, out double qx, out double qz);
            double d = CoverMath.Len(qx - px, qz - pz);
            s.FromX = px; s.FromZ = pz; s.ToX = qx; s.ToZ = qz; s.Y = r.Y;
            s.X = px; s.Z = pz;
            s.Duration = d <= sn.shortRange ? sn.shortS : Math.Min(d / sn.longSpeed, sn.longMaxS);
            s.Timer = 0;
            s.Speed = 0;
            s.PopAmount = s.LeanAmount = s.AutoRaise = 0;
            s.State = CoverState.Enter;
            f.Events.Add("enter");
            if (speed >= sn.slamSpeed) f.Events.Add("slam");
            if (s.Duration <= 0) { s.State = CoverState.Attached; f.Events.Add("attached"); }
            ReserveNearest(s, r);
        }

        void StepEnter(PlayerCoverState s, in CoverIntents i, double dt, PlayerFrame f)
        {
            var r = store.Rail(s.RailId);
            if (!store.RailValid(r)) { Leave(s, f, "compromised", stagger: true); return; }
            s.Timer += dt;
            double u = s.Duration > 0 ? Math.Min(1, s.Timer / s.Duration) : 1;
            double e = 1 - (1 - u) * (1 - u) * (1 - u); // ease-out, no overshoot
            s.X = s.FromX + (s.ToX - s.FromX) * e;
            s.Z = s.FromZ + (s.ToZ - s.FromZ) * e;
            if (u >= 1) { s.State = CoverState.Attached; s.X = s.ToX; s.Z = s.ToZ; f.Events.Add("attached"); }
        }

        // ---- ATTACHED and its sub-states --------------------------------------------------------------------------------

        void StepAttached(PlayerCoverState s, in CoverIntents i, double dt, PlayerFrame f)
        {
            var pl = cfg.player;
            var r = store.Rail(s.RailId);
            if (!store.RailValid(r)) { Leave(s, f, "compromised", stagger: true); return; }
            bool tap = pl.entryMode != "hold";
            if ((tap && i.CoverPressed) || (!tap && !i.CoverHeld)) { Leave(s, f, "exit", stagger: false); return; }

            double tx = r.Tx, tz = r.Tz;
            double along = i.MoveX * tx + i.MoveZ * tz, away = i.MoveX * r.Nx + i.MoveZ * r.Nz;
            if (i.Sprint && away > 0.3) { Leave(s, f, "exit", stagger: false); return; }
            s.PullTimer = away >= pl.exit.pull ? s.PullTimer + dt : 0;
            if (s.PullTimer >= pl.exit.pullS) { Leave(s, f, "exit", stagger: false); return; }

            double len = r.Length;
            bool edgeA = r.EndA != EndKind.Concave && s.T - 0 <= pl.slide.edgeZone;
            bool edgeB = r.EndB != EndKind.Concave && len - s.T <= pl.slide.edgeZone;
            bool high = r.Cls == RailClass.High;

            // Vault: a vaultable low rail, forward input and jump.
            if (s.State == CoverState.Attached && i.Jump && -away >= 0.5 && r.Vaultable && pl.abilities.vault)
            {
                if (TryVault(s, r, f)) return;
                f.Events.Add("vault_refused");
            }
            // Dash: jump with a marked rail.
            if (s.State == CoverState.Attached && i.Jump && pl.abilities.dash && s.DashRailId != null && -away < 0.5)
            {
                var dashRail = store.Rail(s.DashRailId);
                if (store.RailValid(dashRail))
                {
                    Release(s);
                    s.State = CoverState.Dash;
                    s.LastRailId = s.RailId;
                    s.RailId = dashRail.Id;
                    s.T = s.DashT;
                    dashRail.PointAt(s.T, out s.ToX, out s.ToZ);
                    s.Y = dashRail.Y;
                    f.Events.Add("dash");
                    return;
                }
            }

            // Aim and fire sub-states.
            if (i.Aim)
            {
                if (!high)
                {
                    if (s.State != CoverState.Pop) { s.State = CoverState.Pop; f.Events.Add("pop"); }
                }
                else if (edgeA || edgeB)
                {
                    if (s.State != CoverState.Lean) { s.State = CoverState.Lean; s.Side = edgeB ? 1 : -1; f.Events.Add("lean"); }
                }
                else
                {
                    s.State = CoverState.Attached;
                    // Within reach of an open end: slide there first; otherwise aim normally and the barrel check blocks.
                    double toA = r.EndA != EndKind.Concave ? s.T : double.PositiveInfinity, toB = r.EndB != EndKind.Concave ? len - s.T : double.PositiveInfinity;
                    double near = Math.Min(toA, toB);
                    if (near <= pl.lean.autoSlideToEdge) along = toB <= toA ? 1 : -1;
                    else f.AimBlocked = true;
                }
            }
            else if (i.Fire || s.Now < s.BlindUntil)
            {
                if (i.Fire) s.BlindUntil = s.Now + pl.blind.holdS;
                if (s.State != CoverState.Blind) { s.State = CoverState.Blind; f.Events.Add("blind"); }
            }
            else s.State = CoverState.Attached;

            // Pop and lean amounts.
            s.PopAmount = Approach(s.PopAmount, s.State == CoverState.Pop ? 1 : 0, dt / (s.State == CoverState.Pop ? pl.pop.inS : pl.pop.outS));
            s.LeanAmount = Approach(s.LeanAmount, s.State == CoverState.Lean ? 1 : 0, dt / pl.lean.inS);
            if (s.State == CoverState.Pop)
            {
                // Auto-raise when the lip blocks the barrel.
                double muzzle = r.Y + (cfg.Posture("pop").eye + cfg.Posture("pop").chest) / 2 + 0.05 + s.AutoRaise;
                if (muzzle < r.Top + 0.05 && s.AutoRaise < pl.pop.autoRaiseMax) s.AutoRaise = Math.Min(pl.pop.autoRaiseMax, s.AutoRaise + pl.pop.autoRaiseStep);
                f.AimBlocked = r.Y + (cfg.Posture("pop").eye + cfg.Posture("pop").chest) / 2 + 0.05 + s.AutoRaise < r.Top + 0.05;
            }
            else s.AutoRaise = 0;

            // Slide (not while popped, leaning or blind-firing).
            double max = high ? pl.slide.high : pl.slide.low;
            double target = s.State == CoverState.Attached ? Clamp(along, -1, 1) * max : 0;
            double accel = max / pl.slide.accelS;
            s.Speed = Approach(s.Speed, target, accel * dt);
            double lo = Lo(r), hi = Hi(r);
            s.T = Clamp(s.T + s.Speed * dt, lo, hi);
            if ((s.T <= lo && s.Speed < 0) || (s.T >= hi && s.Speed > 0)) s.Speed = 0;
            if (Math.Abs(s.Speed) > 0.05) s.Side = s.Speed > 0 ? 1 : -1;
            if (edgeB && s.State != CoverState.Lean) s.Side = 1;
            else if (edgeA && s.State != CoverState.Lean) s.Side = -1;
            f.AtEdge = edgeA || edgeB;
            r.PointAt(s.T, out s.X, out s.Z);
            if (s.State == CoverState.Lean)
            {
                double ox = s.Side > 0 ? tx : -tx, oz = s.Side > 0 ? tz : -tz;
                double lat = cfg.Posture("lean").lateral * s.LeanAmount;
                if (s.Side > 0) { s.X = r.Bx + ox * lat; s.Z = r.Bz + oz * lat; s.T = len; }
                else { s.X = r.Ax + ox * lat; s.Z = r.Az + oz * lat; s.T = 0; }
            }
            s.Y = r.Y;

            // Wrap: hold into a convex end.
            if (pl.abilities.wrap && s.State == CoverState.Attached && ((edgeB && r.EndB == EndKind.Convex && along > 0.5 && s.T >= hi - 1e-9) || (edgeA && r.EndA == EndKind.Convex && along < -0.5 && s.T <= lo + 1e-9)))
            {
                s.WrapHold += dt;
                if (s.WrapHold >= pl.wrap.holdS) { s.WrapHold = 0; if (TryWrap(s, r, along > 0, f)) return; }
            }
            else s.WrapHold = 0;

            // Dash marker scan at the tier's rate.
            if (pl.abilities.dash)
            {
                s.DashScanTimer -= dt;
                if (s.DashScanTimer <= 0)
                {
                    s.DashScanTimer = 1.0 / Math.Max(1e-6, tier.dashScanHz);
                    ScanDash(s, r, i.CamX, i.CamZ);
                }
            }
            ReserveNearest(s, r);
        }

        void ScanDash(PlayerCoverState s, Rail current, double cx, double cz)
        {
            var d = cfg.player.dash;
            s.DashRailId = null;
            double cl = CoverMath.Len(cx, cz);
            if (cl <= 0) return;
            cx /= cl; cz /= cl;
            store.RailsNear(s.X, s.Z, d.range, rails);
            double best = double.PositiveInfinity;
            foreach (var r in rails)
            {
                if (r.Id == current.Id) continue;
                if (cx * r.Nx + cz * r.Nz > cfg.player.entry.facingDot) continue;
                double t = Clamp(r.Project(s.X, s.Z), Lo(r), Hi(r));
                r.PointAt(t, out double qx, out double qz);
                double tx = qx - s.X, tz = qz - s.Z, dist = CoverMath.Len(tx, tz);
                if (dist < cfg.player.snap.shortRange || dist > d.range) continue;
                if ((tx * cx + tz * cz) / dist < d.coneCos) continue;
                if (!store.PathClear(s.X, s.Z, qx, qz, s.Y)) continue;
                if (dist < best) { best = dist; s.DashRailId = r.Id; s.DashT = t; }
            }
        }

        void StepDash(PlayerCoverState s, in CoverIntents i, double dt, PlayerFrame f)
        {
            var r = store.Rail(s.RailId);
            if (!store.RailValid(r)) { Leave(s, f, "compromised", stagger: true); return; }
            double dx = s.ToX - s.X, dz = s.ToZ - s.Z, d = CoverMath.Len(dx, dz);
            double step = cfg.player.dash.speed * dt;
            if (d <= cfg.player.dash.slideInLast || d <= step)
            {
                BeginEnter(s, r, s.X, s.Y, s.Z, cfg.player.dash.speed, f);
                return;
            }
            s.X += dx / d * step;
            s.Z += dz / d * step;
        }

        bool TryVault(PlayerCoverState s, Rail r, PlayerFrame f)
        {
            var v = cfg.player.vault;
            double reach = 2 * cfg.generation.wallOffset + r.DepthMm / 1000.0;
            double lx = s.X - r.Nx * reach, lz = s.Z - r.Nz * reach;
            double lipTop = r.Top + v.clearance;
            var near = new List<CoverSource>();
            for (int k = 1; k <= v.sweepSteps; k++)
            {
                double u = (double)k / v.sweepSteps;
                double x = s.X + (lx - s.X) * u, z = s.Z + (lz - s.Z) * u;
                store.SourcesNear(x, z, cfg.heights.capsuleRadius, near);
                foreach (var src in near)
                {
                    if (src.Use == CoverUse.None) continue;
                    // Anything the capsule would hit on its arc: taller than the vaulted lip and not overhead.
                    if (src.Y1 > lipTop && src.Y0 < lipTop + cfg.heights.capsuleHeight && CoverMath.Inside(x, z, src.Box, cfg.heights.capsuleRadius)) return false;
                }
            }
            if (store.Obstructed(lx, lz, r.Y, cfg.heights.capsuleRadius)) return false;
            Release(s);
            s.FromX = s.X; s.FromZ = s.Z; s.ToX = lx; s.ToZ = lz;
            s.State = CoverState.Vault;
            s.Timer = 0;
            s.Duration = v.durationS;
            s.LastRailId = s.RailId;
            f.Events.Add("vault");
            return true;
        }

        bool TryWrap(PlayerCoverState s, Rail r, bool towardB, PlayerFrame f)
        {
            double ex = towardB ? r.Bx : r.Ax, ez = towardB ? r.Bz : r.Az;
            double ox = towardB ? r.Tx : -r.Tx, oz = towardB ? r.Tz : -r.Tz;
            double wall = cfg.generation.wallOffset;
            // The adjacent face's stand line passes beside the corner: wall + offset out along the end direction.
            double cx = ex - r.Nx * wall + ox * wall, cz = ez - r.Nz * wall + oz * wall;
            store.RailsNear(cx, cz, 0.6, rails);
            foreach (var n in rails)
            {
                if (n.Id == r.Id) continue;
                if (Math.Abs(n.Nx * r.Nx + n.Nz * r.Nz) > 0.2) continue; // must be perpendicular
                if (n.Nx * ox + n.Nz * oz < 0.7) continue;               // facing out past this end
                bool shared = false;
                foreach (var id in n.SourceIds) if (Array.IndexOf(r.SourceIds, id) >= 0) { shared = true; break; }
                if (!shared) continue;
                double t = Clamp(n.Project(cx, cz), Lo(n), Hi(n));
                Release(s);
                s.FromX = s.X; s.FromZ = s.Z;
                n.PointAt(t, out s.ToX, out s.ToZ);
                s.LastRailId = s.RailId;
                s.RailId = n.Id;
                s.T = t;
                s.Side = (n.Tx * -r.Nx + n.Tz * -r.Nz) > 0 ? 1 : -1;
                s.State = CoverState.Wrap;
                s.Timer = 0;
                s.Duration = cfg.player.wrap.durationS;
                f.Events.Add("wrap");
                return true;
            }
            return false;
        }

        void StepTimed(PlayerCoverState s, double dt, PlayerFrame f, CoverState next, string evt)
        {
            s.Timer += dt;
            double u = s.Duration > 0 ? Math.Min(1, s.Timer / s.Duration) : 1;
            if (s.State == CoverState.Vault || s.State == CoverState.Wrap)
            {
                s.X = s.FromX + (s.ToX - s.FromX) * u;
                s.Z = s.FromZ + (s.ToZ - s.FromZ) * u;
            }
            if (u < 1) return;
            if (s.State == CoverState.Wrap) { s.X = s.ToX; s.Z = s.ToZ; ReserveNearest(s, store.Rail(s.RailId)); }
            if (next == CoverState.Free) { s.RailId = null; s.Speed = 0; }
            s.State = next;
            f.Events.Add(evt);
        }

        void Leave(PlayerCoverState s, PlayerFrame f, string evt, bool stagger, bool immediate = false)
        {
            Release(s);
            s.LastRailId = s.RailId;
            s.ReentryUntil = s.Now + cfg.player.exit.exitS + cfg.player.exit.reentryS;
            s.PullTimer = s.WrapHold = 0;
            s.PopAmount = s.LeanAmount = s.AutoRaise = 0;
            s.DashRailId = null;
            s.Timer = 0;
            if (immediate) { s.State = CoverState.Free; s.RailId = null; }
            else if (stagger) { s.State = CoverState.Stagger; s.Duration = cfg.player.staggerS; }
            else { s.State = CoverState.Exit; s.Duration = cfg.player.exit.exitS; }
            f.Events.Add(evt);
        }

        void ReserveNearest(PlayerCoverState s, Rail r)
        {
            if (r == null) return;
            double rad = cfg.reservation.playerRadius;
            store.SlotsNear(s.State == CoverState.Enter ? s.ToX : s.X, s.State == CoverState.Enter ? s.ToZ : s.Z, rad, slots);
            foreach (var slot in slots)
            {
                if (slot.RailId != r.Id) continue;
                if (slot.Id == s.SlotId) { store.Reservations.Renew(Owner, s.Now); return; }
                if (store.Reservations.Reserve(slot, Owner, s.Now, isPlayer: true) == ReserveResult.Ok) { s.SlotId = slot.Id; return; }
            }
            store.Reservations.Renew(Owner, s.Now);
        }

        void Release(PlayerCoverState s)
        {
            store.Reservations.Release(Owner);
            s.SlotId = null;
        }

        // ---- output ------------------------------------------------------------------------------------------------------

        void Fill(PlayerCoverState s, in CoverIntents i, PlayerFrame f, double px, double py, double pz)
        {
            var pl = cfg.player;
            var r = s.RailId != null ? store.Rail(s.RailId) : null;
            f.State = s.State;
            f.RailId = s.State == CoverState.Free ? null : s.RailId;
            f.SlotId = s.SlotId;
            f.T = s.T;
            f.Side = s.Side;
            f.Lean = s.LeanAmount;
            f.Pop = s.PopAmount;
            f.DashTargetRailId = s.State == CoverState.Attached ? s.DashRailId : null;
            bool inCover = r != null && s.State != CoverState.Free && s.State != CoverState.Exit && s.State != CoverState.Stagger && s.State != CoverState.Vault && s.State != CoverState.Dash;
            if (s.State == CoverState.Free || s.State == CoverState.Exit || s.State == CoverState.Stagger)
            {
                f.AnchorX = px; f.AnchorY = py; f.AnchorZ = pz;
            }
            else { f.AnchorX = s.X; f.AnchorY = s.Y; f.AnchorZ = s.Z; }
            if (r != null) { f.Tx = r.Tx; f.Tz = r.Tz; f.Nx = r.Nx; f.Nz = r.Nz; }
            double lip = r?.Lip ?? 0;
            string hide = lip >= cfg.HighLip ? "high-hide" : "low-hide";
            if (!inCover) f.Posture = "stand";
            else
                switch (s.State)
                {
                    case CoverState.Pop: f.Posture = s.PopAmount >= 0.5 ? "pop" : hide; break;
                    case CoverState.Lean: f.Posture = s.LeanAmount >= 0.5 ? "lean" : hide; break;
                    case CoverState.Blind: f.Posture = "blind"; break;
                    default: f.Posture = hide; break;
                }
            f.Crouch = inCover && (f.Posture == "low-hide" || f.Posture == "blind" && lip < cfg.heights.lowMax);
            var cam = cfg.camera;
            switch (f.Posture)
            {
                case "pop": f.Camera = cam.pop; f.CameraShoulder = cam.pop.shoulder * s.Side; break;
                case "lean": f.Camera = cam.lean; f.CameraShoulder = cam.lean.shoulder * s.Side; break;
                case "low-hide": f.Camera = inCover ? cam.low : null; f.CameraShoulder = cam.low.shoulder * s.Side; break;
                case "high-hide": f.Camera = cam.high; f.CameraShoulder = (f.AtEdge ? cam.high.edgeShoulder : cam.high.shoulder) * s.Side; break;
                case "blind": f.Camera = lip < cfg.heights.lowMax ? cam.low : cam.high; f.CameraShoulder = f.Camera.shoulder * s.Side; break;
                default: f.Camera = null; f.CameraShoulder = 0; break;
            }
            switch (f.Posture)
            {
                case "pop": f.WeaponMode = "ads"; break;
                case "lean": f.WeaponMode = "lean"; break;
                case "blind": f.WeaponMode = "blind"; f.SpreadMul = pl.blind.spreadMul; f.RecoilMul = pl.blind.recoilMul; break;
                case "low-hide":
                case "high-hide": f.WeaponMode = inCover ? "hide" : "free"; break;
                default: f.WeaponMode = "free"; break;
            }
            f.Exposure = Exposure.Of(new ExposureInput
            {
                X = inCover ? s.X : px, Y = inCover ? s.Y : py, Z = inCover ? s.Z : pz, Posture = f.Posture,
                Nx = r?.Nx ?? 0, Nz = r?.Nz ?? 0, Side = s.Side, Lip = lip, LastShotAt = s.LastShotAt,
            }, cfg);
        }

        // Slide limits: 0.25 m short of a concave end; convex and open ends can be reached.
        double Lo(Rail r) => Math.Min(r.EndA == EndKind.Concave ? cfg.player.slide.endStop : 0, r.Length / 2);
        double Hi(Rail r) => Math.Max(r.Length - (r.EndB == EndKind.Concave ? cfg.player.slide.endStop : 0), r.Length / 2);

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        static double Approach(double v, double target, double step) => v < target ? Math.Min(target, v + step) : Math.Max(target, v - step);
    }
}
