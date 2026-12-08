/* 在已保存的岩洞主样板中回放横版输入，确认普通攻击、Spine 挖掘和放置的真实入口。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.CharacterCore;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Ossastra.WorldRendering.SideView;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    [InitializeOnLoad]
    public static partial class TerrainModificationPlayAcceptance
    {
        private const string Job = "TerrainModification.PlayAcceptance";
        private static readonly TerrainPoint OpenCell = new TerrainPoint(3, -1);
        private static readonly TerrainPoint ProtectedCell = new TerrainPoint(7, -1);
        private static readonly TerrainPoint CeilingCell = new TerrainPoint(12, 12);

        private static int stage, revision, placementSupply, toolAcceptances, normalAcceptances, toolReleases, normalReleases;
        private static double since, deadline;
        private static string failure;
        private static RuntimeTerrainStudy terrain;
        private static TerrainModificationTool tool;
        private static SideViewCharacter owner;
        private static Camera camera;
        private static Vector2 pointer;
        private static Keyboard keyboard;
        private static Mouse mouse;
        private static Gamepad gamepad;
        private static InputSettings priorInputSettings, testInputSettings;
        private static bool priorBackground;

        static TerrainModificationPlayAcceptance()
        {
            if (!SessionState.GetBool(Job, false)) return;
            EditorApplication.playModeStateChanged += ModeChanged;
            if (EditorApplication.isPlaying) BeginPlayback();
        }

        public static void RunInExistingEditor(string evidenceFolder)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != TerrainForegroundCaveSample.ScenePath ||
                scene.isDirty || SessionState.GetBool(Job, false))
                throw new InvalidOperationException("请先在已保存的岩洞主样板编辑状态开始验收。");
            PrepareEvidence(evidenceFolder);
            EditorApplication.EnterPlaymode();
        }

        public static void RunInCurrentPlay(string evidenceFolder)
        {
            var scene = SceneManager.GetActiveScene();
            if (!EditorApplication.isPlaying || scene.path != TerrainForegroundCaveSample.ScenePath ||
                SceneManager.sceneCount != 1 || SessionState.GetBool(Job, false))
                throw new InvalidOperationException("实际输入验收需独立运行现有手绘岩洞。");
            PrepareEvidence(evidenceFolder);
            BeginPlayback();
        }

        private static void PrepareEvidence(string evidenceFolder)
        {
            Directory.CreateDirectory(evidenceFolder);
            SessionState.SetString(Job + ".evidence", evidenceFolder);
            SessionState.SetString(Job + ".result", "未完成");
            SessionState.SetBool(Job, true);
            EditorApplication.playModeStateChanged -= ModeChanged;
            EditorApplication.playModeStateChanged += ModeChanged;
        }

        private static void ModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode) BeginPlayback();
            if (change == PlayModeStateChange.ExitingPlayMode) RestoreInput();
            if (change != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(Job, false)) return;

            SessionState.EraseBool(Job);
            EditorApplication.playModeStateChanged -= ModeChanged;
            var result = SessionState.GetString(Job + ".result", "未完成");
            Debug.Log("地块改造实际输入验收 · " + result);
            var folder = SessionState.GetString(Job + ".evidence", "");
            if (!string.IsNullOrEmpty(folder)) File.WriteAllText(Path.Combine(folder, "实际输入结果.txt"), result);
        }

        private static void BeginPlayback()
        {
            deadline = EditorApplication.timeSinceStartup + 50;
            stage = toolAcceptances = normalAcceptances = toolReleases = normalReleases = 0;
            failure = null;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            try
            {
                Require(EditorApplication.timeSinceStartup < deadline, "实际输入验收超时，阶段 " + stage);
                Require(failure == null, failure);
                if (stage == 0)
                {
                    terrain = UnityEngine.Object.FindObjectOfType<RuntimeTerrainStudy>();
                    tool = UnityEngine.Object.FindObjectOfType<TerrainModificationTool>();
                    camera = Camera.main;
                    owner = tool != null ? Array.Find(tool.actors, actor => actor != null && actor.HasPlayerInput) : null;
                    if (camera == null || terrain?.State == null || owner == null || owner.DataBus == null) return;
                    PrepareInput();
                    return;
                }

                double elapsed = Time.unscaledTimeAsDouble - since;
                switch (stage)
                {
                    case 1 when elapsed > .5:
                        AimAt(OpenCell);
                        Next();
                        break;
                    case 2 when elapsed > .2:
                        MouseState(true);
                        Next();
                        break;
                    case 3 when elapsed > .12:
                        MouseState(false);
                        Next();
                        break;
                    case 4 when normalReleases > 0 && !owner.ActionActive:
                        Require(normalAcceptances > 0 && terrain.State.Revision == revision && tool.SuccessfulUses == 0,
                            "普通攻击不应提交改格。");
                        Send(Key.K);
                        Next();
                        break;
                    case 5 when tool.ToolSelected && elapsed > .1:
                        Send();
                        AimAt(CeilingCell);
                        Next();
                        break;
                    case 6 when elapsed > .1:
                        Require(tool.TryScreenCell(pointer, out var ceiling) && ceiling.Equals(CeilingCell),
                            "鼠标指向洞顶时没有保留目标高度。");
                        AimAt(OpenCell);
                        Next();
                        break;
                    case 7 when elapsed > .16:
                        Require(tool.TryScreenCell(pointer, out var floor) && floor.Equals(OpenCell),
                            "脚下的点击未选中原地图目标格。");
                        Send(Key.G);
                        Next();
                        break;
                    case 8 when elapsed > .1:
                        Send();
                        Next();
                        break;
                    case 9 when tool.SuccessfulUses == 1 && !owner.ActionActive:
                        Require(toolAcceptances == 1 && toolReleases >= 1 && terrain.State.Revision == revision + 1 &&
                            !terrain.State.Snapshot.Current.TryGetKit(OpenCell, out _), "真实工具未能只挖掉一次目标格。");
                        Capture("01-实际工具挖开地块");
                        AimAt(ProtectedCell);
                        Next();
                        break;
                    case 10 when elapsed > .18:
                        Send(Key.G);
                        Next();
                        break;
                    case 11 when elapsed > .16:
                        Send();
                        Require(terrain.State.Revision == revision + 1 && tool.Status.Contains("保护") && toolAcceptances == 1,
                            "保护目标没有给出拒绝理由，状态为 " + tool.Status);
                        Capture("02-工具遇到保护格");
                        AimAt(OpenCell);
                        Next();
                        break;
                    case 12 when elapsed > .18:
                        Send(Key.H);
                        Next();
                        break;
                    case 13 when elapsed > .12:
                        Send();
                        Next();
                        break;
                    case 14 when tool.SuccessfulUses == 2 && !owner.ActionActive:
                        Require(toolAcceptances == 2 && toolReleases >= 2 && terrain.State.Revision == revision + 2 &&
                            terrain.State.Snapshot.Current.TryGetKit(OpenCell, out _) &&
                            !terrain.State.Snapshot.IsOriginal(OpenCell) && tool.RemainingPlacementUnits == placementSupply - 1,
                            "真实放置未保留新格来源，或试验供应结算次数异常。");
                        Capture("03-铺放后使用新格来源");
                        gamepad = InputSystem.AddDevice<Gamepad>();
                        InputSystem.QueueStateEvent(gamepad, new GamepadState { rightStick = Vector2.up });
                        Next();
                        break;
                    case 15 when elapsed > .2:
                        Require(tool.Target.HasValue && tool.Target.Value.y >= 3, "手柄右杆向上未选到头顶格。");
                        InputSystem.QueueStateEvent(gamepad, new GamepadState { rightStick = Vector2.down });
                        Next();
                        break;
                    case 16 when elapsed > .2:
                        Require(tool.Target.HasValue && tool.Target.Value.y < 0, "手柄右杆向下未选到脚下格。");
                        InputSystem.RemoveDevice(gamepad);
                        gamepad = null;
                        VerifyCaveOutput();
                        Next();
                        break;
                    case 17 when comparison.Active == SideViewRenderComparison.Recipe.Legacy:
                        Capture("07-新通道中性对照");
                        comparison.SelectOSLight();
                        Next();
                        break;
                    case 18 when comparison.Active == SideViewRenderComparison.Recipe.OSLight:
                        Capture("08-新通道正常光照");
                        Send(Key.D);
                        Next();
                        break;
                    case 19 when owner.transform.position.x > 9.65f:
                        jumpStart = owner.transform.position.y;
                        Send(Key.D, Key.Space);
                        Next();
                        break;
                    case 20 when owner.transform.position.y > jumpStart + .65f:
                        Send();
                        Capture("09-穿过新通道后起跳");
                        Finish($"通过 · 普攻接受 {normalAcceptances}，普攻释放 {normalReleases}，工具接受 {toolAcceptances}，" +
                            $"工具释放 {toolReleases}，有效修改 {tool.SuccessfulUses}。鼠标与模拟手柄上下选格、保护拒绝、铺放与新格来源通过。"
                            + Environment.NewLine + outputReport + Environment.NewLine +
                            $"角色走过新通道后起跳，实拍 X={owner.transform.position.x:F2}，Y={owner.transform.position.y:F2}。");
                        break;
                }
                if (elapsed > (stage == 19 ? 7 : 4) && stage > 0)
                    throw new InvalidOperationException($"阶段 {stage} 未完成，工具状态「{tool.Status}」，动作「{owner.LastFact}」。");
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish("失败 · " + error.Message);
            }
        }

        private static void PrepareInput()
        {
            Require(terrain.State.Check(OpenCell, TerrainModifyOperation.Dig) == TerrainModifyReason.Allowed,
                "当前样板没有开放验收挖掘格 " + OpenCell);
            Require(terrain.State.Check(ProtectedCell, TerrainModifyOperation.Dig) == TerrainModifyReason.Protected,
                "当前样板没有在验收格配置保护 " + ProtectedCell);
            revision = terrain.State.Revision;
            placementSupply = tool.RemainingPlacementUnits;
            priorBackground = Application.runInBackground;
            Application.runInBackground = true;
            priorInputSettings = InputSystem.settings;
            testInputSettings = UnityEngine.Object.Instantiate(priorInputSettings);
            testInputSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            testInputSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = testInputSettings;
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            owner.ActionObserved += Observe;
            foreach (var sceneObject in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                sceneObject.BroadcastMessage("OnApplicationFocus", true, SendMessageOptions.DontRequireReceiver);
                sceneObject.BroadcastMessage("OnApplicationPause", false, SendMessageOptions.DontRequireReceiver);
            }
            Send();
            Next();
        }

        private static Guid supportedAction, normalAction;
        private static void Observe(ActionFact fact)
        {
            if (fact.Kind == ActionFactKind.Accepted)
            {
                string source = fact.Source ?? "";
                if (source.StartsWith("ability:", StringComparison.Ordinal))
                {
                    supportedAction = fact.ActionId;
                    if (terrain.State.Revision != revision + toolAcceptances)
                        failure = "工具在动画作用前改写了地块。";
                    toolAcceptances++;
                }
                else
                {
                    normalAction = fact.ActionId;
                    normalAcceptances++;
                }
            }
            if (fact.Kind != ActionFactKind.Released || fact.Release == null) return;
            if (fact.ActionId == supportedAction) toolReleases++;
            if (fact.ActionId == normalAction) normalReleases++;
        }

        private static void AimAt(TerrainPoint point)
        {
            float cell = TerrainScale.Cell(terrain.workshop.map);
            pointer = camera.WorldToScreenPoint(terrain.workshop.transform.TransformPoint(
                new Vector3((point.x + .5f) * cell, (point.y + .5f) * cell)));
            MouseState(false);
        }

        private static void MouseState(bool press) => InputSystem.QueueStateEvent(mouse,
            new MouseState { position = pointer }.WithButton(MouseButton.Left, press));

        private static void Send(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        private static void Next()
        {
            stage++;
            since = Time.unscaledTimeAsDouble;
        }

        private static void Capture(string name)
        {
            var target = RenderTexture.GetTemporary(1600, 900, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "当前渲染管线无法拍摄验收图片。");
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                image = new Texture2D(1600, 900, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(SessionState.GetString(Job + ".evidence", ""), name + ".png"), image.EncodeToPNG());
            }
            finally
            {
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static void Finish(string result)
        {
            SessionState.SetString(Job + ".result", result);
            RestoreInput();
            EditorApplication.ExitPlaymode();
        }

        private static void RestoreInput()
        {
            EditorApplication.update -= Tick;
            if (owner != null) owner.ActionObserved -= Observe;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
            if (testInputSettings == null) return;
            InputSystem.settings = priorInputSettings;
            Application.runInBackground = priorBackground;
            UnityEngine.Object.DestroyImmediate(testInputSettings);
            testInputSettings = null;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
