using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
#if UNITY_EDITOR
    [System.Serializable]
    internal sealed class TerrainRequirementReference
    {
        public string requirement;
        public UnityEngine.Object image;
    }
#endif

    [CreateAssetMenu(menuName = "OSSASTRA/地图/横版平台铺设规则", fileName = "横版平台铺设规则")]
    public sealed class TerrainPlatformRule : ScriptableObject
    {
#if UNITY_EDITOR
        [SerializeField, HideInInspector] private TerrainRequirementReference[] requirementReferences = System.Array.Empty<TerrainRequirementReference>();
#endif
        public enum Role { Left, Middle, Right }
        public static readonly string[] SlotNames = { "顶面 · 左端", "顶面 · 连续中段", "顶面 · 右端" };

        [InspectorName("交替使用中段变体")] public bool alternate = true;

        public string Missing(TerrainLibrary library)
        {
            if (library == null) return "请选择地形素材库";
            bool Valid(TerrainArt art) => art != null && art.Image != null && System.Array.IndexOf(library.items, art) >= 0;
            var missing = new System.Collections.Generic.List<string>();
            if (!System.Array.Exists(library.EndChoices(true), Valid)) missing.Add("左端");
            if (library.platformMiddle == null || library.platformMiddle.Length == 0 ||
                !System.Array.TrueForAll(library.platformMiddle, Valid)) missing.Add("中段");
            if (!System.Array.Exists(library.EndChoices(false), Valid)) missing.Add("右端");
            return missing.Count == 0 ? null : "请从本库配置有效图件：" + string.Join("、", missing);
        }
    }
}
