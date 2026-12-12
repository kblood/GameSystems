using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using GameSystems.Vehicles;

namespace GameSystems.TwoWheel
{
    /// <summary>Combined bike and rider tuning. Vectors are in the JS frame (+X left), relative to the model's ground origin.</summary>
    public sealed class TwoWheelSpec
    {
        public const string Schema = "opencity-unity.two-wheel.v1";
        public string Id { get; }
        public string Name { get; }
        public bool IsBicycle { get; }
        public Vec3 DimensionsM { get; }
        public double WheelbaseM { get; }
        public double FrontRadiusM { get; }
        public double RearRadiusM { get; }
        public double FrontTyreWidthM { get; }
        public double RearTyreWidthM { get; }
        public double RakeRad { get; }
        public double TrailM { get; }
        public double ForkOffsetM { get; }
        public double SteeringAxisGroundZ { get; }
        public Vec3 SteeringAxis { get; }
        public Vec3 FrontAxle { get; }
        public Vec3 RearAxle { get; }
        public Vec3 SwingarmPivot { get; }
        public Vec3 BottomBracket { get; }
        public double ForkTravelM { get; }
        public double RearTravelM { get; }
        public double CrankLengthM { get; }
        public IReadOnlyDictionary<string, Vec3> HardPoints { get; }
        public bool FootDownLeft { get; }
        public double FootDownLeanRad { get; }
        public double TorsoLeanRad { get; }
        public Vec3 RiderEntry { get; }

        public double BikeMassKg { get; }
        public double RiderMassKg { get; }
        public double MassKg => BikeMassKg + RiderMassKg;
        /// <summary>The spec's effective laden centre of mass.</summary>
        public Vec3 ComM { get; }
        public double DragAreaM2 { get; }
        public double RollingResistance { get; }
        public double MaxLeanRad { get; }
        public double FrontBrakeMaxDecel { get; }
        public double RearBrakeMaxDecel { get; }
        public double PedalPowerW { get; }
        public double SprintPowerW { get; }
        public double MaxPedalForceN { get; }
        public double CadenceRpm { get; }
        public IReadOnlyList<double> GearRatios { get; }
        public double IdleRpm { get; }
        public double RedlineRpm { get; }
        public double PeakPowerW { get; }
        public double PeakPowerRpm { get; }
        public double PeakTorqueNm { get; }
        public double PeakTorqueRpm { get; }
        public double PrimaryRatio { get; }
        public double FinalRatio { get; }
        public double Efficiency { get; }
        public double WheelieLimitRad => IsBicycle ? 0.20 : 0.30;
        public double StoppieLimitRad => 0.15;
        public double ImpactDeltaVMps => IsBicycle ? 4 : 6;

