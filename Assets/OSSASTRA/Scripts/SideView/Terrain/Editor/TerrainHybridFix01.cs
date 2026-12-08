/* 在原横版混合场更新岩洞造型与独立配光，保留工坊作者数据的身份。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.Characters;
using Ossastra.Development.VoxelSurface;
using Ossastra.EnvironmentSimulation;
using Ossastra.EnvironmentSimulation.Rendering;
using Ossastra.WorldRendering.SideView;
using Ossastra.WorldRendering.VoxelSurface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainHybridCaveSample
    {
        private const string FixSceneGuid = "5c4b55e7320896e4583da45efbdc7a80";
        private const string FixMapGuid = "6c28563e646948a42a9ddabbdf2e4ad6";
        private const string FixArt = "E:/WORLDCREATOR/XingHaiHuiLang/研究/OS-HYBRID-01-FIX01/原创素材";
        private const string LookFolder = Folder + "/岩洞受光";

        public static string ApplyFix01()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != ScenePath ||
                AssetDatabase.AssetPathToGUID(scene.path) != FixSceneGuid || AssetDatabase.AssetPathToGUID(MapPath) != FixMapGuid)
                throw new InvalidOperationException("视觉纠偏仅接入已保存的混合岩洞原场。");

            var root = Local<TerrainWorkshopRoot>(scene);
            var environment = scene.GetRootGameObjects().Single(go => go.name == "体素环境照明").GetComponent<EnvironmentRoot>();
            if (root.map == null || AssetDatabase.GetAssetPath(root.map) != MapPath || EditorUtility.IsDirty(root.map) ||
                root.map.cellSize != 1 || root.map.modification == null || environment.gameplayCamera == null)
                throw new InvalidOperationException("混合地图、格尺度或环境配置与执行计划不符。");

            var manifest = JsonUtility.FromJson<KitManifest>(File.ReadAllText(Path.Combine(FixArt, "kit.json")));
            if (manifest?.items == null || manifest.items.Length != 22 || manifest.artStep != .125f)
                throw new InvalidOperationException("缺少纠偏版原创构件输出。");

            string geometry = TerrainMeshLayoutAcceptance.Run();
            HybridVoxelSurfaceAcceptance.Check();
            var art = ImportKit(FixArt, manifest, revise: true);
            foreach (var item in art.Values) AssetDatabase.SaveAssetIfDirty(item);
            bool firstComposition = environment.GetComponent<HybridVoxelSurfaceSession>() == null;
            ConfigureFixMap(root.map, firstComposition);
            ConfigureFixLighting(scene, root, environment);
            TerrainWorkshopBake.Rebuild(root);
            EditorUtility.SetDirty(root.map);
            AssetDatabase.SaveAssetIfDirty(root.map);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("混合岩洞保存失败。");
            HybridVoxelSurfaceAcceptance.CheckAuthoredScope(environment.GetComponent<HybridVoxelSurfaceSession>());
            return $"{scene.path}\n{geometry}\n三维会话与独立资产检查通过。原场保留，{root.map.tiles.Count} 格、{art.Count} 件原创构件。";
        }

        private static void ConfigureFixMap(TerrainMap map, bool firstComposition)
        {
            var body = map.Layer(TerrainLayerKind.Body);
            var border = map.Layer(TerrainLayerKind.Border);
            body.localDepth = 1.06f;
            border.localDepth = .50f;
            foreach (var rule in body.meshRules) rule.fitToGrid = true;
            foreach (var rule in border.meshRules)
            {
                var size = rule.art.meshSize;
                switch (rule.slot)
                {
                    case TerrainSlot.Top: rule.offset.y = .125f - size.y * .5f; rule.fitToGrid = true; break;
                    case TerrainSlot.Ceiling: rule.offset.y = size.y * .5f - .125f; rule.fitToGrid = true; break;
                    case TerrainSlot.Left: rule.offset.x = size.x * .5f - .125f; rule.fitToGrid = true; break;
                    case TerrainSlot.Right: rule.offset.x = .125f - size.x * .5f; rule.fitToGrid = true; break;
                    case TerrainSlot.Convex:
                    case TerrainSlot.Concave:
                        var center = rule.slot == TerrainSlot.Convex ? new Vector2(.1875f, -.1875f) : new Vector2(.125f, 0f);
                        rule.art.meshPivot = new Vector3(.5f + center.x / size.x, .5f + center.y / size.y, .5f);
                        rule.cornerJoin = .25f;
                        rule.offset = Vector3.zero;
                        EditorUtility.SetDirty(rule.art);
                        AssetDatabase.SaveAssetIfDirty(rule.art);
                        break;
                    case TerrainSlot.Cap: rule.fitToGrid = true; break;
                }
            }

            // Keep the workshop support and collision data authoritative for the new visual test span.
            if (firstComposition)
            {
                var main = map.kits[0].Id;
                var soil = map.kits[1].Id;
                map.Edit(grid =>
                {
                    Paint(grid, main, -22, 6, 8, 9);
                    Paint(grid, main, -22, 10, -10, 10);
                    Paint(grid, main, -15, 0, -12, 1);
                    Paint(grid, main, -14, 2, -13, 2);
                    Paint(grid, main, 10, 0, 14, 0);
                    Paint(grid, soil, 2, -4, 6, -1);
                    return true;
                });
                var area = new RectInt(10, 5, 4, 2);
                if (!map.modification.breakableAreas.Contains(area)) map.modification.breakableAreas.Add(area);
                var crossChunk = new RectInt(10, -2, 4, 2);
                if (!map.modification.breakableAreas.Contains(crossChunk)) map.modification.breakableAreas.Add(crossChunk);
            }

            map.modification.interior.revealCells = 2f;
            map.modification.interior.softness = 1f;
            var decor = map.Layer(TerrainLayerKind.Decor);
            var foreground = map.Layer(TerrainLayerKind.Foreground);
            var near = map.Layer(TerrainLayerKind.Near);
            var middle = map.Layer(TerrainLayerKind.Middle);
            // Near columns and middle arches are composed across the opening. Distant terrain retains its region rules.
            near.meshRules = Array.Empty<TerrainMeshRule>();
            middle.meshRules = Array.Empty<TerrainMeshRule>();
            decor.meshRules = decor.meshRules.Where(rule => rule.art.purpose == "moss-top").ToArray();
            foreach (var item in decor.meshRules) { item.spacing = 8f; item.offset.y = .08f; }
            SetStamp("near-west-post", -13.45f, 5.3f, 1.85f, 16.7f);
            SetStamp("near-east-post", 15.9f, 5.2f, 1.9f, 17.1f);
            SetStamp("left-foundation", 1.3f, 3.9f, 2.6f, 15.2f, "near-west-post");
            SetStamp("broken-arch", -8.25f, 5f, 15.5f, 13.7f);
            SetStamp("east-broken-arch", 12.1f, 7.1f, 14.8f, 12.5f);
            SetStamp("entrance-silhouette", -15.9f, -1.8f, 2.2f, 6.2f);
            SetStamp("foreground-beam-test", 14.2f, 5f, 1.7f, 11.1f);
            foreground.localDepth = -4f;

            var air = map.atmosphere.lights.Single(item => item.id == "hybrid-draft-air");
            air.position = new Vector2(.8f, 5.4f);
            air.size = new Vector2(38f, 19f);
            air.opacity = .17f;
            air.tint = new Color(.16f, .31f, .59f);
            var spot = map.atmosphere.lights.Single(item => item.id == "hybrid-crossing-beam");
            spot.label = "柱侧冷蓝光斑";
            spot.shape = TerrainAtmosphereShape.Spot;
            spot.position = new Vector2(4.3f, 3.35f);
            spot.size = new Vector2(12.6f, 9.3f);
            spot.rotation = 0;
            spot.opacity = .47f;
            spot.softness = .7f;
            spot.tint = new Color(.08f, .46f, .88f);

            void SetStamp(string id, float x, float y, float w, float h, string useArtOf = null)
            {
                var stamp = map.stamps.Find(item => item.id == id);
                if (stamp == null || stamp.locked) return;
                stamp.position = new Vector2(x, y);
                stamp.size = new Vector2(w, h);
                if (useArtOf != null) stamp.art = map.stamps.Find(item => item.id == useArtOf)?.art ?? stamp.art;
            }
        }

        private static void ConfigureFixLighting(Scene scene, TerrainWorkshopRoot root, EnvironmentRoot environment)
        {
            EnsureFolder(LookFolder);
            var day = Asset<DayCycleProfileSO>(LookFolder + "/冷蓝昼夜.asset");
            day.daySunColor = day.nightSunColor = day.sunsetSunColor = new Color(.63f, .79f, 1f);
            day.dayAmbientSky = day.nightAmbientSky = new Color(.24f, .36f, .59f);
            day.dayAmbientEquator = day.nightAmbientEquator = new Color(.19f, .29f, .47f);
            day.dayAmbientGround = day.nightAmbientGround = new Color(.12f, .19f, .34f);
            day.daySunIntensity = day.nightSunIntensity = 1.5f;
            day.dayFillIntensity = day.nightFillIntensity = .27f;
            EditorUtility.SetDirty(day);
            AssetDatabase.SaveAssetIfDirty(day);
            var weather = Asset<WeatherProfileSO>(LookFolder + "/岩洞天气.asset");
            weather.sunlightTint = weather.ambientTint = Color.white;
            weather.cloudCoverage = weather.cloudDensity = weather.fogDensity = weather.rain = weather.wetness = 0;
            EditorUtility.SetDirty(weather);
            AssetDatabase.SaveAssetIfDirty(weather);
            environment.dayCycle = day;
            environment.initialWeather = weather;
            environment.manualSun = true;
            environment.sunAzimuthDegrees = 208;
            environment.sunElevationDegrees = 32;
            environment.timeHours = 12;
            environment.sunIntensityMultiplier = 1f;
            environment.ambientMultiplier = .85f;
            environment.sunTemperatureOffset = 0;
            environment.shadowStrength = .75f;

            var sky = environment.GetComponent<EnvironmentSkyBinding>();
            var former = scene.GetRootGameObjects().Single(go => go.name == "SideViewEnvironment");
            former.GetComponent<EnvironmentSkyBinding>().enabled = false;
            former.GetComponent<EnvironmentRoot>().enabled = false;
            SetLamp(sky.localLights[0], "VoxelLit · 台面冷光", new Vector3(-4.5f, 4.2f, -2.3f), new Color(.36f, .62f, 1f), 3.4f, 13);
            SetLamp(sky.localLights[1], "VoxelLit · 洞底反光", new Vector3(4.9f, 3f, -1.5f), new Color(.22f, .64f, 1f), 5.4f, 13);

            var camera = environment.gameplayCamera;
            camera.backgroundColor = new Color(.041f, .091f, .177f);
            var hybrid = camera.GetComponent<SideViewHybridLighting>();
            hybrid.groundMask = true;
            hybrid.groundReveal = Rect.zero;
            hybrid.groundCoreColor = new Color(.018f, .026f, .051f);
            Local<SideViewRenderComparison>(scene).SetAtmosphereStartupRecipe(SideViewRenderComparison.Recipe.OSLight);

            var comparison = GetOrAdd<VoxelSurfaceComparison>(environment.gameObject);
            var session = GetOrAdd<HybridVoxelSurfaceSession>(environment.gameObject);
            var panel = GetOrAdd<VoxelSurfacePanel>(camera.gameObject);
            comparison.lightContextCamera = camera;
            comparison.keyLight = environment.lightingBinding.sun;
            comparison.directionalFill = environment.lightingBinding.fill;
            comparison.mode = VoxelSurfaceComparisonMode.Faceted;
            comparison.shapedProfile = comparison.originalCLiveProfile = Required<VoxelSurfaceProfileSO>(Response);
            comparison.calibratedProfile = Required<VoxelSurfaceProfileSO>("Assets/OSSASTRA/WorldRendering/VoxelSurface/LookDev/Profiles/CalibratedResponse.asset");
            comparison.shapedBaselineProfile = Required<VoxelSurfaceProfileSO>("Assets/OSSASTRA/WorldRendering/VoxelSurface/Profiles/FacetedC0_v11.asset");
            var material = root.map.Layer(TerrainLayerKind.Border).meshRules[0].art.meshPrefab
                .GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var settings = comparison.shapedProfile.settings.Clone();
            settings.litFaceBoost = .16f;
            settings.backFaceDarkening = .12f;
            var reference = FixLook("本场冷蓝参考", settings, environment, material, true);
            comparison.saveLookTarget = FixLook("本场三维候选", settings, environment, material, false);
            session.defaultTarget = FixLook("本场三维默认", settings, environment, material, false);
            comparison.lookPresets = Array.Empty<VoxelSurfaceLookSO>();
            session.comparison = comparison;
            session.environment = environment;
            session.referenceLook = reference;
            session.managedSceneGuid = FixSceneGuid;
            panel.comparison = comparison;
            panel.coordinator = Local<CharacterControlCoordinator>(scene);
            panel.hybrid = session;
            panel.SetExpanded(false);
        }

        private static VoxelSurfaceLookSO FixLook(string label, VoxelSurfaceSettings settings, EnvironmentRoot environment,
            Material material, bool refresh)
        {
            var look = Asset<VoxelSurfaceLookSO>(LookFolder + "/" + label + ".asset");
            if (!refresh && look.responseProfile != null) return look;
            var profile = Asset<VoxelSurfaceProfileSO>(LookFolder + "/" + label + "受光.asset");
            profile.settings = settings.Clone();
            look.label = label;
            look.responseProfile = profile;
            look.hybridLighting = HybridVoxelLightingSettings.Read(environment);
            look.materials = new[] { new VoxelSurfaceLookSO.MaterialOverride { source = material, replacement = material } };
            EditorUtility.SetDirty(profile);
            EditorUtility.SetDirty(look);
            AssetDatabase.SaveAssetIfDirty(profile);
            AssetDatabase.SaveAssetIfDirty(look);
            return look;
        }

        private static T GetOrAdd<T>(GameObject owner) where T : Component =>
            owner.TryGetComponent<T>(out var component) ? component : owner.AddComponent<T>();

        private static void SetLamp(Light light, string label, Vector3 point, Color tint, float intensity, float range)
        {
            light.name = label;
            light.transform.localPosition = point;
            light.color = tint;
            light.intensity = intensity;
            light.range = range;
        }
    }
}
