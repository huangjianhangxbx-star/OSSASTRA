/* 使用原工坊占格运行正式地块改造，并保留关闭改造时的旧缺口研究入口。 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ossastra.SideView.TerrainLab;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.SideView.TerrainWorkshop
{
    [DisallowMultipleComponent]
    public sealed class RuntimeTerrainStudy : MonoBehaviour
    {
        private const string BakedOutputName = "地形工坊 · 派生输出";
        public TerrainWorkshopRoot workshop;
        public Vector2Int gateMin = new Vector2Int(12, -1);
        public Vector2Int gateMax = new Vector2Int(14, 0);
        public bool showControls = true;
        public LayerMask placementObstacleLayers;

        private TerrainGrid grid;
        private TerrainTile[] initialTiles;
        private TerrainTile[] gate;
        private readonly List<(MeshRenderer renderer, bool wasHidden)> bakedCards =
            new List<(MeshRenderer, bool)>();
        private readonly List<(BoxCollider collider, bool wasEnabled)> bakedColliders =
            new List<(BoxCollider, bool)>();
        private GameObject output;
        private SideViewComparisonCardCatalog catalog;
        private readonly List<Material> generatedMaterials = new List<Material>();
        private TerrainMutationOutput mutationOutput;
        private TerrainSolution researchSolution;

        public TerrainModificationState State { get; private set; }
        public TerrainSolution CurrentSolution => mutationOutput?.Solution ?? researchSolution;
        public Transform CurrentOutput => mutationOutput?.Root ?? (output == null ? null : output.transform);
        public string Status { get; private set; } = "等待进入 Play";
        public int CellCount => State?.Snapshot.Current.Count ?? grid?.Count ?? 0;
        public int RebuiltCards => mutationOutput?.RebuiltCards ?? 0;
        public int RebuiltModelChunks => mutationOutput?.RebuiltModelChunks ?? 0;
        public int RebuiltColliders => mutationOutput?.RebuiltColliders ?? 0;
        public float LastPublishMilliseconds => mutationOutput?.LastPublishMilliseconds ?? 0;

        private void Start()
        {
            if (workshop == null) workshop = GetComponent<TerrainWorkshopRoot>();
            if (workshop?.map?.modification?.enabled == true)
            {
                if (PrepareModification())
                {
                    PublishModification(State.Snapshot);
                    if (File.Exists(State.SampleSavePath)) LoadModification();
                }
                return;
            }
            if (Prepare() && bakedColliders.Count == 0) Commit(grid);
        }

        private void OnEnable()
        {
            if (State != null && PrepareModification()) PublishModification(State.Snapshot);
        }

        private bool PrepareModification()
        {
            if (!Application.isPlaying || !isActiveAndEnabled || workshop?.map?.modification?.enabled != true) return false;
            mutationOutput ??= new TerrainMutationOutput(workshop, this);
            State ??= new TerrainModificationState(workshop.map, PublishModification, id => TerrainProtectionAnchor.Resolve(workshop, id));
            if (!State.CanModify)
            {
                Status = "请为作者地图启用地块改造并保存稳定身份。";
                return false;
            }
            return true;
        }

        private bool PublishModification(TerrainModificationSnapshot snapshot)
        {
            if (mutationOutput == null || !isActiveAndEnabled) return false;
            bool published = mutationOutput.Publish(snapshot, workshop.map.modification.interior);
            Status = published ? $"实体 {snapshot.Current.Count} 格 · 改造 {snapshot.Changed.Count} 格"
                : "地块改造未提交。 " + mutationOutput.Error;
            return published;
        }

        public TerrainStorageResult SaveModification() =>
            ApplyStorage(state => state.Save(state.SampleSavePath));

        public TerrainStorageResult LoadModification() =>
            ApplyStorage(state => state.Load(state.SampleSavePath, PlacementAccess));

        public TerrainStorageResult ResetModification() => ApplyStorage(state =>
        {
            var reset = state.Reset(PlacementAccess);
            if (!reset.Success || !File.Exists(state.SampleSavePath)) return reset;
            var saved = state.Save(state.SampleSavePath);
            return saved.Success
                ? new TerrainStorageResult(TerrainModifyReason.Allowed, "已恢复作者地形并更新试玩存档。")
                : new TerrainStorageResult(saved.Reason, "已恢复本次试玩的作者地形。 " + saved.Detail);
        });

        private TerrainStorageResult ApplyStorage(Func<TerrainModificationState, TerrainStorageResult> apply)
        {
            if (!isActiveAndEnabled || State == null) return new TerrainStorageResult(TerrainModifyReason.Disabled);
            var result = apply(State);
            Status = result.Detail;
            return result;
        }

        private TerrainModifyReason PlacementAccess(TerrainPoint point) =>
            BlocksPlacement(point) ? TerrainModifyReason.ActorOverlap : TerrainModifyReason.Allowed;

        public bool BlocksPlacement(TerrainPoint point)
        {
            var root = workshop.transform;
            float cell = TerrainScale.Cell(workshop.map);
            float depth = Mathf.Max(.2f, workshop.map.collisionDepth);
            var scale = root.lossyScale;
            var half = Vector3.Scale(new Vector3(cell * .499f, cell * .499f, depth * .499f),
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            Physics.SyncTransforms();
            return Physics.OverlapBox(root.TransformPoint((point.x + .5f) * cell, (point.y + .5f) * cell, 0),
                    half, root.rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore)
                .Any(hit => hit is CharacterController || (placementObstacleLayers.value & (1 << hit.gameObject.layer)) != 0);
        }

        public bool Occupied(TerrainPoint point) => (State?.Snapshot.Current ?? grid)?.TryGetKit(point, out _) == true;

        public bool Dig()
        {
            if (!Prepare()) return false;
            var draft = new TerrainGrid(grid.Tiles);
            if (draft.Paint(gate.Select(tile => tile.point), null) == 0) return false;
            return Commit(draft);
        }

        public bool Refill()
        {
            if (!Prepare()) return false;
            var missing = gate.Where(tile => !grid.TryGetKit(tile.point, out _)).ToArray();
            if (missing.Length == 0) return false;
            if (OverlapsCharacter(missing))
            {
                Status = "缺口中有角色，请先离开再回填。";
                return false;
            }
            var draft = new TerrainGrid(grid.Tiles);
            foreach (var group in missing.GroupBy(tile => tile.kit))
                draft.Paint(group.Select(tile => tile.point), group.Key);
            return Commit(draft);
        }

        public bool ResetTerrain()
        {
            if (!Prepare() || output == null) return false;
            var missing = gate.Where(tile => !grid.TryGetKit(tile.point, out _)).ToArray();
            if (OverlapsCharacter(missing))
            {
                Status = "缺口中有角色，请先离开再恢复。";
                return false;
            }
            var original = new TerrainGrid(initialTiles);
            if (bakedColliders.Count == 0) return Commit(original);

            var solution = TerrainAssembly.Solve(workshop.map, original);
            ReleaseOutput();
            SetBakedEnabled(true);
            grid = original;
            researchSolution = solution;
            Physics.SyncTransforms();
            Report();
            return true;
        }

        private bool Prepare()
        {
            if (!Application.isPlaying || !isActiveAndEnabled) return false;
            if (grid != null) return true;
            if (workshop == null) workshop = GetComponent<TerrainWorkshopRoot>();
            if (workshop == null || workshop.map == null)
            {
                Status = "缺少工坊地图。";
                return false;
            }
            if (workshop.map.modification?.enabled == true) return false;

            initialTiles = workshop.map.Read().Tiles.ToArray();
            gate = initialTiles.Where(tile =>
                tile.point.x >= gateMin.x && tile.point.x <= gateMax.x &&
                tile.point.y >= gateMin.y && tile.point.y <= gateMax.y).ToArray();
            if (gate.Length == 0)
            {
                Status = "试验缺口内没有原始实体格。";
                return false;
            }
            grid = new TerrainGrid(initialTiles);
            researchSolution = TerrainAssembly.Solve(workshop.map, grid);
            catalog = workshop.gameObject.scene.GetRootGameObjects()
                .SelectMany(go => go.GetComponentsInChildren<SideViewComparisonCardCatalog>(true)).FirstOrDefault();

            var baked = workshop.transform.Find(BakedOutputName);
            if (baked != null)
            {
                foreach (Transform child in baked)
                {
                    if (child.name.StartsWith("碰撞 ", StringComparison.Ordinal))
                        bakedColliders.AddRange(child.GetComponentsInChildren<BoxCollider>(true)
                            .Select(collider => (collider, collider.enabled)));
                    else if (IsTerrainCard(child.name) && child.TryGetComponent(out MeshRenderer renderer))
                        bakedCards.Add((renderer, renderer.forceRenderingOff));
                }
            }
            Report();
            return true;
        }

        private bool Commit(TerrainGrid draft)
        {
            var map = workshop.map;
            var materials = new List<Material>();
            var cards = new List<SideViewComparisonCardCatalog.Entry>();
            var staged = new GameObject("运行时地形");
            staged.SetActive(false);
            staged.transform.SetParent(workshop.transform, false);
            try
            {
                var solution = TerrainAssembly.Solve(map, draft);
                foreach (var group in Collect(map, solution))
                {
                    var child = AddChild(staged.transform, group.Key.layer.ToString());
                    var patch = child.AddComponent<NgTerrainPatch>();
                    patch.SetQuads(group.Select(part =>
                        new NgTerrainPatch.Quad(part.A, part.B, part.C, part.D, part.FlipX, part.FlipY)
                            { uv = part.UV, fadeVertices = part.FadeVertices }).ToArray());
                    var renderer = child.GetComponent<MeshRenderer>();
                    var material = CreateSurface(group.Key.texture, group.Key.tint);
                    materials.Add(material);
                    renderer.sharedMaterial = material;
                    renderer.sortingLayerName = TerrainLayer.SortingName(group.Key.layer);
                renderer.sortingOrder = group.Key.order;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    child.AddComponent<TerrainWorkshopCardPolicy>().Configure(0, group.Key.light, default, group.Key.groupId, group.Key.layerId);
                    if (catalog != null) cards.Add(TerrainWorkshopCardPolicy.Describe(group.Key.layer, group.Key.light, renderer));
                }
                var collision = AddChild(staged.transform, "3D 碰撞");
                float cell = Mathf.Max(.05f, map.cellSize);
                float depth = Mathf.Max(.2f, map.collisionDepth);
                foreach (var box in draft.CollisionBoxes())
                {
                    var collider = collision.AddComponent<BoxCollider>();
                    collider.center = new Vector3((box.X + box.Width * .5f) * cell,
                        (box.Y + box.Height * .5f) * cell, 0);
                    collider.size = new Vector3(box.Width * cell, box.Height * cell, depth);
                }
                staged.SetActive(true);
                if (staged.GetComponentsInChildren<MeshFilter>().Any(filter => filter.sharedMesh == null))
                    throw new InvalidOperationException("地形画片网格未生成。");

                SetBakedEnabled(false);
                ReleaseOutput();
                output = staged;
                if (catalog != null) catalog.SetRuntimeCards(this, cards.ToArray());
                generatedMaterials.AddRange(materials);
                grid = draft;
                researchSolution = solution;
                Physics.SyncTransforms();
                Report();
                return true;
            }
            catch (Exception error)
            {
                staged.SetActive(false);
                Destroy(staged);
                foreach (var material in materials) Destroy(material);
                Status = "本次编辑未提交。 " + error.Message;
                return false;
            }
        }

        private bool OverlapsCharacter(TerrainTile[] cells)
        {
            var root = workshop.transform;
            float cell = Mathf.Max(.05f, workshop.map.cellSize);
            float depth = Mathf.Max(.2f, workshop.map.collisionDepth);
            var scale = root.lossyScale;
            var half = Vector3.Scale(new Vector3(cell * .47f, cell * .47f, depth * .49f),
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            Physics.SyncTransforms();
            return cells.Any(tile => Physics.OverlapBox(root.TransformPoint((tile.point.x + .5f) * cell,
                (tile.point.y + .5f) * cell, 0), half, root.rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore)
                .Any(hit => hit is CharacterController));
        }

        private static IEnumerable<IGrouping<(TerrainLayerKind layer, string layerId, string groupId,
            int order, float light, Texture2D texture, Color tint), TerrainPart>> Collect(TerrainMap map, TerrainSolution solution)
        {
            var parts = solution.Parts.Where(p => p.Layer == TerrainLayerKind.Body ||
                p.Layer == TerrainLayerKind.Border || p.Layer == TerrainLayerKind.Decor || TerrainMap.IsDecorSide(p.Layer));
            return parts.GroupBy(p => (p.Layer, p.LayerId ?? TerrainMap.DefaultLayerId(p.Layer), p.DecorGroup?.id,
                p.SortOrder(map), p.Light(map), p.Art == null ? null : p.Art.Image, p.Tint));
        }

        private Material CreateSurface(Texture2D texture, Color tint)
        {
            var template = workshop.cardMaterial;
            var shader = template != null ? template.shader : Shader.Find("Sprites/Default");
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("没有可用的地形画片材质。");
            var material = template != null ? new Material(template) : new Material(shader);
            if (!material.HasProperty("_MainTex") || !material.HasProperty("_Color"))
            {
                Destroy(material);
                throw new InvalidOperationException("画片材质缺少 MainTex 或 Color。");
            }
            material.hideFlags = HideFlags.DontSave;
            material.SetTexture("_MainTex", texture == null ? Texture2D.whiteTexture : texture);
            material.SetColor("_Color", tint);
            if (material.HasProperty("_RendererColor")) material.SetColor("_RendererColor", Color.white);
            return material;
        }

        private GameObject AddChild(Transform parent, string label)
        {
            var child = new GameObject(label) { layer = workshop.gameObject.layer };
            child.transform.SetParent(parent, false);
            return child;
        }

        private static bool IsTerrainCard(string label) =>
            label.StartsWith("画片 Body ", StringComparison.Ordinal) ||
            label.StartsWith("画片 Border ", StringComparison.Ordinal) ||
            label.StartsWith("画片 Decor ", StringComparison.Ordinal) ||
            label.StartsWith("画片 RearDecor ", StringComparison.Ordinal) ||
            label.StartsWith("画片 FrontDecor ", StringComparison.Ordinal);

        private void SetBakedEnabled(bool value)
        {
            foreach (var entry in bakedCards)
                if (entry.renderer != null) entry.renderer.forceRenderingOff = !value || entry.wasHidden;
            foreach (var entry in bakedColliders)
                if (entry.collider != null) entry.collider.enabled = value && entry.wasEnabled;
        }

        private void ReleaseOutput()
        {
            if (catalog != null) catalog.SetRuntimeCards(this, null);
            if (output != null)
            {
                output.SetActive(false);
                Destroy(output);
                output = null;
            }
            foreach (var material in generatedMaterials) Destroy(material);
            generatedMaterials.Clear();
        }

        private void Report()
        {
            int missing = gate.Count(tile => !Occupied(tile.point));
            Status = $"实体 {CellCount} 格，缺口挖除 {missing}/{gate.Length} 格";
        }

        private void OnGUI()
        {
            if (!Application.isPlaying || !showControls || State != null) return;
            GUILayout.BeginArea(new Rect(Mathf.Max(8, (Screen.width - 360) * .5f),
                Mathf.Max(8, Screen.height - 151), 360, 63), GUI.skin.box);
            GUILayout.Label(Status);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("挖开缺口")) Dig();
            if (GUILayout.Button("回填缺口")) Refill();
            if (GUILayout.Button("恢复初始")) ResetTerrain();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void OnDisable()
        {
            mutationOutput?.Dispose();
            mutationOutput = null;
            if (grid == null) return;
            ReleaseOutput();
            SetBakedEnabled(true);
            bakedCards.Clear();
            bakedColliders.Clear();
            grid = null;
            researchSolution = null;
        }
    }
}
