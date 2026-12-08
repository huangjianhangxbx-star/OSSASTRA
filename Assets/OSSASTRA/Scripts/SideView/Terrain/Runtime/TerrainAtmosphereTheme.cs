/* 共享场景氛围默认，地图通过显式覆盖改变单图。 */
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CreateAssetMenu(menuName = "OSSASTRA/地图/场景氛围主题")]
    public sealed class TerrainAtmosphereTheme : ScriptableObject
    {
        [ColorUsage(false,true), InspectorName("区域场景基础光")] public Color regionWorld = Color.white;
        [ColorUsage(false,true), InspectorName("区域角色基础光")] public Color regionCharacter = Color.white;
        public TerrainAtmosphereCompensation compensation = TerrainAtmosphereCompensation.Default;
        public TerrainAtmosphereLight[] presets = System.Array.Empty<TerrainAtmosphereLight>();
    }
}
