/*
 * 脚本：SideViewVisualExperiment
 * 功能：提供 OSLight 像素轮廓与艳色辉光的独立对照、参数和本机候选。
 * 边界：仅在指定横版游戏相机上启用，参数保存在当前工程与场景的独立候选中。
 * 协作：成片 Pass 只读取当前相机启用的试验参数，并回报尺寸和缓冲数量。
 */
using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.WorldRendering.SideView
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class SideViewVisualExperiment : MonoBehaviour
    {
        private const string Adventure = "Assets/OSSASTRA/SideView/SC_SideViewAdventure.unity";
        private const string Cave = "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-06C2/SC_CaveForeground.unity";
        private static readonly GUILayoutOption CompareButton = GUILayout.Width(118);
        private static readonly GUILayoutOption PresetButton = GUILayout.Width(70);
        private static int session;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void StartSession() => session++;

        [Serializable]
        private sealed class PixelProfile
        {
            public int logicalHeight = 450;
            public float coverage = .55f, edge = .09f;
            public bool worldPhase;
        }

        [Serializable]
        private sealed class VividProfile
        {
            public bool color = true, glow = true;
            public float vibrance = .26f, threshold = .7f, knee = .15f;
            public float strength = .23f, spread = 1.65f, warmth = .1f, limit = .25f;
        }

        private PixelProfile pixel = new();
        private VividProfile vivid = new();
        private bool pixelEnabled, vividEnabled, expanded, centerOnly, showGrid;
        private int ownerSession = -1;
        private int lastFrame = -1;
        private Vector2Int sourceSize, logicalSize;
        private int bufferCount;
        private string pixelNotice, vividNotice;

        public bool PixelEnabled => pixelEnabled;
        public bool VividEnabled => vividEnabled && vivid.color;
        public bool GlowEnabled => vividEnabled && vivid.glow;
        public int LogicalHeight => pixel.logicalHeight;
        public float Coverage => pixel.coverage;
        public float EdgeThreshold => pixel.edge;
        public bool CenterOnly => centerOnly;
        public bool WorldPhase => pixel.worldPhase;
        public bool ShowGrid => showGrid;
        public Vector4 VividParameters => new(vivid.vibrance, 0, 0, 0);
        public Vector4 GlowParameters => new(vivid.threshold, vivid.knee, vivid.strength, vivid.spread);
        public Vector4 GlowColor => new(1f + .35f * vivid.warmth, 1f, 1f - .35f * vivid.warmth, vivid.limit);
        public int LastFrame => lastFrame;
        public Vector2Int SourceSize => sourceSize;
        public Vector2Int LogicalSize => logicalSize;
        public int ExtraBuffers => bufferCount;

        private static bool Eligible(Camera camera)
        {
            if (!Application.isPlaying || !camera || camera.cameraType != CameraType.Game ||
                !camera.TryGetComponent<SideViewRenderComparison>(out var comparison) ||
                !comparison.isActiveAndEnabled || !comparison.IsOSLightCandidate) return false;
            var scene = camera.gameObject.scene;
            return scene.IsValid() && scene.handle == SceneManager.GetActiveScene().handle &&
                (scene.path == Adventure || scene.path == Cave);
        }

        public static SideViewVisualExperiment Open(Camera camera)
        {
            if (!Eligible(camera)) return null;
            if (!camera.TryGetComponent<SideViewVisualExperiment>(out var experiment))
            {
                experiment = camera.gameObject.AddComponent<SideViewVisualExperiment>();
                experiment.hideFlags = HideFlags.HideInInspector | HideFlags.DontSave;
            }
            if (experiment.ownerSession == session) return experiment;
            experiment.ownerSession = session;
            experiment.pixel = new PixelProfile();
            experiment.vivid = new VividProfile();
            experiment.SetModes(false, false);
            experiment.expanded = experiment.centerOnly = experiment.showGrid = false;
#if UNITY_EDITOR
            experiment.LoadPixel();
            experiment.LoadVivid();
            experiment.pixelNotice = experiment.vividNotice = null;
#endif
            return experiment;
        }

        internal static SideViewVisualExperiment Find(Camera camera)
        {
            if (!Eligible(camera) || !camera.TryGetComponent<SideViewVisualExperiment>(out var current) ||
                !current.isActiveAndEnabled || current.ownerSession != session) return null;
            return current.PixelEnabled || current.VividEnabled || current.GlowEnabled ? current : null;
        }

        public void SetModes(bool usePixel, bool useVivid)
        {
            if (usePixel == pixelEnabled && useVivid == vividEnabled) return;
            (pixelEnabled, vividEnabled) = (usePixel, useVivid);
            lastFrame = -1;
            bufferCount = 0;
        }

        public void SetVividParts(bool useColor, bool useGlow) => (vivid.color, vivid.glow) = (useColor, useGlow);

        public void SetPixelReferenceMode(bool sampleCenter, bool anchorWorld, bool drawGrid)
        {
            centerOnly = sampleCenter;
            pixel.worldPhase = anchorWorld;
            showGrid = drawGrid;
        }

        internal void ReportFrame(Vector2Int source, Vector2Int logical, int extraBuffers)
        {
            sourceSize = source;
            logicalSize = logical;
            bufferCount = extraBuffers;
            lastFrame = Time.frameCount;
        }

        internal static void Draw(Camera camera)
        {
            if (!Eligible(camera)) return;
            if (!camera.TryGetComponent<SideViewVisualExperiment>(out var current) || current.ownerSession != session ||
                !current.expanded)
            {
                string label = current && current.ownerSession == session &&
                    (current.PixelEnabled || current.VividEnabled || current.GlowEnabled)
                    ? "叠加试验 · " + current.ActiveLabel() : "像素轮廓与艳色辉光";
                if (!GUILayout.Button(label)) return;
                current = Open(camera);
                if (!current) return;
                current.expanded = true;
            }
            current.DrawBody(camera);
        }

        private void DrawBody(Camera camera)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("原样", CompareButton)) SetModes(false, false);
            if (GUILayout.Button("仅像素", CompareButton)) SetModes(true, false);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("仅艳色辉光", CompareButton)) SetModes(false, true);
            if (GUILayout.Button("同时开启", CompareButton)) SetModes(true, true);
            GUILayout.EndHorizontal();
            GUILayout.Label(camera.name + " · " + ActiveLabel());
            if (lastFrame >= 0 && Time.frameCount - lastFrame <= 2)
                GUILayout.Label($"输入 {sourceSize.x}×{sourceSize.y} · 逻辑格 {logicalSize.x}×{logicalSize.y} · 额外缓冲 {bufferCount}");
            else if (PixelEnabled || VividEnabled || GlowEnabled)
                GUILayout.Label("等待当前相机新的成片");

            SetModes(GUILayout.Toggle(pixelEnabled, "像素轮廓"), GUILayout.Toggle(vividEnabled, "艳色辉光"));
            if (pixelEnabled) DrawPixel();
            if (vividEnabled) DrawVivid();
            if (GUILayout.Button("收起试验参数")) expanded = false;
        }

        private string ActiveLabel()
        {
            string vividLabel = VividEnabled && GlowEnabled ? "增艳 + 额外辉光" :
                VividEnabled ? "增艳" : GlowEnabled ? "额外辉光" : null;
            if (!PixelEnabled) return vividLabel ?? "原样";
            return vividLabel == null ? "像素" : "像素 + " + vividLabel;
        }

        private void DrawPixel()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("细", PresetButton)) pixel.logicalHeight = 450;
            if (GUILayout.Button("中", PresetButton)) pixel.logicalHeight = 300;
            if (GUILayout.Button("粗", PresetButton)) pixel.logicalHeight = 225;
            GUILayout.EndHorizontal();
            pixel.logicalHeight = Mathf.RoundToInt(Slider("逻辑高度", pixel.logicalHeight, 120, 720, "0"));
            pixel.coverage = Slider("覆盖阈值", pixel.coverage, .15f, .85f);
            pixel.edge = Slider("边缘判定", pixel.edge, .025f, .30f);
            pixel.worldPhase = GUILayout.Toggle(pixel.worldPhase, "按玩法平面对齐网格");
            centerOnly = GUILayout.Toggle(centerOnly, "仅采格心（对照）");
            showGrid = GUILayout.Toggle(showGrid, "显示网格");
            GUILayout.BeginHorizontal();
