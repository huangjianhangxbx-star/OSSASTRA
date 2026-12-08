using Ossastra.Characters;
using Ossastra.Characters.Rendering;
using System.Collections.Generic;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace Ossastra.WorldRendering.SideView
{
    // 接入现有比较面板；保存动作明确区分角色配置与共同成片配置。
    public sealed partial class SideViewOSLightControls : MonoBehaviour
    {
        private const string ResourceFolder = "OSLightCandidate/";
        private const string AssetFolder = "Assets/OSSASTRA/SideView/Resources/OSLightCandidate";
        private static SideViewOSLightSettings shared;
        private static SideViewOSLightSettings blueSession, freyciaSession;
        private static SideViewOSLightControls freezeOwner;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            // 禁用 Domain Reload 时仍从上次明确保存的候选重新开始。
            ClearSession();
            Application.quitting -= ClearSession;
            Application.quitting += ClearSession;
        }

        private static void ClearSession()
        {
            if (freezeOwner) freezeOwner.SetComparisonFrozen(false);
            freezeOwner = null;
            if (shared) Destroy(shared);
            if (blueSession) Destroy(blueSession);
            if (freyciaSession) Destroy(freyciaSession);
            shared = blueSession = freyciaSession = null;
        }
        internal static bool SavedHeroLightEnabled => Resources.Load<SideViewOSLightSettings>(ResourceFolder + "World")?.heroLight == true;
        private readonly SideViewOSLightSettings[] profiles = new SideViewOSLightSettings[2];
        private readonly string[] keys = new string[2];
        private readonly uint[] appliedRevisions = new uint[2];
        private SideViewRenderComparison comparison;
        private SideViewCharacterRendering characters;
        private SideViewHybridLighting hybrid;
        private SideViewOSLightSettings hybridWorld;
        private bool experiment;
        internal SideViewOSLightSettings WorldSettings => experiment ? hybridWorld : shared;
        private bool Available => comparison && comparison.isActiveAndEnabled &&
            (!experiment || hybrid != null && hybrid.OwnsActiveScene);
        private SideViewCameraFollow follow;
        private Button select, debug;
        private Font font;
        private bool expanded, held;
        private bool resumeFollow, comparisonFrozen, freezeOwnsCamera;
        private CharacterControlCoordinator capturedInput;
        private float resumeTimeScale;
        private readonly Dictionary<SkeletonAnimation, UpdateMode> frozenPoses = new Dictionary<SkeletonAnimation, UpdateMode>();
        private bool resumeOrthographic;
        private float resumeFov, resumeSize;
        private int slot;
        private int lightMode;
        private bool inspectingActor;
        private float inspectionZ;
        private Vector3 savedViewPosition;
        private SideViewAceLight[] testLamp;
        private static readonly string[] LightModes = { "场景灯", "无局部灯", "左灯", "右灯" };
        private Vector3 ActorCenter => SideViewRenderComparison.PresentedPosition(characters.actors[slot]) + Vector3.up * 1.35f;

        private SideViewBacklight testRegion, testCue;
        private bool cueActive;

        private void EnsureTestLamp(SideViewAceLighting owner)
        {
            if (testLamp != null && testLamp[0]) return;
            var go = new GameObject("OSLight 角色试灯");
            go.transform.SetParent(owner.transform, false);
            testLamp = new[] { go.AddComponent<SideViewAceLight>() };
        }

        private void SetLightMode(int mode)
        {
            ClearNormalComparison();
            var owner = comparison ? comparison.LightMapOwner : null;
            lightMode = mode;
            darkPreview = DarkPreview.Scene;
            if (!owner) return;
            if (mode >= 2)
            {
                EnsureTestLamp(owner);
                testLamp[0].ConfigureComparisonLamp();
            }
            if (mode == 4)
            {
                if (!testRegion)
                {
                    var region = new GameObject("逆光门洞 · 渐变区域");
                    region.transform.SetParent(owner.transform, false);
                    testRegion = region.AddComponent<SideViewBacklight>();
                    testRegion.priority = int.MaxValue;
                    testRegion.lightSource = testLamp[0].transform;
                    testCue = region.AddComponent<SideViewBacklight>();
                    testCue.scope = SideViewBacklight.Scope.Cue;
                    testCue.priority = int.MaxValue;
                    testCue.worldDirection = new Vector2(-1, .65f);
                    // 调试按钮在固定姿态时也要立即生效。
                    testCue.fadeSeconds = 0f;
                }
                testRegion.transform.position = ActorCenter;
                testLamp[0].transform.position = ActorCenter + new Vector3(2.4f, 1.8f, 0);
            }
            if (testRegion)
            {
                testCue.EndCue();
                testCue.enabled = false;
                testRegion.enabled = mode == 4;
                testRegion.gameObject.SetActive(mode == 4);
                cueActive = false;
            }
            if (testLamp != null) testLamp[0].enabled = mode >= 2;
            owner.SetPreviewLights(mode == 0 ? null : mode == 1 ? System.Array.Empty<SideViewAceLight>() : testLamp);
            PositionTestLamp();
        }

        private void PositionTestLamp()
        {
            bool left = lightMode == 2 || darkPreview == DarkPreview.Left;
            bool right = lightMode == 3 || darkPreview == DarkPreview.Right;
            if ((left || right) && characters.actors[slot] && testLamp != null && testLamp[0])
                testLamp[0].transform.position = ActorCenter + new Vector3(left ? -2.4f : 2.4f, .4f, 0);
        }

        private void LateUpdate()
        {
            if (Available && inspectingActor && held && !comparisonFrozen && characters.actors[slot])
                CenterInspectionCamera();
            if (darkPreview != DarkPreview.Scene && (!expanded || !IsSelectedSourceLook))
                SetLightMode(0);
            if (lightMode == 0 && darkPreview == DarkPreview.Scene) return;
            if (!expanded || !Available || !comparison.IsOSLightCandidate ||
                !characters.actors[slot]) SetLightMode(0);
            else PositionTestLamp();
        }
        private string notice;
        private Vector2 scroll;
        public static SideViewOSLightControls Attach(SideViewRenderComparison comparison, Text statusLabel, Component blue, Component freycia)
        {
            var controls = comparison.GetComponent<SideViewOSLightControls>();
            if (controls) return controls;
            controls = comparison.gameObject.AddComponent<SideViewOSLightControls>();
            controls.comparison = comparison;
            controls.characters = comparison.GetComponent<SideViewCharacterRendering>();
            controls.follow = comparison.GetComponent<SideViewCameraFollow>();
            controls.hybrid = comparison.GetComponent<SideViewHybridLighting>();
            controls.experiment = controls.hybrid != null;
            if (controls.experiment) controls.hybridWorld = Load("World");
            else if (!shared) shared = Load("World");
            for (int i = 0; i < 2 && i < controls.characters.actors.Length; ++i)
            {
                var actor = controls.characters.actors[i];
                if (!actor) continue;
                bool isBlue = blue && blue.transform.IsChildOf(actor.transform);
                bool isFreycia = freycia && freycia.transform.IsChildOf(actor.transform);
                if (isBlue == isFreycia) continue;
                controls.keys[i] = isBlue ? "Blue" : "Freycia";
                if (controls.experiment) controls.profiles[i] = Load(controls.keys[i]);
                else
                {
                    if (isBlue && !blueSession) blueSession = Load("Blue");
                    if (isFreycia && !freyciaSession) freyciaSession = Load("Freycia");
                    controls.profiles[i] = isBlue ? blueSession : freyciaSession;
                }
                controls.Apply(i);
            }
            if (!statusLabel) return controls;
            controls.font = statusLabel.font;
            var row = statusLabel.transform.parent;
            ConfigureRecipeButtons(row, comparison);
            controls.select = controls.MakeButton(row, "SelectD", controls.experiment ? "D  OSLight" : "D-New  OSLight",
                0, -20, comparison.SelectOSLight);
            controls.debug = controls.MakeButton(row, "OSLightDebug", "渲染调试", 158, -20, controls.TogglePanel);
            controls.debug.gameObject.SetActive(false);
            return controls;
        }

        // 旧横版场景已序列化 A/B/C 的按钮，运行时收口入口，无需重存场景。
        private static void ConfigureRecipeButtons(Transform row, SideViewRenderComparison comparison)
        {
            foreach (var button in row.GetComponentsInChildren<Button>(true))
            {
                for (int i = 0; i < button.onClick.GetPersistentEventCount(); ++i)
                {
                    if (button.onClick.GetPersistentTarget(i) != comparison) continue;
                    switch (button.onClick.GetPersistentMethodName(i))
                    {
                        case nameof(SideViewRenderComparison.SelectLegacy):
                        case nameof(SideViewRenderComparison.SelectAce):
                            button.gameObject.SetActive(false);
                            break;
                        case nameof(SideViewRenderComparison.SelectSilksong):
                            ((RectTransform)button.transform).anchoredPosition = new Vector2(-158, -20);
                            break;
                    }
                }
            }
        }

        private Button MakeButton(Transform parent, string name, string title, float x, float y, UnityEngine.Events.UnityAction click)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(148, 32);
            var bg = go.GetComponent<Image>();
            bg.color = new Color(.10f,.16f,.18f,.96f);
            var button = go.GetComponent<Button>();
            button.targetGraphic = bg;
            button.onClick.AddListener(click);
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(rect,false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.font = font;
            label.fontSize = 15;
            label.alignment = TextAnchor.MiddleCenter;
            label.text = title;
            label.raycastTarget = false;
            return button;
        }

        private static SideViewOSLightSettings Load(string key)
        {
            var asset = Resources.Load<SideViewOSLightSettings>(ResourceFolder + key);
            var instance = asset ? Instantiate(asset) : ScriptableObject.CreateInstance<SideViewOSLightSettings>();
            instance.hideFlags = HideFlags.DontSave;
#if !UNITY_EDITOR
            if (PlayerPrefs.HasKey(ResourceFolder + key))
                JsonUtility.FromJsonOverwrite(PlayerPrefs.GetString(ResourceFolder + key), instance);
#endif
            instance.newLook ??= new SideViewOSLightSettings.SourceLook();
            return instance;
        }

        public bool SelectActorLook(int actorSlot, SideViewActorLook mode)
        {
            if (experiment || !Available || !characters || (uint)actorSlot >= profiles.Length || !profiles[actorSlot] ||
                mode != SideViewActorLook.DNew) return false;
            slot = actorSlot;
            ActorChanged(slot);
            comparison.SelectOSLight();
            return true;
        }

        public bool RestoreActorCandidate(int actorSlot)
        {
            if (experiment || (uint)actorSlot >= profiles.Length || !profiles[actorSlot]) return false;
            var saved = Load(keys[actorSlot]);
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(saved), profiles[actorSlot]);
            Destroy(saved);
            ActorChanged(actorSlot);
            notice = "已恢复 " + ActorName(actorSlot) + " 上次保存的角色配置";
            return true;
        }

        public bool SaveSelectedActorCandidate(int actorSlot)
        {
            if (actorSlot < 0 || actorSlot >= profiles.Length || !profiles[actorSlot]) return false;
            return Save(keys[actorSlot], profiles[actorSlot]);
        }

        public bool SaveSharedCandidate() => WorldSettings && Save("World", WorldSettings);

        private bool Save(string key, SideViewOSLightSettings source)
        {
            if (experiment)
            {
                notice = "实验场 OSLight 仅供预览。三维方案在「3D 受光」中保存。";
                return false;
            }
#if UNITY_EDITOR
            string parent = "Assets/OSSASTRA/SideView";
            foreach (string folder in new[] { "Resources", "OSLightCandidate" })
            {
                if (!UnityEditor.AssetDatabase.IsValidFolder(parent + "/" + folder))
                    UnityEditor.AssetDatabase.CreateFolder(parent, folder);
                parent += "/" + folder;
            }
            string path = AssetFolder + "/" + key + ".asset";
            var dest = UnityEditor.AssetDatabase.LoadAssetAtPath<SideViewOSLightSettings>(path);
            if (!dest && UnityEditor.AssetDatabase.LoadMainAssetAtPath(path)) { notice = "保存失败，路径已有其他资产"; return false; }
            if (!dest)
            {
                dest = Instantiate(source);
                dest.hideFlags = HideFlags.None;
                UnityEditor.AssetDatabase.CreateAsset(dest, path);
            }
            else JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), dest);
            UnityEditor.EditorUtility.SetDirty(dest);
            UnityEditor.AssetDatabase.SaveAssetIfDirty(dest);
