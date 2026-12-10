using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>A car pose: ground position and local x axis (ux, uz); the car faces along v = (-uz, ux).</summary>
    public readonly struct CarPose
    {
        public readonly double X, Y, Z, Ux, Uz;
        public CarPose(double x, double y, double z, double ux, double uz) { X = x; Y = y; Z = z; Ux = ux; Uz = uz; }
        public double Vx => -Uz;
        public double Vz => Ux;
    }

    /// <summary>The cover of one car at one pose: its shape boxes, rails for the player and template slots for NPCs.</summary>
    public sealed class CarCoverResult
    {
        public List<CoverSource> Sources;
        public List<Rail> Rails = new List<Rail>();
        public List<Slot> Slots = new List<Slot>();
    }

    /// <summary>
    /// Dynamic car cover (COVER_PLAN §5.5): rails along both sides (split where the lip changes: hood, cabin, boot) and across
    /// nose and tail, and the template slots doorL/R, wheelFL/RL/FR/RR, nose and tail. Ids hang off the car id and the
    /// template, so they stay stable while the car moves; a template whose lip is under 1.02 m (concealment) gets no slot.
    /// </summary>
    public static class CarCover
    {
        public static CarCoverResult Build(string carId, VehicleShape shape, CarPose pose, CoverConfig cfg, ICoverGeometry statics = null, string owner = null)
        {
            var res = new CarCoverResult { Sources = shape.Sources(carId, pose.X, pose.Y, pose.Z, pose.Ux, pose.Uz, cfg, owner) };
            double len = CoverMath.Len(pose.Ux, pose.Uz);
            double ux = pose.Ux / len, uz = pose.Uz / len, vx = -uz, vz = ux;
            var g = cfg.generation;
            bool glass = cfg.sources.vehicle.glassStopsBullets && cfg.sources.vehicle.blocksBullets;
            double off = shape.BodyHalfWidth + g.wallOffset;
            string tile = "car:" + carId;

            // World point of car-local (lx, lz).
            void W(double lx, double lz, out double x, out double z) { x = pose.X + ux * lx + vx * lz; z = pose.Z + uz * lx + vz * lz; }

            // Side rails: +x (left) runs rear→front, -x runs front→rear, so the normal is always (tz, -tx) away from the car.
            var cuts = new List<double> { shape.BodyRear, shape.BodyFront };
            if (glass)
            {
                if (shape.CabinRear > shape.BodyRear && shape.CabinRear < shape.BodyFront) cuts.Add(shape.CabinRear);
                if (shape.CabinFront > shape.BodyRear && shape.CabinFront < shape.BodyFront) cuts.Add(shape.CabinFront);
            }
            cuts.Sort();
            foreach (int side in new[] { 1, -1 })
            {
                var spans = new List<(double z0, double z1, double lip)>();
                for (int i = 0; i + 1 < cuts.Count; i++)
                {
                    double z0 = cuts[i], z1 = cuts[i + 1];
                    if (z1 - z0 < 1e-6) continue;
                    double lip = shape.SideLipAt((z0 + z1) / 2, glass);
                    if (spans.Count > 0 && Cls(spans[spans.Count - 1].lip, cfg) == Cls(lip, cfg)) spans[spans.Count - 1] = (spans[spans.Count - 1].z0, z1, Math.Min(lip, spans[spans.Count - 1].lip));
                    else spans.Add((z0, z1, lip));
                }
                for (int i = 0; i < spans.Count; i++)
                {
                    var (z0, z1, lip) = spans[i];
                    double za = side > 0 ? z0 : z1, zb = side > 0 ? z1 : z0;
                    W(side * off, za, out double ax, out double az);
                    W(side * off, zb, out double bx, out double bz);
                    bool atA = side > 0 ? i == 0 : i == spans.Count - 1, atB = side > 0 ? i == spans.Count - 1 : i == 0;
                    res.Rails.Add(MakeRail($"{tile}:{(side > 0 ? "left" : "right")}:{i}", tile, carId, ax, az, bx, bz, pose.Y, lip, cfg,
                        atA ? EndKind.Convex : EndKind.Open, atB ? EndKind.Convex : EndKind.Open));
                }
            }
            // Nose (+z) and tail (-z) rails: across the width.
            {
                double hw = shape.BodyHalfWidth;
                W(hw, shape.BodyFront + g.wallOffset, out double ax, out double az);
                W(-hw, shape.BodyFront + g.wallOffset, out double bx, out double bz);
                res.Rails.Add(MakeRail($"{tile}:nose", tile, carId, ax, az, bx, bz, pose.Y, shape.EndLip, cfg, EndKind.Convex, EndKind.Convex));
                W(-hw, shape.BodyRear - g.wallOffset, out ax, out az);
                W(hw, shape.BodyRear - g.wallOffset, out bx, out bz);
                res.Rails.Add(MakeRail($"{tile}:tail", tile, carId, ax, az, bx, bz, pose.Y, shape.EndLip, cfg, EndKind.Convex, EndKind.Convex));
            }
            res.Rails.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            // Template slots.
            var occ = new List<CoverSource>();
            foreach (var s in res.Sources) if (s.StopsBullets) occ.Add(s);
            if (statics != null)
            {
                var near = new List<CoverSource>();
                statics.SourcesNear(pose.X, pose.Z, Math.Max(shape.Def.DimensionsM[2], shape.Def.DimensionsM[0]) / 2 + g.maskRadius, near);
                foreach (var s in near) if (s.StopsBullets && !s.Dynamic) occ.Add(s);
            }
            double cabinZ = shape.Cabin.Cz, wb = shape.Def.WheelbaseM / 2;
            foreach (string t in cfg.sources.vehicle.templates)
            {
                double lx, lz;
                bool nose = false, tail = false;
                switch (t)
                {
                    case "doorL": lx = off; lz = cabinZ; break;
                    case "doorR": lx = -off; lz = cabinZ; break;
                    case "wheelFL": lx = off; lz = wb; break;
                    case "wheelRL": lx = off; lz = -wb; break;
                    case "wheelFR": lx = -off; lz = wb; break;
                    case "wheelRR": lx = -off; lz = -wb; break;
                    case "nose": lx = 0; lz = shape.BodyFront + g.wallOffset; nose = true; break;
                    case "tail": lx = 0; lz = shape.BodyRear - g.wallOffset; tail = true; break;
                    default: throw new FormatException($"cover: unknown car slot template '{t}'");
                }
                double lip = nose || tail ? shape.EndLip : shape.SideLipAt(lz, glass);
                if (lip < cfg.LowLip) continue;
                W(lx, lz, out double x, out double z);
                // The rail that holds the slot.
                string railId = nose ? $"{tile}:nose" : tail ? $"{tile}:tail" : null;
                Rail rail = null;
                foreach (var r in res.Rails)
                {
                    if (railId != null ? r.Id == railId : (lx > 0) == r.Id.Contains(":left:") && !r.Id.EndsWith(":nose") && !r.Id.EndsWith(":tail") && OnRail(r, x, z)) { rail = r; break; }
                }
                if (rail == null) continue;
                double tt = rail.Project(x, z);
                var slot = new Slot
                {
                    Id = $"{tile}:{t}", RailId = rail.Id, SourceId = $"car:{carId}", Tile = tile, TMm = CoverMath.Mm(tt),
                    XMm = CoverMath.Mm(x), YMm = CoverMath.Mm(pose.Y), ZMm = CoverMath.Mm(z), Nx = rail.Nx, Nz = rail.Nz,
                    Cls = rail.Cls, LipMm = CoverMath.Mm(lip), Kind = SourceKind.Vehicle, Dynamic = true, Priority = 1,
                };
                slot.KeepRank = CoverMath.Rank(slot.Id);
                slot.HidePosture = slot.Lip >= cfg.HighLip ? "high-hide" : "low-hide";
                slot.PeekOver = slot.Cls == RailClass.Low;
                double lateral = cfg.Posture("lean").lateral;
                if (tt <= g.peekReach && rail.EndA != EndKind.Concave) { slot.HasPeekA = true; slot.PeekAxMm = CoverMath.Mm(rail.Ax - rail.Tx * lateral); slot.PeekAzMm = CoverMath.Mm(rail.Az - rail.Tz * lateral); }
                if (rail.Length - tt <= g.peekReach && rail.EndB != EndKind.Concave) { slot.HasPeekB = true; slot.PeekBxMm = CoverMath.Mm(rail.Bx + rail.Tx * lateral); slot.PeekBzMm = CoverMath.Mm(rail.Bz + rail.Tz * lateral); }
                slot.Flags.Corner = t.StartsWith("wheel") || nose || tail;
                slot.Flags.EngineBlock = t == "wheelFL" || t == "wheelFR" || nose;
                CoverMasks.Build(slot, occ, cfg);
                res.Slots.Add(slot);
            }
            res.Slots.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return res;
        }

        static bool OnRail(Rail r, double x, double z)
        {
            double t = (x - r.Ax) * r.Tx + (z - r.Az) * r.Tz;
            return t >= -1e-3 && t <= r.Length + 1e-3;
        }

        static RailClass Cls(double lip, CoverConfig cfg) => lip < cfg.LowLip ? RailClass.Conceal : lip < cfg.heights.lowMax ? RailClass.Low : RailClass.High;

        static Rail MakeRail(string id, string tile, string carId, double ax, double az, double bx, double bz, double y, double lip, CoverConfig cfg, EndKind ea, EndKind eb)
        {
            double dx = bx - ax, dz = bz - az, l = CoverMath.Len(dx, dz);
            return new Rail
            {
                Id = id, Tile = tile, SourceIds = new[] { $"car:{carId}" },
                AxMm = CoverMath.Mm(ax), AzMm = CoverMath.Mm(az), BxMm = CoverMath.Mm(bx), BzMm = CoverMath.Mm(bz),
                YMm = CoverMath.Mm(y), TopMm = CoverMath.Mm(y + lip),
                Nx = CoverMath.Q4(dz / l), Nz = CoverMath.Q4(-dx / l),
                Cls = Cls(lip, cfg), Dynamic = true, EndA = ea, EndB = eb, Kind = SourceKind.Vehicle,
            };
        }
    }
}
