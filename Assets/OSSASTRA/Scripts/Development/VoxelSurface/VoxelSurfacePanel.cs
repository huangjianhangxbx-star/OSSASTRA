/* 功能：既有体素窗口提供完整原C/校准材质候选切换，以及独立明暗百分比、C0回退与显式保存。
 * 边界：原场只消费比较组件；混合洞穴允许在私有会话调整同场灯及底光。
 * 输入：使用明确协调者/地图owner及角色指针区域，防止滑条穿透攻击、转镜头；禁用精确释放。
 * 生命周期：参数由比较组件合并刷新；可滚动且不暂停世界，不新建材质/RT/Canvas。
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using Ossastra.Characters;
using Ossastra.MapResearch;
using Ossastra.WorldRendering.VoxelSurface;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Ossastra.Development.VoxelSurface
{
    public enum VoxelSurfacePreset { OriginalC0, LitPlusOne, LitPlusTwo, BackMinusOne, BackMinusTwo, Balanced }

    [DefaultExecutionOrder(-220), DisallowMultipleComponent]
    public sealed class VoxelSurfacePanel : MonoBehaviour
    {
        public VoxelSurfaceComparison comparison;
        public HybridVoxelSurfaceSession hybrid;
        [Tooltip("只捕获本窗口交互，不暂停或切换主控。")] public CharacterControlCoordinator coordinator;
        public MapResearchRoot map;
        public bool showPanel = true;
        [SerializeField] bool expanded;
        public bool Expanded => expanded;
        public bool IsCapturingInput => captured;
        public Rect PanelRect => new Rect(12, Mathf.Clamp(Screen.height * .22f, 42, Mathf.Max(42, Screen.height - 320)),
            Mathf.Min(350, Mathf.Max(180, Screen.width - 24)), expanded ? Mathf.Max(180, Mathf.Min(620, Screen.height * .76f - 16)) : 34);
        GUIStyle wrappingLabel;
        Vector2 scroll;
        CharacterControlCoordinator capturedCoordinator, regionCoordinator;
        MapResearchRoot capturedMap;
        readonly List<CharacterInputHandler> registeredInputs = new List<CharacterInputHandler>();
        bool captured, dragging, numericSelected, focusAllowed = true;
        string litText = "0", backText = "0";
        static readonly string[] DiagnosticLabels = { "0 合成", "1 固有色", "2 世界法线", "3 主灯漫反射", "4 间接漫反射", "5 直接镜面", "6 环境反射", "7 真实阴影" };
        private bool CanDisplay => Application.isPlaying && showPanel && isActiveAndEnabled && (hybrid == null ||
            hybrid.OwnsActiveScene && hybrid.gameObject.scene == gameObject.scene);

        public void SetExpanded(bool value)
        { expanded = value; if (!value) ReleaseInput(); RegisterRegions(CanDisplay && focusAllowed); }
        public void SetLitFacePercent(float percent)
        { var s = comparison == null ? null : comparison.SessionSettings; if (s != null) comparison.SetSessionAdjustments(Percent(percent), s.backFaceDarkening); }
        public void SetBackFacePercent(float percent)
        { var s = comparison == null ? null : comparison.SessionSettings; if (s != null) comparison.SetSessionAdjustments(s.litFaceBoost, Percent(percent)); }
        public void RestoreOriginalC()
        { if (comparison != null) { comparison.RestoreOriginalCLive(); SyncText(); } }
        public void ApplyLookPreset(int index)
        {
            if (comparison == null || comparison.lookPresets == null || index < 0 || index >= comparison.lookPresets.Length) return;
            var look = comparison.lookPresets[index];
            if (look != null && !look.developmentOnly && comparison.ApplyLook(look)) SyncText();
        }
        static float Percent(float percent) => float.IsNaN(percent) || float.IsInfinity(percent) ? 0 : Mathf.Round(Mathf.Clamp(percent, 0, 50)) / 100;

        // 单项档位是相对C0的绝对目标，保留另一项；不反复累乘。
        public void ApplyPreset(VoxelSurfacePreset preset)
        {
            if (comparison == null) return;
            var s = comparison.SessionSettings; if (s == null) return;
            switch (preset)
            {
                case VoxelSurfacePreset.OriginalC0: comparison.ResetSessionToC0(); break;
                case VoxelSurfacePreset.LitPlusOne: comparison.SetSessionAdjustments(.1f, s.backFaceDarkening); break;
                case VoxelSurfacePreset.LitPlusTwo: comparison.SetSessionAdjustments(.2f, s.backFaceDarkening); break;
                case VoxelSurfacePreset.BackMinusOne: comparison.SetSessionAdjustments(s.litFaceBoost, .1f); break;
                case VoxelSurfacePreset.BackMinusTwo: comparison.SetSessionAdjustments(s.litFaceBoost, .2f); break;
                case VoxelSurfacePreset.Balanced: comparison.SetSessionAdjustments(.15f, .1f); break;
            }
            SyncText();
        }
        void Update()
        {
            if (!CanDisplay || !focusAllowed)
            {
                ReleaseInput();
                return;
            }
            RegisterRegions(true);
            var pointer = Pointer.current;
            var mouse = pointer == null ? new Vector2(-1, -1) : pointer.position.ReadValue();
            bool hover = PanelRect.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
            bool pressed = pointer != null && pointer.press.isPressed;
            if (hover && pressed) dragging = true;
            if (!pressed) dragging = false;
            if (captured && (capturedCoordinator != coordinator || capturedMap != map)) Capture(false);
            Capture(hover || dragging || expanded && numericSelected);
        }
        void RegisterRegions(bool add)
        {
            if (!add || regionCoordinator != coordinator)
            {
                foreach (var input in registeredInputs) if (input != null) input.RemovePointerRegion(this);
                registeredInputs.Clear(); regionCoordinator = null;
            }
            if (!add || coordinator == null) return;
            if (regionCoordinator == null)
            {
                regionCoordinator = coordinator;
                foreach (var actor in coordinator.Characters)
                    if (actor != null) { var input = actor.GetComponent<CharacterInputHandler>(); if (input != null) registeredInputs.Add(input); }
            }
            foreach (var input in registeredInputs) if (input != null) input.RegisterPointerRegion(this, PanelRect);
        }
        void Capture(bool value)
        {
            if (value == captured) return;
            if (!value)
            {
                if (capturedCoordinator != null) capturedCoordinator.SetInputCapture(this, false);
                if (capturedMap != null) capturedMap.SetUiCameraCapture(this, false);
                capturedCoordinator = null; capturedMap = null; captured = false; return;
            }
            capturedCoordinator = coordinator; capturedMap = map;
            if (capturedCoordinator != null) capturedCoordinator.SetInputCapture(this, true);
            if (capturedMap != null) capturedMap.SetUiCameraCapture(this, true);
            captured = true;
        }

        void OnGUI()
        {
            if (!CanDisplay) return;
            if (wrappingLabel == null) wrappingLabel = new GUIStyle(GUI.skin.label) { wordWrap = true };
            var area = PanelRect;
            var focused = GUI.GetNameOfFocusedControl();
            if (Event.current.type == EventType.MouseDown && !area.Contains(Event.current.mousePosition) && focused.StartsWith("VoxelFace", StringComparison.Ordinal)) GUI.FocusControl("");
            GUILayout.BeginArea(area, GUI.skin.box);
            if (GUILayout.Button((expanded ? "▼ " : "▶ ") + (hybrid == null ? "体素受光" : "3D 受光"), GUILayout.Height(25))) SetExpanded(!expanded);
            if (expanded) { scroll = GUILayout.BeginScrollView(scroll); DrawBody(); GUILayout.EndScrollView(); }
            GUILayout.EndArea();
            numericSelected = expanded && GUI.GetNameOfFocusedControl().StartsWith("VoxelFace", StringComparison.Ordinal);
            var e = Event.current;
            if (area.Contains(e.mousePosition) && (e.type == EventType.MouseDown || e.type == EventType.MouseUp || e.type == EventType.ScrollWheel)) e.Use();
        }
        void DrawBody()
        {
            if (comparison == null) { GUILayout.Label("未接线体素比较组件。", wrappingLabel); return; }
            bool previous = GUI.enabled;
            GUI.enabled = previous && comparison.isActiveAndEnabled;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("A 原版")) comparison.ApplyMode(VoxelSurfaceComparisonMode.Original);
            if (GUILayout.Button("B 校准")) comparison.ApplyMode(VoxelSurfaceComparisonMode.Calibrated);
            if (GUILayout.Button("C 轻分面")) comparison.ApplyMode(VoxelSurfaceComparisonMode.Faceted);
            GUILayout.EndHorizontal();
            if (hybrid != null)
            {
                DrawHybridBody(previous);
                return;
            }
            if (comparison.originalCLiveProfile != null)
            {
                GUILayout.Label("材质风格 · 同位置比较（独立于环境融合）", wrappingLabel);
                if (GUILayout.Button("原 C")) RestoreOriginalC();
                if (comparison.lookPresets != null)
                    for (int i = 0; i < comparison.lookPresets.Length; ++i)
                    {
                        var look = comparison.lookPresets[i];
                        if (look != null && !look.developmentOnly && GUILayout.Button(look.label)) ApplyLookPreset(i);
                    }
                GUILayout.Label(comparison.ActiveLookLabel + " · " + comparison.PreviewState, wrappingLabel);
                GUILayout.Label("旧候选只换旧样块；木屋候选另含明确木/瓦/石槽。地形、草木、水保留固有配色。", wrappingLabel);
            }
            var settings = comparison.SessionSettings;
            bool activeC = comparison.mode == VoxelSurfaceComparisonMode.Faceted && settings != null;
            GUILayout.Label(activeC ? "C独立会话 · 两项0只复位明暗，原C由上方入口恢复" : "C参数暂不应用（A/B保持原响应）", wrappingLabel);
            GUI.enabled = previous && comparison.isActiveAndEnabled && activeC;
            if (settings != null)
            {
                DrawPercent("亮面增强", "VoxelFaceLit", settings.litFaceBoost, ref litText, SetLitFacePercent);
                DrawPercent("背光压暗", "VoxelFaceBack", settings.backFaceDarkening, ref backText, SetBackFacePercent);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("仅亮面 +1")) ApplyPreset(VoxelSurfacePreset.LitPlusOne);
            if (GUILayout.Button("仅亮面 +2")) ApplyPreset(VoxelSurfacePreset.LitPlusTwo);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("仅背光 −1")) ApplyPreset(VoxelSurfacePreset.BackMinusOne);
            if (GUILayout.Button("仅背光 −2")) ApplyPreset(VoxelSurfacePreset.BackMinusTwo);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("恢复原 C0")) ApplyPreset(VoxelSurfacePreset.OriginalC0);
            if (GUILayout.Button("均衡候选")) ApplyPreset(VoxelSurfacePreset.Balanced);
            GUILayout.EndHorizontal();
            if (comparison.saveLookTarget != null && GUILayout.Button("读取已存完整候选")) { comparison.ApplyLook(comparison.saveLookTarget); SyncText(); }
            if (comparison.ActiveLook == null && comparison.saveCandidateProfile != null && GUILayout.Button("读取旧响应候选 Profile")) { comparison.LoadSessionFromProfile(comparison.saveCandidateProfile); SyncText(); }
            GUILayout.Label("当前Profile：" + (comparison.SessionSourceProfile == null ? "未配置" : comparison.SessionSourceProfile.name) +
                "\n统一受光：" + comparison.BindingCount + " 对象（保留自身配色 " + comparison.LightingOnlyBindingCount + "）" +
                "\n候选换色：" + comparison.MappedRendererCount + " 对象 · 不接管2D", wrappingLabel);
            GUI.enabled = GUI.enabled && Application.isEditor;
            if (GUILayout.Button(comparison.ActiveLook == null ? "保存为候选 Profile" : "保存当前候选（材质＋响应）")) comparison.RequestSaveCandidate();
            if (GUILayout.Button("显式设为本对象集默认")) comparison.RequestSetBindingDefault();
            GUI.enabled = previous;
            GUILayout.Label(comparison.SaveStatus, wrappingLabel);
            if (!string.IsNullOrEmpty(comparison.LastSavePath)) GUILayout.Label(comparison.LastSavePath, wrappingLabel);
            GUILayout.Label(comparison.Status, wrappingLabel);
            if (settings != null)
            {
                GUILayout.Label("高级只读：分面 " + settings.mainShape.ToString("0.00") + " · GI " + settings.indirectDiffuse.ToString("0.00") + " · 环境反射 " + settings.environmentSpecular.ToString("0.00"), wrappingLabel);
                GUI.enabled = false; GUILayout.SelectionGrid(Mathf.Clamp(settings.diagnostic, 0, 7), DiagnosticLabels, 2, GUILayout.Height(88)); GUI.enabled = previous;
            }
        }

        private void DrawHybridBody(bool wasEnabled)
        {
            string mode = comparison.mode switch
            {
                VoxelSurfaceComparisonMode.Original => "A 原版",
                VoxelSurfaceComparisonMode.Calibrated => "B 校准",
                _ => "C 轻分面"
            };
            GUILayout.Label(hybrid.PresetLabel + (hybrid.HasUnsavedChanges ? " · 有未保存调整" : "") +
                "  ·  " + mode + "  ·  " + comparison.BindingCount + " 个三维对象", wrappingLabel);
            if (GUILayout.Button("恢复本场冷蓝参考预设")) { hybrid.RestoreReference(); SyncText(); }
            var settings = comparison.SessionSettings;
            bool activeC = settings != null && comparison.mode == VoxelSurfaceComparisonMode.Faceted;
            if (activeC)
            {
                DrawPercent("亮面增强", "VoxelFaceLit", settings.litFaceBoost, ref litText, SetLitFacePercent);
                DrawPercent("背光压暗", "VoxelFaceBack", settings.backFaceDarkening, ref backText, SetBackFacePercent);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("原 C 响应")) RestoreOriginalC();
            if (GUILayout.Button("技术 C0 响应")) { RestoreOriginalC(); ApplyPreset(VoxelSurfacePreset.OriginalC0); }
            GUILayout.EndHorizontal();
            var light = hybrid.Lighting;
            if (light != null)
            {
                var bridge = hybrid.LightBridge;
                string key = hybrid.LightContextReady ? (bridge.KeyValid ? "主灯已发布" : "主灯未进入本帧") : "等待相机灯光";
                string fill = hybrid.LightContextReady && bridge.FillIndex >= 0 ? "补光 #" + bridge.FillIndex : "无当前补光";
                GUILayout.Label(key + " · " + fill, wrappingLabel);
                bool manual = GUILayout.Toggle(light.manualSun, "手调主灯方向");
                bool changed = manual != light.manualSun;
                light.manualSun = manual;
                if (manual)
                {
                    changed |= DrawSlider("主灯方位（度）", ref light.sunAzimuth, 0, 359);
                    changed |= DrawSlider("主灯高度（度）", ref light.sunElevation, -30, 89);
                }
                changed |= DrawSlider("主灯强度", ref light.sunIntensity, 0, 3);
                changed |= DrawSlider("补光倍率", ref light.fillIntensity, 0, 3);
                changed |= DrawSlider("环境底光", ref light.ambientIntensity, 0, 3);
                changed |= DrawSlider("阴影强度", ref light.shadowStrength, 0, 1);
                if (changed) hybrid.SetLighting(light);
            }
            var candidate = comparison.saveLookTarget;
            GUILayout.Label("保存目标 · " + (candidate == null ? "未绑定" : candidate.name), wrappingLabel);
            GUI.enabled = wasEnabled && comparison.isActiveAndEnabled && candidate != null && candidate.hybridLighting?.dayCycle != null;
            if (GUILayout.Button("读取本场候选")) { hybrid.ApplyPreset(candidate); SyncText(); }
            GUI.enabled = wasEnabled && comparison.isActiveAndEnabled && Application.isEditor && activeC && light != null && candidate != null;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存本场候选")) comparison.RequestSaveCandidate();
            if (GUILayout.Button("设为本场默认")) comparison.RequestSetBindingDefault();
            GUILayout.EndHorizontal();
            GUI.enabled = wasEnabled;
            GUILayout.Label(comparison.SaveStatus, wrappingLabel);
        }

        private static bool DrawSlider(string label, ref float value, float minimum, float maximum)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(108));
            float next = GUILayout.HorizontalSlider(value, minimum, maximum);
            GUILayout.Label(value.ToString("0.00", CultureInfo.InvariantCulture), GUILayout.Width(50));
            GUILayout.EndHorizontal();
            if (Mathf.Approximately(next, value)) return false;
            value = next;
            return true;
        }
        void DrawPercent(string label, string control, float value, ref string text, Action<float> set)
        {
            float percent = value * 100;
            GUILayout.Label(label + "  " + percent.ToString("0") + "%");
            GUILayout.BeginHorizontal();
            float next = Mathf.Round(GUILayout.HorizontalSlider(percent, 0, 50));
            if (Mathf.Abs(next - percent) > .1f) { set(next); text = next.ToString("0", CultureInfo.InvariantCulture); }
            if (GUI.GetNameOfFocusedControl() != control) text = percent.ToString("0", CultureInfo.InvariantCulture);
            GUI.SetNextControlName(control);
            string edit = GUILayout.TextField(text, 4, GUILayout.Width(42));
            if (edit != text)
            { text = edit; if (float.TryParse(edit, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) { set(parsed); text = (Percent(parsed) * 100).ToString("0", CultureInfo.InvariantCulture); } }
            GUILayout.Label("%", GUILayout.Width(16)); GUILayout.EndHorizontal();
        }
        void SyncText()
        { var s = comparison == null ? null : comparison.SessionSettings; if (s != null) { litText = (s.litFaceBoost * 100).ToString("0"); backText = (s.backFaceDarkening * 100).ToString("0"); } }
        void OnEnable() => SceneManager.activeSceneChanged += ActiveSceneChanged;
        void OnApplicationFocus(bool value) { focusAllowed = value; if (!value) ReleaseInput(); }
        void OnDisable() { SceneManager.activeSceneChanged -= ActiveSceneChanged; ReleaseInput(); }
        void OnDestroy() => ReleaseInput();

        private void ActiveSceneChanged(Scene before, Scene after)
        {
            if (hybrid != null && !CanDisplay) ReleaseInput();
        }

        private void ReleaseInput()
        {
            dragging = false;
            numericSelected = false;
            Capture(false);
            if (regionCoordinator != null || registeredInputs.Count > 0) RegisterRegions(false);
        }
    }
}
