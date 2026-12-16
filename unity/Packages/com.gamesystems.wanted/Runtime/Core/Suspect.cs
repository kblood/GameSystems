using System;
using System.Globalization;

namespace GameSystems.Wanted
{
    /// <summary>A point in the host's world, metres; x and z are the ground plane (the frame does not matter as long as it stays put).</summary>
    public readonly struct WantedPoint
    {
        public readonly double X, Y, Z;
        public WantedPoint(double x, double y, double z) { X = x; Y = y; Z = z; }
        /// <summary>Distance on the ground plane.</summary>
        public static double Flat(WantedPoint a, WantedPoint b) { double dx = a.X - b.X, dz = a.Z - b.Z; return Math.Sqrt(dx * dx + dz * dz); }
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.0}, {1:0.0}, {2:0.0})", X, Y, Z);
    }

    /// <summary>
    /// The suspect's vehicle as witnesses and officers describe it: model, paint and its colour word (OpenCity
    /// src/vendor/extensions/police-response/search.js describeVehicle, paintName). Null means on foot.
    /// </summary>
    public sealed class VehicleDescription
    {
        public string Id { get; }
        public string ModelId { get; }
        /// <summary>The model's name for people ("Mote hatch").</summary>
        public string Label { get; }
        /// <summary>The paint, 0xRRGGBB.</summary>
        public int Paint { get; }
        /// <summary>The paint as a witness says it: black, white, gray, red, tan, orange, yellow, green, teal, blue or purple.</summary>
        public string Color { get; }

        VehicleDescription(string id, string modelId, string label, int paint)
        {
            Id = id; ModelId = modelId; Label = label; Paint = paint; Color = PaintName(paint);
        }

        /// <summary>A description, or null without a model or with a paint that is not 0..0xFFFFFF.</summary>
        public static VehicleDescription Of(string id, string modelId, string label, int paint) =>
            string.IsNullOrEmpty(modelId) || paint < 0 || paint > 0xffffff ? null : new VehicleDescription(id, modelId, label ?? modelId, paint);

        /// <summary>A description from a "#rrggbb" paint; null when the paint is not one.</summary>
        public static VehicleDescription Of(string id, string modelId, string label, string paint)
        {
            if (paint == null || paint.Length != 7 || paint[0] != '#') return null;
            if (!int.TryParse(paint.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value)) return null;
            return Of(id, modelId, label, value);
        }

        /// <summary>Same model and paint (search.js matchesDescription): what a witness's report can be checked against.</summary>
        public static bool Matches(VehicleDescription report, VehicleDescription current) =>
            report != null && current != null && report.ModelId == current.ModelId && report.Paint == current.Paint;

        /// <summary>The colour word for a paint (search.js paintName).</summary>
        public static string PaintName(int hex)
        {
            double r = ((hex >> 16) & 255) / 255.0, g = ((hex >> 8) & 255) / 255.0, b = (hex & 255) / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), chroma = max - min;
            if (max < .18) return "black";
            if (chroma < .12) return max > .72 ? "white" : "gray";
            double hue = 60 * (max == r ? (g - b) / chroma + (g < b ? 6 : 0) : max == g ? 2 + (b - r) / chroma : 4 + (r - g) / chroma);
            if (hue < 18 || hue >= 335) return "red";
            if (hue < 49) return max < .77 ? "tan" : "orange";
            if (hue < 70) return "yellow";
            if (hue < 170) return "green";
            if (hue < 190) return "teal";
            if (hue < 255) return "blue";
            return "purple";
        }

        public override string ToString() => $"{Color} {Label}";
    }

    /// <summary>
    /// The search round the last sighting (search.js searchStatus): the player is lost once outside the search radius and unseen
    /// for the quiet time. A broken description (another car than the one reported) shrinks the radius to 40 % and the quiet time to 30 %.
    /// </summary>
    public readonly struct SearchStatus
    {
        public readonly double Radius;
        public readonly bool Outside, Lost;
        SearchStatus(double radius, bool outside, bool lost) { Radius = radius; Outside = outside; Lost = lost; }

        public static SearchStatus Of(WantedPoint origin, WantedPoint position, double unseenSeconds, double radius, double quietSeconds, bool changedDescription)
        {
            double r = changedDescription ? radius * .4 : radius;
            double quiet = changedDescription ? quietSeconds * .3 : quietSeconds;
            bool outside = WantedPoint.Flat(position, origin) > r;
            return new SearchStatus(r, outside, outside && unseenSeconds >= quiet);
        }
    }
}
