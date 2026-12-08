/* 在原二维、三维场景中读回各自的渲染与角色接线。验收只保存外部图像和报告。 */
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Ossastra.Characters;
using Ossastra.EnvironmentSimulation;
using Ossastra.EnvironmentSimulation.Rendering;
using Ossastra.SceneVisibility.Rooms.Rendering;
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
    [InitializeOnLoad]
    public static class TerrainHybridRegression
    {
        private const string Job = "OSSASTRA.OS-HYBRID-01.OldScenes";
        private const string SideViewPath = "Assets/OSSASTRA/SideView/SC_SideViewAdventure.unity";
        private const string VoxelPath = "Assets/OSSASTRA/GroundWorkshop/Samples/KT-VIS-04/SC_RoomVisibilityLab.unity";
        private const int Width = 1600, Height = 900;
        private static Camera camera;
        private static RenderTexture target, priorTarget;
        private static bool wasRunningInBackground;
        private static double deadline;
        private static string pending = "";
        private static SideViewRenderComparison.Recipe? requestedRecipe;
        private static int voxelWarmup;

        static TerrainHybridRegression()
        {
            if (SessionState.GetInt(Job + ".scene", 0) == 0) return;
            Subscribe();
            if (EditorApplication.isPlaying) EnteredPlay();
        }

        public static void Run()
            => RunFrom(1);

        public static void RunVoxel()
            => RunFrom(2);

        private static void RunFrom(int start)
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                Enumerable.Range(0, SceneManager.sceneCount).Any(index => SceneManager.GetSceneAt(index).isDirty))
                throw new InvalidOperationException("旧场景回归须在无未保存内容的批处理编辑态运行。");
            Require(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11, "旧场景回归需要真实 Direct3D 11 后端。");
            Require(AssetDatabase.LoadAssetAtPath<SceneAsset>(SideViewPath) &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(VoxelPath), "找不到待回归的原场景。");
            string folder = Environment.GetEnvironmentVariable("OSSASTRA_HYBRID_EVIDENCE") ??
                Path.Combine(Path.GetTempPath(), "Ossastra-Hybrid01");
            Directory.CreateDirectory(folder);
            SessionState.SetString(Job + ".folder", folder);
            SessionState.SetString(Job + ".return", SceneManager.GetActiveScene().path);
            SessionState.SetString(Job + ".report", "");
            SessionState.SetString(Job + ".sideHash", Hash(SideViewPath));
            SessionState.SetString(Job + ".voxelHash", Hash(VoxelPath));
            SessionState.SetInt(Job + ".failed", 0);
            Subscribe();
            OpenAndEnter(start);
        }

        private static void Subscribe()
        {
            EditorApplication.playModeStateChanged -= ModeChanged;
            EditorApplication.playModeStateChanged += ModeChanged;
        }

        private static void OpenAndEnter(int scene)
        {
            SessionState.SetInt(Job + ".scene", scene);
            EditorSceneManager.OpenScene(scene == 1 ? SideViewPath : VoxelPath, OpenSceneMode.Single);
            EditorApplication.EnterPlaymode();
        }

        private static void ModeChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.EnteredPlayMode: EnteredPlay(); break;
                case PlayModeStateChange.ExitingPlayMode: ReleaseTarget(); break;
                case PlayModeStateChange.EnteredEditMode:
                    int scene = SessionState.GetInt(Job + ".scene", 0);
                    if (scene == 1) EditorApplication.delayCall += () => OpenAndEnter(2);
                    else if (scene == 2) EditorApplication.delayCall += Complete;
                    break;
            }
        }

        private static void EnteredPlay()
        {
            deadline = EditorApplication.timeSinceStartup + 26;
            pending = "等待原有相机";
            requestedRecipe = null;
            voxelWarmup = 0;
            wasRunningInBackground = Application.runInBackground;
            Application.runInBackground = true;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            try
            {
                EditorApplication.QueuePlayerLoopUpdate();
                Require(EditorApplication.timeSinceStartup < deadline, "等待逾时 · " + pending);
                bool sideView = SessionState.GetInt(Job + ".scene", 0) == 1;
                string summary = sideView ? CheckSideView() : CheckVoxel();
                if (summary != null) Result("通过 · " + summary, false);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Result("失败 · " + SceneManager.GetActiveScene().path + " · " + error.Message, true);
            }
        }

        private static string CheckSideView()
        {
            var comparison = Object.FindObjectOfType<SideViewRenderComparison>();
            if (comparison == null) return null;
            PrepareTarget(comparison.GetComponent<Camera>());
            var party = Object.FindObjectOfType<CharacterControlCoordinator>();
            pending = $"横版相机、{comparison.Status}、主控 {party?.Current?.ActorId}、时间 {Time.timeSinceLevelLoad:F2} 秒";
            if (!comparison.Active.HasValue || party?.Current?.DataBus == null || Time.timeSinceLevelLoad < .65f) return null;
            Require(comparison.AtmosphereStartupRecipe == SideViewRenderComparison.Recipe.Ace, "原横版场的已保存 C 启动配方变化。");
            var catalog = Object.FindObjectOfType<SideViewComparisonCardCatalog>();
            Require(catalog != null && catalog.Entries.Count > 0 && party.Characters.Count == 2 &&
                comparison.TryGetHeroPosition(out _), "原场角色、二维场景画片或相机目标不完整。");
            if (!requestedRecipe.HasValue)
            {
                requestedRecipe = comparison.Active.Value;
                comparison.SelectOSLight();
                return null;
            }
            if (!comparison.IsOSLightCandidate) return null;
            Require(camera.GetComponent<SideViewHybridLighting>() == null &&
                !TerrainMeshInstance.ActiveInstances.Any(instance => instance && instance.gameObject.scene == camera.gameObject.scene),
                "新混合场的相机或模型登记带进了原二维场。");
            SaveFrame("07-原横版主场-OSLight.png");
            Require(comparison.LastGradeFrame == Time.frameCount &&
                comparison.LightMapOwner?.LastLightMapFrame == Time.frameCount, "原场 D 成片或角色灯图未提交本次相机。");
            return $"原横版主场 · 启动 {requestedRecipe} 后可切 D，二维画片 {catalog.Entries.Count}，双角色与主控「{party.Current.ActorId}」，角色灯图和成片管线均提交。";
        }

        private static string CheckVoxel()
        {
            var surface = Object.FindObjectOfType<VoxelSurfaceComparison>();
            if (surface?.lightContextCamera == null) return null;
            PrepareTarget(surface.lightContextCamera);
            var sky = Object.FindObjectOfType<EnvironmentSkyBinding>();
            var environment = sky?.environment;
            pending = $"体素相机 {camera.name}、{surface.Status}、{sky?.SurfaceStatus}，时间 {Time.timeSinceLevelLoad:F2}，底光 {environment?.Status}";
            if (environment?.Current == null || sky == null || !sky.SurfaceReady) return null;
            Require(environment.Current.Enabled && sky.SurfaceReady && sky.environment == environment &&
                environment.gameplayCamera == camera && surface.BindingCount > 0, pending);
            Require(surface.keyLight != null && surface.directionalFill != null && surface.keyLight != surface.directionalFill &&
                surface.keyLight.type == LightType.Directional && surface.directionalFill.type == LightType.Directional &&
                environment.lightingBinding?.sun == surface.keyLight && environment.lightingBinding?.fill == surface.directionalFill &&
                camera.GetComponent<SideViewHybridLighting>() == null, "旧体素场的原主／补光或相机登记不一致。");
            if (voxelWarmup++ < 3)
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                return null;
            }
            string statsDetail = RoomMaskCameraRegistry.TryGetStatistics(camera, out var previousStats)
                ? $"Room Active={previousStats.Active}, draws={previousStats.SurfaceDraws}, error={previousStats.Error}"
                : "未发现房间统计";
            SaveFrame("08-原三维体素场.png", world: true, statsDetail);
            Require(RoomMaskCameraRegistry.TryGet(camera, out var frame) && frame != null &&
                RoomMaskCameraRegistry.TryGetStatistics(camera, out var stats) && string.IsNullOrEmpty(stats.Error),
                "原三维 Game Camera 的房间渲染 Feature 未登记本次相机。");
            Require(Shader.GetGlobalInt("_VoxelKeyLightValid") == 0 && Shader.GetGlobalInt("_VoxelFillLightValid") == 0,
                "原三维相机完成后遗留受光上下文。");
            return $"原三维体素场 · {camera.name}，{surface.mode}，体素材质登记 {surface.BindingCount}；原主／补光、房间渲染和环境表面已启用。";
        }

        private static void PrepareTarget(Camera next)
        {
            Require(next != null, "保存的游戏相机引用丢失。");
            if (target != null) return;
            camera = next;
            priorTarget = camera.targetTexture;
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                name = "混合回归临时镜头", hideFlags = HideFlags.HideAndDontSave
            };
            camera.targetTexture = target;
        }

        private static void SaveFrame(string name, bool world = false, string details = "")
        {
            RenderTexture before = RenderTexture.active;
            var captureTarget = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            try
            {
                if (world)
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = captureTarget });
                else
                    RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = captureTarget });
                RenderTexture.active = captureTarget;
                image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                image.Apply();
                var pixels = image.GetPixels32();
                var first = pixels[0];
                int varied = 0, magenta = 0;
                for (int pixel = 0; pixel < pixels.Length; pixel += 53)
                {
                    Color32 current = pixels[pixel];
                    if (Math.Abs(current.r - first.r) + Math.Abs(current.g - first.g) + Math.Abs(current.b - first.b) > 20) ++varied;
                    if (current.r > 170 && current.g < 28 && current.b > 160) ++magenta;
                }
                File.WriteAllBytes(Path.Combine(SessionState.GetString(Job + ".folder", ""), name), image.EncodeToPNG());
                Require(varied > 100 && magenta < pixels.Length / 530, "采集画面为空或显示了大量着色器错误粉色。 " + details);
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(captureTarget);
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        private static void ReleaseTarget()
        {
            if (camera != null && camera.targetTexture == target) camera.targetTexture = priorTarget;
            if (target != null) Object.DestroyImmediate(target);
            target = priorTarget = null;
            camera = null;
            Application.runInBackground = wasRunningInBackground;
        }

        private static void Result(string result, bool failed)
        {
            EditorApplication.update -= Tick;
            SessionState.SetString(Job + ".report", SessionState.GetString(Job + ".report", "") + result + Environment.NewLine);
            if (failed) SessionState.SetInt(Job + ".failed", 1);
            Debug.Log(result);
            EditorApplication.ExitPlaymode();
        }

        private static void Complete()
        {
            SessionState.SetInt(Job + ".scene", 0);
            EditorApplication.playModeStateChanged -= ModeChanged;
            bool unchanged = SessionState.GetString(Job + ".sideHash", "") == Hash(SideViewPath) &&
                SessionState.GetString(Job + ".voxelHash", "") == Hash(VoxelPath);
            string report = SessionState.GetString(Job + ".report", "") + (unchanged ? "原场景文件字节校验一致。" : "原场景文件字节校验变化。");
            File.WriteAllText(Path.Combine(SessionState.GetString(Job + ".folder", ""), "原场景回归.txt"), report);
            string prior = SessionState.GetString(Job + ".return", "");
            if (!string.IsNullOrEmpty(prior) && AssetDatabase.LoadAssetAtPath<SceneAsset>(prior))
                EditorSceneManager.OpenScene(prior, OpenSceneMode.Single);
            EditorApplication.Exit(unchanged ? SessionState.GetInt(Job + ".failed", 1) : 1);
        }

        private static string Hash(string path)
        {
            using var sha = SHA256.Create();
            using var input = File.OpenRead(path);
            return Convert.ToBase64String(sha.ComputeHash(input));
        }

        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
