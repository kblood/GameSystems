using System;
using System.Collections.Generic;

namespace GameSystems.Crowd
{
    /// <summary>
    /// OpenCity src/game/city/districts.js: the people density of each district (DISTRICTS[...].people) and the real world's
    /// districtAt (the district polygon a point lies in, or the nearest one by bounding box; downtown when there are none).
    /// </summary>
    public sealed class DistrictMap
    {
        public static readonly IReadOnlyDictionary<string, double> People = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["downtown"] = 1, ["suburbs"] = 0.65, ["docks"] = 0.42, ["industrial"] = 0.5, ["park"] = 0.78, ["highway"] = 0,
            ["midrise"] = 0.85, ["corridor"] = 0.5, ["suburb"] = 0.65,
        };

        private readonly List<(string id, double minX, double maxX, double minZ, double maxZ)> districts = new List<(string, double, double, double, double)>();

        /// <summary>Adds a district by its polygon (x, z pairs); only the bounding box is read, as in the JS.</summary>
        public void Add(string id, IReadOnlyList<(double x, double z)> polygon)
        {
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
            foreach (var (x, z) in polygon)
            {
                minX = JsMath.Min(minX, x); maxX = JsMath.Max(maxX, x);
                minZ = JsMath.Min(minZ, z); maxZ = JsMath.Max(maxZ, z);
            }
            districts.Add((id, minX, maxX, minZ, maxZ));
        }

        public int Count => districts.Count;

        /// <summary>realDistrictAt(districts, x, z).</summary>
        public string At(double x, double z)
        {
            string best = "downtown";
            double gap = double.PositiveInfinity;
            foreach (var d in districts)
            {
                double dx = JsMath.Max(d.minX - x, 0, x - d.maxX), dz = JsMath.Max(d.minZ - z, 0, z - d.maxZ);
                double distance = JsMath.Hypot(dx, dz);
                if (distance < gap) { best = d.id; gap = distance; }
            }
            return best;
        }

        /// <summary>DISTRICTS[districtAt(city, point)].people (an unknown id reads 1).</summary>
        public double DensityAt(double x, double z) => People.TryGetValue(At(x, z), out double people) ? people : 1;
    }
}
