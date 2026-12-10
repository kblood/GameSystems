using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>A world point NPCs can see and hit.</summary>
    public readonly struct ExposurePoint
    {
        public readonly string Name;
        public readonly double X, Y, Z;
        public ExposurePoint(string name, double x, double y, double z) { Name = name; X = x; Y = y; Z = z; }
    }

    /// <summary>Who is exposed how: a character's floor position, posture and (in cover) the rail frame.</summary>
    public struct ExposureInput
    {
        public double X, Y, Z;
        public string Posture;
        /// <summary>The cover normal (away from the wall); zero when not in cover.</summary>
        public double Nx, Nz;
        /// <summary>-1 toward rail end a, +1 toward end b (lean and blind fire side).</summary>
        public int Side;
        /// <summary>The cover lip height above the floor (blind fire hands rise above it).</summary>
        public double Lip;
        /// <summary>Last shot time; firing reveals the shooter for exposeAfterFireS.</summary>
        public double LastShotAt;
    }

    public sealed class ExposureResult
    {
        public readonly List<ExposurePoint> Points = new List<ExposurePoint>();
        public ExposurePoint Eye, Muzzle;
        public double DamageMul;
        public double VisibleUntil;
    }

    /// <summary>
    /// The posture table turned into world points (COVER_PLAN §6.3): the eye NPC perception samples, the points police can
    /// hit, the damage multiplier and the muzzle the character's own shots start from (so a hidden player cannot fire over
    /// the lip). One table drives sight, damage, near misses and the muzzle.
    /// </summary>
    public static class Exposure
    {
        public static ExposureResult Of(in ExposureInput s, CoverConfig cfg)
        {
            var r = new ExposureResult();
            string name = s.Posture ?? "stand";
            var p = cfg.Posture(name);
            double tx = -s.Nz, tz = s.Nx; // rail tangent; side +1 is toward +t
            double ox = 0, oz = 0;
            if (name == "lean") { ox = tx * s.Side * p.lateral; oz = tz * s.Side * p.lateral; }
            r.DamageMul = p.damageMul;
            r.Eye = new ExposurePoint("eye", s.X + ox, s.Y + p.eye, s.Z + oz);
            if (name == "blind")
            {
                // Hands over the lip (low) or around the end (high), at the wall face.
                double wall = cfg.generation.wallOffset;
                double hx = s.X - s.Nx * wall, hz = s.Z - s.Nz * wall, hy = s.Y + s.Lip + p.handsAboveLip;
                if (s.Lip >= cfg.heights.lowMax)
                {
                    hx = s.X + tx * s.Side * p.lateral; hz = s.Z + tz * s.Side * p.lateral; hy = s.Y + cfg.Posture("stand").chest;
                    if (p.lateral <= 0) { hx = s.X + tx * s.Side * cfg.Posture("lean").lateral; hz = s.Z + tz * s.Side * cfg.Posture("lean").lateral; }
                }
                var hands = new ExposurePoint("hands", hx, hy, hz);
                if (cfg.player.blind.handsExposed) r.Points.Add(hands);
                r.Muzzle = hands;
            }
            else
            {
                r.Points.Add(new ExposurePoint("head", s.X + ox, s.Y + p.head, s.Z + oz));
                r.Points.Add(new ExposurePoint("chest", s.X + ox, s.Y + p.chest, s.Z + oz));
                // Muzzle at shoulder height, between eye and chest; hidden postures keep it behind the lip.
                r.Muzzle = new ExposurePoint("muzzle", s.X + ox, s.Y + (p.eye + p.chest) / 2 + 0.05, s.Z + oz);
            }
            r.VisibleUntil = s.LastShotAt + cfg.player.exposeAfterFireS;
            return r;
        }

        /// <summary>Hidden from a threat eye when every exposure point is blocked (by <paramref name="losBlocked"/>, e.g. the store's SegmentBlocked or the game's losBlocked).</summary>
        public static bool HiddenFrom(ExposureResult e, double ex, double ey, double ez, Func<double, double, double, double, double, double, bool> losBlocked, double now = double.NegativeInfinity)
        {
            if (now < e.VisibleUntil) return false;
            foreach (var p in e.Points)
                if (!losBlocked(ex, ey, ez, p.X, p.Y, p.Z)) return false;
            return true;
        }

        /// <summary>The first exposure point a shot from the muzzle can reach, or null (COVER_PLAN §6.3 police damage).</summary>
        public static ExposurePoint? Hittable(ExposureResult e, double mx, double my, double mz, Func<double, double, double, double, double, double, bool> losBlocked)
        {
            foreach (var p in e.Points)
                if (!losBlocked(mx, my, mz, p.X, p.Y, p.Z)) return p;
            return null;
        }
    }
}
