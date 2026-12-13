// 蓝花仍是工坊的独立装饰。只在同一场景、同一地面上查找指定材质，交叠时交给最近的主花。
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.Interaction
{
    internal sealed class SaveFlowerBed
    {
        private static readonly int Wave = Shader.PropertyToID("_FlowerWave");
        private readonly List<SpriteRenderer> flowers = new List<SpriteRenderer>();
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private Vector4 state;

        public void Bind(SaveFlowerView owner, Material material, float radius)
        {
            Release();
            var scene = owner.gameObject.scene;
            if (material == null || radius <= 0 || !scene.isLoaded || !material.HasProperty(Wave)) return;
            var roots = scene.GetRootGameObjects();
            var points = new List<SaveFlowerView>();
            var sprites = new List<SpriteRenderer>();
            foreach (var root in roots) points.AddRange(root.GetComponentsInChildren<SaveFlowerView>(true));
            var origin = owner.transform.position;
            foreach (var root in roots)
            {
                root.GetComponentsInChildren(true, sprites);
                foreach (var item in sprites)
                {
                    if (item.sharedMaterial != material) continue;
                    var pos = item.transform.position;
                    float distance = owner.BedDistance(pos, material);
                    if (float.IsPositiveInfinity(distance)) continue;
                    bool closest = true;
                    foreach (var other in points)
                    {
                        if (other == owner || !other.isActiveAndEnabled) continue;
                        float d = other.BedDistance(pos, material);
                        if (d < distance || d == distance && other.GetInstanceID() < owner.GetInstanceID())
                        {
                            closest = false;
                            break;
                        }
                    }
                    if (closest) flowers.Add(item);
                }
            }
            state = new Vector4(origin.x, 0, 1f / radius, 1f);
        }

        public void Show(float seconds)
        {
            state.y = seconds;
            foreach (var item in flowers)
            {
                if (item == null) continue;
                item.GetPropertyBlock(block);
                block.SetVector(Wave, state);
                item.SetPropertyBlock(block);
            }
        }

        public void Release()
        {
            state = Vector4.zero;
            Show(0);
            flowers.Clear();
        }
    }
}
