using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GameSystems.Vehicles
{
    /// <summary>
    /// The crush curve (vehicle-damage/crumple.js CRUMPLE_CURVE): crush depth from a crash's delta-v. A crash dissipates
    /// e = (dv - thresholdMps)^2 / 2 J/kg above the elastic threshold; a crush zone of constant stiffness stores k x^2 / 2, so the
    /// crush x = depthPerMps x (dv - threshold), deeper by sideSoftness across the flank, capped at maxDepthM and maxFraction of the
    /// car's extent along the push. Radius R = radiusM + radiusGain x D (widthRatio times wider along the ground).
    /// </summary>
    [Serializable]
    public sealed class CrumpleCurve
    {
        public double ThresholdMps = 0.8, DepthPerMps = 0.052, SideSoftness = 1.5, MaxDepthM = 0.7, MaxFraction = 0.36, RadiusM = 0.4,
            RadiusGain = 0.9, WidthRatio = 1.5, DamageDepthM = 0.3, MinDepthM = 0.004, CornerZone = 0.22, CornerGain = 0.6;

        public static CrumpleCurve Default() => new CrumpleCurve();

        public CrumpleCurve Clone() => (CrumpleCurve)MemberwiseClone();

        /// <summary>Throws when a value is negative or not finite (crumpleCurve's override check).</summary>
        public CrumpleCurve Validate()
        {
            foreach (double value in new[] { ThresholdMps, DepthPerMps, SideSoftness, MaxDepthM, MaxFraction, RadiusM, RadiusGain, WidthRatio,
                         DamageDepthM, MinDepthM, CornerZone, CornerGain })
            {
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) throw new ArgumentException("Crumple curve values must be non-negative numbers");
            }
            return this;
        }
    }

    /// <summary>
    /// Per-tier crumple limits (CRUMPLE_TIERS): the most vertices one hit may move (the dent shrinks to fit), fold (wrinkle) and
    /// buckle amplitudes, and whether shading normals are recomputed for the touched vertices.
    /// </summary>
    public sealed class CrumpleTier
    {
        public readonly int Vertices;
        public readonly double Wrinkle, Buckle;
        public readonly bool Normals;

        public CrumpleTier(int vertices, double wrinkle, double buckle, bool normals)
        {
            Vertices = vertices; Wrinkle = wrinkle; Buckle = buckle; Normals = normals;
        }

        public static readonly CrumpleTier High = new CrumpleTier(14000, 0.32, 0.5, true);
        public static readonly CrumpleTier Medium = new CrumpleTier(9000, 0.3, 0.45, true);
        public static readonly CrumpleTier Low = new CrumpleTier(5000, 0.22, 0.38, true);
        public static readonly CrumpleTier Minimal = new CrumpleTier(3000, 0, 0.3, true);

        /// <summary>The tier for a quality name (HIGH, MEDIUM, LOW, MINIMAL); unknown names get MEDIUM, as in the JS.</summary>
        public static CrumpleTier ForQuality(string quality)
        {
            switch (quality)
            {
                case "HIGH": return High;
                case "LOW": return Low;
                case "MINIMAL": return Minimal;
                default: return Medium;
            }
        }

        /// <summary>Debris pool sizes per tier (deformation.js DAMAGE_BUDGETS).</summary>
        public static int DebrisBudget(string quality) => quality == "HIGH" ? 24 : quality == "MEDIUM" ? 10 : quality == "LOW" ? 3 : 0;
    }

    /// <summary>The engine-free crumple formulas of vehicle-damage/crumple.js.</summary>
    public static class CrumpleMath
    {
        /// <summary>Crush energy per kg of car (J/kg) a delta-v dissipates beyond the elastic threshold.</summary>
        public static double Energy(double deltaV, CrumpleCurve curve)
        {
            double above = JsMath.Max(0, deltaV - curve.ThresholdMps);
            return 0.5 * (above * above);
        }

        /// <summary>How much softer than the nose the structure behind an outward normal is (1 front/rear, sideSoftness across).</summary>
        public static double Softness(Vec3? normal, CrumpleCurve curve)
        {
            if (!normal.HasValue) return 1;
            Vec3 n = normal.Value;
            double length = n.Norm();
            if (!JsMath.Truthy(length)) length = 1;
            double x = n.X / length;
            return 1 + (curve.SideSoftness - 1) * (x * x);
        }

        /// <summary>Crush depth (m) of a delta-v: sqrt(2 e / k), linear in the delta-v above the threshold, capped.</summary>
        public static double Depth(double deltaV, CrumpleCurve curve, Vec3? normal = null) =>
            JsMath.Min(curve.MaxDepthM, curve.DepthPerMps * Softness(normal, curve) * Math.Sqrt(2 * Energy(deltaV, curve)));

        /// <summary>Crush depth (m) of a damage amount without a delta-v (shots, blasts): damageDepthM x sqrt(damage), capped.</summary>
        public static double DamageDepth(double damage, CrumpleCurve curve) =>
            JsMath.Min(curve.MaxDepthM, curve.DamageDepthM * Math.Sqrt(JsMath.Max(0, damage)));

        public static double Radius(double depth, CrumpleCurve curve) => curve.RadiusM + curve.RadiusGain * depth;

        /// <summary>Lateral falloff f(t) = (1 - t^2)^2, 0 from t = 1.</summary>
        public static double Falloff(double t)
        {
            if (t >= 1) return 0;
            double s = 1 - t * t;
            return s * s;
        }

        /// <summary>
        /// The dent's footprint distance: the offset (l, with its n component removed) measured `wide` times shorter horizontally
        /// across the face than vertically. Hits from above or below stay round.
        /// </summary>
        public static double Footprint(double lx, double ly, double lz, Vec3 n, double wide)
        {
            double all = lx * lx + ly * ly + lz * lz;
            if (wide == 1) return Math.Sqrt(all);
            double ax = -n.Y * n.X, ay = 1 - n.Y * n.Y, az = -n.Y * n.Z;
            double length = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (length < 0.3) return Math.Sqrt(all);
            double up = (lx * ax + ly * ay + lz * az) / length;
            return Math.Sqrt(up * up + JsMath.Max(0, all - up * up) / (wide * wide));
        }

        /// <summary>Smooth deterministic folds, a function of position only (vertices split at a seam move together).</summary>
        public static double Wrinkle(double x, double y, double z) =>
            0.6 * Math.Sin(7.3 * x + 3.1 * z + 1.7) * Math.Cos(6.1 * y - 4.3 * z) + 0.4 * Math.Sin(11.9 * y + 5.3 * x - 2.1 * z);

        /// <summary>Fold pattern for buckling, in [-0.25, 1]: mostly outwards, a few creases pulled in.</summary>
        public static double Buckle(double x, double y, double z) =>
            0.375 + 0.625 * Math.Sin(5.7 * x - 4.9 * y + 6.3 * z + 0.4) * Math.Cos(4.1 * x + 3.3 * z);

        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex WheelPattern = new Regex(@"wheel|tire|tyre|(^|[^t])rim($|[^a-z])|hub|(?<!lamp_?)brake|caliper|^steer_", Options);
        private static readonly Regex InteriorPattern = new Regex(@"interior|seat|dash|steering|pedal|gauge|cabin_in", Options);
        private static readonly Regex PanelPattern = new Regex(@"door|quarter|fender|wing|hood|bonnet|trunk|boot|tailgate", Options);
        private static readonly Regex GlassPattern = new Regex(@"glass|window|windshield|windscreen", Options);
        private static readonly Regex LampPattern = new Regex(@"lamp|light|led|indicator|beacon", Options);

        /// <summary>A material as the classifier sees it.</summary>
        public struct MaterialInfo
        {
            public string Name;
            public double Transmission, Opacity;
            public bool Transparent;

            public MaterialInfo(string name, double transmission = 0, bool transparent = false, double opacity = 1)
            {
                Name = name; Transmission = transmission; Transparent = transparent; Opacity = opacity;
            }
        }

        /// <summary>
        /// crumple.js classifyMesh: the surface kind of a mesh from the names of the node and its ancestors up to the car root
        /// (nearest first) and its materials; null for a mesh that never deforms (wheels, tyres, brakes, seats and other interior).
        /// </summary>
        public static DentMeshKind? Classify(IReadOnlyList<string> namesToRoot, IReadOnlyList<MaterialInfo> materials, ICollection<string> wheels = null)
        {
            foreach (string name in namesToRoot)
            {
                if ((wheels != null && name != null && wheels.Contains(name)) || WheelPattern.IsMatch(name ?? "")) return null;
            }
            bool Named(Regex pattern)
            {
                foreach (string name in namesToRoot) if (pattern.IsMatch(name ?? "")) return true;
                return false;
            }
            bool interiorMaterial = false, glassMaterial = false, lampMaterial = false;
            foreach (MaterialInfo m in materials)
            {
                interiorMaterial |= InteriorPattern.IsMatch(m.Name ?? "");
                glassMaterial |= m.Transmission > 0 || (m.Transparent && m.Opacity < 0.95) || GlassPattern.IsMatch(m.Name ?? "");
                lampMaterial |= LampPattern.IsMatch(m.Name ?? "");
            }
            if (Named(InteriorPattern) || interiorMaterial) return Named(PanelPattern) ? DentMeshKind.Lining : (DentMeshKind?)null;
            if (glassMaterial || Named(GlassPattern)) return DentMeshKind.Glass;
            if (lampMaterial || Named(LampPattern)) return DentMeshKind.Lamp;
            return DentMeshKind.Body;
        }
    }
}
