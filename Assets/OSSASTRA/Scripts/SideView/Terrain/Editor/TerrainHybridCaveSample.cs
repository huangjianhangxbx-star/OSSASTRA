/* 在原工程内维护唯一的横版混合样板，复用横版玩法和体素环境照明的已保存配置。 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ossastra.Characters;
using Ossastra.EnvironmentSimulation;
using Ossastra.EnvironmentSimulation.Rendering;
using Ossastra.SceneVisibility.Rooms;
using Ossastra.WorldRendering.SideView;
using Ossastra.WorldRendering.VoxelSurface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainHybridCaveSample
    {
        public const string Folder = "Assets/OSSASTRA/SideView/PrivateValidation/OS-HYBRID-01";
        public const string ScenePath = Folder + "/SC_SideViewHybridValidation.unity";
        public const string MapPath = Folder + "/混合岩洞.asset";
        public const string AtmosphereThemePath = Folder + "/岩洞受光/混合岩洞氛围.asset";
        private const string VoxelScene = "Assets/OSSASTRA/GroundWorkshop/Samples/KT-VIS-04/SC_RoomVisibilityLab.unity";
        private const string Response = "Assets/OSSASTRA/WorldRendering/VoxelSurface/LookDev/Profiles/OriginalCLive.asset";
        private const string WorkshopExport = "E:/WORLDCREATOR/XingHaiHuiLang/研究/OS-HYBRID-01/原创素材";
        public static readonly TerrainPoint DigCell = new TerrainPoint(3, -1);
        public static readonly TerrainPoint ProtectedCell = new TerrainPoint(7, -1);

        [Serializable] private sealed class KitManifest { public float artStep; public Module[] items; }
        [Serializable] private sealed class Module
        {
            public string id, name, role, model, source;
            public float[] size;
            public ModuleSurface[] materials;
        }
        [Serializable] private sealed class ModuleSurface { public string slot, texture; public float roughness; }

        [MenuItem("OSSASTRA/地形工坊/打开二维角色与三维岩洞样板")]
        public static void Open()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Required<SceneAsset>(ScenePath);
            if (SceneManager.GetActiveScene().path != ScenePath) EditorSceneManager.OpenScene(ScenePath);
            TerrainWorkshopWindow.Open();
        }

        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt).Any(scene => scene.isDirty))
                throw new InvalidOperationException("请在已保存的编辑状态生成混合样板。");

            string export = Environment.GetEnvironmentVariable("OSSASTRA_HYBRID_ART") ?? WorkshopExport;
            var manifest = JsonUtility.FromJson<KitManifest>(File.ReadAllText(Path.Combine(export, "kit.json")));
            if (manifest?.items == null || manifest.items.Length < 16 || !Mathf.Approximately(manifest.artStep, .125f))
                throw new InvalidOperationException("混合样板需要已导出的 0.125 体素素材套装。");
            Debug.Log(TerrainMeshLayoutAcceptance.Run());

            string formerPath = SceneManager.GetActiveScene().path;
            EnsureFolder(Folder);
            var items = ImportKit(export, manifest);
            var baseMap = Required<TerrainMap>(TerrainForegroundCaveSample.MapPath);
            var library = Asset<TerrainLibrary>(Folder + "/混合岩洞图件.asset");
            library.items = items.Values.ToArray();
            EditorUtility.SetDirty(library);
            var kit = Asset<TerrainKit>(Folder + "/混合岩洞规则.asset");
            kit.SetAuthoringId(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(kit)));
            kit.themeLibrary = library;
            EditorUtility.SetDirty(kit);
            var soil = Asset<TerrainKit>(Folder + "/混合岩洞沉积层.asset");
            soil.SetAuthoringId(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(soil)));
            soil.themeLibrary = library;
            EditorUtility.SetDirty(soil);
            var map = Asset<TerrainMap>(MapPath);
            ConfigureMap(map, kit, soil, library, items, baseMap);

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null &&
                !AssetDatabase.CopyAsset(TerrainForegroundCaveSample.ScenePath, ScenePath))
                throw new IOException("无法在原工程复制横版玩法组件至混合样板。");
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath);
                var root = Local<TerrainWorkshopRoot>(scene);
                var runtime = Local<RuntimeTerrainStudy>(scene);
                var camera = Local<SideViewCameraFollow>(scene).GetComponent<Camera>();
                var party = Local<CharacterControlCoordinator>(scene);
                var comparison = Local<SideViewRenderComparison>(scene);
                var oldCaveTool = Local<TerrainModificationTool>(scene);
                if (party.Characters.Count != 2 || oldCaveTool.tool == null)
                    throw new InvalidOperationException("混合样板缺少原横版双角色或改造工具。");

                foreach (var contact in root.GetComponentsInChildren<TerrainProtectionAnchor>(true))
                    Object.DestroyImmediate(contact.gameObject);
                var baked = root.transform.Find(TerrainWorkshopBake.OutputName);
                if (baked != null) Object.DestroyImmediate(baked.gameObject);
                root.map = map;
                root.frozen = root.locked = false;
                runtime.workshop = root;
                for (int i = 0; i < party.Characters.Count; i++)
                    party.Characters[i].transform.position = new Vector3(i * 2f - 1, .065f, 0);
                var dummy = scene.GetRootGameObjects().FirstOrDefault(go => go.name == "横版动作练习")?.transform.Find("击打木桩");
                if (dummy != null) dummy.position = new Vector3(8f, .04f, 0f);
                camera.orthographic = false;
                camera.fieldOfView = map.gameLens.VerticalFov;
                camera.transform.SetPositionAndRotation(new Vector3(0, 4.25f, -map.gameLens.PlaneDistance), Quaternion.identity);
                camera.backgroundColor = new Color(.079f, .126f, .188f);
                camera.farClipPlane = Mathf.Max(camera.farClipPlane, 115f);
                var cameraProfile = Asset<SideViewCameraProfile>(Folder + "/混合岩洞镜头.asset");
                var profileData = new SerializedObject(cameraProfile);
                profileData.FindProperty("worldBounds").rectValue = new Rect(-24, -11, 87, 32);
                profileData.FindProperty("verticalOffset").floatValue = 4.25f;
                profileData.ApplyModifiedPropertiesWithoutUndo();
                var follow = new SerializedObject(camera.GetComponent<SideViewCameraFollow>());
                follow.FindProperty("profile").objectReferenceValue = cameraProfile;
                follow.ApplyModifiedPropertiesWithoutUndo();
                comparison.SetAtmosphereStartupRecipe(SideViewRenderComparison.Recipe.OSLight);
                var variables = new SerializedObject(comparison);
                variables.FindProperty("useAuthoredSilksongMasks").boolValue = false;
                variables.FindProperty("darknessSourceRoot").objectReferenceValue = null;
                variables.ApplyModifiedPropertiesWithoutUndo();
                Wire3DLighting(scene, root, camera);
                TerrainWorkshopBake.Rebuild(root);
                EditorUtility.SetDirty(map);
                EditorSceneManager.MarkSceneDirty(scene);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("混合样板场景保存失败。");
                Debug.Log($"OS-HYBRID-01 · {items.Count} 个可编辑素材 · {map.tiles.Count} 格 · {ScenePath}");
            }
            finally
            {
                if (!string.IsNullOrEmpty(formerPath) && formerPath != ScenePath && !Application.isBatchMode)
                    EditorSceneManager.OpenScene(formerPath);
            }
        }

        private static void ConfigureMap(TerrainMap map, TerrainKit kit, TerrainKit soil, TerrainLibrary library,
            IReadOnlyDictionary<string, TerrainArt> art, TerrainMap source)
        {
            map.cellSize = 1;
            map.collisionDepth = 3;
            map.referencePixelsPerCell = 8;
            map.scalePresetVersion = 0;
            map.gameLens = new SideViewMapLens { enabled = true, fieldOfView = 24, visibleHeight = 15 };
            map.kits = new[] { kit, soil };
            map.library = library;
            map.layers = TerrainMap.CreateLayers();
            map.tiles.Clear();
            map.stamps.Clear();
            map.overrides.Clear();
            map.pieceEdits.Clear();
            map.meshEdits.Clear();
            map.decorGroups.Clear();
            map.foreground = new TerrainForeground();
            map.background = new TerrainBackground { enabled = true, id = "hybrid-background" };
            map.background.regions.Add(new TerrainBackgroundRegion { id = "hybrid-entry", label = "入口侧厅",
                bounds = new Rect(-28, -10, 47, 32), seed = 1523,
                allowed = new List<Rect> { new Rect(-28, -7, 47, 7), new Rect(-28, 12, 47, 9) }
            });
            map.background.regions.Add(new TerrainBackgroundRegion { id = "hybrid-hall", label = "风化柱廊",
                bounds = new Rect(18, -9, 50, 33), seed = 321 });
            map.Edit(grid =>
            {
                Paint(grid, kit.Id, -24, -7, 62, -1);
                Paint(grid, kit.Id, -24, 0, -14, 6);
                Paint(grid, kit.Id, -13, 0, -9, 1);
                Paint(grid, kit.Id, 12, 0, 14, 0);
                Paint(grid, kit.Id, 15, 0, 22, 1);
                Paint(grid, kit.Id, 23, 0, 27, 2);
                Paint(grid, kit.Id, 28, 0, 32, 0);
                Paint(grid, kit.Id, 40, 0, 50, 1);
                Paint(grid, kit.Id, 51, 0, 62, 3);
                Paint(grid, kit.Id, -21, 8, -9, 10);
                Paint(grid, kit.Id, -8, 9, -4, 11);
                Paint(grid, kit.Id, 5, 8, 11, 9);
                Paint(grid, kit.Id, 12, 7, 18, 10);
                Paint(grid, kit.Id, 19, 9, 23, 11);
                Paint(grid, kit.Id, 29, 10, 45, 12);
                Paint(grid, kit.Id, 33, 4, 37, 4);
                Paint(grid, kit.Id, 45, 6, 49, 7);
                Paint(grid, soil.Id, 2, -2, 5, -1);
                Paint(grid, soil.Id, 3, -3, 6, -3);
                Paint(grid, soil.Id, 13, 7, 16, 8);
                Paint(grid, soil.Id, 31, -4, 36, -3);
                return true;
            });

            SetLayer(map, TerrainLayerKind.Body, 1.35f,
                Rule(art, "rock-a", TerrainSlot.Fill, 5), Rule(art, "rock-b", TerrainSlot.Fill, 3),
                Rule(art, "soil-a", TerrainSlot.Fill, 2, supportKit: soil.Id),
                Rule(art, "soil-b", TerrainSlot.Fill, 1, supportKit: soil.Id));
            SetLayer(map, TerrainLayerKind.Border, .95f,
                Rule(art, "ledge-a", TerrainSlot.Top, 3), Rule(art, "ledge-b", TerrainSlot.Top, 2),
                Rule(art, "wall-left", TerrainSlot.Left, 1), Rule(art, "wall-right", TerrainSlot.Right, 1),
                Rule(art, "ceiling", TerrainSlot.Ceiling, 1), Rule(art, "outer-corner", TerrainSlot.Convex, 1),
                Rule(art, "inner-corner", TerrainSlot.Concave, 1), Rule(art, "end-cap", TerrainSlot.Cap, 1));
            SetLayer(map, TerrainLayerKind.Decor, .1f,
                Rule(art, "rubble", TerrainSlot.Attached, 1, 5), Rule(art, "moss", TerrainSlot.Attached, .8f, 5),
                Rule(art, "wall-foot", TerrainSlot.Attached, .6f, 8));
            var near = SetLayer(map, TerrainLayerKind.Near, 5.5f,
                Rule(art, "wall-panel", TerrainSlot.Fill, 1, 7), Rule(art, "post", TerrainSlot.Fill, .35f, 7));
            var middle = SetLayer(map, TerrainLayerKind.Middle, 13f,
                Rule(art, "arch", TerrainSlot.Fill, 1, 12), Rule(art, "broken-span", TerrainSlot.Fill, .7f, 12));
            var far = SetLayer(map, TerrainLayerKind.Far, 26f,
                Rule(art, "far-cliff-a", TerrainSlot.Fill, 1, 15), Rule(art, "far-cliff-b", TerrainSlot.Fill, .9f, 15));
            Stamp(map, far, art["far-cliff-a"], "west-bedrock", new Vector2(-16.0f, 5), new Vector2(16f, 21f));
            Stamp(map, far, art["far-cliff-b"], "central-bedrock", new Vector2(.15f, 4), new Vector2(15.5f, 19f));
            Stamp(map, far, art["far-cliff-a"], "east-bedrock", new Vector2(15.7f, 6), new Vector2(15f, 23f));
            Stamp(map, middle, art["arch"], "broken-arch", new Vector2(-4.4f, 4.3f), new Vector2(10.7f, 11.8f));
            Stamp(map, middle, art["broken-span"], "east-broken-arch", new Vector2(13.3f, 4.5f), new Vector2(10.6f, 11.7f));
            Stamp(map, near, art["post"], "near-west-post", new Vector2(-6.6f, 4.4f), new Vector2(1.45f, 12f));
            Stamp(map, near, art["post"], "near-east-post", new Vector2(10.75f, 6.3f), new Vector2(1.5f, 13.3f));
            Stamp(map, near, art["wall-panel"], "left-foundation", new Vector2(-10.2f, 1.2f), new Vector2(5.2f, 6.9f));
            var front = SetLayer(map, TerrainLayerKind.Foreground, -5f);
            Stamp(map, front, art["near-monolith"], "entrance-silhouette", new Vector2(-10.7f, -1f), new Vector2(3.6f, 9.3f));
            var exempt = Asset<TerrainArt>(Folder + "/光照豁免柱.asset");
            EditorUtility.CopySerialized(art["near-monolith"], exempt);
            exempt.name = "光照豁免柱";
            exempt.meshAtmosphere = false;
            EditorUtility.SetDirty(exempt);
            Stamp(map, front, exempt, "foreground-beam-test", new Vector2(9.8f, 2.7f), new Vector2(2.5f, 7.2f));
            Stamp(map, front, art["near-monolith"], "hall-silhouette", new Vector2(34.2f, -2.2f), new Vector2(3.7f, 9.8f));
            foreach (var layer in map.layers.Where(layer => layer.presentation == TerrainPresentation.Mesh3D))
                library.StoreLayerDefault(layer);
            EditorUtility.SetDirty(library);

            map.atmosphere = new TerrainAtmosphere
            {
                enabled = true, theme = GetOrCreateAtmosphereTheme(source.atmosphere?.theme),
                startupRecipe = (int)SideViewRenderComparison.Recipe.OSLight
            };
            map.atmosphere.lights.Add(new TerrainAtmosphereLight
            {
                id = "hybrid-crossing-beam", label = "柱前光束遮挡检验", shape = TerrainAtmosphereShape.Beam,
                space = TerrainAtmosphereSpace.Behind, position = new Vector2(8.8f, 4.5f),
                size = new Vector2(4.4f, 17.5f), rotation = -24, opacity = .32f, softness = .48f,
                tint = new Color(.52f, .71f, .91f, 1)
            });
            map.atmosphere.lights.Add(new TerrainAtmosphereLight
            {
                id = "hybrid-draft-air", label = "深处环境雾卡", shape = TerrainAtmosphereShape.Air,
                space = TerrainAtmosphereSpace.Far, position = new Vector2(21, 4.9f),
                size = new Vector2(43, 11), opacity = .21f, tint = new Color(.25f, .48f, .67f, 1)
            });
            map.atmosphere.lights.Add(new TerrainAtmosphereLight
            {
                id = "hybrid-role-lamp", label = "入口反射光 · 仅角色", visible = false,
                position = new Vector2(.35f, 3.2f),
                lamp = new TerrainAtmosphereLamp
                {
                    kind = TerrainAtmosphereLampKind.Managed, groups = SideViewAceLightGroups.Character,
                    size = new Vector2(10.8f, 7), intensity = 1.2f,
                    ambient = new Color(.82f, .92f, 1f, .5f),
                    bright = new Color(.66f, .81f, 1f, .7f),
                    highlight = new Color(.79f, .9f, 1f, .85f)
                }
            });
            map.modification = new TerrainModificationConfig
            {
                enabled = true, id = "side-view-hybrid-validation", toolId = source.modification.toolId,
                bounds = new RectInt(-25, -8, 89, 28), placementKit = soil.Id,
                interior = new TerrainInteriorStyle()
            };
            map.modification.breakableAreas.Add(new RectInt(2, -3, 4, 3));
            map.modification.breakableAreas.Add(new RectInt(12, 7, 3, 3));
            map.modification.protections.Add(new TerrainProtectionSource
            {
                label = "柱脚基础保留", area = new RectInt(7, -3, 2, 3), blockDig = true
            });
            map.modification.breakableCells.Add(ProtectedCell);
            map.modification.interests.Add(new TerrainInterestPoint
            {
                id = "hybrid-vein", label = "近地表矿脉", category = "物资", point = new TerrainPoint(3, -2)
            });
            EditorUtility.SetDirty(map);
        }

        private static void Paint(TerrainGrid grid, string kit, int left, int bottom, int right, int top)
            => grid.Paint(TerrainGrid.Rectangle(new TerrainPoint(left, bottom), new TerrainPoint(right, top)), kit);

        private static TerrainLayer SetLayer(TerrainMap map, TerrainLayerKind kind, float depth, params TerrainMeshRule[] rules)
        {
            var layer = map.Layer(kind);
            layer.presentation = TerrainPresentation.Mesh3D;
            layer.spaceMode = TerrainSpaceMode.TrueDepth;
            layer.localDepth = depth;
            layer.meshRules = rules;
            return layer;
        }

        private static TerrainMeshRule Rule(IReadOnlyDictionary<string, TerrainArt> art, string name, TerrainSlot slot,
            float weight, float spacing = 0, string supportKit = null) => new TerrainMeshRule
        {
            art = art[name], slot = slot, weight = weight, spacing = spacing, supportKit = supportKit,
            extent = Vector2Int.one, alignToSupport = slot != TerrainSlot.Left && slot != TerrainSlot.Right && slot != TerrainSlot.Ceiling
        };

        private static void Stamp(TerrainMap map, TerrainLayer layer, TerrainArt art, string id, Vector2 center, Vector2 size)
            => map.stamps.Add(new TerrainStamp { id = id, art = art, layer = layer.kind, layerId = layer.Id,
                position = center, size = size });

        private static Dictionary<string, TerrainArt> ImportKit(string source, KitManifest manifest, bool revise = false)
        {
            string files = Folder + "/原创构件";
            EnsureFolder(files);
            var art = new Dictionary<string, TerrainArt>(StringComparer.Ordinal);
            var response = Required<VoxelSurfaceProfileSO>(Response);
            var shader = Shader.Find("Ossastra/WorldRendering/VoxelLit");
            if (shader == null) throw new InvalidOperationException("未找到原有 VoxelLit。");
            foreach (var item in manifest.items)
            {
                string modelSource = Path.Combine(source, item.model);
                var folder = files + "/" + item.id;
                EnsureFolder(folder);
                var sourcePath = $"{folder}/{Path.GetFileName(modelSource)}";
                CopyToAsset(modelSource, sourcePath);
                var model = Required<GameObject>(sourcePath);
                if (item.materials == null || item.materials.Length == 0)
                    throw new IOException($"原创模块缺少表面数据：{item.id}。");
                var materials = item.materials.Select(slot => ImportSurface(source, folder, slot, shader, response, revise)).ToArray();

                var wrapper = new GameObject(item.name);
                try
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, wrapper.transform);
                    var renderers = instance.GetComponentsInChildren<MeshRenderer>(true);
                    if (renderers.Length == 0) throw new InvalidOperationException($"模块缺少模型网格：{item.id}。");
                    foreach (var render in renderers)
                    {
                        var originalSlots = render.sharedMaterials;
                        render.sharedMaterials = originalSlots.Select((old, index) =>
                            materials.FirstOrDefault(candidate => old != null && candidate.name == old.name) ??
                            materials[Mathf.Min(index, materials.Length - 1)]).ToArray();
                        render.shadowCastingMode = ShadowCastingMode.On;
                        render.receiveShadows = true;
                    }
                    var bounds = renderers[0].bounds;
                    foreach (var render in renderers.Skip(1)) bounds.Encapsulate(render.bounds);
                    var originalSize = new Vector3(item.size[0], item.size[1], item.size[2]);
                    if (Vector3.Distance(bounds.size, originalSize) > .02f)
                        throw new InvalidOperationException($"{item.id} 的 FBX 尺寸为 {bounds.size:F3}，工坊记录为 {originalSize:F3}。");
                    instance.transform.localPosition -= bounds.center;
                    var prefab = PrefabUtility.SaveAsPrefabAsset(wrapper, folder + "/构件.prefab");
                    if (prefab == null) throw new IOException($"原创构件无法保存：{item.id}。");
                    string artPath = folder + "/" + item.name + ".asset";
                    string oldName = folder + "/图件.asset";
                    if (AssetDatabase.LoadAssetAtPath<TerrainArt>(oldName) != null &&
                        AssetDatabase.LoadAssetAtPath<TerrainArt>(artPath) == null)
                    {
                        string error = AssetDatabase.MoveAsset(oldName, artPath);
                        if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                    }
                    var record = Asset<TerrainArt>(artPath);
                    record.theme = "混合岩洞";
                    record.purpose = item.role;
                    record.origin = Path.Combine(source, item.source);
                    record.meshPrefab = prefab;
                    record.meshSize = bounds.size;
                    record.meshPivot = Vector3.one * .5f;
                    EditorUtility.SetDirty(record);
                    art.Add(item.id, record);
                }
                finally { Object.DestroyImmediate(wrapper); }
            }
            return art;
        }

        private static Material ImportSurface(string source, string folder, ModuleSurface slot,
            Shader shader, VoxelSurfaceProfileSO response, bool revise)
        {
            string textureSource = Path.Combine(source, slot.texture);
            string texturePath = folder + "/" + Path.GetFileName(textureSource);
            string materialPath = folder + "/" + slot.slot + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (revise && material != null && material.HasProperty("_BaseMap"))
            {
                string formerPath = AssetDatabase.GetAssetPath(material.GetTexture("_BaseMap"));
                if (formerPath.StartsWith(folder + "/", StringComparison.Ordinal) && formerPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    texturePath = formerPath;
            }
            CopyToAsset(textureSource, texturePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            if (importer.filterMode != FilterMode.Point || importer.wrapMode != TextureWrapMode.Clamp || importer.mipmapEnabled ||
                importer.npotScale != TextureImporterNPOTScale.None ||
                importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.filterMode = FilterMode.Point;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            if (material == null)
            {
                material = new Material(shader) { name = slot.slot };
                AssetDatabase.CreateAsset(material, materialPath);
            }
            material.SetTexture("_BaseMap", Required<Texture2D>(texturePath));
            material.SetFloat("_Smoothness", 1f - slot.roughness);
            material.SetFloat("_Metallic", 0f);
            if (revise) new VoxelSurfaceSettings().ApplyTo(material);
            else response.settings.ApplyTo(material);
            EditorUtility.SetDirty(material);
            if (revise) AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static void Wire3DLighting(Scene scene, TerrainWorkshopRoot root, Camera camera)
        {
            var previous = scene.GetRootGameObjects().FirstOrDefault(go => go.name == "体素环境照明");
            if (previous != null) Object.DestroyImmediate(previous);
            foreach (var light in scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Light>(true)))
                light.enabled = false;

            // Tuanjie exposes additive Scene loading for a source scene. It stays inactive and is closed without saving.
            var original = EditorSceneManager.OpenScene(VoxelScene, OpenSceneMode.Additive);
            try
            {
                var source = Local<EnvironmentRoot>(original);
                var sourceSky = Local<EnvironmentSkyBinding>(original);
                var sourceBinding = source.lightingBinding;
                var rig = new GameObject("体素环境照明");
                rig.SetActive(false);
                SceneManager.MoveGameObjectToScene(rig, scene);
                var environment = rig.AddComponent<EnvironmentRoot>();
                var binding = rig.AddComponent<EnvironmentLightingBinding>();
                var sky = rig.AddComponent<EnvironmentSkyBinding>();
                EditorUtility.CopySerialized(source, environment);
                EditorUtility.CopySerialized(sourceSky, sky);
                var sun = CopyLight(sourceBinding.sun, "VoxelLit · 主光与阴影", rig.transform);
                var fill = CopyLight(sourceBinding.fill, "VoxelLit · 方向补光", rig.transform);
                environment.gameplayCamera = camera;
                environment.lightingBinding = binding;
                environment.externalTimeSource = null;
                environment.previewInEditMode = false;
                environment.clockRunning = false;
                environment.automaticWeather = false;
                binding.root = environment;
                binding.sun = sun;
                binding.fill = fill;
                sky.environment = environment;
                sky.previewConsumer = null;
                var interior = rig.AddComponent<RoomRegion>();
                interior.roomId = "hybrid-light-only-interior";
                interior.volumes = new[]
                {
                    new RoomLocalBox { center = new Vector3(25f, 2.5f, 1.15f), size = new Vector3(45f, 9f, 12.5f) }
                };
                sky.indoorRegions = new[] { interior };
                sky.indoorVolumeOverrides = Array.Empty<EnvironmentIndoorVolumeOverride>();
                sky.rainShelters = Array.Empty<BoxCollider>();
                sky.syncSkyColorTo2D = false;
                sky.localLights = new[]
                {
                    LocalLamp(rig.transform, "VoxelLit · 入口冷光", new Vector3(-4, 5, -2), new Color(.45f, .72f, 1f), 5.0f, 14f),
                    LocalLamp(rig.transform, "VoxelLit · 柱廊暖光", new Vector3(20, 4, -1.5f), new Color(1, .68f, .36f), 5.5f, 15f)
                };
                var hybrid = camera.GetComponent<SideViewHybridLighting>();
                if (hybrid == null) hybrid = camera.gameObject.AddComponent<SideViewHybridLighting>();
                hybrid.workshop = root;
                hybrid.keyLight = sun;
                hybrid.directionalFill = fill;
                hybrid.groundReveal = new Rect(1.5f, -3.5f, 5.3f, 3.3f);
                hybrid.behindLightDepth = 1.8f;
                rig.SetActive(true);
                RenderSettings.sun = sun;
                Debug.Log($"混合样板照明来源 · {source.dayCycle.name} · 时间 {source.timeHours:F1} · 底光 {source.ambientMultiplier:F2} · 阴影 {source.shadowStrength:F2}");
            }
            finally { EditorSceneManager.CloseScene(original, true); }
        }

        private static Light CopyLight(Light source, string label, Transform parent)
        {
            if (source == null) throw new InvalidOperationException($"已保存体素环境没有 {label}。");
            var light = new GameObject(label).AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.rotation = source.transform.rotation;
            EditorUtility.CopySerialized(source, light);
            if (source.TryGetComponent<UniversalAdditionalLightData>(out var data))
                EditorUtility.CopySerialized(data, light.gameObject.AddComponent<UniversalAdditionalLightData>());
            return light;
        }

        private static Light LocalLamp(Transform parent, string label, Vector3 position, Color tint, float intensity, float range)
        {
            var light = new GameObject(label).AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.localPosition = position;
            light.type = LightType.Point;
            light.color = tint;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.Soft;
            return light;
        }

        private static T Local<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<T>(true)).Single();

        private static T Required<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new IOException($"缺少工程资产 {path}。");

        public static TerrainAtmosphereTheme GetOrCreateAtmosphereTheme(TerrainAtmosphereTheme source)
        {
            var saved = AssetDatabase.LoadAssetAtPath<TerrainAtmosphereTheme>(AtmosphereThemePath);
            if (saved != null) return saved;
            if (AssetDatabase.LoadMainAssetAtPath(AtmosphereThemePath) != null)
                throw new InvalidOperationException("混合岩洞氛围位置已有不同类型的资源。");
            EnsureFolder(Path.GetDirectoryName(AtmosphereThemePath).Replace('\\', '/'));
            var theme = source != null ? Object.Instantiate(source) : ScriptableObject.CreateInstance<TerrainAtmosphereTheme>();
            theme.name = "混合岩洞氛围";
            AssetDatabase.CreateAsset(theme, AtmosphereThemePath);
            return theme;
        }

        private static T Asset<T>(string path) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) return existing;
            var created = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private static void CopyToAsset(string source, string target)
        {
            string fullTarget = Path.GetFullPath(target);
            if (!File.Exists(fullTarget) || !File.ReadAllBytes(fullTarget).SequenceEqual(File.ReadAllBytes(source)))
            {
                File.Copy(source, fullTarget, true);
                AssetDatabase.ImportAsset(target, ImportAssetOptions.ForceSynchronousImport);
            }
        }
    }
}
