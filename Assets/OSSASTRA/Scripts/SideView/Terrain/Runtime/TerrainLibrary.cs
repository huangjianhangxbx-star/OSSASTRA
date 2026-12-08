/* 素材库收藏可复用的图件引用，支持从工坊添加项目自有 Sprite 或图片。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CreateAssetMenu(menuName = "OSSASTRA/地图/地形素材库", fileName = "新建地形素材库")]
    public sealed class TerrainLibrary : ScriptableObject
    {
#if UNITY_EDITOR
        [SerializeField, HideInInspector] private TerrainRequirementReference[] requirementReferences = System.Array.Empty<TerrainRequirementReference>();
#endif
        [HideInInspector] public TerrainRule[] shapeRules = Array.Empty<TerrainRule>();
        public static readonly string[] ShapeNames = { "内部填充", "顶面", "左墙", "右墙", "洞顶／底面", "外角", "内角", "短边端头", "附着装饰" };
        [InspectorName("基础地形铺设规则")] public TerrainPlatformRule platformRule;
        [Serializable]
        public sealed class Seam
        {
            public TerrainArt art;
            public TerrainPlatformRule.Role role;
            // Pixels measured from the left, right and top edges of the cropped artwork.
            public float leftInset, rightInset, surfaceDepth;
        }
        [HideInInspector] public List<Seam> platformSeams = new List<Seam>();
        public Rect PlatformPixels(TerrainArt art, TerrainPlatformRule.Role role)
        {
            var size = art.PixelSize;
            var seam = platformSeams?.Find(s => s != null && s.art == art && s.role == role);
            float left = role == TerrainPlatformRule.Role.Left ? 0 : Mathf.Clamp(seam?.leftInset ?? 0, 0, size.x - 1);
            float right = role == TerrainPlatformRule.Role.Right ? 0 : Mathf.Clamp(seam?.rightInset ?? 0, 0, size.x - left - 1);
            return new Rect(left, Mathf.Clamp(seam?.surfaceDepth ?? 0, 0, size.y), size.x - left - right, size.y);
        }
        [HideInInspector] public TerrainArt[] leftVariants = Array.Empty<TerrainArt>();
        [HideInInspector] public TerrainArt[] rightVariants = Array.Empty<TerrainArt>();
        public TerrainArt[] EndChoices(bool left)
        {
            var first = left ? platformLeft : platformRight;
            var extra = left ? leftVariants : rightVariants;
            return new[]{first}.Concat(extra ?? Array.Empty<TerrainArt>()).Where(a => a && a.Image).ToArray();
        }
        [InspectorName("顶面 · 左端")] public TerrainArt platformLeft;
        [InspectorName("顶面 · 中段变体")] public TerrainArt[] platformMiddle = Array.Empty<TerrainArt>();
        [InspectorName("顶面 · 右端")] public TerrainArt platformRight;
        public TerrainArt[] items = Array.Empty<TerrainArt>();
        public TerrainFamily[] families = Array.Empty<TerrainFamily>();
        [SerializeField] private List<TerrainLayer> layerDefaults = new List<TerrainLayer>();
        public IEnumerable<TerrainLayer> LayerDefaults => (layerDefaults ?? Enumerable.Empty<TerrainLayer>())
            .Where(layer => layer != null).Select(layer => layer.Copy());
        public TerrainLayer LayerDefault(string id) => layerDefaults?.FirstOrDefault(layer => layer?.Id == id)?.Copy();

        public void StoreLayerDefault(TerrainLayer layer)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            layerDefaults ??= new List<TerrainLayer>();
            var value = new TerrainLayer { kind = layer.kind, id = layer.Id, label = layer.label };
            value.CopyDrawingFrom(layer);
            int index = layerDefaults.FindIndex(previous => previous?.Id == value.Id);
            if (index < 0) layerDefaults.Add(value);
            else layerDefaults[index] = value;
        }
    }
}
