namespace Ossastra.SideView.TerrainWorkshop
{
    // Keep the historical entry callable by older local editor tools.
    internal static class TerrainWorkshopExample
    {
        public static TerrainMap Create() => TerrainCaveTheme05.EnsureSample();
    }
}
