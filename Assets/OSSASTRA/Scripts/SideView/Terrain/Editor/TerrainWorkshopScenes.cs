/*
 * 工坊打开、保存、复制套件和隔离试玩入口。
 * 由现有横版场保留角色、镜头和音画接线，再换入原创地形；正式入口和原场景不承担作者数据。
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ossastra.Characters;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    [InitializeOnLoad]
    public static class TerrainWorkshopScenes
    {
        public const string ExampleFolder = "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-01";
        public const string ExampleScene = TerrainForegroundCaveSample.ScenePath;
        public const string DecorStudyScene = "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-03B/SC_WallJointStudy.unity";
        private const string GameplayTemplate = "Assets/OSSASTRA/SideView/SC_SideViewAdventure.unity";
        private const string PreviousPlayScene = "Ossastra.TerrainWorkshop.PreviousPlayScene";
        private const string OwnPlayScene = "Ossastra.TerrainWorkshop.OwnPlayScene";
        private static readonly string[] RetiredRoots =
        {
            "background", "core", "decor", "foreground", "atmosphere", "findings", "碰撞轮廓", "横版地图边界",
            "Tut_01 left3 入口", "Tut_01 过门读数", "Tut_01 世界状态测试档", "SV-SLICE-01", "EsVisualReference"
        };

        [MenuItem("OSSASTRA/主验证场景/横版冒险（角色与战斗）", false, 1)]
        public static void OpenAdventure()
        {
            if (SceneManager.GetActiveScene().path != GameplayTemplate && CanChangeScene())
                EditorSceneManager.OpenScene(GameplayTemplate, OpenSceneMode.Single);
        }

        [MenuItem("OSSASTRA/主验证场景/岩洞工坊（地图制作）", false, 2)]
        private static void OpenTerrainWorkshop() => TerrainForegroundCaveSample.Open();

        static TerrainWorkshopScenes()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.EnteredEditMode)
                    RestoreStartup();
            };
            EditorApplication.quitting += RestoreStartup;
        }

        public static TerrainWorkshopRoot OpenExample()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return null;
            var current = SceneManager.GetActiveScene();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ExampleScene) == null)
                throw new FileNotFoundException("未找到本地手绘岩洞样板。", ExampleScene);
            if (current.path != ExampleScene && !CanChangeScene()) return null;
            var scene = current.path == ExampleScene ? current : EditorSceneManager.OpenScene(ExampleScene, OpenSceneMode.Single);
            return Find(scene) ?? throw new InvalidOperationException("手绘岩洞样板缺少工坊根。");
        }

        internal static bool IsExperimentalAsset(Object asset) => asset != null && IsExperimentalAssetPath(AssetDatabase.GetAssetPath(asset));

        internal static bool IsExperimentalAssetPath(string path) =>
            path.StartsWith(TerrainHybridCaveSample.Folder + "/", StringComparison.OrdinalIgnoreCase);

        internal static bool CanUseAtmosphereTheme(bool experimental, TerrainAtmosphereTheme theme) =>
            theme == null || experimental == IsExperimentalAsset(theme);

        internal static bool UsesExperimentalTerrain(TerrainMap map) => map != null && (IsExperimentalAsset(map) ||
            map.layers?.Any(layer => layer?.presentation == TerrainPresentation.Mesh3D) == true ||
            map.kits?.Any(kit => IsExperimentalAsset(kit)) == true || IsExperimentalAsset(map.library));

        internal static bool UsesExperimentalTerrain(TerrainWorkshopRoot workshop) => workshop != null &&
            (workshop.gameObject.scene.path == TerrainHybridCaveSample.ScenePath || UsesExperimentalTerrain(workshop.map));

        public static TerrainWorkshopRoot OpenDecorStudy()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return null;
            var current = SceneManager.GetActiveScene();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DecorStudyScene) == null)
                throw new FileNotFoundException("未找到本地岩洞样板。", DecorStudyScene);
            if (current.path != DecorStudyScene && !CanChangeScene()) return null;
            var scene = current.path == DecorStudyScene ? current : EditorSceneManager.OpenScene(DecorStudyScene, OpenSceneMode.Single);
            var root = Find(scene);
            if (root == null) throw new InvalidOperationException("岩洞样板缺少工坊根。");
            var oldMap = Path.GetDirectoryName(DecorStudyScene).Replace('\\', '/') + "/接墙样板.asset";
            if (AssetDatabase.GetAssetPath(root.map) == oldMap)
            {
                var sample = TerrainCaveTheme05.EnsureSample();
                Undo.RecordObject(root, "接入岩洞尺度样板");
                root.map = sample;
                TerrainCaveTheme05.FitSampleCamera(root);
                TerrainWorkshopBake.Rebuild(root);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            return root;
        }

        public static TerrainMap CreateMap(string path, TerrainMap basis)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.LoadMainAssetAtPath(path) != null) return null;
            var map = CreateHandDrawnDraft(basis);
            AssetDatabase.CreateAsset(map, path);
            return map;
        }

        internal static TerrainMap CreateHandDrawnDraft(TerrainMap basis)
        {
            if (basis == null || UsesExperimentalTerrain(basis))
                basis = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainForegroundCaveSample.MapPath);
            if (basis == null || UsesExperimentalTerrain(basis))
                throw new InvalidOperationException("缺少可用于新建地图的手绘岩洞主题。");

            var map = ScriptableObject.CreateInstance<TerrainMap>();
            map.kits = basis.kits.ToArray();
            map.library = basis.library;
            if (basis.background?.enabled == true && basis.background.theme != null)
                map.background = new TerrainBackground { enabled = true, theme = basis.background.theme };
            if (basis.atmosphere?.enabled == true && basis.atmosphere.theme != null && CanUseAtmosphereTheme(false, basis.atmosphere.theme))
                map.atmosphere = new TerrainAtmosphere
                {
                    enabled = true, theme = basis.atmosphere.theme, startupRecipe = (int)ResolveTrialRecipe(basis)
                };
            map.collisionDepth = basis.collisionDepth;
            map.layers = basis.layers.Where(layer => layer != null).Select(layer => layer.Copy()).ToArray();
            var theme = basis.kits.Length == 1 ? basis.kits[0] : null;
            if (theme != null && theme.defaultDecor?.Length > 0) TerrainCaveTheme05.ApplyTheme(map, theme);
            else if (basis.decorGroups != null)
                foreach (var group in basis.decorGroups)
                    if (group != null) map.decorGroups.Add(group.ForNewMap());
            TerrainScale.ApplyNewMap(map);
            map.EnsureDecorLayers();
            map.ApplyLayerDefaultsToNewMap(TerrainPresentation.Sprite2D);
            // The new map may inherit an authored layer profile. Keep an explicitly chosen plane.
            var near = map.Layer(TerrainLayerKind.Near);
            var far = map.Layer(TerrainLayerKind.Far);
            if (map.background?.enabled == true && map.background.theme != null &&
                near?.spaceMode == TerrainSpaceMode.LegacyParallax && far?.spaceMode == TerrainSpaceMode.LegacyParallax &&
                near.localDepth == 0 && far.localDepth == 0)
                map.background.theme.ApplyRecommendedDepths(near, far);
            return map;
        }

        public static TerrainKit CopyKit(TerrainKit source, string path)
        {
            if (source == null || string.IsNullOrEmpty(path) || AssetDatabase.LoadMainAssetAtPath(path) != null) return null;
            var kit = Object.Instantiate(source);
            kit.state = Mathf.Min(kit.state, 1);
            AssetDatabase.CreateAsset(kit, path);
            kit.SetAuthoringId(AssetDatabase.AssetPathToGUID(path));
            EditorUtility.SetDirty(kit);
            AssetDatabase.SaveAssetIfDirty(kit);
            return kit;
        }

        public static TerrainWorkshopRoot Find(Scene scene) => scene.IsValid() && scene.isLoaded
            ? scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<TerrainWorkshopRoot>(true)).SingleOrDefault()
            : null;

        internal static IEnumerable<TerrainFamily> FamiliesFor(TerrainMap map)
        {
            return map.layers.Where(l => l?.library != null).Select(l => l.library).Append(map.library)
                .Where(l => l != null).Distinct().SelectMany(l => l.families ?? Array.Empty<TerrainFamily>())
                .Concat(map.decorGroups.Where(g => g != null).Select(g => g.family)).Where(f => f != null).Distinct();
        }

        public static bool Save(TerrainWorkshopRoot root, TerrainMap map)
        {
            if (map == null) return false;
            if (map.EnsureDecorLayers()) EditorUtility.SetDirty(map);
            AssetDatabase.SaveAssetIfDirty(map);
            if (map.background?.theme != null) AssetDatabase.SaveAssetIfDirty(map.background.theme);
            if (map.atmosphere?.theme != null && CanUseAtmosphereTheme(
                    root != null ? UsesExperimentalTerrain(root) : UsesExperimentalTerrain(map), map.atmosphere.theme))
                AssetDatabase.SaveAssetIfDirty(map.atmosphere.theme);
            if (map.library != null)
            {
                AssetDatabase.SaveAssetIfDirty(map.library);
                foreach (var art in map.library.items.Where(art => art != null)) AssetDatabase.SaveAssetIfDirty(art);
            }
            foreach (var kit in map.kits.Where(kit => kit != null)) AssetDatabase.SaveAssetIfDirty(kit);
            foreach (var family in FamiliesFor(map)) AssetDatabase.SaveAssetIfDirty(family);
            return root == null || EditorSceneManager.SaveScene(root.gameObject.scene);
        }

        public static string Play(TerrainWorkshopRoot root)
        {
            if (root == null || root.map == null) return "先打开示例，或为地图新建试玩场。";
            var scene = root.gameObject.scene;
            if (scene.path.Length == 0 || EditorApplication.isPlayingOrWillChangePlaymode) return "请在编辑模式中保存试玩场。";
            if (FindLocal<CharacterControlCoordinator>(scene) == null || FindLocal<SideViewCameraFollow>(scene) == null ||
                FindLocal<Ossastra.SideView.Slice.FormalSideViewScene>(scene) == null)
                return "当前场没有双角色、镜头或正式玩法装配。请从工坊新建试玩场。";
            if (SceneManager.sceneCount > 1 && !CanChangeScene()) return "请先处理其他场景的未保存改动。";
            if (!Save(root, root.map)) return "保存失败。";
            if (SceneManager.sceneCount > 1) EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Single);
            var startup = AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path);
            SessionState.SetString(PreviousPlayScene, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            SessionState.SetString(OwnPlayScene, scene.path);
            EditorSceneManager.playModeStartScene = startup;
            try { EditorApplication.EnterPlaymode(); }
            catch { RestoreStartup(); throw; }
            return null;
        }

        private static void RestoreStartup()
        {
            string own = SessionState.GetString(OwnPlayScene, "");
            if (string.IsNullOrEmpty(own)) return;
            var current = EditorSceneManager.playModeStartScene;
            if (current != null && AssetDatabase.GetAssetPath(current) == own)
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(PreviousPlayScene, ""));
            SessionState.EraseString(OwnPlayScene);
            SessionState.EraseString(PreviousPlayScene);
        }

        public static TerrainWorkshopRoot CreatePlayScene(TerrainMap map, string path, bool confirmed = false)
        {
            if (map == null || string.IsNullOrEmpty(path) || AssetDatabase.LoadMainAssetAtPath(path) != null) return null;
            if (UsesExperimentalTerrain(map))
                throw new InvalidOperationException("请在现有 Hybrid 实验场使用「试玩」。");
            if (!confirmed && !CanChangeScene()) return null;
            string mapPath = AssetDatabase.GetAssetPath(map);
            var atmosphere = map.atmosphere?.enabled == true ? map.atmosphere : null;
            var recipe = ResolveTrialRecipe(map);
            var linkedLights = atmosphere?.lights.Where(light => light?.lamp != null &&
                light.lamp.kind != TerrainAtmosphereLampKind.None && !string.IsNullOrEmpty(light.lamp.externalId))
                .Select(light => light.lamp.externalId).ToHashSet();
            string priorScene = SceneManager.GetActiveScene().path;
            // 先从空场打开已保存模板。原场的美术与导航对象在内存移除后才保存新路径。
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var scene = EditorSceneManager.OpenScene(GameplayTemplate, OpenSceneMode.Additive);
            try
            {
                var party = FindLocal<CharacterControlCoordinator>(scene);
                var follow = FindLocal<SideViewCameraFollow>(scene);
                var comparison = FindLocal<SideViewRenderComparison>(scene);
                var catalog = FindLocal<SideViewComparisonCardCatalog>(scene);
                if (party == null || party.Characters.Count != 2 || follow == null || comparison == null || catalog == null)
                    throw new InvalidOperationException("正式横版模板缺少双角色、镜头或画片清单。");

                foreach (var source in scene.GetRootGameObjects())
                {
                    if (RetiredRoots.Contains(source.name)) Object.DestroyImmediate(source);
                    else if (source.name == "横版动作练习")
                        foreach (var child in source.transform.Cast<Transform>().ToArray())
                            if (child.name != "击打木桩") Object.DestroyImmediate(child.gameObject);
                }
                catalog.SetAuthoringEntries(Array.Empty<SideViewComparisonCardCatalog.Entry>());
                comparison.SetAtmosphereStartupRecipe(recipe);
                var render = new SerializedObject(comparison);
                render.FindProperty("useAuthoredSilksongMasks").boolValue = false;
                render.FindProperty("darknessSourceRoot").objectReferenceValue = null;
                render.ApplyModifiedPropertiesWithoutUndo();

                var cameraProfile = AssetDatabase.LoadAssetAtPath<SideViewCameraProfile>(
                    AssetDatabase.GUIDToAssetPath("b3bbc8d83d3462a46bb4c67e0f620aed"));
                if (cameraProfile == null) throw new InvalidOperationException("缺少横版镜头跟随预设。");
                var followData = new SerializedObject(follow);
                followData.FindProperty("profile").objectReferenceValue = cameraProfile;
                followData.ApplyModifiedPropertiesWithoutUndo();
                for (int i = 0; i < party.Characters.Count; i++)
                    party.Characters[i].transform.position = new Vector3(1.5f * i, .06f, 0);
                var camera = follow.GetComponent<Camera>();
                camera.transform.position = new Vector3(0, 3.5f, camera.transform.position.z);
                camera.backgroundColor = new Color(.115f, .175f, .235f);
                foreach (var light in scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<SideViewAceLight>(false)))
                    if (!light.name.Contains("Diagnostic") && linkedLights?.Contains(light.AtmosphereId) != true)
                        light.transform.position += Vector3.right * 3f;
                var dummy = scene.GetRootGameObjects().FirstOrDefault(go => go.name == "横版动作练习")?.transform.Find("击打木桩");
                if (dummy != null) dummy.position = new Vector3(6, .05f, 0);

                SceneManager.SetActiveScene(scene);
                var root = new GameObject("横版地形工坊").AddComponent<TerrainWorkshopRoot>();
                // 切换场景可能卸载旧场未引用的作者资产；按已核实路径读回。
                root.map = AssetDatabase.LoadAssetAtPath<TerrainMap>(mapPath);
                if (root.map == null) throw new InvalidOperationException("无法读回作者地图 " + mapPath);
                if (!root.map.HasCameraBounds)
                {
                    root.map.cameraBounds = follow.LegacyCameraBounds;
                    EditorUtility.SetDirty(root.map);
                    AssetDatabase.SaveAssetIfDirty(root.map);
                }
                TerrainWorkshopBake.Rebuild(root);
                if (root.map.atmosphere?.enabled == true)
                    foreach (var light in root.map.atmosphere.lights)
                        if (light?.lamp?.kind == TerrainAtmosphereLampKind.External &&
                            SideViewAtmosphereLights.FindExternal(root, light.lamp) == null)
                            Debug.LogWarning($"场景氛围 ·「{light.label}」的外部灯未随地图继承。", root);
                if (!EditorSceneManager.SaveScene(scene, path))
                    throw new InvalidOperationException("无法保存隔离试玩场。");
                return Find(EditorSceneManager.OpenScene(path, OpenSceneMode.Single));
            }
            catch
            {
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                if (!string.IsNullOrEmpty(priorScene)) EditorSceneManager.OpenScene(priorScene, OpenSceneMode.Single);
                throw;
            }
        }

        internal static SideViewRenderComparison.Recipe ResolveTrialRecipe(TerrainMap map)
        {
            var atmosphere = map?.atmosphere;
            if (atmosphere?.enabled == true)
                return SideViewRenderComparison.ResolvePlayableRecipe((SideViewRenderComparison.Recipe)atmosphere.startupRecipe);
            return SideViewRenderComparison.Recipe.OSLight;
        }

        private static T FindLocal<T>(Scene scene) where T : Component => scene.GetRootGameObjects()
            .SelectMany(go => go.GetComponentsInChildren<T>(false)).FirstOrDefault();

        private static bool CanChangeScene() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
    }
}