#else
            PlayerPrefs.SetString(ResourceFolder + key, JsonUtility.ToJson(source));
            PlayerPrefs.Save();
#endif
            notice = "已保存 " + key;
            return true;
        }

        private void ActorChanged(int i)
        {
            ++profiles[i].revision;
            Apply(i);
        }

        private void Apply(int i)
        {
            var p = profiles[i];
            appliedRevisions[i] = p.revision;
            var mode = experiment ? SideViewActorLook.DCurrent : SideViewActorLook.DNew;
            var source = p.newLook;
            characters.SetCandidateLook(i, mode, source.environmentEnabled, source.highlightEnabled);
            characters.SetCandidateLightResponse(i, source.lightResponse, source.readabilityFloor);
            characters.SetCandidateDimColorProtection(i, source.protectDimColor);
            characters.SetCandidateSampling(i, mode == SideViewActorLook.DNew && source.trilinear, source.lodBias);
            if (mode == SideViewActorLook.DNew)
            {
                characters.SetCandidateActor(i, new Vector3(1f, source.environmentTint, source.highlightProtection),
                    new Vector4(source.innerWidth, source.innerEnabled ? source.innerStrength : 0f,
                        source.outerWidth, source.outerEnabled ? source.outerStrength : 0f));
                characters.SetCandidateHardRim(i, p.hardRimWidth, 0f);
                characters.SetDNewBacklightRim(i, source.backlightRimWidth, source.backlightRimStrength);
                ApplyLook03(i, source);
                return;
            }
            characters.SetCandidateActor(i, new Vector3(p.midtone,p.environmentTint,p.highlightProtection),
                new Vector4(p.innerWidth,p.innerEnabled ? p.innerStrength : 0,p.outerWidth,p.outerEnabled ? p.outerStrength : 0));
            characters.SetCandidateHardRim(i, p.hardRimWidth, p.hardRimEnabled ? p.hardRimStrength : 0);
        }

        private void Update()
        {
            bool available = Available;
            if (select && select.gameObject.activeSelf != available) select.gameObject.SetActive(available);
            if (available)
                for (int i = 0; i < profiles.Length; ++i)
                    if (profiles[i] && profiles[i].revision != appliedRevisions[i]) Apply(i);
            bool showDebug = available && comparison.IsOSLightCandidate;
            if (normalComparisonActor >= 0 && (!showDebug || normalComparisonActor != slot || !IsSelectedSourceLook))
                SetLightMode(0);
            if (debug && debug.gameObject.activeSelf != showDebug) debug.gameObject.SetActive(showDebug);
            if (!showDebug) RestoreLook03Diagnostics();
            // 在 B 与 D-New 之间切换时保留机位和姿态，便于同画面对照。
            if (!showDebug && (!available || !comparison.IsSilksong))
            {
                SetComparisonFrozen(false);
                ReleaseCamera();
            }
            if (nativeCropActor >= 0 && (nativeCropActor != slot || !IsSelectedSourceLook ||
                nativeCropResolution != new Vector2Int(Screen.width, Screen.height)))
                ClearNativeCrops();
        }

