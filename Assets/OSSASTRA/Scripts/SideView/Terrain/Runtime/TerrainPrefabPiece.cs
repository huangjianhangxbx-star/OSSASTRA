using System;
using System.Collections.Generic;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.SideView.TerrainWorkshop
{
    [ExecuteAlways, DisallowMultipleComponent]
    [AddComponentMenu("OSSASTRA/地图/工坊预制图件")]
    public sealed class TerrainPrefabPiece : MonoBehaviour
    {
        [SerializeField, HideInInspector] private TerrainWorkshopRoot owner;
        [SerializeField, HideInInspector] private string layerId;
        [InspectorName("层内顺序偏移")] public int orderOffset;

        public TerrainWorkshopRoot Owner => owner;
        public string LayerId => layerId;
        public TerrainLayer AssignedLayer => owner && owner.map ? owner.map.Layer(layerId) : null;

        private const HideFlags GeneratedFlags = HideFlags.HideInInspector | HideFlags.DontSave;

        // Keep the author’s original SortingGroups, including their order inside a subgroup.
        private sealed class GroupState
        {
            public SortingGroup group;
            public bool generated, enabled, sortAtRoot, used;
            public int layer, order;

            public void Restore()
            {
                if (!group) return;
                if (!generated)
                {
                    group.sortingLayerID = layer;
                    group.sortingOrder = order;
                    group.sortAtRoot = sortAtRoot;
                }
                group.enabled = !generated && enabled;
            }
        }

        private readonly Dictionary<Transform, GroupState> sorting = new Dictionary<Transform, GroupState>();
        private readonly List<Transform> released = new List<Transform>();
        private readonly Dictionary<Transform, TerrainLayer> drawLayers = new Dictionary<Transform, TerrainLayer>();
        private readonly Dictionary<SpriteRenderer, Material> sources = new Dictionary<SpriteRenderer, Material>();
        private SideViewComparisonCardCatalog catalog;
        private TerrainPrefabDrawing drawing;
        private TerrainLayer appliedLayer;
        private int stateKey;
        private bool dirty = true;
        private float nextCatalogSearch;
#if UNITY_EDITOR
        private bool resumeAfterSave;
#endif

        public void Bind(TerrainWorkshopRoot target, TerrainLayer layer)
        {
            owner = target;
            layerId = layer.Id;
            Apply();
        }

        public void Apply()
        {
            dirty = true;
            Refresh();
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += BeforeSceneSave;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += AfterSceneSave;
#endif
            Apply();
        }
#if UNITY_EDITOR
        private void BeforeSceneSave(UnityEngine.SceneManagement.Scene scene, string path)
        {
            if (gameObject.scene != scene) return;
            // Save authored SortingGroup values, including instance overrides. Restore the
            // workshop's transient display after the snapshot is serialized.
            resumeAfterSave = false;
            foreach (var state in sorting.Values)
                if (!state.generated && state.used)
                {
                    state.Restore();
                    resumeAfterSave = true;
                }
            if (resumeAfterSave) dirty = true;
        }
        private void AfterSceneSave(UnityEngine.SceneManagement.Scene scene)
        {
            if (gameObject.scene == scene && resumeAfterSave)
            {
                resumeAfterSave = false;
                Apply();
            }
        }
#endif
        private void OnValidate() => dirty = true;
        private void OnTransformChildrenChanged() => dirty = true;
        private void Update() => Refresh();

        private void Refresh()
        {
            if (!isActiveAndEnabled) return;
            var layer = AssignedLayer;
            if (layer == null)
            {
                if (appliedLayer != null) Release();
                return;
            }
            if (layer.SupportsDepth && (layer.spaceMode == TerrainSpaceMode.TrueDepth ||
                layer.Id == TerrainMap.PropLayerId && layer.spaceMode == TerrainSpaceMode.GameplayPlane))
            {
                var position = owner.transform.InverseTransformPoint(transform.position);
                float depth = layer.spaceMode == TerrainSpaceMode.GameplayPlane ? 0 : layer.DecorationDepth(orderOffset);
                if (Mathf.Abs(position.z - depth) > .00001f)
                {
                    position.z = depth;
                    transform.position = owner.transform.TransformPoint(position);
                }
            }
            if (!drawing) TryGetComponent(out drawing);
            int key = ConfigurationKey(layer);
            bool rebuild = dirty || appliedLayer != layer || stateKey != key;
            if (rebuild)
            {
                ApplySorting(layer);
                appliedLayer = layer;
                stateKey = key;
                dirty = false;
            }
            if (!Application.IsPlaying(gameObject)) return;
            if (!catalog)
            {
                if (Time.unscaledTime < nextCatalogSearch) return;
                nextCatalogSearch = Time.unscaledTime + 1;
                foreach (var root in gameObject.scene.GetRootGameObjects())
                    if ((catalog = root.GetComponentInChildren<SideViewComparisonCardCatalog>(true))) break;
                rebuild = true;
            }
            if (catalog && rebuild)
            {
                var entries = ComparisonCards(layer);
                catalog.SetRuntimeCards(this, entries, Array.ConvertAll(entries, entry => entry.Renderer));
            }
        }

        private int ConfigurationKey(TerrainLayer layer)
        {
            var key = new HashCode();
            key.Add(orderOffset);
            key.Add(layer.kind);
            key.Add(layer.order);
            key.Add(layer.light);
            key.Add(layer.worldAmbientResponse);
            key.Add(layer.blurRadius1080);
            key.Add(layer.DisplayFocus(false));
            if (drawing && drawing.enabled && drawing.groups != null)
                foreach (var part in drawing.groups)
                {
                    if (part == null || !part.node) continue;
                    var target = owner.map.Layer(part.layerId);
                    key.Add(target);
                    key.Add(target?.kind);
                    key.Add(target?.order);
                    key.Add(part.orderOffset);
                    key.Add(part.node);
                    key.Add(part.node.parent);
                }
            return key.ToHashCode();
        }

        private GroupState Track(Transform node, SortingGroup existing = null)
        {
            if (sorting.TryGetValue(node, out var state) && state.group) return state;
            var group = existing ? existing : node.GetComponent<SortingGroup>();
            if (!group)
            {
                group = node.gameObject.AddComponent<SortingGroup>();
                group.hideFlags = GeneratedFlags;
            }
            state = new GroupState
            {
                group = group, generated = group.hideFlags == GeneratedFlags, enabled = group.enabled,
                sortAtRoot = group.sortAtRoot, layer = group.sortingLayerID, order = group.sortingOrder
            };
            sorting[node] = state;
            return state;
        }

        private void SortNode(Transform node, TerrainLayer layer, int instanceOffset, int partOffset)
        {
            var state = Track(node);
            state.used = true;
            state.group.sortingLayerID = SortingLayer.NameToID(TerrainLayer.SortingName(layer.kind));
            long order = (long)layer.order + instanceOffset + partOffset;
            state.group.sortingOrder = (int)Math.Max(short.MinValue, Math.Min(short.MaxValue, order));
            // A configured child must escape its enclosing group to draw across actors.
            state.group.sortAtRoot = true;
            state.group.enabled = true;
        }

        private void ApplySorting(TerrainLayer layer)
        {
            foreach (var state in sorting.Values) state.used = false;
            drawLayers.Clear();
            SortNode(transform, layer, orderOffset, 0);
            if (drawing && drawing.enabled && drawing.groups != null && drawing.TryValidate(out _))
                foreach (var part in drawing.groups)
                {
                    if (part == null || !part.node) continue;
                    var target = owner.map.Layer(part.layerId) ?? layer;
                    if (target == layer && part.orderOffset == 0) continue;
                    drawLayers.Add(part.node, target);
                    SortNode(part.node, target, target == layer ? orderOffset : 0, part.orderOffset);
                }
            foreach (var state in sorting.Values)
                if (!state.used) state.Restore();
            // Explicit root-sorting on an unassigned descendant would escape the item's draw level.
            foreach (var group in GetComponentsInChildren<SortingGroup>(true))
            {
                if (!group.enabled || !group.sortAtRoot || group.transform == transform || drawLayers.ContainsKey(group.transform) ||
                    group.GetComponentInParent<TerrainPrefabPiece>(true) != this) continue;
                var state = Track(group.transform, group);
                state.used = true;
                group.sortAtRoot = false;
            }
            ReleaseUnusedStates();
        }

        private void ReleaseUnusedStates()
        {
            released.Clear();
            foreach (var pair in sorting)
                if (!pair.Key || (!pair.Value.generated && !pair.Value.used)) released.Add(pair.Key);
            foreach (var node in released) sorting.Remove(node);
        }

        private TerrainLayer DrawLayer(Transform node, TerrainLayer fallback)
        {
            for (; node && node != transform; node = node.parent)
                if (drawLayers.TryGetValue(node, out var layer)) return layer;
            return fallback;
        }

        internal bool ControlsSorting(Transform node) => isActiveAndEnabled && AssignedLayer != null &&
            (node == transform || drawLayers.ContainsKey(node));

        public SideViewComparisonCardCatalog.Entry[] ComparisonCards(TerrainLayer layer)
        {
            var entries = new List<SideViewComparisonCardCatalog.Entry>();
            foreach (var sprite in GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (sprite.GetComponentInParent<TerrainPrefabPiece>(true) != this ||
                    sprite.GetComponentInParent<TerrainSceneDecoration>(true) is TerrainSceneDecoration decor &&
                    decor.RegistersComparisonRenderer(sprite)) continue;
                var material = sprite.sharedMaterial;
                if (!material || sprite.sharedMaterials.Length != 1) continue;
                // Animated sprites retain their property blocks. Custom shader effects keep their own material.
                switch (material.shader.name)
                {
                    case "Sprites/Default":
                    case "SceneLab/SourceSprite":
                    case "Universal Render Pipeline/2D/Sprite-Lit-Default":
                    case "Universal Render Pipeline/2D/Sprite-Unlit-Default":
                        sources[sprite] = material;
                        break;
                    case "Ossastra/SideView/ComparisonCard":
                        if (!sources.TryGetValue(sprite, out material)) continue;
                        break;
                    default: continue;
                }
                var draw = DrawLayer(sprite.transform, layer);
                entries.Add(TerrainWorkshopCardPolicy.Describe(draw.kind, layer.light, sprite, material));
            }
            return entries.ToArray();
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= BeforeSceneSave;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved -= AfterSceneSave;
#endif
            Release();
        }

        private void Release()
        {
            if (catalog) catalog.SetRuntimeCards(this, null);
            catalog = null;
            nextCatalogSearch = 0;
            appliedLayer = null;
            dirty = true;
            drawLayers.Clear();
            foreach (var state in sorting.Values)
            {
                state.Restore();
                state.used = false;
            }
            ReleaseUnusedStates();
        }

        private void OnDestroy()
        {
            foreach (var state in sorting.Values)
                if (state.generated && state.group)
                {
#if UNITY_EDITOR
                    if (!Application.IsPlaying(gameObject))
                    {
                        // 退出试玩或删除整件时，Unity 正在销毁同一物体上的组件。
                        // 等到下次编辑器更新，只清理单独移除图件组件后遗留的临时组。
                        var group = state.group;
                        UnityEditor.EditorApplication.delayCall += () =>
                        {
                            if (!group || group.hideFlags != GeneratedFlags || group.enabled) return;
                            var piece = group.GetComponentInParent<TerrainPrefabPiece>(true);
                            if (piece && piece.sorting.TryGetValue(group.transform, out var tracked) &&
                                tracked.group == group) return;
                            DestroyImmediate(group);
                        };
                        continue;
                    }
#endif
                    Destroy(state.group);
                }
        }
    }
}
