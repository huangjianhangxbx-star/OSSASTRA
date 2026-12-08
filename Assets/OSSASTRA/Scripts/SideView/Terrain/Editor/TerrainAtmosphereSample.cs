/* 在独立目录建立可走、可回环的氛围作者样板，保留原地图与美术引用。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainAtmosphereSample
    {
        public const string Folder = "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-07";
        public const string ScenePath = Folder + "/SC_CaveAtmosphere.unity";
        public const string MapPath = Folder + "/岩洞氛围样板.asset";
        public const string ThemePath = Folder + "/岩洞氛围默认.asset";

        [MenuItem("OSSASTRA/地形工坊/打开场景氛围样板")]
        public static void Open()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Build();
            if (SceneManager.GetActiveScene().path != ScenePath &&
                EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var scene = SceneManager.GetActiveScene();
            if (scene.path == ScenePath) TerrainWorkshopWindow.OpenAtmosphere(TerrainWorkshopScenes.Find(scene));
        }

        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在编辑模式建立氛围样板。");
            var source = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainBackgroundCaveSample.MapPath);
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(Folder)?.Replace('\\', '/'), Path.GetFileName(Folder));
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath))
                TerrainBackgroundCaveSample.Build(ScenePath);
            source = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainBackgroundCaveSample.MapPath);
            if (source == null) throw new FileNotFoundException("缺少连续岩洞地图配置。");

            var scene = SceneManager.GetSceneByPath(ScenePath);
            var previous = SceneManager.GetActiveScene();
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                var root = TerrainWorkshopScenes.Find(scene);
                var comparison = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<SideViewRenderComparison>(true))
                    .SingleOrDefault();
                if (root == null || comparison == null) throw new InvalidOperationException("样板缺少地图或渲染接线。");
                var map = AssetDatabase.LoadAssetAtPath<TerrainMap>(MapPath);
                if (map != null && root.map == map) return;
                if (root.map != source || scene.isDirty)
                    throw new InvalidOperationException("专用氛围样板存在他人编辑，保留现场。");

                if (map == null)
                {
                    var theme = AssetDatabase.LoadAssetAtPath<TerrainAtmosphereTheme>(ThemePath);
                    if (theme == null)
                    {
                        theme = ScriptableObject.CreateInstance<TerrainAtmosphereTheme>();
                        theme.compensation = comparison.CaptureAtmosphereReference(SideViewRenderComparison.Recipe.OSLight);
                        theme.presets = CreatePresets(source.cellSize);
                        AssetDatabase.CreateAsset(theme, ThemePath);
                    }
                    map = Object.Instantiate(source);
                    map.name = "岩洞氛围样板";
                    map.atmosphere = CreateAtmosphere(map.cellSize, theme);
                    AssetDatabase.CreateAsset(map, MapPath);
                }
                root.map = map;
                comparison.SetAtmosphereStartupRecipe(SideViewRenderComparison.Recipe.OSLight);
                // 样板保持 06C1 原有形状、碰撞和镜头。氛围运行时从新地图恢复。
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("保存氛围样板失败。");
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                if (previous.IsValid() && previous.isLoaded && SceneManager.GetActiveScene() != previous)
                    SceneManager.SetActiveScene(previous);
            }
        }

        private static TerrainAtmosphereLight[] CreatePresets(float cell)
        {
            return new[]
            {
                new TerrainAtmosphereLight
                {
                    label = "岩壁冷光", space = TerrainAtmosphereSpace.Far,
                    size = new Vector2(20, 14) * cell, tint = new Color(.31f, .49f, .75f, 1), opacity = .35f
                },
                new TerrainAtmosphereLight
                {
                    label = "暖色窗束", shape = TerrainAtmosphereShape.Beam, space = TerrainAtmosphereSpace.Behind,
                    size = new Vector2(8, 16) * cell, rotation = 25, tint = new Color(1, .76f, .44f, 1), opacity = .34f
                },
                new TerrainAtmosphereLight
                {
                    label = "前方薄空气", shape = TerrainAtmosphereShape.Air, space = TerrainAtmosphereSpace.Front,
                    size = new Vector2(10, 4) * cell, tint = new Color(.89f, .70f, .53f, 1), opacity = .11f
                }
            };
        }

        private static TerrainAtmosphere CreateAtmosphere(float cell, TerrainAtmosphereTheme theme)
        {
            Vector2 Point(float x, float y) => new Vector2(x, y) * cell;
            Rect Area(float x, float y, float w, float h) => new Rect(Point(x, y), Point(w, h));
            var data = new TerrainAtmosphere { enabled = true, theme = theme };
            data.overrides = TerrainAtmosphereFields.Enabled;
            data.compensation.enabled = true;
            var cool = new TerrainAtmosphereRegion
            {
                id = "cave-cool", label = "暗处低廊", bounds = Area(-24, -3, 49, 16), feather = 4 * cell,
                compensation = theme.compensation
            };
            cool.compensation.tint = new Color(.65f, .78f, .97f, 1);
            cool.compensation.opacity = .38f;
            var warm = new TerrainAtmosphereRegion
            {
                id = "cave-warm", label = "漏光大厅", bounds = Area(18, -3, 26, 36), feather = 5 * cell, priority = 1,
                compensation = theme.compensation
            };
            warm.compensation.tint = new Color(1, .85f, .62f, 1);
            warm.compensation.opacity = .54f;
            data.regions.Add(cool);
            data.regions.Add(warm);
            data.lights.Add(new TerrainAtmosphereLight
            {
                id = "deep-wall-cool", label = "深壁冷光", space = TerrainAtmosphereSpace.Far,
                position = Point(29, 16), size = Point(29, 29), opacity = .37f, softness = .78f,
                tint = new Color(.26f, .48f, .84f, 1)
            });
            data.lights.Add(new TerrainAtmosphereLight
            {
                id = "corridor-soft-blue", label = "低廊近壁柔光", space = TerrainAtmosphereSpace.Behind,
                position = Point(6, 3.8f), size = Point(18, 11), opacity = .24f, softness = .8f,
                tint = new Color(.31f, .49f, .70f, 1), useCrop = true, crop = Area(-2, 0, 21, 11)
            });
            data.lights.Add(new TerrainAtmosphereLight
            {
                id = "hall-warm-beam", label = "大厅窗孔暖束", shape = TerrainAtmosphereShape.Beam,
                space = TerrainAtmosphereSpace.Behind, position = Point(29, 8), size = Point(11, 20),
                rotation = 25, opacity = .34f, softness = .64f, tint = new Color(1, .76f, .44f, 1),
                useCrop = true, crop = Area(21, .3f, 18, 13.4f),
                lamp = new TerrainAtmosphereLamp
                {
                    kind = TerrainAtmosphereLampKind.Managed, enabled = true, localPosition = Point(28, 4),
                    followTransform = false, size = Point(14, 13), intensity = 1.25f,
                    groups = SideViewAceLightGroups.Both
                }
            });
            data.lights.Add(new TerrainAtmosphereLight
            {
                id = "opening-front-air", label = "下方薄空气", shape = TerrainAtmosphereShape.Air,
                space = TerrainAtmosphereSpace.Front, position = Point(30, 1.4f), size = Point(10, 4),
                opacity = .11f, softness = .8f, tint = new Color(.89f, .70f, .53f, 1),
                useCrop = true, crop = Area(25, .15f, 12, 5)
            });
            return data;
        }
    }
}