        public static TwoWheelSpec Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            // The framework's JSON reader exposes objects, arrays, numbers and strings as typed XML nodes.
            try
            {
                using var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), new XmlDictionaryReaderQuotas());
                return new TwoWheelSpec(XElement.Load(reader));
            }
            catch (XmlException ex)
            {
                throw new FormatException("Invalid two-wheel JSON.", ex);
            }
        }

        TwoWheelSpec(XElement root)
        {
            if (String(root, "schema") != Schema || String(root, "frame") != "unity-model")
                throw new FormatException("Unsupported two-wheel schema or coordinate frame.");
            Id = String(root, "id");
            Name = String(root, "name");
            IsBicycle = String(root, "class") switch
            {
                "bicycle" => true,
                "motorcycle" => false,
                _ => throw new FormatException("Invalid two-wheel class.")
            };
            DimensionsM = Vector(Field(root, "dimensionsM"), false);
            var geometry = Field(root, "geometry");
            var rider = Field(root, "rider");
            var dynamics = Field(root, "dynamics");

            WheelbaseM = Positive(geometry, "wheelbaseM");
            FrontRadiusM = Positive(geometry, "wheelRadiusFM");
            RearRadiusM = Positive(geometry, "wheelRadiusRM");
            FrontTyreWidthM = Positive(geometry, IsBicycle ? "tyreWidthM" : "tyreWidthFM");
            RearTyreWidthM = IsBicycle ? FrontTyreWidthM : Positive(geometry, "tyreWidthRM");
            RakeRad = Positive(geometry, "rakeRad");
            TrailM = Positive(geometry, "trailM");
            ForkOffsetM = Positive(geometry, "forkOffsetM");
            SteeringAxisGroundZ = Number(Field(geometry, "steeringAxisGroundZ"));
            SteeringAxis = Vector(Field(geometry, "steeringAxisDir"));
            FrontAxle = Vector(Field(geometry, "frontAxle"));
            RearAxle = Vector(Field(geometry, "rearAxle"));
            var hardPoints = Field(root, "hardPoints").Elements().Where(e => Type(e) == "array");
            HardPoints = new ReadOnlyDictionary<string, Vec3>(hardPoints.ToDictionary(e => e.Name.LocalName, e => Vector(e)));

            FootDownLeft = String(rider, "footDownSide") switch
            {
                "left" => true,
                "right" => false,
                _ => throw new FormatException("Invalid footDownSide.")
            };
            FootDownLeanRad = Positive(rider, "footDownLeanRad");
            TorsoLeanRad = Positive(rider, "torsoLeanRad");
            RiderEntry = Vector(Field(rider, "entry"));

            BikeMassKg = Positive(dynamics, "massKg");
            RiderMassKg = Positive(dynamics, "riderMassKg");
            ComM = Vector(Field(dynamics, "comM"));
            DragAreaM2 = Positive(dynamics, "dragAreaM2");
            RollingResistance = Optional(dynamics, "rollingResistance", 0);
            MaxLeanRad = Positive(dynamics, "maxLeanRad");
            if (RakeRad >= Math.PI / 2 || SteeringAxis.Y <= 0 || ComM.Y <= 0 ||
                ComM.Z <= RearAxle.Z || ComM.Z >= FrontAxle.Z || FrontAxle.Z <= RearAxle.Z ||
                MaxLeanRad >= Math.PI / 2 || FootDownLeanRad >= MaxLeanRad)
                throw new FormatException("Invalid two-wheel geometry or lean range.");

            // Basalt's v1 spec omits brake decelerations. Optional fields override these defaults.
            FrontBrakeMaxDecel = Optional(dynamics, "brakeFrontMaxDecel", IsBicycle ? 5.5 : 12.5);
            RearBrakeMaxDecel = Optional(dynamics, "brakeRearMaxDecel", IsBicycle ? 3.0 : 4.0);
            var ratios = ArrayOf(Field(dynamics, "gearRatios"));
            if (ratios.Length == 0 || ratios.Any(r => r <= 0))
                throw new FormatException("Expected positive gear ratios.");
            if (IsBicycle)
            {
                if (dynamics.Element("gears") is XElement count && Number(count) != ratios.Length)
                    throw new FormatException("Gear count does not match gearRatios.");
                double sprockets = Positive(geometry, "frontTeeth") / Positive(geometry, "rearTeeth");
                GearRatios = Array.AsReadOnly(Array.ConvertAll(ratios, r => r * sprockets));
                BottomBracket = Vector(Field(geometry, "bottomBracket"));
                CrankLengthM = Positive(geometry, "crankLengthM");
                PedalPowerW = Positive(dynamics, "pedalPowerW");
                SprintPowerW = Positive(dynamics, "sprintPowerW");
                MaxPedalForceN = Positive(dynamics, "maxPedalForceN");
                CadenceRpm = Positive(dynamics, "cadenceRpm");
                return;
            }

            GearRatios = Array.AsReadOnly(ratios);
            SwingarmPivot = Vector(Field(geometry, "swingarmPivot"));
            if (SwingarmPivot.Z <= RearAxle.Z) throw new FormatException("The swingarm pivot must be ahead of the rear axle.");
            ForkTravelM = Optional(geometry, "forkTravelM", 0);
            RearTravelM = Optional(geometry, "rearTravelM", 0);
            IdleRpm = Positive(dynamics, "idleRpm");
            RedlineRpm = Positive(dynamics, "redlineRpm");
            PeakPowerW = Positive(dynamics, "peakPowerW");
            PeakPowerRpm = Positive(dynamics, "peakPowerRpm");
            PeakTorqueNm = Positive(dynamics, "peakTorqueNm");
            PeakTorqueRpm = Positive(dynamics, "peakTorqueRpm");
            PrimaryRatio = Positive(dynamics, "primaryRatio");
            FinalRatio = Positive(dynamics, "finalRatio");
            Efficiency = Positive(dynamics, "efficiency");
            if (!(IdleRpm < PeakTorqueRpm && PeakTorqueRpm < PeakPowerRpm && PeakPowerRpm < RedlineRpm) || Efficiency > 1)
                throw new FormatException("Invalid motorcycle RPM range or drivetrain efficiency.");
        }

        static string Type(XElement element) => (string)element.Attribute("type");
        static XElement Field(XElement parent, string key) => parent.Element(key) ??
            throw new FormatException($"Missing two-wheel field '{key}'.");

        static string String(XElement parent, string key)
        {
            XElement value = Field(parent, key);
            return Type(value) == "string" && value.Value.Length > 0 ? value.Value :
                throw new FormatException($"Expected a string for '{key}'.");
        }

        static double Number(XElement value)
        {
            if (Type(value) != "number" ||
                !double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) ||
                double.IsNaN(result) || double.IsInfinity(result))
                throw new FormatException($"Expected a finite number for '{value.Name}'.");
            return result;
        }

        static double Positive(XElement parent, string key)
        {
            double value = Number(Field(parent, key));
            return value > 0 ? value : throw new FormatException($"Expected a positive value for '{key}'.");
        }

        static double Optional(XElement parent, string key, double fallback)
        {
            if (parent.Element(key) is not XElement value) return fallback;
            double number = Number(value);
            return number >= 0 ? number : throw new FormatException($"Expected a non-negative value for '{key}'.");
        }

        static double[] ArrayOf(XElement element) => Type(element) == "array"
            ? element.Elements().Select(Number).ToArray()
            : throw new FormatException($"Expected an array for '{element.Name}'.");

        static Vec3 Vector(XElement element, bool mirror = true)
        {
            double[] values = ArrayOf(element);
            if (values.Length != 3) throw new FormatException($"Expected three components for '{element.Name}'.");
            return new Vec3(mirror ? -values[0] : values[0], values[1], values[2]);
        }
    }
}
