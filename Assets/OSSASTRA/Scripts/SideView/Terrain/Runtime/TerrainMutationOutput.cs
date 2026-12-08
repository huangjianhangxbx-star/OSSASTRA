/* 地块改造派生输出。复用作者片段与渲染清单，安全替换内容变化的网格和碰撞件。 */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Ossastra.Characters;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed partial class TerrainMutationOutput : IDisposable
    {
        private const string BakedName = "地形工坊 · 派生输出";
        private const int ChunkCells = 12;
        private const string CollisionPrefix = "碰撞 ";

        private readonly TerrainWorkshopRoot workshop;
        private readonly Component owner;
        private readonly SideViewComparisonCardCatalog catalog;
        private readonly Dictionary<BatchKey, Card> cards = new Dictionary<BatchKey, Card>();
        private readonly Dictionary<(int, int, int, int), GameObject> collision = new Dictionary<(int, int, int, int), GameObject>();
        private readonly Dictionary<string, GameObject> models = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<(Texture2D, Color), Material> surfaces = new Dictionary<(Texture2D, Color), Material>();
        private readonly (MeshRenderer renderer, bool hidden)[] bakedCards;
        private readonly (Transform chunk, MeshRenderer renderer, bool hidden)[] bakedModels;
        private readonly Dictionary<string, Transform> bakedModelChunks = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private readonly (BoxCollider collider, bool enabled)[] bakedColliders;
        private readonly TerrainSolution original;
        private readonly Vector2 parallaxOrigin;
        private GameObject output;

        public TerrainSolution Solution { get; private set; }
        public Transform Root => output == null ? null : output.transform;
        public string Error { get; private set; }
        public int RebuiltCards { get; private set; }
        public int RebuiltModelChunks { get; private set; }
        public int RebuiltColliders { get; private set; }
        public float LastPublishMilliseconds { get; private set; }

        private readonly struct BatchKey : IEquatable<BatchKey>
        {
            private readonly (int x, int y, TerrainLayerKind layer, string layerId, string group, int order,
                float light, float parallax, float depth, TerrainFocusGroup focus, Texture2D texture, Color tint) value;
            public int x => value.x;
            public int y => value.y;
            public TerrainLayerKind layer => value.layer;
            public string layerId => value.layerId;
            public string group => value.group;
            public int order => value.order;
            public float light => value.light;
            public float parallax => value.parallax;
            public float depth => value.depth;
            public TerrainFocusGroup focus => value.focus;
            public Texture2D texture => value.texture;
            public Color tint => value.tint;

            public BatchKey(int x, int y, TerrainLayerKind layer, string layerId, string group, int order,
                float light, float parallax, float depth, TerrainFocusGroup focus, Texture2D texture, Color tint) =>
                value = (x, y, layer, layerId, group, order, light, parallax, depth, focus, texture, tint);

            public bool Equals(BatchKey other) => value.Equals(other.value);
            public override bool Equals(object other) => other is BatchKey key && Equals(key);
            public override int GetHashCode() => value.GetHashCode();
        }

        private sealed class Card
        {
            public GameObject Object;
            public Mesh Mesh;
            public Hash128 Content;
            public SideViewComparisonCardCatalog.Entry Entry;
        }

        public TerrainMutationOutput(TerrainWorkshopRoot workshop, Component owner)
        {
            this.workshop = workshop;
            this.owner = owner;
            var roots = workshop.gameObject.scene.GetRootGameObjects();
            catalog = roots.SelectMany(go => go.GetComponentsInChildren<SideViewComparisonCardCatalog>(true)).FirstOrDefault();
            var follow = roots.SelectMany(go => go.GetComponentsInChildren<SideViewCameraFollow>(true)).FirstOrDefault();
            if (follow != null) parallaxOrigin = workshop.transform.InverseTransformPoint(follow.transform.position);
            var baked = workshop.transform.Find(BakedName);
            var children = baked == null ? Array.Empty<Transform>() : baked.Cast<Transform>().ToArray();
            bakedCards = children.Where(t => IsReplacedCard(t.name))
                .SelectMany(t => t.GetComponentsInChildren<MeshRenderer>(true))
                .Select(renderer => (renderer, renderer.forceRenderingOff)).ToArray();
            var modelChildren = children.Where(child => child.name.StartsWith("模型块 ", StringComparison.Ordinal)).ToArray();
            bakedModels = modelChildren.SelectMany(child => child.GetComponentsInChildren<TerrainMeshInstance>(true)
                .Where(instance => TerrainMeshLayout.FollowsTerrain(instance.Kind))
                .SelectMany(instance => instance.Renderers)
                .Select(renderer => (child, renderer, renderer.forceRenderingOff))).ToArray();
            foreach (var chunk in TerrainMeshLayout.Chunks(TerrainMeshLayout.Solve(workshop.map, terrainOnly: true)))
            {
                string prefix = TerrainMeshLayout.ChunkPrefix(chunk.Key);
                var sceneChunk = modelChildren.FirstOrDefault(child => child.name.StartsWith(prefix, StringComparison.Ordinal));
                if (sceneChunk != null) bakedModelChunks.Add(TerrainMeshLayout.ChunkName(chunk), sceneChunk);
            }
            bakedColliders = children.Where(t => t.name.StartsWith(CollisionPrefix, StringComparison.Ordinal))
                .SelectMany(t => t.GetComponentsInChildren<BoxCollider>(true))
                .Select(collider => (collider, collider.enabled)).ToArray();
            Solution = original = TerrainAssembly.Solve(workshop.map);
        }

        public bool Publish(TerrainModificationSnapshot snapshot, TerrainInteriorStyle style)
        {
            var elapsed = Stopwatch.StartNew();
            RebuiltCards = RebuiltColliders = RebuiltModelChunks = 0;
            Error = null;
            if (snapshot.Changed.Count == 0 && bakedColliders.Length != 0)
            {
                if (output != null) ClearOutput();
                Solution = original;
                Physics.SyncTransforms();
                LastPublishMilliseconds = (float)elapsed.Elapsed.TotalMilliseconds;
                return true;
            }

            var nextCards = new Dictionary<BatchKey, Card>();
            var nextBoxes = new Dictionary<(int, int, int, int), GameObject>();
            var stagedCards = new List<Card>();
            var stagedBoxes = new List<GameObject>();
            var nextModels = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            var stagedModels = new List<GameObject>();
            var keepBaked = new HashSet<Transform>();
            var oldSurfaces = new HashSet<(Texture2D, Color)>(surfaces.Keys);
            try
            {
                var current = TerrainAssembly.Solve(workshop.map, snapshot.Current);
                if (output == null)
                {
                    output = new GameObject("地块改造 · 运行时输出") { hideFlags = HideFlags.DontSave };
                    output.transform.SetParent(workshop.transform, false);
                }
                foreach (var (key, polygons) in BuildGeometry(original, current, snapshot, style))
                {
                    var content = Signature(polygons);
                    if (!cards.TryGetValue(key, out var existing) || existing.Content != content)
                    {
                        existing = CreateCard(key, polygons, content, stagedCards);
                        RebuiltCards++;
                    }
                    nextCards.Add(key, existing);
                }
                foreach (var chunk in TerrainMeshLayout.Chunks(TerrainMeshLayout.Solve(workshop.map, snapshot.Current, true)))
                {
                    string name = TerrainMeshLayout.ChunkName(chunk);
                    if (bakedModelChunks.TryGetValue(name, out var bakedChunk))
                    {
                        keepBaked.Add(bakedChunk);
                        continue;
                    }
                    if (!models.TryGetValue(name, out var existing))
                    {
                        existing = Child(name);
                        stagedModels.Add(existing);
                        RebuiltModelChunks++;
                        foreach (var placement in chunk)
                        {
                            var prefab = Object.Instantiate(placement.Art.meshPrefab, existing.transform, false);
                            TerrainMeshInstance.Bind(prefab, placement, true);
                        }
                    }
                    nextModels.Add(name, existing);
                }

                float cell = TerrainScale.Cell(workshop.map);
                float depth = Mathf.Max(.2f, workshop.map.collisionDepth);
                foreach (var box in CollisionBlocks(snapshot.Current))
                {
                    var key = (box.X, box.Y, box.Width, box.Height);
                    if (!collision.TryGetValue(key, out var existing))
                    {
                        existing = Child(FormattableString.Invariant($"碰撞 {box.X},{box.Y} {box.Width}×{box.Height}"));
                        stagedBoxes.Add(existing);
                        var collider = existing.AddComponent<BoxCollider>();
                        collider.center = new Vector3((box.X + box.Width * .5f) * cell,
                            (box.Y + box.Height * .5f) * cell, 0);
                        collider.size = new Vector3(box.Width * cell, box.Height * cell, depth);
                        RebuiltColliders++;
                    }
                    nextBoxes.Add(key, existing);
                }

                // Old output and solid collision stay active until all replacement fragments exist.
                foreach (var card in stagedCards) card.Object.SetActive(true);
                foreach (var chunk in stagedModels) chunk.SetActive(true);
                foreach (var box in stagedBoxes) box.SetActive(true);
                SetBakedEnabled(false, keepBaked);
                foreach (var pair in cards)
                    if (!nextCards.TryGetValue(pair.Key, out var keep) || keep != pair.Value) Release(pair.Value);
                foreach (var pair in collision)
                    if (!nextBoxes.ContainsKey(pair.Key)) Remove(pair.Value);
                foreach (var pair in models)
                    if (!nextModels.ContainsKey(pair.Key)) Remove(pair.Value);

                cards.Clear();
                collision.Clear();
                models.Clear();
                foreach (var pair in nextCards) cards.Add(pair.Key, pair.Value);
                foreach (var pair in nextBoxes) collision.Add(pair.Key, pair.Value);
                foreach (var pair in nextModels) models.Add(pair.Key, pair.Value);
                if (catalog != null)
                    catalog.SetRuntimeCards(owner, cards.Values.Select(card => card.Entry).ToArray(),
                        bakedCards.Select(card => card.renderer).Where(renderer => renderer != null).ToArray());
                ReleaseUnusedSurfaces(new HashSet<(Texture2D, Color)>(cards.Keys.Select(key => (key.texture, key.tint))));
                Solution = current;
                Physics.SyncTransforms();
                LastPublishMilliseconds = (float)elapsed.Elapsed.TotalMilliseconds;
                return true;
            }
            catch (Exception error)
            {
                foreach (var staged in stagedCards) Release(staged);
                foreach (var staged in stagedBoxes) Remove(staged);
                foreach (var staged in stagedModels) Remove(staged);
                ReleaseUnusedSurfaces(oldSurfaces);
                if (cards.Count == 0 && collision.Count == 0 && models.Count == 0 && output != null)
                {
                    Remove(output);
                    output = null;
                }
                Error = error.Message;
                LastPublishMilliseconds = (float)elapsed.Elapsed.TotalMilliseconds;
                return false;
            }
        }

        private GameObject Child(string name)
        {
            var child = new GameObject(name) { layer = workshop.gameObject.layer, hideFlags = HideFlags.DontSave };
            child.SetActive(false);
            child.transform.SetParent(output.transform, false);
            return child;
        }

        private Card CreateCard(BatchKey key, List<TerrainSurfacePolygon> polygons, Hash128 content, List<Card> staged)
        {
            var gameObject = Child($"画片 {key.layer} [{key.x},{key.y}]");
            var card = new Card { Object = gameObject, Content = content };
            staged.Add(card);
            gameObject.transform.localPosition = new Vector3(0, 0, key.depth);
            var filter = gameObject.AddComponent<MeshFilter>();
            var renderer = gameObject.AddComponent<MeshRenderer>();
            card.Mesh = CreateMesh(polygons);
            filter.sharedMesh = card.Mesh;
            renderer.sharedMaterial = Surface(key.texture, key.tint);
            renderer.sortingLayerName = TerrainLayer.SortingName(key.layer);
                renderer.sortingOrder = key.order;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var policy = gameObject.AddComponent<TerrainWorkshopCardPolicy>();
            policy.IsRuntimeTerrainCard = true;
            policy.Configure(key.parallax, key.light,
                key.group == null || key.parallax == 0 ? Vector2.zero : parallaxOrigin, key.group, key.layerId, key.focus);
            card.Entry = TerrainWorkshopCardPolicy.Describe(key.layer, key.light, renderer);
            return card;
        }

        private Material Surface(Texture2D texture, Color tint)
        {
            if (surfaces.TryGetValue((texture, tint), out var surface)) return surface;
            var template = workshop.cardMaterial;
            var shader = template == null ? Shader.Find("Sprites/Default") : template.shader;
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("没有可用的地形画片材质。");
            var material = template == null ? new Material(shader) : new Material(template);
            material.hideFlags = HideFlags.HideAndDontSave;
            if (!material.HasProperty("_Color") || !material.HasProperty("_MainTex"))
            {
                Object.Destroy(material);
                throw new InvalidOperationException("画片材质缺少 MainTex 或 Color。");
            }
            material.SetTexture("_MainTex", texture == null ? Texture2D.whiteTexture : texture);
            material.SetColor("_Color", tint);
            if (material.HasProperty("_RendererColor")) material.SetColor("_RendererColor", Color.white);
            surfaces.Add((texture, tint), material);
            return material;
        }

        private static Mesh CreateMesh(List<TerrainSurfacePolygon> polygons)
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var colors = new List<Color32>();
            foreach (var polygon in polygons)
            {
                int start = vertices.Count;
                foreach (var vertex in polygon.Vertices)
                {
                    vertices.Add(vertex.position);
                    uv.Add(vertex.uv);
                    colors.Add(new Color(1, 1, 1, vertex.alpha));
                }
                for (int i = 1; i + 1 < polygon.Vertices.Length; i++)
                {
                    triangles.Add(start);
                    triangles.Add(start + i);
                    triangles.Add(start + i + 1);
                }
            }
            var mesh = new Mesh
            {
                name = "地块改造片段", hideFlags = HideFlags.HideAndDontSave,
                indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        private static Hash128 Signature(List<TerrainSurfacePolygon> polygons)
        {
            var hash = new Hash128();
            foreach (var polygon in polygons)
            {
                hash.Append(polygon.Vertices.Length);
                foreach (var vertex in polygon.Vertices)
                {
                    hash.Append(vertex.position.x);
                    hash.Append(vertex.position.y);
                    hash.Append(vertex.uv.x);
                    hash.Append(vertex.uv.y);
                    hash.Append(vertex.alpha);
                }
            }
            return hash;
        }

        private static IEnumerable<TerrainBox> CollisionBlocks(TerrainGrid grid)
        {
            int Chunk(int point) => Mathf.FloorToInt(point / (float)ChunkCells);
            foreach (var tiles in grid.Tiles.GroupBy(tile => (Chunk(tile.point.x), Chunk(tile.point.y))))
            foreach (var box in new TerrainGrid(tiles).CollisionBoxes())
                yield return box;
        }

        private static bool IsReplacedCard(string name) =>
            name.StartsWith("画片 Body ", StringComparison.Ordinal) ||
            name.StartsWith("画片 Border ", StringComparison.Ordinal) ||
            name.StartsWith("画片 Decor ", StringComparison.Ordinal) ||
            name.StartsWith("画片 RearDecor ", StringComparison.Ordinal) ||
            name.StartsWith("画片 FrontDecor ", StringComparison.Ordinal);

        private void SetBakedEnabled(bool available, HashSet<Transform> keepModels = null)
        {
            foreach (var (renderer, hidden) in bakedCards)
                if (renderer != null) renderer.forceRenderingOff = !available || hidden;
            foreach (var (chunk, renderer, hidden) in bakedModels)
                if (renderer != null) renderer.forceRenderingOff = hidden || (!available && keepModels?.Contains(chunk) != true);
            foreach (var (collider, enabled) in bakedColliders)
                if (collider != null) collider.enabled = available && enabled;
        }

        private void ReleaseUnusedSurfaces(HashSet<(Texture2D, Color)> kept)
        {
            foreach (var key in surfaces.Keys.Where(key => !kept.Contains(key)).ToArray())
            {
                Object.Destroy(surfaces[key]);
                surfaces.Remove(key);
            }
        }

        private void ClearOutput()
        {
            if (catalog != null) catalog.SetRuntimeCards(owner, null);
            SetBakedEnabled(true);
            foreach (var card in cards.Values) Release(card);
            cards.Clear();
            collision.Clear();
            models.Clear();
            if (output != null)
            {
                Remove(output);
                output = null;
            }
            ReleaseUnusedSurfaces(new HashSet<(Texture2D, Color)>());
        }

        private static void Release(Card card)
        {
            Remove(card.Object);
            if (card.Mesh != null) Object.Destroy(card.Mesh);
        }

        private static void Remove(GameObject item)
        {
            item.SetActive(false);
            Object.Destroy(item);
        }

        public void Dispose()
        {
            if (output != null) ClearOutput();
        }
    }
}