#if UNITY_EDITOR
            if (GUILayout.Button("保存候选", PresetButton)) pixelNotice = Save("pixel", pixel) ? "已保存本场像素候选" : "像素候选保存失败";
            if (GUILayout.Button("读取候选", PresetButton)) LoadPixel();
#endif
            if (GUILayout.Button("恢复参数", PresetButton))
            {
                pixel = new PixelProfile();
                centerOnly = showGrid = false;
                pixelNotice = null;
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(pixelNotice)) GUILayout.Label(pixelNotice);
        }

        private void DrawVivid()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("克制", PresetButton)) ApplyVividPreset(.26f, .23f, 1.65f, .25f);
            if (GUILayout.Button("明显", PresetButton)) ApplyVividPreset(.48f, .45f, 2.4f, .38f);
            if (GUILayout.Button("强烈", PresetButton)) ApplyVividPreset(.70f, .72f, 3.3f, .52f);
            GUILayout.EndHorizontal();
            vivid.color = GUILayout.Toggle(vivid.color, "选择性增艳");
            if (vivid.color) vivid.vibrance = Slider("增艳强度", vivid.vibrance, 0f, 1f);
            vivid.glow = GUILayout.Toggle(vivid.glow, "额外辉光");
            if (vivid.glow)
            {
                vivid.threshold = Slider("亮部阈值", vivid.threshold, .20f, 1.25f);
                vivid.knee = Slider("阈值软度", vivid.knee, .025f, .40f);
                vivid.strength = Slider("辉光强度", vivid.strength, 0f, 1.15f);
                vivid.spread = Slider("扩散范围", vivid.spread, .5f, 5f);
                vivid.warmth = Slider("偏冷 / 偏暖", vivid.warmth, -1f, 1f);
                vivid.limit = Slider("最大贡献", vivid.limit, 0f, .65f);
            }
            GUILayout.BeginHorizontal();
