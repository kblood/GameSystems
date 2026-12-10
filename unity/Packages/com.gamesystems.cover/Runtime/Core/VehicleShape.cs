using System;
using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>The numbers of a vehicle definition that the shape needs (vehicle.json dimensionsM and dynamics).</summary>
    public sealed class VehicleDef
    {
        public string Id;
        public int Schema = 2;
        /// <summary>Width, height, length (m).</summary>
        public double[] DimensionsM;
        public double[] ChassisSizeM, ChassisOffsetM;
        public double RadiusM, WheelbaseM, TrackM;

        /// <summary>A definition for cars with no dynamics data: one chassis box of the fallback dimensions.</summary>
        public static VehicleDef Fallback(string id, double[] dims) => new VehicleDef
        {
            Id = id, Schema = 1, DimensionsM = (double[])dims.Clone(),
            ChassisSizeM = new[] { dims[0], dims[1] * 0.64, dims[2] }, ChassisOffsetM = new[] { 0, dims[1] * 0.32, 0.0 },
            RadiusM = 0.33, WheelbaseM = dims[2] * 0.6, TrackM = dims[0] * 0.8,
        };
    }

    /// <summary>One box of the car shape in the car's local frame (x lateral, y up from the ground, z forward).</summary>
    public readonly struct ShapePanel
    {
        public readonly string Name;
        public readonly double Cx, Cy, Cz, Sx, Sy, Sz;
        public readonly bool Glass;
        public ShapePanel(string name, double cx, double cy, double cz, double sx, double sy, double sz, bool glass)
        { Name = name; Cx = cx; Cy = cy; Cz = cz; Sx = sx; Sy = sy; Sz = sz; Glass = glass; }
        public double Top => Cy + Sy / 2;
        public double Bottom => Cy - Sy / 2;
    }

    /// <summary>
    /// The car panel shape (COVER_PLAN §3.1 vehicle-shape.js and §5.5), the same boxes OpenCity's bullet trace uses: the upper
    /// body from 1.65 × wheel radius to 0.64 × height over the body length, sills between and outside the axles with open wheel
    /// arches, and the cabin box (0.70 width, 0.47 length, centred at 0.77 × height and -0.08 × length). Tyres are left out,
    /// which can only under-claim cover. Local frame: z forward, x to the car's left (+x), y up from the ground.
    /// </summary>
    public sealed class VehicleShape
    {
        public readonly VehicleDef Def;
        public readonly List<ShapePanel> Body = new List<ShapePanel>();
        public readonly ShapePanel Cabin;
        public readonly double BodyHalfWidth, BodyFront, BodyRear, UpperTop, CabinFront, CabinRear;

        public VehicleShape(VehicleDef def)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            double width = def.DimensionsM[0], height = def.DimensionsM[1], length = def.DimensionsM[2];
            double bw = def.ChassisSizeM[0], bl = def.ChassisSizeM[2], bz = def.ChassisOffsetM[2];
            if (def.Schema == 1)
            {
                Body.Add(new ShapePanel("body", def.ChassisOffsetM[0], def.ChassisOffsetM[1], bz, bw, def.ChassisSizeM[1], bl, false));
                Cabin = new ShapePanel("cabin", 0, 1.26, 0.05, 1.50, 0.40, 2.1, true);
                UpperTop = def.ChassisOffsetM[1] + def.ChassisSizeM[1] / 2;
            }
            else
            {
                double r = def.RadiusM;
                double upperBottom = r * 1.65, upperTop = height * 0.64, sillBottom = r * 0.80;
                double inside = def.WheelbaseM / 2 - r, outside = def.WheelbaseM / 2 + r;
                void Panel(string n, double bottom, double top, double start, double end) =>
                    Body.Add(new ShapePanel(n, 0, (bottom + top) / 2, (start + end) / 2, bw, top - bottom, end - start, false));
                Panel("upper", upperBottom, upperTop, bz - bl / 2, bz + bl / 2);
                Panel("sillMid", sillBottom, upperBottom, -inside, inside);
                Panel("sillRear", sillBottom, upperBottom, bz - bl / 2, -outside);
                Panel("sillFront", sillBottom, upperBottom, outside, bz + bl / 2);
                Cabin = new ShapePanel("cabin", 0, height * 0.77, -length * 0.08, width * 0.70, height * 0.36, length * 0.47, true);
                UpperTop = upperTop;
            }
            BodyHalfWidth = bw / 2;
            BodyFront = bz + bl / 2;
            BodyRear = bz - bl / 2;
            CabinFront = Cabin.Cz + Cabin.Sz / 2;
            CabinRear = Cabin.Cz - Cabin.Sz / 2;
        }

        /// <summary>
        /// The lip beside the car at longitudinal position z: the highest bullet-stopping box a hider there crouches against
        /// (the cabin top where the cabin spans z and glass stops bullets, else the upper body top at 0.64 × height).
        /// </summary>
        public double SideLipAt(double z, bool glassStops)
        {
            double lip = z >= BodyRear && z <= BodyFront ? UpperTop : 0;
            if (glassStops && z >= CabinRear && z <= CabinFront) lip = Math.Max(lip, Cabin.Top);
            return lip;
        }

        /// <summary>The lip at the nose or tail: the upper body top (0.64 × height), as COVER_PLAN §5.5 measures it.</summary>
        public double EndLip => UpperTop;

        /// <summary>The shape's boxes as world sources for a car at ground position (x, y, z) whose local x axis is (ux, uz).</summary>
        public List<CoverSource> Sources(string carId, double x, double y, double z, double ux, double uz, CoverConfig cfg, string owner = null)
        {
            double len = CoverMath.Len(ux, uz);
            ux /= len; uz /= len;
            double vx = -uz, vz = ux;
            var list = new List<CoverSource>();
            var v = cfg.sources.vehicle;
            void Add(ShapePanel p)
            {
                bool stops = v.blocksBullets && (!p.Glass || v.glassStopsBullets);
                list.Add(new CoverSource
                {
                    Id = $"car:{carId}:{p.Name}", Kind = SourceKind.Vehicle, Detail = p.Name,
                    Use = stops ? CoverUse.Auto : CoverUse.Conceal, BlocksBullets = stops, Dynamic = true, Owner = owner ?? carId,
                    Box = new Obb2(x + ux * p.Cx + vx * p.Cz, z + uz * p.Cx + vz * p.Cz, ux, uz, p.Sx / 2, p.Sz / 2),
                    Y0 = y + p.Bottom, Y1 = y + p.Top,
                });
            }
            foreach (var p in Body) Add(p);
            Add(Cabin);
            return list;
        }
    }
}
