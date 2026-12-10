using System.IO;
using NUnit.Framework;

namespace GameSystems.Cover.Tests
{
    public static class Paths
    {
        /// <summary>unity/Packages/com.gamesystems.cover, found from the test binary (bin/Debug/net8.0).</summary>
        public static string Package => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../../Packages/com.gamesystems.cover"));
        public static string Core => Path.Combine(Package, "Runtime", "Core");
        public static string Data => Path.Combine(Package, "Runtime", "Data");
        public static string ConfigJson => Path.Combine(Data, "cover.data.json");
        public static string ProfilesJson => Path.Combine(Data, "cover-profiles.data.json");
    }
}
