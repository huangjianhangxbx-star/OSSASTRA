using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [DisallowMultipleComponent]
    [AddComponentMenu("OSSASTRA/地图/图件绘制分组")]
    public sealed class TerrainPrefabDrawing : MonoBehaviour
    {
        [Serializable]
        public sealed class Group
        {
            public string label;
            public Transform node;
            public string layerId;
            public int orderOffset;
        }

        public Group[] groups = Array.Empty<Group>();

        public bool TryValidate(out string issue)
        {
            issue = null;
            if (groups == null || groups.Length == 0) return true;
            var roots = new HashSet<Transform>();
            foreach (var group in groups)
            {
                var node = group?.node;
                if (!node) continue;
                if (node == transform || !node.IsChildOf(transform))
                {
                    issue = $"「{node.name}」需要是此图件根节点下面的子节点。";
                    return false;
                }
                if (!roots.Add(node))
                {
                    issue = $"「{node.name}」已被重复指定，请保留一个归属。";
                    return false;
                }
            }
            foreach (var node in roots)
                for (var parent = node.parent; parent != transform; parent = parent.parent)
                    if (roots.Contains(parent))
                    {
                        issue = $"「{parent.name}」已包含「{node.name}」，请只指定其中一个。";
                        return false;
                    }
            return true;
        }
    }
}
