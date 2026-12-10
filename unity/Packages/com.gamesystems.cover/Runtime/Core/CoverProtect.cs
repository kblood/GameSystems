using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>Supplies the boxes near a point for exact tests: static sources plus attached cars.</summary>
    public interface ICoverGeometry
    {
        /// <summary>Fills <paramref name="into"/> with every source whose bounds come within <paramref name="radius"/> of (x, z), sorted by id.</summary>
        void SourcesNear(double x, double z, double radius, List<CoverSource> into);
    }

    /// <summary>
    /// Sector masks and the runtime protection test (COVER_PLAN §5.2 step 9 and §5.3). Masks are a broadphase: a bit is set
    /// only when all three sub-rays of the sector (the centre direction and ±7.5°) are blocked by the 2.5D lip test against
    /// the slot's own sources and boxes within 3 m. The exact test runs for close or raised threats.
    /// </summary>
    public static class CoverMasks
    {
        public static void Build(Slot s, IReadOnlyList<CoverSource> occluders, CoverConfig cfg)
        {
            var g = cfg.generation;
            var hide = cfg.Posture(s.HidePosture);
            double fy = s.Y, headY = fy + hide.head;
            s.ProtectLevel = Mask(s, occluders, g.maskLevel.range, fy + g.maskLevel.eye, headY);
            s.ProtectElevated = Mask(s, occluders, g.maskElevated.range, fy + g.maskElevated.eye, headY);
            // Shoot: from the pop eye over a low lip, or from a peek point at the lean eye, at a standing chest 4 m away.
            ushort shoot = 0;
            double chest = fy + cfg.Posture("stand").chest, range = g.maskLevel.range;
            for (int sec = 0; sec < CoverMath.SectorCount; sec++)
            {
                double dx = CoverMath.Dirs48[3 * sec, 0], dz = CoverMath.Dirs48[3 * sec, 1];
                double tx = s.X + dx * range, tz = s.Z + dz * range;
                bool clear = false;
                if (s.PeekOver) clear = !Blocked(occluders, s.X, fy + cfg.Posture("pop").eye, s.Z, tx, chest, tz);
                double leanEye = fy + cfg.Posture("lean").eye;
                if (!clear && s.HasPeekA) clear = !Blocked(occluders, s.PeekAxMm / 1000.0, leanEye, s.PeekAzMm / 1000.0, tx, chest, tz);
                if (!clear && s.HasPeekB) clear = !Blocked(occluders, s.PeekBxMm / 1000.0, leanEye, s.PeekBzMm / 1000.0, tx, chest, tz);
                if (clear) shoot |= (ushort)(1 << sec);
            }
            s.Shoot = shoot;
        }

        static ushort Mask(Slot s, IReadOnlyList<CoverSource> occ, double range, double eyeY, double headY)
        {
            ushort mask = 0;
            for (int sec = 0; sec < CoverMath.SectorCount; sec++)
            {
                bool all = true;
                for (int k = -1; k <= 1 && all; k++)
                {
                    int d = (3 * sec + k + 48) % 48;
                    double tx = s.X + CoverMath.Dirs48[d, 0] * range, tz = s.Z + CoverMath.Dirs48[d, 1] * range;
                    all = Blocked(occ, tx, eyeY, tz, s.X, headY, s.Z);
                }
                if (all) mask |= (ushort)(1 << sec);
            }
            return mask;
        }

        /// <summary>True when any bullet-stopping source blocks the 3D segment a→b (the 2.5D lip test).</summary>
        public static bool Blocked(IReadOnlyList<CoverSource> occ, double ax, double ay, double az, double bx, double by, double bz)
        {
            for (int i = 0; i < occ.Count; i++)
            {
                var o = occ[i];
                if (CoverMath.SegmentBlocked(ax, ay, az, bx, by, bz, o.Box, o.Y0, o.Y1)) return true;
            }
            return false;
        }

        [System.ThreadStatic] static List<CoverSource> near;

        /// <summary>
        /// Does the slot protect a hider in <paramref name="posture"/> (null: the slot's hide posture) from a threat whose eye
        /// is at (tx, ty, tz)? Step 1: the level or elevated mask bit of the threat's sector (elevated when the eye is more than
        /// 0.5 m above a level eye). Step 2: the exact 2.5D lip test when the threat is within 8 m or raised. It can
        /// under-claim, never over-claim against the geometry it is given.
        /// </summary>
        public static bool Protects(Slot s, double tx, double ty, double tz, string posture, ICoverGeometry geometry, CoverConfig cfg) =>
            Protects(s, tx, ty, tz, posture, geometry, cfg, out _);

        public static bool Protects(Slot s, double tx, double ty, double tz, string posture, ICoverGeometry geometry, CoverConfig cfg, out bool exactRan)
        {
            var g = cfg.generation;
            exactRan = false;
            double dx = tx - s.X, dz = tz - s.Z;
            int sec = CoverMath.Sector(dx, dz);
            double rise = ty - (s.Y + g.maskLevel.eye);
            bool elevated = rise > g.exactRise;
            ushort mask = elevated ? s.ProtectElevated : s.ProtectLevel;
            if ((mask & (1 << sec)) == 0) return false;
            double dist = CoverMath.Len(dx, dz);
            if (dist >= g.exactRange && !elevated) return true;
            if (geometry == null) return true;
            exactRan = true;
            var p = cfg.Posture(posture ?? s.HidePosture);
            near ??= new List<CoverSource>();
            geometry.SourcesNear(s.X, s.Z, g.maskRadius, near);
            for (int i = near.Count - 1; i >= 0; i--) if (!near[i].StopsBullets) near.RemoveAt(i);
            return Blocked(near, tx, ty, tz, s.X, s.Y + p.head, s.Z);
        }
    }
}
