/* 在原工程运行样板的真实角色路线，记录游戏镜头和近镜批次。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    [InitializeOnLoad]
    public static class TerrainForegroundPlayAcceptance
    {
        private const string Job = "OS06C2.PlayAcceptance";
        private static int stage;
        private static float since, baseY, maxY, maxX;
        private static double deadline;
        private static string evidence;
        private static Keyboard keyboard;
        private static TerrainWorkshopRoot root;
        private static SideViewRenderComparison comparison;
        private static Camera camera;
        private static TerrainWorkshopCardPolicy[] cards;
        private static Matrix4x4[] displayPoses;
        private static TerrainPart[] visibleParts;
        private static InputSettings inputSettings, backgroundSettings;
        private static bool background, settingsOverridden;

        static TerrainForegroundPlayAcceptance()
        {
            if (!SessionState.GetBool(Job, false)) return;
            EditorApplication.playModeStateChanged += ModeChanged;
            if (EditorApplication.isPlaying) EditorApplication.update += Tick;
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("此入口用于原工程的后台原生验收。");
            var args = Environment.GetCommandLineArgs();
            int output = Array.IndexOf(args, "-os06c2Evidence");
            if (output < 0 || output + 1 >= args.Length) throw new ArgumentException("提供验收输出路径 -os06c2Evidence。");
            int trialArg = Array.IndexOf(args, "-os06c2Trial");
            bool trial = trialArg >= 0;
            if (trial && trialArg + 1 >= args.Length)
                throw new ArgumentException("请在 -os06c2Trial 后指定已有试玩场景的 Assets/...unity 路径。");
            string scenePath = trial ? args[trialArg + 1] : TerrainForegroundCaveSample.ScenePath;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                throw new InvalidOperationException($"找不到已有验收场景：{scenePath}");

            string report = Path.GetFullPath(args[output + 1]);
            Directory.CreateDirectory(report);
            if (!trial) TerrainForegroundCaveSample.Validate();
            int returnScene = Array.IndexOf(args, "-os06c2ReturnScene");
            SessionState.SetString(Job + ".returnScene", returnScene >= 0 && returnScene + 1 < args.Length
                ? args[returnScene + 1] : SceneManager.GetActiveScene().path);
            EditorSceneManager.OpenScene(scenePath);
            Begin(report, trial);
        }

        public static void RunInExistingEditor(string output)
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                scene.path != TerrainForegroundCaveSample.ScenePath || scene.isDirty ||
                SessionState.GetBool(Job, false))
                throw new InvalidOperationException("请在已有岩洞主样板保存后的编辑状态开始验收。");

            TerrainForegroundCaveSample.Validate();
            string report = Path.GetFullPath(output);
            Directory.CreateDirectory(report);
            Begin(report, false);
        }

        private static void Begin(string report, bool trial)
        {
            stage = 0;
            SessionState.SetInt(Job + ".result", 1);
            SessionState.SetString(Job + ".directory", report);
            SessionState.SetBool(Job + ".trial", trial);
            SessionState.SetBool(Job, true);
            EditorApplication.playModeStateChanged -= ModeChanged;
            EditorApplication.playModeStateChanged += ModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void ModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                deadline = EditorApplication.timeSinceStartup + 90;
                evidence = SessionState.GetString(Job + ".directory", "");
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(Job, false))
            {
                SessionState.EraseBool(Job);
                EditorApplication.playModeStateChanged -= ModeChanged;
                int result = SessionState.GetInt(Job + ".result", 1);
                Debug.Log($"OS06C2 真实路线验收 · 结果 {result}（0 为通过）");
                if (!Application.isBatchMode) return;
                string prior = SessionState.GetString(Job + ".returnScene", "");
                if (!string.IsNullOrEmpty(prior) && AssetDatabase.LoadAssetAtPath<SceneAsset>(prior) != null)
                    EditorSceneManager.OpenScene(prior);
                EditorApplication.Exit(result);
            }
        }

        private static void Tick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("近镜路线超时。");
                if (stage == 0)
                {
                    camera = Camera.main;
                    root = UnityEngine.Object.FindObjectOfType<TerrainWorkshopRoot>();
                    comparison = UnityEngine.Object.FindObjectOfType<SideViewRenderComparison>();
                    if (camera == null || root == null || comparison == null || !comparison.Active.HasValue ||
                        !comparison.TryGetHeroPosition(out var first)) return;
                    cards = root.GetComponentsInChildren<TerrainWorkshopCardPolicy>().Where(c => c.LayerId == "depth:canopy").ToArray();
                    if (cards.Length == 0) throw new InvalidOperationException("实际场景没有近镜绘制批次。");
                    displayPoses = cards.Select(c => c.transform.localToWorldMatrix).ToArray();
                    visibleParts = TerrainAssembly.Solve(root.map).Parts.Where(p => p.ForegroundRegionId != null).ToArray();
                    root.SetComparison(TerrainViewComparison.DepthOnly);
                    inputSettings = InputSystem.settings;
                    backgroundSettings = UnityEngine.Object.Instantiate(inputSettings);
                    backgroundSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    backgroundSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    background = Application.runInBackground;
                    Application.runInBackground = true;
                    InputSystem.settings = backgroundSettings;
                    settingsOverridden = true;
                    keyboard = InputSystem.AddDevice<Keyboard>();
                    // 后台编辑器没有 Game 窗口焦点。按真实生命周期重放焦点事件，再走正式输入与运动路径。
                    foreach (var sceneRoot in SceneManager.GetActiveScene().GetRootGameObjects())
                    {
                        sceneRoot.BroadcastMessage("OnApplicationFocus", true, SendMessageOptions.DontRequireReceiver);
                        sceneRoot.BroadcastMessage("OnApplicationPause", false, SendMessageOptions.DontRequireReceiver);
                    }
                    Send();
                    baseY = maxY = first.y;
                    Next();
                    return;
                }
                if (!comparison.TryGetHeroPosition(out var hero)) return;
                maxY = Mathf.Max(maxY, hero.y);
                maxX = Mathf.Max(maxX, hero.x);
                float elapsed = Time.unscaledTime - since;
                switch (stage)
                {
                    case 1 when elapsed > .42f:
                        bool trial = SessionState.GetBool(Job + ".trial", false);
                        Record(trial ? "06-既有试玩" : "01-开场清晰", hero);
                        if (trial) { Finish(0); return; }
                        Send(Key.D);
                        Next();
                        break;
                    case 2 when hero.x > 23 || elapsed > 6:
                        Record("02-走进大厅", hero);
                        Send(Key.D, Key.Space);
                        Next();
                        break;
                    case 3 when elapsed > .3f:
                        Record("03-跳起观察", hero);
                        RecordRaisedView(hero);
                        Send();
                        var lensFocus = camera.GetComponent<SideViewLayerFocus>();
                        if (lensFocus != null) lensFocus.Configure(lensFocus.FarRadius1080, 5);
                        root.SetComparison(TerrainViewComparison.DepthAndFocus);
                        Next();
                        break;
                    case 4 when elapsed > .9f:
                        Record("04-开启近镜失焦", hero);
                        Send(Key.A);
                        Next();
                        break;
                    case 5 when hero.x < .6f || elapsed > 7:
                        Send();
                        Next();
                        break;
                    case 6 when elapsed > .45f:
                        Record("05-返回", hero);
                        if (maxX < 14 || hero.x > 6 || maxY < baseY + .5f)
                            throw new InvalidOperationException($"路线实测不足，最远 {maxX:F2}，返程 {hero.x:F2}，起跳 {baseY:F2} → {maxY:F2}。");
                        Finish(0);
                        break;
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(1);
            }
        }

        private static void Send(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        private static void Next()
        {
            stage++;
            since = Time.unscaledTime;
        }

        private static void RecordRaisedView(Vector3 hero)
        {
            var support = visibleParts.SingleOrDefault(part => part.ForegroundSupport &&
                part.ForegroundRegionId == "hall-roots");
            if (support == null)
                throw new InvalidOperationException("岩洞主样板没有生成大厅承接石。");
            var hanging = visibleParts.Single(part => !part.ForegroundSupport &&
                part.ForegroundStructureId == support.ForegroundStructureId);
            var original = camera.transform.position;
            try
            {
                camera.transform.position = original + Vector3.up * 2.5f;
                var plane = TerrainWorkshopBake.DisplayPlane(root.transform, root.map, hanging);
                var view = new TerrainForegroundView(camera);
                if (!view.SeesEdge(plane, hanging.B, hanging.C))
                    throw new InvalidOperationException("抬高镜头后的取样没有拍到垂根顶部接头。");
                Record("06-抬高镜头检查接头", hero);
            }
            finally
            {
                camera.transform.position = original;
            }
        }

        private static void Record(string title, Vector3 hero)
        {
            if (!cards.Select(c => c.transform.localToWorldMatrix).SequenceEqual(displayPoses))
                throw new InvalidOperationException("真实深度前景没有保持固定显示锚点。");
            var view = new TerrainForegroundView(camera);
            foreach (var part in visibleParts)
            {
                var plane = TerrainWorkshopBake.DisplayPlane(root.transform, root.map, part);
                if (TerrainForegroundView.CutSegments(part).Any(e => view.SeesEdge(plane, e.start, e.end)))
                    throw new InvalidOperationException($"{title} 捕获到裸露裁边「{part.Art.name}」。");
            }
            Debug.Log($"OS06C2 {title} · 主控 {hero:F3} · 镜头 {camera.transform.position:F3} · 顶点 {maxY:F3} · 批次 {cards.Length} · {comparison.Active} · {root.Comparison}");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || string.IsNullOrEmpty(evidence)) return;
            var target = RenderTexture.GetTemporary(1600, 900, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request)) return;
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                image = new Texture2D(1600, 900, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(evidence, title + ".png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static void Finish(int code)
        {
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (settingsOverridden)
            {
                InputSystem.settings = inputSettings;
                Application.runInBackground = background;
                UnityEngine.Object.DestroyImmediate(backgroundSettings);
                settingsOverridden = false;
            }
            EditorApplication.update -= Tick;
            SessionState.SetInt(Job + ".result", code);
            EditorApplication.ExitPlaymode();
        }
    }
}
