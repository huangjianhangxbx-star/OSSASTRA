using System.Collections;
using Ossastra.Characters.Rendering;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    public sealed partial class SideViewOSLightControls
    {
        public enum DarkPreview { Scene, Dim, Dark, Left, Right, Walk }

        private static readonly string[] DarkScenes = { "正常", "微光", "黑暗", "左灯", "右灯" };
        private static readonly string[] DarkLampGroups = { "角色", "世界", "两者" };
        private const int PreviewCropSize = 136;

        private DarkPreview darkPreview;
        private SideViewAceLightGroups previewLampGroups = SideViewAceLightGroups.Character;
        private bool darkToolsExpanded = true, samplingToolsExpanded;
        private Coroutine previewCapture;
        private readonly Texture2D[] nativeCrops = new Texture2D[2];
        private readonly string[] nativeCropLabels = new string[2];
        private int normalComparisonActor = -1;
        private bool normalComparisonEnabled, ownsNormalFreeze, ownsNormalInspection;
        private int nativeCropActor = -1;
        private Vector2Int nativeCropResolution;

        public bool SetDarkPreview(DarkPreview mode, SideViewAceLightGroups groups = SideViewAceLightGroups.Character)
        {
            if (mode == DarkPreview.Scene)
            {
                SetLightMode(0);
                return true;
            }

            if ((uint)mode > (uint)DarkPreview.Walk || !IsSelectedSourceLook ||
                (groups != SideViewAceLightGroups.Character && groups != SideViewAceLightGroups.World &&
                 groups != SideViewAceLightGroups.Both)) return false;
            var owner = comparison.LightMapOwner;
            if (!owner || !characters.actors[slot]) return false;

            SetLightMode(0);
            darkPreview = mode;
            previewLampGroups = groups;
            bool walk = mode == DarkPreview.Walk;
            bool hasLamp = walk || mode == DarkPreview.Left || mode == DarkPreview.Right;
            if (hasLamp)
            {
                EnsureTestLamp(owner);
                var lamp = testLamp[0];
                if (walk)
                {
                    lamp.ConfigureWalkPreviewLamp();
                    // Anchor once in world space. The side-lamp modes follow ActorCenter instead.
                    lamp.transform.position = ActorCenter;
                }
                else lamp.ConfigureComparisonLamp(groups);
                lamp.enabled = true;
                PositionTestLamp();
            }

            float level = mode == DarkPreview.Dark || walk ? 0f : .25f;
            var ambient = new Color(level, level, level, 1f);
            owner.SetPreviewLights(hasLamp ? testLamp : System.Array.Empty<SideViewAceLight>(),
                ambient, keepWorldLights: !hasLamp || walk);
            return true;
        }

        private bool IsSelectedSourceLook => !experiment && Available && comparison.IsOSLightCandidate &&
            profiles[slot] && characters.GetCandidateLook(slot) == SideViewActorLook.DNew;

        public bool SetActorLightResponse(int actorSlot, float response, float floor)
        {
            if (!CanEditSource(actorSlot) || float.IsNaN(response) || float.IsNaN(floor)) return false;
            var look = profiles[actorSlot].newLook;
            look.lightResponse = Mathf.Clamp01(response);
            look.readabilityFloor = Mathf.Clamp01(floor);
            ActorChanged(actorSlot);
            return true;
        }

        public bool SetActorDimColorProtection(int actorSlot, bool enabled)
        {
            if (!CanEditSource(actorSlot)) return false;
            profiles[actorSlot].newLook.protectDimColor = enabled;
            ActorChanged(actorSlot);
            return true;
        }

        public bool SetActorSampling(int actorSlot, bool trilinear, float lodBias)
        {
            if (!CanEditSource(actorSlot) || float.IsNaN(lodBias)) return false;
            var look = profiles[actorSlot].newLook;
            look.trilinear = trilinear;
            look.lodBias = Mathf.Clamp(lodBias, -1f, 0f);
            ActorChanged(actorSlot);
            return true;
        }

        private bool CanEditSource(int actorSlot) => !experiment && Available && characters &&
            (uint)actorSlot < profiles.Length && profiles[actorSlot];

        private void DrawNormalComparison()
        {
            if (!IsSelectedSourceLook) return;
            if (normalComparisonActor != slot)
            {
                if (characters.TryGetCandidateNormalMap(slot, out _, out _) && GUILayout.Button("开始法线对照"))
                    BeginNormalComparison();
                return;
            }

            if (characters.TryGetCandidateNormalMap(slot, out var texture, out var strength))
                GUILayout.Label($"法线 · {texture.name} · {strength:0.##}");
            else GUILayout.Label("当前材质未启用法线");
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(normalComparisonEnabled ? "法线开 · 切换" : "法线关 · 切换"))
                {
                    normalComparisonEnabled = !normalComparisonEnabled;
                    characters.SetCandidateNormalComparison(slot, true, normalComparisonEnabled);
                }
                if (GUILayout.Button(darkPreview == DarkPreview.Left ? "换右灯" : "换左灯"))
                {
                    darkPreview = darkPreview == DarkPreview.Left ? DarkPreview.Right : DarkPreview.Left;
                    PositionTestLamp();
                }
                if (GUILayout.Button("结束对照")) SetLightMode(0);
            }
        }

        private void BeginNormalComparison()
        {
            if (!SetDarkPreview(DarkPreview.Left, SideViewAceLightGroups.Character)) return;

            normalComparisonActor = slot;
            normalComparisonEnabled = true;
            characters.SetCandidateNormalComparison(slot, true, true);
            bool wasFrozen = comparisonFrozen;
            if (!wasFrozen && !held && follow && follow.enabled)
            {
                InspectActor();
                CenterInspectionCamera();
                ownsNormalInspection = true;
            }
            SetComparisonFrozen(true);
            ownsNormalFreeze = !wasFrozen && comparisonFrozen;
        }

        private void ClearNormalComparison()
        {
            if (normalComparisonActor < 0) return;
            if (characters) characters.SetCandidateNormalComparison(normalComparisonActor, false, true);
            normalComparisonActor = -1;
            if (ownsNormalFreeze) SetComparisonFrozen(false);
            if (ownsNormalInspection) ReleaseCamera();
            ownsNormalFreeze = ownsNormalInspection = false;
        }

        private void DrawDarkTools(SideViewOSLightSettings.SourceLook look)
        {
            darkToolsExpanded = GUILayout.Toggle(darkToolsExpanded,
                darkToolsExpanded ? "▾ 暗场受光" : "▸ 暗场受光", GUI.skin.button);
            if (!darkToolsExpanded) return;

            var owner = comparison.LightMapOwner;
            using (new GUIEnabledScope(owner && characters.actors[slot]))
            {
                int shown = darkPreview == DarkPreview.Walk ? -1 : (int)darkPreview;
                int selected = GUILayout.Toolbar(shown, DarkScenes);
                if (selected >= 0 && selected != shown) SetDarkPreview((DarkPreview)selected, previewLampGroups);

                bool walk = darkPreview == DarkPreview.Walk;
                if (GUILayout.Button(walk ? "把试灯移到当前位置" : "从亮走到暗"))
                {
                    if (comparisonFrozen) SetComparisonFrozen(false);
                    SetDarkPreview(DarkPreview.Walk);
                }

                if (darkPreview == DarkPreview.Walk && testLamp != null && testLamp[0])
                {
                    float distance = ActorCenter.x - testLamp[0].transform.position.x;
                    GUILayout.Label($"固定角色灯 · 向右走出光区（{distance:0.0} / {testLamp[0].Size.x * .5f:0.0}）");
                }
                else if (darkPreview == DarkPreview.Left || darkPreview == DarkPreview.Right)
                {
                    int group = previewLampGroups == SideViewAceLightGroups.Character ? 0 :
                        previewLampGroups == SideViewAceLightGroups.World ? 1 : 2;
                    int selectedGroup = GUILayout.Toolbar(group, DarkLampGroups);
                    if (selectedGroup != group)
                        SetDarkPreview(darkPreview, selectedGroup == 0 ? SideViewAceLightGroups.Character :
                            selectedGroup == 1 ? SideViewAceLightGroups.World : SideViewAceLightGroups.Both);
                    GUILayout.Label("局部光图使用所选灯组的试灯");
                }
                else if (darkPreview != DarkPreview.Scene)
                    GUILayout.Label("角色环境光临时降低 · 世界沿用场景灯");
                else if (owner)
                    GUILayout.Label(lightMode == 0 ? $"场景局部灯 · {owner.CharacterLightsInRange(ActorCenter)} 盏照到角色中心" : "光源 · 角色试灯");
            }

            look.lightResponse = Field("光照响应", look.lightResponse, 0f, 1f);
            look.readabilityFloor = Field("最低可读度", look.readabilityFloor, 0f, 1f);
            look.protectDimColor = GUILayout.Toggle(look.protectDimColor, "微光保色（仅角色）");
            if (darkPreview != DarkPreview.Scene && GUILayout.Button("恢复当前场景灯光"))
                SetDarkPreview(DarkPreview.Scene);
        }

        private void DrawSamplingTools(SideViewOSLightSettings.SourceLook look)
        {
            samplingToolsExpanded = GUILayout.Toggle(samplingToolsExpanded,
                samplingToolsExpanded ? "▾ 线稿与采样" : "▸ 线稿与采样", GUI.skin.button);
            if (!samplingToolsExpanded) return;

            look.trilinear = GUILayout.Toolbar(look.trilinear ? 1 : 0, SamplingChoices) == 1;
            if (look.trilinear) look.lodBias = Field("细节偏移", look.lodBias, -1f, 0f);
            GUILayout.Label(characters.GetCandidateSamplingStatus(slot));

            var view = comparison.GetComponent<Camera>();
            if (!view) return;
            GUILayout.Label($"游戏输出 {view.pixelWidth} × {view.pixelHeight}");
            using (new GUIEnabledScope(comparisonFrozen && previewCapture == null && characters.actors[slot]))
            {
                if (GUILayout.Button(look.trilinear ? "抓取候选原生像素" : "抓取原样原生像素"))
                {
                    previewCapture = StartCoroutine(CaptureNativeCrop(view, slot, look.trilinear ? 1 : 0));
                }
            }
            if (!comparisonFrozen) GUILayout.Label("固定当前姿态与镜头后可抓取两档对照");

            using (new GUILayout.HorizontalScope())
            {
                for (int i = 0; i < nativeCrops.Length; ++i)
                {
                    using (new GUILayout.VerticalScope(GUILayout.Width(PreviewCropSize)))
                    {
                        GUILayout.Label(nativeCropLabels[i] ?? SamplingChoices[i]);
                        Rect rect = GUILayoutUtility.GetRect(PreviewCropSize, PreviewCropSize,
                            GUILayout.ExpandWidth(false));
                        if (nativeCrops[i]) GUI.DrawTexture(rect, nativeCrops[i]);
                        else GUI.Box(rect, "待抓取");
                    }
                }
            }
        }

        private static readonly string[] SamplingChoices = { "原样", "候选 A" };

        private IEnumerator CaptureNativeCrop(Camera view, int actorSlot, int index)
        {
            // Wait for a complete frame with the panel out of the crop and the material applied.
            yield return null;
            yield return new WaitForEndOfFrame();
            previewCapture = null;
            if (!view || !comparisonFrozen || actorSlot != slot || !IsSelectedSourceLook) yield break;
            var point = view.WorldToScreenPoint(ActorCenter);
            if (point.z <= 0f || point.x < 0f || point.x >= Screen.width || point.y < 0f || point.y >= Screen.height)
            {
                notice = "所选角色不在当前游戏视口内";
                yield break;
            }

            var frame = ScreenCapture.CaptureScreenshotAsTexture();
            if (!frame) yield break;
            try
            {
                int width = Mathf.Min(PreviewCropSize, frame.width);
                int height = Mathf.Min(PreviewCropSize, frame.height);
                int x = Mathf.Clamp(Mathf.RoundToInt(point.x) - width / 2, 0, frame.width - width);
                int y = Mathf.Clamp(Mathf.RoundToInt(point.y) - height / 2, 0, frame.height - height);
                var crop = new Texture2D(width, height, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
                crop.SetPixels(frame.GetPixels(x, y, width, height));
                crop.Apply(false, true);
                if (nativeCrops[index]) Destroy(nativeCrops[index]);
                nativeCrops[index] = crop;
                nativeCropLabels[index] = index == 0 ? "原样 · 1:1" : "候选 A · 1:1";
                nativeCropActor = actorSlot;
                nativeCropResolution = new Vector2Int(Screen.width, Screen.height);
            }
            finally { Destroy(frame); }
        }

        private void ClearNativeCrops()
        {
            if (previewCapture != null)
            {
                StopCoroutine(previewCapture);
                previewCapture = null;
            }
            for (int i = 0; i < nativeCrops.Length; ++i)
            {
                if (nativeCrops[i]) Destroy(nativeCrops[i]);
                nativeCrops[i] = null;
                nativeCropLabels[i] = null;
            }
            nativeCropActor = -1;
        }

        private readonly struct GUIEnabledScope : System.IDisposable
        {
            private readonly bool previous;
            public GUIEnabledScope(bool enabled)
            {
                previous = GUI.enabled;
                GUI.enabled = previous && enabled;
            }
            public void Dispose() => GUI.enabled = previous;
        }
    }
}
