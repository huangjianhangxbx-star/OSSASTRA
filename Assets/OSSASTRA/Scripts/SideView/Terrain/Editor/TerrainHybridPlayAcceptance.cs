/* 通过实际 Universal Renderer 验证同一相机的贴图角色、体素照明、共同效果及运行改格。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.Characters;
using Ossastra.EnvironmentSimulation.Rendering;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Unity.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    [InitializeOnLoad]
    public static class TerrainHybridPlayAcceptance
    {
        private const string Job = "OSSASTRA.OS-HYBRID-01.Acceptance";
        private static RuntimeTerrainStudy terrain;
        private static SideViewCharacter actor;
        private static SideViewRenderComparison comparison;
        private static Camera camera;
        private static Keyboard keyboard;
        private static InputSettings originalSettings, temporarySettings;
        private static bool previousBackground;
        private static bool backgroundOverride;
        private static RenderTexture backgroundTarget;
        private static double deadline;
        private static int stage;
        private static float initialX, launchY;
        private static string report, lastPreparation;
        private static string recording;
        private static double recordingStart, nextFrame;
        private static int recordedFrames, performanceSamples;
        private static float rightmost, leftmost;
        private static long drawTotal, batchTotal;
        private static ProfilerRecorder draws, batches;
        private static bool recordedSwitch;
        private static string Evidence => SessionState.GetString(Job + ".folder", "");

        static TerrainHybridPlayAcceptance()
        {
            if (!SessionState.GetBool(Job, false)) return;
            EditorApplication.playModeStateChanged += State;
            if (EditorApplication.isPlaying) Begin();
        }

        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请先保存并退出当前试玩。");
            EditorSceneManager.OpenScene(TerrainHybridCaveSample.ScenePath);
            string folder = Environment.GetEnvironmentVariable("OSSASTRA_HYBRID_EVIDENCE") ??
                Path.Combine(Path.GetTempPath(), "Ossastra-Hybrid01");
            Directory.CreateDirectory(folder);
            SessionState.SetString(Job + ".folder", folder);
            SessionState.SetString(Job + ".result", "验收未完成。");
            SessionState.SetBool(Job, true);
            EditorApplication.playModeStateChanged -= State;
            EditorApplication.playModeStateChanged += State;
            EditorApplication.EnterPlaymode();
        }

        private static void State(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode) Begin();
            if (change == PlayModeStateChange.ExitingPlayMode) RestoreInput();
            if (change != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(Job, false)) return;
            SessionState.EraseBool(Job);
            EditorApplication.playModeStateChanged -= State;
            string result = SessionState.GetString(Job + ".result", "验收未完成。");
            File.WriteAllText(Path.Combine(Evidence, "横版混合验收.txt"), result);
            Debug.Log(result);
            if (Application.isBatchMode) EditorApplication.Exit(result.StartsWith("通过") ? 0 : 1);
        }

        private static void Begin()
        {
            stage = 0;
            recordedFrames = performanceSamples = 0;
            drawTotal = batchTotal = 0;
            recordedSwitch = false;
            deadline = EditorApplication.timeSinceStartup + 40;
            previousBackground = Application.runInBackground;
            Application.runInBackground = true;
            backgroundOverride = true;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            try
            {
                EditorApplication.QueuePlayerLoopUpdate();
                Require(EditorApplication.timeSinceStartup < deadline, "验收逾时，步骤 " + stage + " · " + lastPreparation);
                if (stage == 0)
                {
                    terrain = Object.FindObjectOfType<RuntimeTerrainStudy>();
                    camera = Camera.main;
                    comparison = Object.FindObjectOfType<SideViewRenderComparison>();
                    actor = Object.FindObjectOfType<CharacterControlCoordinator>()?.Current;
                    if (camera != null && backgroundTarget == null && Application.isBatchMode)
                    {
                        backgroundTarget = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                        camera.targetTexture = backgroundTarget;
                    }
                    lastPreparation = $"地形 {terrain?.Status} · 主控 {actor?.name} · 镜头 {camera?.name} · {comparison?.Active} · {comparison?.Status} · {Time.timeSinceLevelLoad:F2}s";
                    if (terrain?.State == null || actor == null || camera == null || Time.timeSinceLevelLoad < .7f) return;
                    Require(comparison?.Active == SideViewRenderComparison.Recipe.OSLight, lastPreparation);
                    VerifyScene();
                    PrepareInput();
                    initialX = actor.transform.position.x;
                    Send(Key.D);
                    stage = 1;
                }
                else if (stage == 1 && actor.transform.position.x > initialX + 2)
                {
                    launchY = actor.transform.position.y;
                    Send(Key.D, Key.Space);
                    stage = 2;
                }
                else if (stage == 2 && actor.transform.position.y > launchY + .55f)
                {
                    Capture("06-实际前进与起跳");
                    report += $"\n键盘 D 向右移动，Space 抬高角色至 {actor.transform.position.y:F2}。";
                    StartRecording();
                }
                else if (stage == 3) RecordRoute();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish("失败 · " + error.Message + "\n" + report);
            }
        }

        private static void VerifyScene()
        {
            var root = terrain.workshop;
            var hybrid = camera.GetComponent<SideViewHybridLighting>();
            Require(hybrid != null && hybrid.keyLight != null && !camera.orthographic, "未启用真实透视镜头与体素灯。");
            Require(Object.FindObjectOfType<EnvironmentSkyBinding>()?.SurfaceReady == true, "旧有环境表面参数未实际上传。");
            var scene = terrain.gameObject.scene;
            var generated = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<TerrainMeshInstance>(false)).ToArray();
            Require(generated.Select(instance => instance.LayerId).Distinct().Count() >= 6, "原生网格层缺失。");
            var catalog = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<SideViewComparisonCardCatalog>()).Single();
            Require(!catalog.Entries.Any(), "混合场景仍登记了二维环境卡片。");
            Require(terrain.State.Check(TerrainHybridCaveSample.ProtectedCell, TerrainModifyOperation.Dig) == TerrainModifyReason.Protected,
                "保护格未拒绝挖掘。");
            var point = TerrainHybridCaveSample.DigCell;
            Require(ContainsCollision(root.transform, point) && terrain.Occupied(point), "起始地块或碰撞未载入。");
            var before = Capture("01-双管线与共同氛围");
            Require(hybrid.KeyValid && hybrid.FillIndex >= 0, "当前 URP 灯表未找到原主灯或补光。");
            Require(hybrid.LastSurfaceRendererCount > hybrid.LastSurfaceExemptCount && hybrid.LastSurfaceExemptCount > 0,
                $"共同合成登记异常：共 {hybrid.LastSurfaceRendererCount}，豁免 {hybrid.LastSurfaceExemptCount}。");
            bool surfaceEffects = hybrid.surfaceEffects;
            bool atmosphereLights = hybrid.atmosphereLights;
            hybrid.surfaceEffects = false;
            hybrid.atmosphereLights = false;
            var noCommon = Capture("02-二维与三维独立光照");
            Light[] nativeLights = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Light>())
                .Where(light => light.enabled).ToArray();
            foreach (var light in nativeLights) light.enabled = false;
            var noNative = Capture("03-关闭三维灯");
            var actorRenderers = Object.FindObjectOfType<CharacterControlCoordinator>().Characters
                .SelectMany(character => character.GetComponentsInChildren<Renderer>(true)).Where(renderer => renderer.enabled).ToArray();
            foreach (var renderer in actorRenderers) renderer.enabled = false;
            var behindActors = Capture(null);
            foreach (var renderer in actorRenderers) renderer.enabled = true;
            foreach (var light in nativeLights) light.enabled = true;
            hybrid.SetDiagnostics(new SideViewHybridDiagnostics { roleLights = false, roleEdges = false });
            var noRoleLights = Capture("07-关闭二维角色灯与边光");
            hybrid.SetDiagnostics(new SideViewHybridDiagnostics { shadows = false });
            var noShadows = Capture(null);
            hybrid.SetDiagnostics(null);

            Require(nativeLights.Length >= 2, "当前画面的三维方向光或局部灯缺失。");
            float sceneDifference = Difference(noCommon, noNative, new RectInt(0, 0, 1600, 900), 6);
            var bounds = actorRenderers.Select(renderer => renderer.bounds)
                .Where(box => box.size.x < 20 && box.size.y < 20).ToArray();
            Require(bounds.Length > 0, "找不到角色可见渲染范围。");
            var viewport = bounds.SelectMany(box => new[] { camera.WorldToViewportPoint(box.min), camera.WorldToViewportPoint(box.max) }).ToArray();
            int left = Mathf.FloorToInt(viewport.Min(point => point.x) * 1600) - 3;
            int bottom = Mathf.FloorToInt(viewport.Min(point => point.y) * 900) - 3;
            int right = Mathf.CeilToInt(viewport.Max(point => point.x) * 1600) + 3;
            int top = Mathf.CeilToInt(viewport.Max(point => point.y) * 900) + 3;
            var actorArea = new RectInt(left, bottom, right - left, top - bottom);
            float actorDifference = ActorDifference(noCommon, noNative, behindActors, actorArea, out int actorPixels);
            float roleDifference = ActorDifference(noCommon, noRoleLights, behindActors, actorArea, out _);
            int rolePixels = ChangedPixels(noCommon, noRoleLights, actorArea, 6);
            float independentWorld = Difference(noCommon, noRoleLights, new RectInt(0, 0, 1600, 240), 4);
            float shadowDifference = Difference(noCommon, noShadows, new RectInt(0, 0, 1600, 900), 6);
            float atmosphereDifference = Difference(before, noCommon, new RectInt(0, 0, 1600, 900), 6);
            report = $"体素实例 {generated.Length}，{generated.Select(instance => instance.LayerId).Distinct().Count()} 个网格层，二维环境卡片 0。" +
                $" 关闭三维直射后的全图 RGB 平均差 {sceneDifference:F2}/255，角色轮廓内部 {actorPixels} 像素差 {actorDifference:F2}/255。" +
                $" 二维角色灯开关使角色区域 {rolePixels} 像素变化超过 2/255，轮廓内部均差 {roleDifference:F2}/255，远离角色的地形均差 {independentWorld:F2}/255。" +
                $" 关闭三维阴影的全图 RGB 差 {shadowDifference:F2}/255。" +
                $" 共同效果的全图 RGB 平均差 {atmosphereDifference:F2}/255。{SystemInfo.graphicsDeviceName}，1600×900。";
            Require(sceneDifference > .7f, "关闭三维灯未形成可量化的环境变化。");
            Require(actorPixels > 400 && actorDifference < 2.5f, "切换三维直射后，角色轮廓内部同时变化。");
            Require(rolePixels > 25 && independentWorld < .2f && comparison.LightMapOwner?.LastLightMapFrame == Time.frameCount,
                "二维角色灯开关没有产生独立的角色像素变化。");
            Require(shadowDifference > .005f, "三维真实阴影开关未改变像素。");
            Require(atmosphereDifference > .1f, "共同效果未形成可量化的画面变化。");
            hybrid.surfaceEffects = surfaceEffects;
            hybrid.atmosphereLights = atmosphereLights;

            int revision = terrain.State.Revision;
            var manualReveal = hybrid.groundReveal;
            hybrid.groundReveal = Rect.zero;
            Submit(TerrainModifyOperation.Dig, point);
            Physics.SyncTransforms();
            Require(!terrain.Occupied(point) && !ContainsCollision(root.transform, point) &&
                terrain.CurrentOutput.GetComponentsInChildren<TerrainMeshInstance>().Length > 0,
                "挖掘后占格、3D 模型或碰撞未同步。");
            Capture("04-挖开后三维碰撞更新");
            Require(hybrid.LastExcavatedCellCount == 1 && hybrid.LastRevealRevision == terrain.State.Revision,
                "画面未读取当前挖掘版本的显露范围。");
            string savePath = Path.Combine(Path.GetTempPath(), "Ossastra-Hybrid01-" + Guid.NewGuid().ToString("N") + ".json");
            var saved = terrain.State.Save(savePath);
            Require(saved.Success, "独立验收存档写入失败：" + saved.Detail);
            Submit(TerrainModifyOperation.Place, point);
            Physics.SyncTransforms();
            Require(terrain.Occupied(point) && ContainsCollision(root.transform, point) &&
                terrain.State.Revision == revision + 2 && !terrain.State.Snapshot.IsOriginal(point), "复位格未保留新放置来源。");
            Capture("05-重新放置三维地块");
            Require(hybrid.LastExcavatedCellCount == 0, "已重新放置的地块仍计入地下显露。");
            Require(terrain.State.Load(savePath).Success && !terrain.Occupied(point), "从独立验收存档恢复失败。");
            Require(terrain.State.Reset().Success && terrain.Occupied(point), "从作者档恢复失败。");
            hybrid.groundReveal = manualReveal;
            report += "\n保护拒绝、挖开、放回、实时显露、存档恢复、作者态还原通过，使用同一套运行碰撞。";
        }

        private static void StartRecording()
        {
            recording = Path.Combine(Path.GetTempPath(), "Ossastra-Hybrid01-Route-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(recording);
            File.WriteAllText(Path.Combine(Evidence, "录像帧目录.txt"), recording);
            recordingStart = nextFrame = EditorApplication.timeSinceStartup;
            deadline = recordingStart + 42;
            leftmost = rightmost = actor.transform.position.x;
            draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 1);
            batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count", 1);
            stage = 3;
        }

        private static void RecordRoute()
        {
            double now = EditorApplication.timeSinceStartup;
            double seconds = now - recordingStart;
            if (now < nextFrame) return;
            bool returning = seconds >= 15;
            if (returning && !recordedSwitch)
            {
                var session = Object.FindObjectOfType<CharacterControlCoordinator>();
                recordedSwitch = session.SwitchNext();
                if (recordedSwitch) actor = session.Current;
            }
            float x = actor.transform.position.x;
            rightmost = Mathf.Max(x, rightmost);
            leftmost = Mathf.Min(x, leftmost);
            var key = returning ? Key.A : Key.D;
            bool jump = seconds % 1.7 < .2;
            if (returning && x < -8 || !returning && x > 47) Send();
            else if (jump) Send(key, Key.Space);
            else Send(key);

            if (draws.Valid && batches.Valid && draws.LastValue > 0)
            {
                drawTotal += draws.LastValue;
                batchTotal += batches.LastValue;
                performanceSamples++;
            }
            string path = Path.Combine(recording, $"frame-{recordedFrames++:0000}.png");
            Capture(null, 640, 360, path);
            nextFrame += 1d / 12;
            if (seconds < 30 || recordedFrames < 270) return;
            string counters = performanceSamples == 0 ? "批处理计数器未提供绘制调用或批次数。" :
                $"1600×900 实测 {performanceSamples} 次 CPU 渲染计数，平均 {drawTotal / performanceSamples} Draw Calls／{batchTotal / performanceSamples} Batches。";
            report += $"\n录像 {recordedFrames} 帧，{seconds:F2} 秒原生运行，游玩 X={leftmost:F2} 至 {rightmost:F2}，双角色切换 {recordedSwitch}。{counters}";
            Require(rightmost - leftmost >= 10 && recordedSwitch, "录像未覆盖足够的横向路线或双角色切换。");
            Finish("通过 · " + report);
        }

        private static void Submit(TerrainModifyOperation operation, TerrainPoint point)
        {
            var state = terrain.State;
            var receipt = state.Submit(new TerrainModificationRequest
            {
                actionId = "hybrid-check-" + operation, mapId = state.MapId, toolId = state.ToolId, effect = 0,
                revision = state.Revision, operation = operation, points = new[] { point }
            });
            Require(receipt.Success, $"正式地块服务拒绝 {operation}：{receipt.Reason} · {terrain.Status}");
        }

        private static bool ContainsCollision(Transform root, TerrainPoint point)
        {
            var position = root.TransformPoint(point.x + .5f, point.y + .5f, 0);
            return Physics.OverlapSphere(position, .15f, -1, QueryTriggerInteraction.Ignore)
                .OfType<BoxCollider>().Any(box => box.transform.IsChildOf(root));
        }

        private static Color32[] Capture(string title, int width = 1600, int height = 900, string file = null)
        {
            Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "此验收需要真实图形后端。");
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                if (width != 1600 && backgroundTarget != null)
                    Graphics.Blit(backgroundTarget, target);
                else
                {
                    var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                    Require(RenderPipeline.SupportsRenderRequest(camera, request), "当前相机不支持真实画面采集。");
                    RenderPipeline.SubmitRenderRequest(camera, request);
                }
                RenderTexture.active = target;
                image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                if (title != null) file = Path.Combine(Evidence, title + ".png");
                if (file != null) File.WriteAllBytes(file, image.EncodeToPNG());
                return width == 1600 ? image.GetPixels32() : Array.Empty<Color32>();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        private static float Difference(Color32[] a, Color32[] b, RectInt rect, int step)
        {
            long total = 0;
            int samples = 0;
            for (int y = Mathf.Max(0, rect.yMin); y < Mathf.Min(900, rect.yMax); y += step)
            for (int x = Mathf.Max(0, rect.xMin); x < Mathf.Min(1600, rect.xMax); x += step)
            {
                var p = a[x + y * 1600];
                var q = b[x + y * 1600];
                total += Math.Abs(p.r - q.r) + Math.Abs(p.g - q.g) + Math.Abs(p.b - q.b);
                samples += 3;
            }
            return (float)total / Mathf.Max(samples, 1);
        }

        private static float ActorDifference(Color32[] a, Color32[] b, Color32[] noActors, RectInt rect, out int pixels)
        {
            int sum = 0;
            pixels = 0;
            bool VisibleAt(int index) => Distance(b[index], noActors[index]) >= 54;
            for (int y = Mathf.Max(2, rect.yMin); y < Mathf.Min(898, rect.yMax); y++)
            for (int x = Mathf.Max(2, rect.xMin); x < Mathf.Min(1598, rect.xMax); x++)
            {
                int index = x + y * 1600;
                if (!VisibleAt(index) || !VisibleAt(index - 2) || !VisibleAt(index + 2) ||
                    !VisibleAt(index - 3200) || !VisibleAt(index + 3200)) continue;
                pixels++;
                sum += Distance(a[index], b[index]);
            }
            return (float)sum / Mathf.Max(1, 3 * pixels);
        }

        private static int Distance(Color32 left, Color32 right) =>
            Math.Abs(left.r - right.r) + Math.Abs(left.g - right.g) + Math.Abs(left.b - right.b);

        private static int ChangedPixels(Color32[] a, Color32[] b, RectInt rect, int threshold)
        {
            int changed = 0;
            for (int y = Mathf.Max(0, rect.yMin); y < Mathf.Min(900, rect.yMax); y++)
            for (int x = Mathf.Max(0, rect.xMin); x < Mathf.Min(1600, rect.xMax); x++)
            {
                int index = x + y * 1600;
                if (Distance(a[index], b[index]) > threshold) changed++;
            }
            return changed;
        }

        private static void PrepareInput()
        {
            originalSettings = InputSystem.settings;
            temporarySettings = Object.Instantiate(originalSettings);
            temporarySettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            temporarySettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = temporarySettings;
            keyboard = InputSystem.AddDevice<Keyboard>();
            foreach (var go in terrain.gameObject.scene.GetRootGameObjects())
            {
                go.BroadcastMessage("OnApplicationFocus", true, SendMessageOptions.DontRequireReceiver);
                go.BroadcastMessage("OnApplicationPause", false, SendMessageOptions.DontRequireReceiver);
            }
        }

        private static void Send(params Key[] keys)
        {
            if (keyboard != null) InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        }

        private static void RestoreInput()
        {
            if (draws.Valid) draws.Dispose();
            if (batches.Valid) batches.Dispose();
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            if (backgroundOverride)
            {
                Application.runInBackground = previousBackground;
                backgroundOverride = false;
            }
            if (backgroundTarget != null)
            {
                if (camera != null && camera.targetTexture == backgroundTarget) camera.targetTexture = null;
                Object.DestroyImmediate(backgroundTarget);
                backgroundTarget = null;
            }
            if (temporarySettings == null) return;
            InputSystem.settings = originalSettings;
            Object.DestroyImmediate(temporarySettings);
            temporarySettings = null;
        }

        private static void Finish(string result)
        {
            EditorApplication.update -= Tick;
            SessionState.SetString(Job + ".result", result);
            EditorApplication.ExitPlaymode();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
