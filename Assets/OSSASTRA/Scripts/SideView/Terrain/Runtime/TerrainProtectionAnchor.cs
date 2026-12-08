/* 给任意作者场景物件提供稳定的地形保护接触点。显隐、活跃状态及相机裁剪均不参与保护判定。 */
using System;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [DisallowMultipleComponent]
    public sealed class TerrainProtectionAnchor : MonoBehaviour
    {
        [HideInInspector] public string id;
        public Vector2 contactOffset;
        public string StableId => id;

        public TerrainPoint Cell(TerrainWorkshopRoot root)
        {
            Vector3 contact = root.transform.InverseTransformPoint(transform.TransformPoint(contactOffset));
            float cell = TerrainScale.Cell(root.map);
            return new TerrainPoint(Mathf.FloorToInt(contact.x / cell), Mathf.FloorToInt(contact.y / cell));
        }

        public static TerrainProtectionAnchor Find(TerrainWorkshopRoot root, string stableId)
        {
            if (root == null || string.IsNullOrEmpty(stableId) || !root.gameObject.scene.isLoaded) return null;
            TerrainProtectionAnchor match = null;
            foreach (var sceneRoot in root.gameObject.scene.GetRootGameObjects())
                foreach (var anchor in sceneRoot.GetComponentsInChildren<TerrainProtectionAnchor>(true))
                {
                    if (!string.Equals(anchor.id, stableId, StringComparison.Ordinal)) continue;
                    if (match != null) return null;
                    match = anchor;
                }
            return match;
        }

        public static TerrainPoint? Resolve(TerrainWorkshopRoot root, string stableId)
        {
            var anchor = Find(root, stableId);
            return anchor != null ? anchor.Cell(root) : (TerrainPoint?)null;
        }
    }
}