#if UNITY_EDITOR
        private const string RenderDebugMenu = "OSSASTRA/横版/渲染调试";

        private static SideViewOSLightControls GameCameraControls()
        {
            var camera = Camera.main;
            return Application.isPlaying && camera ? camera.GetComponent<SideViewOSLightControls>() : null;
        }

        [UnityEditor.MenuItem(RenderDebugMenu, true)]
        private static bool CanToggleGameCameraPanel()
        {
            var controls = GameCameraControls();
            return controls && controls.Available && controls.comparison.IsOSLightCandidate;
        }

        [UnityEditor.MenuItem(RenderDebugMenu)]
        private static void ToggleGameCameraPanel()
        {
            if (CanToggleGameCameraPanel()) GameCameraControls().TogglePanel();
        }
#endif
        private void TogglePanel()
        {
            expanded = !expanded;
            if (!expanded) { RestoreLook03Diagnostics(); SetLightMode(0); SetComparisonFrozen(false); ReleaseCamera(); }
            else if (characters.session && characters.session.Current)
            {
                int current = System.Array.IndexOf(characters.actors, characters.session.Current);
                if (current >= 0 && current < profiles.Length && profiles[current]) slot = current;
            }
        }

        private void ReleaseCamera()
        {
            if (held && follow)
            {
                var view = follow.GetComponent<Camera>();
                view.transform.position = savedViewPosition;
                view.orthographic = resumeOrthographic;
                view.fieldOfView = resumeFov;
                view.orthographicSize = resumeSize;
                follow.enabled = resumeFollow;
            }
            inspectingActor = false;
            held = false;
        }

        private void InspectActor()
        {
            HoldCamera();
            inspectingActor = true;
            var view = follow.GetComponent<Camera>();
            inspectionZ = view.transform.position.z;
            if (view.orthographic) view.orthographicSize = Mathf.Min(view.orthographicSize, 3.5f);
            else view.fieldOfView = Mathf.Min(view.fieldOfView, 2 * Mathf.Rad2Deg *
                Mathf.Atan2(3.5f, Mathf.Max(.1f, view.WorldToViewportPoint(ActorCenter).z)));
        }

        private void CenterInspectionCamera()
        {
            var center = ActorCenter;
            var view = follow.GetComponent<Camera>();
            view.transform.position = new Vector3(center.x, center.y, inspectionZ);
        }

        private void HoldCamera()
        {
            if (held || !follow) return;
            var view = follow.GetComponent<Camera>();
            var position = view.transform.position;
            bool projection = view.orthographic;
            float size = view.orthographicSize, fov = view.fieldOfView;
            resumeFollow = follow.enabled;
            follow.enabled = false;
            // Disabling the follow component restores the map lens. Capture that state for release.
            savedViewPosition = view.transform.position;
            resumeOrthographic = view.orthographic;
            resumeFov = view.fieldOfView;
            resumeSize = view.orthographicSize;
            view.transform.position = position;
            view.orthographic = projection;
            view.fieldOfView = fov;
            view.orthographicSize = size;
            held = true;
        }

        public void SetComparisonFrozen(bool frozen)
        {
            if (frozen == comparisonFrozen) return;
            if (frozen)
            {
                if (!Available || !characters || freezeOwner && freezeOwner != this) return;
                freezeOwner = this;
                freezeOwnsCamera = !held;
                HoldCamera();
                foreach (var actor in characters.actors)
                {
                    if (!actor) continue;
                    foreach (var spine in actor.GetComponentsInChildren<SkeletonAnimation>(true))
                    {
                        if (!spine.isActiveAndEnabled || spine.Renderer == null || frozenPoses.ContainsKey(spine)) continue;
                        frozenPoses.Add(spine, spine.UpdateMode);
                        spine.UpdateMode = UpdateMode.Nothing;
                    }
                }
                capturedInput = characters.session;
                if (capturedInput) capturedInput.SetInputCapture(this, true);
                resumeTimeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
            else
            {
                foreach (var pair in frozenPoses)
                    if (pair.Key && pair.Key.Renderer != null && pair.Key.UpdateMode == UpdateMode.Nothing) pair.Key.UpdateMode = pair.Value;
                frozenPoses.Clear();
                ClearNativeCrops();
                if (capturedInput) capturedInput.SetInputCapture(this, false);
                capturedInput = null;
                if (Time.timeScale == 0f) Time.timeScale = resumeTimeScale;
                if (freezeOwnsCamera) ReleaseCamera();
                freezeOwnsCamera = false;
                freezeOwner = null;
            }
            comparisonFrozen = frozen;
        }

        private void OnDisable()
        {
            RestoreLook03Diagnostics();
            SetLightMode(0);
            SetComparisonFrozen(false);
            ReleaseCamera();
            if (select) select.gameObject.SetActive(false);
            if (debug) debug.gameObject.SetActive(false);
        }
        private void OnDestroy()
        {
            SetComparisonFrozen(false);
            ReleaseCamera();
            if (hybridWorld)
            {
                Destroy(hybridWorld);
                foreach (var profile in profiles) if (profile) Destroy(profile);
            }
            if (testRegion) Destroy(testRegion.gameObject);
            if (testLamp != null && testLamp[0]) Destroy(testLamp[0].gameObject);
            if (select) Destroy(select.gameObject);
            if (debug) Destroy(debug.gameObject);
        }

        private static float Field(string label, float value, float low, float high)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(88));
            value = GUILayout.HorizontalSlider(value,low,high);
            GUILayout.Label(value.ToString("0.00"), GUILayout.Width(42));
            GUILayout.EndHorizontal();
            return value;
        }

        private string ActorName(int i) => keys[i] == "Blue" ? "小蓝" : keys[i] == "Freycia" ? "芙蕾" : "未绑定";

        private void DrawViewControls()
        {
            if (experiment || !profiles[slot]) return;
            GUILayout.Label("当前材质  " + characters.GetCharacterMaterialLabel(slot));
            DrawNormalComparison();
            if (normalComparisonActor < 0 && GUILayout.Button(comparisonFrozen ? "恢复姿态与镜头" : "固定当前姿态与镜头"))
                SetComparisonFrozen(!comparisonFrozen);
        }

        private static void DrawEnvironmentColor(SideViewOSLightSettings.SourceLook look)
        {
            look.environmentEnabled = GUILayout.Toggle(look.environmentEnabled, "环境受色");
            if (look.environmentEnabled) look.environmentTint = Field("受色强度", look.environmentTint, 0, 1);
        }

        private static void DrawRimSettings(SideViewOSLightSettings.SourceLook look)
        {
            look.innerEnabled = GUILayout.Toggle(look.innerEnabled, "方向内边光");
            if (look.innerEnabled)
            {
                look.innerStrength = Field("内光强度", look.innerStrength, 0, 3);
                look.innerWidth = Field("内光宽度", look.innerWidth, 1f, SideViewCharacterRendering.DNewMaximumRimWidth);
            }
            look.outerEnabled = GUILayout.Toggle(look.outerEnabled, "外柔光");
            if (look.outerEnabled)
            {
                look.outerStrength = Field("外光强度", look.outerStrength, 0, 2);
                look.outerWidth = Field("外光宽度", look.outerWidth, 1, 4);
            }
        }

        private void OnGUI()
        {
            if (previewCapture != null || !Available || !expanded || !comparison.IsOSLightCandidate) return;
            var oldFont = GUI.skin.font;
            GUI.skin.font = font;
            float w = Mathf.Min(Screen.width - 12, IsSelectedSourceLook ? 344 : 310);
            // Leave the right-hand lane to the terrain tools and radar.
            bool stackBelowTools = Screen.width < w + 336;
            float top = stackBelowTools ? 346f : 80f;
            float rightInset = stackBelowTools ? 6f : 312f;
            GUILayout.BeginArea(new Rect(Screen.width - w - rightInset, top, w,
                Mathf.Min(520, Mathf.Max(80, Screen.height - top - 4))), GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            int nextSlot = GUILayout.Toolbar(slot, new[] { ActorName(0), ActorName(1) });
            if (nextSlot != slot)
            {
                ResetContourView();
                slot = nextSlot;
            }
            DrawViewControls();
            if (!comparisonFrozen && follow && GUILayout.Button(held ? "恢复镜头跟随" : "仅固定机位"))
            {
                if (held) ReleaseCamera();
                else if (follow.enabled) HoldCamera();
            }
            var p = profiles[slot];
            if (p)
            {
                var owner = comparison.LightMapOwner;
                if (follow && !held && follow.enabled && GUILayout.Button("放大查看所选角色"))
                    InspectActor();
                if (owner && characters.actors[slot])
                {
                    GUILayout.Label("角色试灯 · " + ActorName(slot));
                    DrawTestLights();
                    if (lightMode == 0)
                        GUILayout.Label("角色中心在 " + owner.CharacterLightsInRange(ActorCenter) + " 盏局部灯范围内");
                }
                bool previousChange = GUI.changed;
                GUI.changed = false;
                if (experiment) DrawHybridLook(p);
                else
                {
                    DrawDarkTools(p.newLook);
                    DrawSamplingTools(p.newLook);
                    DrawEnvironmentColor(p.newLook);
                    DrawLook03Contour(p.newLook);
                    DrawLook03Highlight(p.newLook);
                    if (GUILayout.Button("恢复 D-New 受光推荐值"))
                    {
                        p.newLook = new SideViewOSLightSettings.SourceLook
                        {
                            trilinear = p.newLook.trilinear,
                            lodBias = p.newLook.lodBias
                        };
                        GUI.changed = true;
                    }
                }
                if (GUI.changed) ActorChanged(slot);
                GUI.changed |= previousChange;
                if (!experiment)
                {
                    if (GUILayout.Button("保存 " + ActorName(slot) + " 当前配置")) SaveSelectedActorCandidate(slot);
                    if (GUILayout.Button("恢复 " + ActorName(slot) + " 已保存配置")) RestoreActorCandidate(slot);
                }
            }
            if (!experiment) DrawLook03AirDiagnostics();
            GUILayout.Label("共同成片");
            var world = WorldSettings;
            world.bloom = GUILayout.Toggle(world.bloom,"Bloom");
            world.grade = GUILayout.Toggle(world.grade,"颜色曲线");
            bool authoredAtmosphere = comparison.UsesAuthoredAtmosphere;
            if (authoredAtmosphere) GUILayout.Label("角色背景光斑由当前地图的「场景氛围」控制。");
            else world.heroLight = GUILayout.Toggle(world.heroLight,"角色跟随背景光斑");
            if (GUILayout.Button("恢复成片推荐值"))
            {
                world.bloom = world.grade = true;
                if (!authoredAtmosphere) world.heroLight = false;
            }
            if (experiment) GUILayout.Label("实验场 OSLight 预览 · 三维方案在「3D 受光」中保存");
            else if (GUILayout.Button("保存共同成片配置")) SaveSharedCandidate();
            if (!string.IsNullOrEmpty(notice)) GUILayout.Label(notice);
            if (!experiment) SideViewVisualExperiment.Draw(comparison.GetComponent<Camera>());
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.skin.font = oldFont;
        }

        private void DrawTestLights()
        {
            int shown = lightMode == 4 || darkPreview != DarkPreview.Scene ? -1 : lightMode;
            int mode = GUILayout.Toolbar(shown, LightModes);
            if (mode >= 0 && mode != shown) SetLightMode(mode);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(lightMode == 4 && !cueActive ? "结束门洞逆光" : "门洞逆光"))
                SetLightMode(lightMode == 4 && !cueActive ? 0 : 4);
            if (GUILayout.Button(cueActive ? "结束左上逆光" : "左上逆光"))
                SetCuePreview(!cueActive);
            GUILayout.EndHorizontal();

            if (lightMode != 4 || !testRegion) return;
            var source = cueActive ? testCue : testRegion;
            source.weight = Field("逆光权重", source.weight, 0, 1);
            float actual = SideViewBacklight.Sample(testRegion.gameObject.scene, ActorCenter).z;
            GUILayout.Label("当前权重 " + actual.ToString("0.00") +
                (cueActive ? " · 固定左上方" : " · 左右走出 3 米恢复"));
        }

        private void SetCuePreview(bool enabled)
        {
            SetLightMode(enabled ? 4 : 0);
            if (!enabled || !testCue) return;

            testRegion.enabled = false;
            testCue.enabled = true;
            testCue.BeginCue();
            testLamp[0].transform.position = ActorCenter + new Vector3(-2.4f, 1.8f, 0);
            cueActive = true;
        }

        private static void DrawHybridLook(SideViewOSLightSettings p)
        {
            p.midtone = Field("主体中间调",p.midtone,.5f,1.5f);
            p.environmentTint = Field("环境染色",p.environmentTint,0,1);
            p.highlightProtection = Field("高光保护",p.highlightProtection,0,1);
            p.innerEnabled = GUILayout.Toggle(p.innerEnabled,"方向内边光");
            p.innerStrength = Field("内光强度",p.innerStrength,0,3);
            p.innerWidth = Field("内光宽度",p.innerWidth,1,8);
            p.hardRimEnabled = GUILayout.Toggle(p.hardRimEnabled,"方向硬边光");
            if (p.hardRimEnabled)
            {
                p.hardRimStrength = Field("硬边强度",p.hardRimStrength,0,2);
                p.hardRimWidth = Field("硬边宽度",p.hardRimWidth,1,6);
            }
            p.outerEnabled = GUILayout.Toggle(p.outerEnabled,"外柔光");
            p.outerStrength = Field("外光强度",p.outerStrength,0,2);
            p.outerWidth = Field("外光宽度",p.outerWidth,1,4);
            if (GUILayout.Button("恢复实验场受光推荐值"))
            {
                var defaults = ScriptableObject.CreateInstance<SideViewOSLightSettings>();
                defaults.newLook = p.newLook;
                defaults.actorLook = p.actorLook;
                defaults.bloom = p.bloom;
                defaults.grade = p.grade;
                defaults.heroLight = p.heroLight;
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(defaults), p);
                Destroy(defaults);
                GUI.changed = true;
            }
        }
    }
}