#if UNITY_EDITOR
            if (GUILayout.Button("保存候选", PresetButton)) vividNotice = Save("vivid", vivid) ? "已保存本场艳色辉光候选" : "艳色辉光候选保存失败";
            if (GUILayout.Button("读取候选", PresetButton)) LoadVivid();
#endif
            if (GUILayout.Button("恢复参数", PresetButton))
            {
                vivid = new VividProfile();
                vividNotice = null;
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(vividNotice)) GUILayout.Label(vividNotice);
        }

        private void ApplyVividPreset(float vibrance, float strength, float spread, float limit)
        {
            vivid.vibrance = vibrance;
            vivid.strength = strength;
            vivid.spread = spread;
            vivid.limit = limit;
        }

        private static float Slider(string label, float value, float min, float max, string format = "0.00")
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(78));
            value = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(value.ToString(format), GUILayout.Width(38));
            GUILayout.EndHorizontal();
            return value;
        }

#if UNITY_EDITOR
        private string ProfileKey(string lane) => $"{Application.dataPath}/SideViewVisualExperiment/v1/{gameObject.scene.path}/{lane}";

        private bool Save<T>(string lane, T profile) where T : class
        {
            try { UnityEditor.EditorPrefs.SetString(ProfileKey(lane), JsonUtility.ToJson(profile)); return true; }
            catch (ArgumentException) { return false; }
        }

        private T Load<T>(string lane, T defaults) where T : class
        {
            string json = UnityEditor.EditorPrefs.GetString(ProfileKey(lane), string.Empty);
            if (string.IsNullOrEmpty(json)) return null;
            try { JsonUtility.FromJsonOverwrite(json, defaults); return defaults; }
            catch (ArgumentException) { return null; }
        }

        private void LoadPixel()
        {
            var restored = Load("pixel", new PixelProfile());
            pixelNotice = restored == null ? "本场没有可读取的像素候选" : "已读取本场像素候选";
            if (restored == null) return;
            restored.logicalHeight = Mathf.Clamp(restored.logicalHeight, 120, 720);
            restored.coverage = Bound(restored.coverage, .15f, .85f, .55f);
            restored.edge = Bound(restored.edge, .025f, .30f, .09f);
            pixel = restored;
        }

        private void LoadVivid()
        {
            var restored = Load("vivid", new VividProfile());
            vividNotice = restored == null ? "本场没有可读取的艳色辉光候选" : "已读取本场艳色辉光候选";
            if (restored == null) return;
            restored.vibrance = Bound(restored.vibrance, 0f, 1f, .26f);
            restored.threshold = Bound(restored.threshold, .20f, 1.25f, .7f);
            restored.knee = Bound(restored.knee, .025f, .40f, .15f);
            restored.strength = Bound(restored.strength, 0f, 1.15f, .23f);
            restored.spread = Bound(restored.spread, .5f, 5f, 1.65f);
            restored.warmth = Bound(restored.warmth, -1f, 1f, .1f);
            restored.limit = Bound(restored.limit, 0f, .65f, .25f);
            vivid = restored;
        }

        private static float Bound(float value, float min, float max, float fallback) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);
#endif
    }
}
