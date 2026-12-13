using GameSystems.Vehicles;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    public class WearMaterialTests
    {
        // The carkit cars' materials (mote_hatch, vireo_coupe, halden_suv) as wear.js sorts them.
        [TestCase("Paint", true, false)]
        [TestCase("Plastic_Textured", true, true)]
        [TestCase("Trim_GlossBlack", true, true)]
        [TestCase("Trim_SatinBlack", true, true)]
        [TestCase("Paint_Caliper", true, false)]
        [TestCase("Interior_Plastic", false, true)]
        [TestCase("Cavity_Black", false, false)]
        [TestCase("Glass_Tinted", false, false)]
        [TestCase("Lamp_LED_Head", false, false)]
        [TestCase("Metal_Chrome", false, false)]
        [TestCase("Rubber_Tire", false, false)]
        [TestCase("", false, false)]
        public void SortsTheCarkitMaterialsAsWearJs(string name, bool wear, bool plastic)
        {
            Assert.That(WearMaterial.Is(name), Is.EqualTo(wear));
            Assert.That(WearMaterial.IsPlastic(name), Is.EqualTo(plastic));
        }
    }
}
