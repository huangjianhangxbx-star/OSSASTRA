/* 编辑地图后的可见画片、3D 碰撞及光照登记，提供近镜头的实际和书签显示平面。内容相同的分块继续使用原场景对象。 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Ossastra.SideView.TerrainLab;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainWorkshopBake
    {
        public const string OutputName = "地形工坊 · 派生输出";
        private const int ChunkCells = 12;
        private const string CollisionName = "碰撞";

        // Legacy visual motion lives on the rendered card, outside author data. All chunks in
        // a layer/group with nonzero parallax share its translation. Never cache the moving matrix.
        private static Transform cachedRoot;
        private static readonly Dictionary<(string layer,string group),Transform> legacyCards = new();

        internal static Matrix4x4 DisplayPlane(Transform root, TerrainLayer layer, bool attached, TerrainDecorGroup group = null)
        {
            if (layer != null && !attached && layer.spaceMode == TerrainSpaceMode.LegacyParallax &&
                !TerrainMap.IsDecorSide(layer.kind) && (group?.parallax ?? layer.parallax) != 0)
            {
                if (cachedRoot != root)
                {
                    cachedRoot = root;
                    legacyCards.Clear();
                    var output = root.Find(OutputName);
                    if (output != null)
                        foreach (var card in output.GetComponentsInChildren<TerrainWorkshopCardPolicy>(true))
                            if (card.Parallax != 0 && !string.IsNullOrEmpty(card.LayerId))
                                legacyCards[(card.LayerId,card.DecorGroupId ?? "")] = card.transform;
                }
                if (legacyCards.TryGetValue((layer.Id,group?.id ?? ""),out var live) && live != null)
                    return live.localToWorldMatrix;
            }
            return layer?.kind == TerrainLayerKind.Foreground && !attached
                ? ForegroundDisplayPlaneAt(root, layer, default, false)
                : TerrainLayerSpace.DisplayMatrix(root, layer?.DisplayDepth(attached) ?? 0);
        }

        internal static Matrix4x4 DisplayPlane(Transform root, TerrainMap map, TerrainPart part)
            => DisplayPlane(root, map.Layer(part.Layer,part.LayerId), part.DecorAttached, part.DecorGroup);

        internal static Matrix4x4 ForegroundDisplayPlaneAt(Transform root, TerrainLayer layer, Vector3 cameraPosition, bool followsCamera)
        {
            float depth = layer?.DisplayDepth(false) ?? 0;
            if (root.TryGetComponent<TerrainWorkshopRoot>(out var workshop) && workshop.Comparison == TerrainViewComparison.FlatBaseline)
                depth = 0;
            // 独立前景批次沿用工坊的局部零点，只有旧视差模式能在这里移动。
            Vector2 offset = followsCamera && layer?.spaceMode == TerrainSpaceMode.LegacyParallax ?
                TerrainWorkshopCardPolicy.ParallaxOffset(root, cameraPosition, layer.parallax, Vector2.zero) : Vector2.zero;
            return TerrainLayerSpace.DisplayMatrix(root, depth, offset);
        }

        private sealed class Batch
        {
            public int x, y, order;
            public TerrainLayerKind layer;
            public string layerId;
            public float light, parallax, depth;
            public TerrainFocusGroup focus;
            public string decorGroup;
            public Vector2 parallaxOrigin;
            public Texture2D image;
            public Color tint;
            public List<TerrainPart> parts = new List<TerrainPart>();

            public string Identity()
            {
                string textureId = "";
                long textureLocal = 0;
                if (image != null) AssetDatabase.TryGetGUIDAndLocalFileIdentifier(image, out textureId, out textureLocal);
                string key = FormattableString.Invariant($"{x}:{y}:{(int)layer}:{order}:{textureId}:{textureLocal}:{TintKey(tint)}");
                return layerId == TerrainMap.DefaultLayerId(layer) ? key : key + ":" + layerId;
            }

            public string Signature()
            {
                var contents = new StringBuilder();
                contents.Append(Identity()).Append(FormattableString.Invariant($":{light:R}:{parallax:R}"));
                if (depth != 0 || focus != TerrainFocusGroup.Sharp)
                    contents.Append(FormattableString.Invariant($":depth:{depth:R}:{(int)focus}"));
                if (!string.IsNullOrEmpty(decorGroup))
                    contents.Append(FormattableString.Invariant($":decor:{decorGroup}:{parallaxOrigin.x:R}:{parallaxOrigin.y:R}"));
                foreach (var part in parts)
                {
                    Vector2[] points = { part.A, part.B, part.C, part.D };
                    foreach (var point in points)
                        contents.Append(FormattableString.Invariant($":{point.x:R},{point.y:R}"));
                    if (part.FadeVertices != 0) contents.Append("fade").Append(part.FadeVertices);
                    var uv = part.UV;
                    contents.Append(FormattableString.Invariant($":{uv.x:R},{uv.y:R},{uv.width:R},{uv.height:R}:{part.FlipX}:{part.FlipY}"));
                }
                return Hash128.Compute(contents.ToString()).ToString();
            }
        }

        public static TerrainSolution Rebuild(TerrainWorkshopRoot root)
            => RebuildWithSolution(root,null);

        internal static TerrainSolution RebuildWithSolution(TerrainWorkshopRoot root,TerrainSolution solution)
        {
            if (root == null || root.map == null)
                throw new InvalidOperationException("需先为工坊根绑定地图资产。");
            cachedRoot = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在编辑状态重建地图。");
            if (root.locked || root.frozen)
                throw new InvalidOperationException("地图已锁定或派生结果已冻结。请先解除对应状态。");
            var scene = root.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded || EditorUtility.IsPersistent(root))
                throw new InvalidOperationException("需在打开的作者场景中重建。");

            var map = root.map;
            var path = AssetDatabase.GetAssetPath(map);
            if (string.IsNullOrEmpty(path))
                throw new InvalidOperationException("请先创建或保存地图资产。");
            var catalogs = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<SideViewComparisonCardCatalog>(true)).ToArray();
            if (catalogs.Length > 1)
                throw new InvalidOperationException("场景存在多个横版渲染清单，无法判断地形应登记在哪一个。");
            var catalog = catalogs.FirstOrDefault();
            if (solution==null || solution.Source!=map) solution=TerrainAssembly.Solve(map);
            var follow = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Ossastra.Characters.SideViewCameraFollow>(true)).FirstOrDefault();
            Vector2 parallaxOrigin = follow == null ? Vector2.zero : (Vector2)root.transform.InverseTransformPoint(follow.transform.position);
            var batches = Collect(map, solution, parallaxOrigin);
            float cell = Mathf.Max(.05f, map.cellSize);
            float depth = Mathf.Max(.2f, map.collisionDepth);
            var boxes = solution.CollisionBoxes;
            var output = root.transform.Find(OutputName);
            var retainedEntries = catalog == null ? null : catalog.Entries.Where(entry => entry.Renderer != null &&
                (output == null || !entry.Renderer.transform.IsChildOf(output))).ToList();
            var previous = output == null ? new Dictionary<string, Transform>() :
                output.Cast<Transform>().ToDictionary(child => child.name, StringComparer.Ordinal);
            var retained = new HashSet<Transform>();
            var created = new List<Transform>();
            var materialByKey = new Dictionary<(Texture2D, Color), Material>();
            var expected = new List<(Batch batch, Transform child)>();
            bool madeOutput = output == null;
            if (madeOutput) output = AddChild(root.transform, OutputName);
            Transform collision = null;

            try
            {
                string basis = root.cardMaterial == null ? "default" :
                    AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(root.cardMaterial));
                foreach (var batch in batches)
                {
                    string name = $"画片 {batch.layer} [{batch.x},{batch.y}] {batch.Signature()} {basis}";
                    if (!previous.TryGetValue(name, out var child))
                    {
                        // 完成持久材质解析再建立场景对象，失败时仍可保留上一套派生结果。
                        var key = (batch.image, batch.tint);
                        if (!materialByKey.TryGetValue(key, out var material))
                        {
                            material = MaterialFor(path, root.cardMaterial, batch.image, batch.tint);
                            materialByKey.Add(key, material);
                        }
                        child = AddChild(output, name);
                        created.Add(child);
                        child.localPosition = Vector3.forward * batch.depth;
                        var patch = child.gameObject.AddComponent<NgTerrainPatch>();
                        patch.SetQuads(batch.parts.Select(Quad).ToArray());
                        var renderer = child.GetComponent<MeshRenderer>();
                        renderer.sharedMaterial = material;
                        renderer.sortingOrder = batch.order;
                        renderer.shadowCastingMode = ShadowCastingMode.Off;
                        renderer.receiveShadows = false;
                        child.gameObject.AddComponent<TerrainWorkshopCardPolicy>().Configure(batch.parallax, batch.light, batch.parallaxOrigin, batch.decorGroup, batch.layerId, batch.focus);
                    }
                    else if (child.TryGetComponent<TerrainWorkshopCardPolicy>(out var policy) && policy.LayerId != batch.layerId)
                    {
                        policy.Configure(batch.parallax, batch.light, batch.parallaxOrigin, batch.decorGroup, batch.layerId, batch.focus);
                        EditorUtility.SetDirty(policy);
                    }
                    child.GetComponent<MeshRenderer>().sortingLayerName = TerrainLayer.SortingName(batch.layer);
                    retained.Add(child);
                    expected.Add((batch, child));
                }

                foreach (var models in TerrainMeshLayout.Chunks(TerrainMeshLayout.Solve(map, solution.Grid)))
                {
                    string key = TerrainMeshLayout.ChunkName(models, MeshAssetIdentity);
                    if (!previous.TryGetValue(key, out var child))
                    {
                        child = AddChild(output, key);
                        created.Add(child);
                        foreach (var placement in models)
                        {
                            var prefab = (GameObject)PrefabUtility.InstantiatePrefab(placement.Art.meshPrefab, child);
                            TerrainMeshInstance.Bind(prefab, placement, false);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(prefab.transform);
                            foreach (var body in prefab.GetComponentsInChildren<Rigidbody>(true))
                                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
                            foreach (var body in prefab.GetComponentsInChildren<Rigidbody2D>(true))
                                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
                            foreach (var collider in prefab.GetComponentsInChildren<Collider>(true))
                                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                            foreach (var collider in prefab.GetComponentsInChildren<Collider2D>(true))
                                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                        }
                    }
                    retained.Add(child);
                }

                string collisionKey = CollisionName + " " + FormattableString.Invariant($"{cell:R}:{depth:R}");
                if (!previous.TryGetValue(collisionKey, out collision))
                {
                    collision = AddChild(output, collisionKey);
                    created.Add(collision);
                }
                retained.Add(collision);
                var prior = collision.Cast<Transform>().ToDictionary(child => child.name, StringComparer.Ordinal);
                var geometry = new HashSet<string>(StringComparer.Ordinal);
                foreach (var box in boxes)
                {
                    string key = FormattableString.Invariant($"{box.X},{box.Y} {box.Width}×{box.Height}");
                    geometry.Add(key);
                    if (prior.ContainsKey(key)) continue;
                    var block = AddChild(collision, key);
                    created.Add(block);
                    var collider = block.gameObject.AddComponent<BoxCollider>();
                    collider.center = new Vector3((box.X + box.Width * .5f) * cell, (box.Y + box.Height * .5f) * cell, 0);
                    collider.size = new Vector3(box.Width * cell, box.Height * cell, depth);
                }
                foreach (var pair in prior)
                    if (!geometry.Contains(pair.Key))
                        Object.DestroyImmediate(pair.Value.gameObject);
                foreach (var child in previous.Values)
                    if (!retained.Contains(child))
                        Object.DestroyImmediate(child.gameObject);
            }
            catch
            {
                foreach (var item in created.AsEnumerable().Reverse())
                    if (item != null) Object.DestroyImmediate(item.gameObject);
                if (madeOutput && output != null) Object.DestroyImmediate(output.gameObject);
                throw;
            }

            if (catalog != null)
            {
                retainedEntries.AddRange(expected.Select(pair => CatalogEntry(pair.batch, pair.child.GetComponent<MeshRenderer>())));
                catalog.SetAuthoringEntries(retainedEntries.ToArray());
                EditorUtility.SetDirty(catalog);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            return solution;
        }

        public static void SetBakedVisible(Transform root, bool visible)
        {
            if (root == null) return;
            var output = root.Find(OutputName);
            if (output == null) return;
            foreach (var renderer in output.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.GetComponentInParent<TerrainMeshInstance>() == null)
                    renderer.forceRenderingOff = !visible;
        }

        internal static string MeshAssetIdentity(TerrainArt art) =>
            AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(art)) + ":" +
            AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(art.meshPrefab));

        public static void DrawPreview(Transform root, TerrainSolution solution, Func<TerrainPart,bool> isShown = null)
        {
            if (root == null || solution == null || Event.current.type != EventType.Repaint) return;
            Handles.BeginGUI();
            var originalColor = GUI.color;
            var originalMatrix = GUI.matrix;
            try
            {
                var map = root.GetComponent<TerrainWorkshopRoot>().map;
                foreach (var part in WithContactShadows(solution).OrderBy(part => part.SortOrder(map)))
                {
                    if (map.UsesMesh(part.Layer, part.LayerId)) continue;
                    if (isShown != null && !isShown(part)) continue;
                    var display = DisplayPlane(root, map, part);
                    var a = HandleUtility.WorldToGUIPoint(display.MultiplyPoint3x4(part.A));
                    var b = HandleUtility.WorldToGUIPoint(display.MultiplyPoint3x4(part.B));
                    var c = HandleUtility.WorldToGUIPoint(display.MultiplyPoint3x4(part.C));
                    var horizontal = c - b;
                    var vertical = a - b;
                    if (horizontal.sqrMagnitude < .05f || vertical.sqrMagnitude < .05f) continue;
                    var matrix = Matrix4x4.identity;
                    matrix.SetColumn(0, new Vector4(horizontal.x, horizontal.y, 0, 0));
                    matrix.SetColumn(1, new Vector4(vertical.x, vertical.y, 0, 0));
                    matrix.SetColumn(3, new Vector4(b.x, b.y, 0, 1));
                    GUI.matrix = originalMatrix * matrix;
                    GUI.color = part.Tint;
                    var uv = part.UV;
                    if (part.FlipX) uv = new Rect(uv.xMax, uv.y, -uv.width, uv.height);
                    if (part.FlipY) uv = new Rect(uv.x, uv.yMax, uv.width, -uv.height);
                    var image=part.Art == null ? Texture2D.whiteTexture : part.Art.Image;
                    if(part.FadeVertices==0) GUI.DrawTextureWithTexCoords(new Rect(0,0,1,1),image,uv,true);
                    else {
                        // GUI axes run B->C and B->A. Subdivide only the short fading tail.
                        bool across=((part.FadeVertices & 2)!=0)!=((part.FadeVertices & 4)!=0);
                        bool fadeAtStart=(part.FadeVertices & 2)!=0;
                        int steps=Mathf.Clamp(Mathf.CeilToInt(across?horizontal.magnitude:vertical.magnitude),1,48);
                        for(int i=0;i<steps;i++){
                            float t=(float)i/steps, span=1f/steps;
                            var tint=part.Tint;tint.a*=fadeAtStart?t+span*.5f:1-t-span*.5f;GUI.color=tint;
                            var rect=across?new Rect(t,0,span,1):new Rect(0,t,1,span);
                            var src=across?new Rect(uv.x+t*uv.width,uv.y,span*uv.width,uv.height):
                                new Rect(uv.x,uv.y+(1-t-span)*uv.height,uv.width,span*uv.height);
                            GUI.DrawTextureWithTexCoords(rect,image,src,true);
                        }
                    }
                }
            }
            finally
            {
                GUI.matrix = originalMatrix;
                GUI.color = originalColor;
                Handles.EndGUI();
            }
        }

        private static IEnumerable<TerrainPart> WithContactShadows(TerrainSolution solution)
        {
            foreach (var part in solution.Parts)
            {
                if (part.Art?.contactShadow?.enabled == true)
                    foreach (var shadow in TerrainContactShadow.BrushStrips(part, solution)) yield return shadow;
                yield return part;
            }
        }

        private static IEnumerable<TerrainPart> ChunkParts(TerrainMap map, TerrainSolution solution)
        {
            float chunk = Mathf.Max(.05f, map.cellSize) * ChunkCells;
            foreach (var part in WithContactShadows(solution))
            {
                if (part.Layer != TerrainLayerKind.Body || part.FadeVertices != 0)
                {
                    yield return part;
                    continue;
                }
                var bounds = part.Bounds;
                int firstX = Mathf.FloorToInt(bounds.xMin / chunk), lastX = Mathf.CeilToInt(bounds.xMax / chunk);
                int firstY = Mathf.FloorToInt(bounds.yMin / chunk), lastY = Mathf.CeilToInt(bounds.yMax / chunk);
                for (int y = firstY; y < lastY; y++)
                for (int x = firstX; x < lastX; x++)
                {
                    var rect = Rect.MinMaxRect(Mathf.Max(bounds.xMin, x * chunk), Mathf.Max(bounds.yMin, y * chunk),
                        Mathf.Min(bounds.xMax, (x + 1) * chunk), Mathf.Min(bounds.yMax, (y + 1) * chunk));
                    var uv = part.UV;
                    float u = (rect.xMin - bounds.xMin) / bounds.width, v = (rect.yMin - bounds.yMin) / bounds.height;
                    yield return new TerrainPart
                    {
                        Bounds = rect, A = rect.min, B = new Vector2(rect.xMin, rect.yMax),
                        C = rect.max, D = new Vector2(rect.xMax, rect.yMin), Layer = part.Layer, LayerId = part.LayerId, Slot = part.Slot,
                        Art = part.Art, Tint = part.Tint, UV = new Rect(uv.x + uv.width * u, uv.y + uv.height * v,
                            uv.width * rect.width / bounds.width, uv.height * rect.height / bounds.height)
                    };
                }
            }
        }

        private static IReadOnlyList<Batch> Collect(TerrainMap map, TerrainSolution solution, Vector2 parallaxOrigin)
        {
            float chunk = Mathf.Max(.05f, map.cellSize) * ChunkCells;
            var groups = ChunkParts(map, solution).Where(part => !map.UsesMesh(part.Layer, part.LayerId)).GroupBy(part =>
                (x: Mathf.FloorToInt(part.Bounds.center.x / chunk), y: Mathf.FloorToInt(part.Bounds.center.y / chunk),
                part.Layer, layerId: part.LayerId ?? TerrainMap.DefaultLayerId(part.Layer), groupId: part.DecorGroup?.id,
                light: Mathf.Clamp01(part.Light(map)), parallax: part.Parallax(map), depth: part.DisplayDepth(map), focus: part.DisplayFocus(map),
                order: part.SortOrder(map), image: part.Art == null ? null : part.Art.Image, part.Tint));
            return groups.Select(group => new Batch
            {
                x = group.Key.x, y = group.Key.y, layer = group.Key.Layer, layerId = group.Key.layerId, order = group.Key.order,
                image = group.Key.image, tint = group.Key.Tint, parts = group.ToList(),
                decorGroup = group.Key.groupId, light = group.Key.light, parallax = group.Key.parallax, depth = group.Key.depth, focus = group.Key.focus,
                parallaxOrigin = group.Key.groupId == null || group.Key.parallax == 0 ? Vector2.zero : parallaxOrigin
            }).OrderBy(batch => batch.order).ThenBy(batch => batch.Identity(), StringComparer.Ordinal).ToArray();
        }

        private static NgTerrainPatch.Quad Quad(TerrainPart part)
        {
            var quad = new NgTerrainPatch.Quad(part.A, part.B, part.C, part.D, part.FlipX, part.FlipY);
            quad.uv = part.UV;
            quad.fadeVertices = part.FadeVertices;
            return quad;
        }

        private static Material MaterialFor(string mapPath, Material template, Texture2D image, Color tint)
        {
            string directory = Path.GetDirectoryName(mapPath).Replace('\\', '/');
            string guid = AssetDatabase.AssetPathToGUID(mapPath);
            string folder = directory + "/WorkShopMesh_" + guid.Substring(0, 8);
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(directory, "WorkShopMesh_" + guid.Substring(0, 8));
            string textureId = "";
            long textureLocal = 0;
            if (image != null) AssetDatabase.TryGetGUIDAndLocalFileIdentifier(image, out textureId, out textureLocal);
            string materialKey = template == null ? "default" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(template));
            string key = $"{textureId}{textureLocal}:{TintKey(tint)}:{materialKey}";
            string path = $"{folder}/Surface_{Hash128.Compute(key)}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var shader = template == null ? Shader.Find("Sprites/Default") : template.shader;
            if (shader == null) throw new InvalidOperationException("找不到可用的地形画片材质。");
            var material = template == null ? new Material(shader) : new Material(template);
            if (!material.HasProperty("_MainTex") || !material.HasProperty("_Color"))
            {
                Object.DestroyImmediate(material);
                throw new InvalidOperationException("地形画片材质需要 MainTex 和 Color 属性。");
            }
            material.name = Path.GetFileNameWithoutExtension(path);
            material.SetTexture("_MainTex", image == null ? Texture2D.whiteTexture : image);
            material.SetColor("_Color", tint);
            if (material.HasProperty("_RendererColor")) material.SetColor("_RendererColor", Color.white);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static SideViewComparisonCardCatalog.Entry CatalogEntry(Batch batch, MeshRenderer renderer)
            => TerrainWorkshopCardPolicy.Describe(batch.layer, batch.light, renderer);

        private static Transform AddChild(Transform root, string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(root, false);
            return child;
        }

        private static string TintKey(Color tint) => FormattableString.Invariant($"{tint.r:R},{tint.g:R},{tint.b:R},{tint.a:R}");
    }
}

