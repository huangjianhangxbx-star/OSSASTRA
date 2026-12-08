using System;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CreateAssetMenu(menuName = "OSSASTRA/地图/地形主题", fileName = "新建地形主题")]
    public sealed class TerrainMapTheme : ScriptableObject
    {
        [InspectorName("基础地形画笔")] public TerrainLibrary[] terrainBrushes = Array.Empty<TerrainLibrary>();
        [InspectorName("地形修饰画笔")] public TerrainFamily[] decorBrushes = Array.Empty<TerrainFamily>();
        [InspectorName("图层预设")] public TerrainLayer[] layerPresets = Array.Empty<TerrainLayer>();
    }
}
