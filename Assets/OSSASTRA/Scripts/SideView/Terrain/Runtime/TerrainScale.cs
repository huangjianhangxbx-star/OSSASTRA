using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainSizeUnit { Cells, World, ReferencePixels }

    /// <summary>Authoring lengths for explicit workshop meshes. The logical grid is serialized per map.</summary>
    public static class TerrainScale
    {
        // Hornet root collider and the map's 1-world-unit tile were measured in the same XY space.
        public const float ReferenceBodyHeight = 2.0788989067f;
        public const float BaselineBodyHeight = 1.5f;
        public const float RecommendedCell = BaselineBodyHeight / ReferenceBodyHeight;
        public const int DrawingPixels = 64;
        public const int Version = 1;

        public static void ApplyNewMap(TerrainMap map)
        {
            map.cellSize = RecommendedCell;
            map.referencePixelsPerCell = DrawingPixels;
            map.scalePresetVersion = Version;
        }

        public static float Cell(TerrainMap map) => Mathf.Max(.05f, map.cellSize);
        public static int PixelsPerCell(TerrainMap map) =>
            map.referencePixelsPerCell > 0 ? map.referencePixelsPerCell : DrawingPixels;

        public static Vector2 WorldSize(Vector2 length, TerrainSizeUnit unit, TerrainMap map)
        {
            switch (unit)
            {
                case TerrainSizeUnit.World: return length;
                case TerrainSizeUnit.ReferencePixels: return length * (Cell(map) / PixelsPerCell(map));
                default: return length * Cell(map);
            }
        }

        public static Vector2 StampCells(TerrainArt art, TerrainMap map)
        {
            if (art.stampSize.x > 0 && art.stampSize.y > 0)
                return WorldSize(art.stampSize, art.stampSizeUnit, map) / Cell(map);
            return new Vector2(2.6f, 2.6f * art.PixelSize.y / Mathf.Max(1, art.PixelSize.x));
        }
    }
}
