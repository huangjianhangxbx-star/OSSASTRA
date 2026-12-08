/* 在已打开的独立混合场验证真实 URP 受光、完整材质和隔离候选的实际读写。 */
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Ossastra.Characters;
using Ossastra.Development.VoxelSurface;
using Ossastra.SideView.TerrainWorkshop;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.WorldRendering.VoxelSurface
{
    public static class HybridVoxelSurfaceLiveAcceptance
    {
        private const int Width = 1600, Height = 900;
        private const string Evidence = "E:/WORLDCREATOR/XingHaiHuiLang/研究/OS-HYBRID-01-FIX01/验收";

        public static string CheckLighting()
        {
            var session = FindSession(true);
            var comparison = session.comparison;
            var bridge = session.LightBridge;
            var camera = comparison.lightContextCamera;
            var actors = Active<CharacterControlCoordinator>().Characters.SelectMany(character =>
                character.GetComponentsInChildren<Renderer>(true)).Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
            var lighting = session.Lighting;
            var diagnostics = bridge.Diagnostics;
            var viewport = camera.aspect;
            Directory.CreateDirectory(Evidence);
            string bindings = InspectLiveBindings();
            try
            {
                camera.aspect = 16f / 9f;
                var actorArea = BoundsOnScreen(camera, actors);
                var samples = InViewBodyCells(camera);
                bridge.SetDiagnostics(null);
                var baseline = TerrainHybridFix01Acceptance.Capture(camera, Path.Combine(Evidence,"08-三维受光-参考.png"));
                Require(bridge.KeyValid && bridge.FillIndex >= 0, "当前镜头的真实主灯或补光身份未发布。");
                float keyBefore = bridge.keyLight.intensity;
                float fillBefore = bridge.directionalFill.intensity;
                float ambientBefore = session.environment.Current.AmbientIntensity;
                var dim = lighting.Clone();
                dim.sunIntensity *= .06f;
                session.SetLighting(dim);
                Require(keyBefore > .05f && bridge.keyLight.intensity < keyBefore * .12f &&
                    Mathf.Approximately(bridge.directionalFill.intensity, fillBefore) &&
                    Mathf.Approximately(session.environment.Current.AmbientIntensity, ambientBefore),
                    "单独调主灯时真实主灯未按倍率变化，或误改补光和环境底光。");
                var lowLight = TerrainHybridFix01Acceptance.Capture(camera, Path.Combine(Evidence,"08-三维受光-主灯调暗.png"));

                Color32[] withoutActors;
                try
                {
                    foreach (var renderer in actors) renderer.enabled = false;
                    withoutActors = TerrainHybridFix01Acceptance.Capture(camera);
                }
                finally { foreach (var renderer in actors) if (renderer != null) renderer.enabled = true; }

                int worldCount = 0, actorsCount = 0, blackCount = 0;
                long worldDifference = 0, actorDifference = 0;
                for (int y = 3; y < Height - 3; ++y)
                for (int x = 3; x < Width - 3; ++x)
                {
                    int p = x + y * Width;
                    if (actorArea.Contains(new Vector2Int(x, y)))
                    {
                        if (Distance(lowLight[p], withoutActors[p]) < 54 ||
                            Distance(lowLight[p - 2], withoutActors[p - 2]) < 54 ||
                            Distance(lowLight[p + 2], withoutActors[p + 2]) < 54 ||
                            Distance(lowLight[p - 2 * Width], withoutActors[p - 2 * Width]) < 54 ||
                            Distance(lowLight[p + 2 * Width], withoutActors[p + 2 * Width]) < 54) continue;
                        ++actorsCount;
                        actorDifference += Distance(baseline[p], lowLight[p]);
                    }
                    else if (x % 4 == 0 && y % 4 == 0)
                    {
                        ++worldCount;
                        worldDifference += Distance(baseline[p], lowLight[p]);
                    }
                }
                foreach (int sample in samples)
                    if (MaxChannel(baseline[sample]) <= 37 && MaxChannel(lowLight[sample]) <= 37 &&
                        Distance(baseline[sample], lowLight[sample]) <= 9) ++blackCount;
                float worldMean = worldDifference / (float)Mathf.Max(1, worldCount * 3);
                float roleMean = actorDifference / (float)Mathf.Max(1, actorsCount * 3);
                string report = $"三维主灯 {keyBefore:F3}→{bridge.keyLight.intensity:F3}，补光 {fillBefore:F3} 和底光 {ambientBefore:F3} 保持。\n" +
                    $"环境 RGB 均差 {worldMean:F3}/255，角色轮廓内 {actorsCount} 像素均差 {roleMean:F3}/255，" +
                    $"固定黑芯采样 {blackCount}/{samples.Count}。\n" + bindings;
                File.WriteAllText(Path.Combine(Evidence,"08-三维受光量测.txt"), report);
                Require(worldMean > .10f && actorsCount >= 400 && roleMean < 2.5f && blackCount >= 4, report);
                return report;
            }
            finally
            {
                bridge.SetDiagnostics(diagnostics);
                session.SetLighting(lighting);
                camera.aspect = viewport;
            }
        }

        public static string InspectLiveBindings()
        {
            var session = FindSession(true);
            session.RefreshRegisteredMeshes();
            var comparison = session.comparison;
            var instances = TerrainMeshInstance.ActiveInstances.Where(instance => instance != null &&
                instance.gameObject.scene == session.gameObject.scene && instance.Kind != TerrainLayerKind.Atmosphere).ToArray();
            var current = new HashSet<Renderer>(instances.SelectMany(instance => instance.Renderers).Where(IsEligible));
            Require(current.Count == comparison.BindingCount && current.Count > 0 &&
                comparison.bindings.All(binding => binding.lightingOnly && current.Contains(binding.renderer)),
                "运行重建后仍登记了无效模型，或出现漏登记和非三维部件。");
            var body = instances.Where(item => item.Kind == TerrainLayerKind.Body).SelectMany(item => item.Renderers).Where(IsEligible).ToArray();
            var edge = instances.Where(item => item.Kind == TerrainLayerKind.Border).SelectMany(item => item.Renderers).Where(IsEligible).ToArray();
            Require(body.Length > 0 && edge.Length > 0, "找不到合法的黑芯和石沿渲染对象。");
            foreach (var binding in comparison.bindings)
            {
                var currentSlots = binding.renderer.sharedMaterials;
                Require(currentSlots.Length == binding.original.Length,
                    "比较会话改变了模型的材质槽总数。");
                for (int index = 0; index < currentSlots.Length; ++index)
                {
                    var source = binding.original[index];
                    var active = currentSlots[index];
                    if (source == null) { Require(active == null, "比较会话填入原本空白的材质槽。"); continue; }
                    Require(active != null && active.shader == source.shader &&
                        active.GetTexture("_BaseMap") == source.GetTexture("_BaseMap") &&
                        active.FindPass("SideViewHybridSurface") == source.FindPass("SideViewHybridSurface"),
                        "候选覆盖了模型原纹理或黑芯可见表面的 Pass。");
                }
            }
            return $"在用三维 Renderer {current.Count} 个，主体 {body.Length}、石沿 {edge.Length}，全部槽位保留实际 VoxelLit、原纹理及可见面 Pass。";
        }

        public static string ReadInputState()
        {
            FindSession(true);
            var window = Active<VoxelSurfacePanel>();
            var tool = Active<TerrainModificationTool>();
            var player = window.coordinator.Current;
            var pointer = Pointer.current == null ? Vector2.zero : Pointer.current.position.ReadValue();
            bool inside = window.PanelRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
            return $"视口 {Screen.width}×{Screen.height} · 面板 {window.PanelRect} · 指针 {pointer} · 面板内 {inside} · " +
                $"展开 {window.Expanded} · 输入捕获 {window.IsCapturingInput} · 主控 {player?.ActorId} · 允许角色输入 {player?.HasPlayerInput} · " +
                $"动作 {player?.LastFact} · 工具 {tool.ToolSelected} · 目标 {tool.Target} · 成功 {tool.SuccessfulUses} · 地图版本 {tool.terrain.State.Revision}";
        }

        public static string CheckSaveRestore(bool queueReferenceDefault = false)
        {
            var session = FindSession(true);
            var comparison = session.comparison;
            var candidate = comparison.saveLookTarget;
            var profile = candidate.responseProfile;
            Require(!EditorUtility.IsDirty(candidate) && !EditorUtility.IsDirty(profile), "候选或响应已有未保存内容。");
            var backupLook = Object.Instantiate(candidate);
            var backupSettings = Object.Instantiate(profile);
            backupLook.name = candidate.name;
            backupSettings.name = profile.name;
            string scenePath = session.gameObject.scene.path;
            var protectedFiles = new[]
            {
                scenePath,
                AssetDatabase.GetAssetPath(session.referenceLook),
                AssetDatabase.GetAssetPath(session.referenceLook.responseProfile),
                AssetDatabase.GetAssetPath(session.referenceLook.hybridLighting.dayCycle),
                AssetDatabase.GetAssetPath(comparison.originalCLiveProfile),
                AssetDatabase.GetAssetPath(comparison.calibratedProfile)
            }.Where(path => !string.IsNullOrEmpty(path)).Distinct().ToDictionary(path => path, Hash);

            string lookPath = AssetDatabase.GetAssetPath(candidate);
            string profilePath = AssetDatabase.GetAssetPath(profile);
            string originalCandidate = Hash(lookPath) + Hash(profilePath);
            bool keepReference = false;
            try
            {
                Require(session.RestoreReference(), "Play 中无法恢复冷蓝参考。");
                var response = comparison.SessionSettings;
                var lights = session.Lighting;
                VerifyModes(comparison);

                float candidateLit = Mathf.Clamp(response.litFaceBoost + .09f, 0f, .5f);
                var candidateLights = lights.Clone();
                candidateLights.sunIntensity *= .65f;
                candidateLights.fillIntensity *= 1.35f;
                candidateLights.ambientIntensity *= .82f;
                comparison.SetSessionAdjustments(candidateLit, response.backFaceDarkening);
                comparison.RefreshParameters();
                session.SetLighting(candidateLights);
                Require(session.HasUnsavedChanges, "表面与环境参数修改后没有显示未保存。");

                // 即使调用既有保存命令，误指到参考资产也不得写入。
                try
                {
                    comparison.saveLookTarget = session.referenceLook;
                    comparison.RequestSaveCandidate();
                    Require(comparison.LastSavedLook != session.referenceLook && Hash(AssetDatabase.GetAssetPath(session.referenceLook)) ==
                        protectedFiles[AssetDatabase.GetAssetPath(session.referenceLook)], "错误保存目标覆盖了参考资产。");
                }
                finally { comparison.saveLookTarget = candidate; }

                comparison.RequestSaveCandidate();
                Require(comparison.LastSavedLook == candidate && !session.HasUnsavedChanges &&
                    Hash(lookPath) + Hash(profilePath) != originalCandidate, "候选没有实际落盘。");
                AssetDatabase.ImportAsset(profilePath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(lookPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var reread = AssetDatabase.LoadAssetAtPath<VoxelSurfaceLookSO>(lookPath);
                Require(reread == candidate && Mathf.Approximately(reread.responseProfile.settings.litFaceBoost, candidateLit) &&
                    SameLights(reread.hybridLighting, candidateLights), "独立候选重新导入后没有读到完整参数。");
                Require(session.RestoreReference() && SameLights(session.Lighting, lights) &&
                    Mathf.Approximately(comparison.SessionSettings.litFaceBoost, response.litFaceBoost),
                    "恢复参考只恢复了部分材料或环境设置。");
                Require(session.ApplyPreset(reread) && SameLights(session.Lighting, candidateLights) &&
                    Mathf.Approximately(comparison.SessionSettings.litFaceBoost, candidateLit),
                    "重新读取已存候选后，实际表面或环境没有生效。");

                if (queueReferenceDefault)
                {
                    Require(session.RestoreReference(), "设默认前无法复原本场参考。");
                    comparison.RequestSaveCandidate();
                    Require(!session.HasUnsavedChanges && comparison.LastSavedLook == candidate &&
                        SameLights(candidate.hybridLighting, lights), "冷蓝参考没有写入独立候选。");
                    comparison.RequestSetBindingDefault();
                    Require(comparison.SaveStatus.Contains("已登记完整默认请求"), "冷蓝默认没有走实际退出 Play 保存队列。");
                    keepReference = true;
                }
                foreach (var item in protectedFiles) Require(Hash(item.Key) == item.Value, "原参考或原场景文件发生变化：" + item.Key);
                var report = "原版、校准、轻分面均套用真实轮廓槽，晚绑定仍保留原贴图；试调、保存、重新导入、恢复冷蓝参考、读回候选通过。\n" +
                    $"候选 {lookPath}\n响应 {profilePath}\n" +
                    (keepReference ? "已将参考候选排队设为本场默认，退出 Play 后在 Edit 验证。" : "独立候选和响应已归还原值。");
                Directory.CreateDirectory(Evidence);
                File.WriteAllText(Path.Combine(Evidence,"11-候选保存与恢复.txt"), report);
                return report;
            }
            finally
            {
                try
                {
                    if (!keepReference)
                    {
                        EditorUtility.CopySerialized(backupSettings, profile);
                        EditorUtility.CopySerialized(backupLook, candidate);
                        EditorUtility.SetDirty(profile);
                        EditorUtility.SetDirty(candidate);
                        AssetDatabase.SaveAssetIfDirty(profile);
                        AssetDatabase.SaveAssetIfDirty(candidate);
                    }
                    session.RestoreReference();
                }
                finally
                {
                    Object.DestroyImmediate(backupLook);
                    Object.DestroyImmediate(backupSettings);
                }
            }
        }

        public static string CheckReferenceDefault()
        {
            var session = FindSession(false);
            Require(!Application.isPlaying, "等默认队列在 Edit 完成，再检查作者配置。");
            var stored = session.defaultTarget;
            Require(stored.hybridIsDefault && stored != session.comparison.saveLookTarget &&
                SameLights(stored.hybridLighting, session.referenceLook.hybridLighting) &&
                JsonUtility.ToJson(stored.responseProfile.settings) == JsonUtility.ToJson(session.referenceLook.responseProfile.settings),
                "在 Edit 未读取到本场独立默认值。");
            string result = "默认已在 Edit 读回 · " + AssetDatabase.GetAssetPath(stored);
            File.AppendAllText(Path.Combine(Evidence, "11-候选保存与恢复.txt"), "\n" + result);
            return result;
        }

        private static void VerifyModes(VoxelSurfaceComparison comparison)
        {
            var binding = comparison.bindings.First(item => item.original.Any(material => material != null && material.HasProperty("_VoxelMainShape")));
            int slot = Array.FindIndex(binding.original, material => material != null && material.HasProperty("_VoxelMainShape"));
            comparison.ApplyMode(VoxelSurfaceComparisonMode.Original);
            Require(binding.renderer.sharedMaterials[slot] == binding.original[slot], "A 未归还该模型的真实原位材质。");
            comparison.ApplyMode(VoxelSurfaceComparisonMode.Calibrated);
            Require(binding.renderer.sharedMaterials[slot] != binding.original[slot] &&
                Mathf.Approximately(binding.renderer.sharedMaterials[slot].GetFloat("_VoxelMainShape"), comparison.calibratedProfile.settings.mainShape),
                "B 没有应用校准受光档。");
            comparison.ApplyMode(VoxelSurfaceComparisonMode.Faceted);
            Require(Mathf.Approximately(binding.renderer.sharedMaterials[slot].GetFloat("_VoxelMainShape"), comparison.SessionSettings.mainShape),
                "C 没有应用当前轻分面会话。");
        }

        private static HybridVoxelSurfaceSession FindSession(bool needsPlay)
        {
            var session = Active<HybridVoxelSurfaceSession>();
            Require(!needsPlay || Application.isPlaying && session.Lighting != null, "请在已有混合岩洞完成 Play 初始化后验收。");
            HybridVoxelSurfaceAcceptance.CheckAuthoredScope(session);
            return session;
        }

        private static T Active<T>() where T : Component => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(false)).Single();

        private static RectInt BoundsOnScreen(Camera camera, Renderer[] actors)
        {
            var bounds = actors.Select(renderer => renderer.bounds).Where(box => box.size.x < 20 && box.size.y < 20).ToArray();
            Require(bounds.Length != 0, "没有可对照的真实角色轮廓。");
            var points = bounds.SelectMany(box => new[] { camera.WorldToViewportPoint(box.min), camera.WorldToViewportPoint(box.max) }).ToArray();
            int minX = Mathf.FloorToInt(points.Min(point => point.x) * Width) - 4;
            int maxX = Mathf.CeilToInt(points.Max(point => point.x) * Width) + 4;
            int minY = Mathf.FloorToInt(points.Min(point => point.y) * Height) - 4;
            int maxY = Mathf.CeilToInt(points.Max(point => point.y) * Height) + 4;
            return new RectInt(minX, minY, maxX - minX, maxY - minY);
        }

        private static IReadOnlyCollection<int> InViewBodyCells(Camera camera)
        {
            var ids = new HashSet<int>();
            foreach (var node in TerrainMeshInstance.ActiveInstances)
            {
                if (node == null || node.gameObject.scene != camera.gameObject.scene || node.Kind != TerrainLayerKind.Body) continue;
                foreach (var renderer in node.Renderers)
                {
                    if (!IsEligible(renderer)) continue;
                    var bounds = renderer.bounds;
                    var uv = camera.WorldToViewportPoint(new Vector3(bounds.center.x, bounds.center.y, bounds.min.z));
                    if (uv.z <= 0 || uv.x <= .05f || uv.x >= .95f || uv.y <= .05f || uv.y >= .95f) continue;
                    ids.Add(Mathf.FloorToInt(uv.x * Width) + Mathf.FloorToInt(uv.y * Height) * Width);
                }
            }
            return ids;
        }

        private static bool IsEligible(MeshRenderer renderer)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) return false;
            var slots = renderer.sharedMaterials.Where(slot => slot != null).ToArray();
            return slots.Length > 0 && slots.All(slot => slot.shader != null && slot.shader.name == "Ossastra/WorldRendering/VoxelLit");
        }

        private static bool SameLights(HybridVoxelLightingSettings first, HybridVoxelLightingSettings second) =>
            first != null && second != null && first.dayCycle == second.dayCycle && JsonUtility.ToJson(first) == JsonUtility.ToJson(second);

        private static int MaxChannel(Color32 value) => Mathf.Max(value.r, Mathf.Max(value.g, value.b));

        private static int Distance(Color32 a, Color32 b) => Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);

        private static string Hash(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return Convert.ToBase64String(sha.ComputeHash(stream));
        }

        private static void Require(bool valid, string reason)
        {
            if (!valid) throw new InvalidOperationException(reason);
        }
    }
}
#endif
