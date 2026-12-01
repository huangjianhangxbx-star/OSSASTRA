/*
 * 脚本：GameMenuRoot
 * 功能：管理固定导航、角色舞台、指针视差与装备详情的黑雾转场。
 * 边界：输入捕获属于 MenuInputAdapter。角色选择只读取队伍身份和展示资产。
 */
using System;
using Ossastra.Characters;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;
using Text = UnityEngine.UI.Text;

namespace Ossastra.UI.GameMenu
{
    [DisallowMultipleComponent]
    public sealed class GameMenuRoot : MonoBehaviour
    {
        private static readonly string[] Titles = { "记录", "技能", "装备", "遗物", "收集", "信息", "地图", "调试项" };
        private static readonly string[] Directions =
        {
            "", "方向键  选择", "1 / 3  分类    方向键  选择", "方向键  选择",
            "滚轮  浏览    方向键  选择", "1 / 3  分类    方向键  选择",
            "Tab  归位    1 / 3  区域    Shift  休息点    滚轮  缩放    Enter  标记",
            "滚轮  浏览    方向键  选择    Enter  切换"
        };
        private static readonly string[] PadDirections =
        {
            "", "十字键  选择", "LT / RT  分类    十字键  选择", "十字键  选择",
            "十字键  浏览", "LT / RT  分类    十字键  选择",
            "Start  归位    LT / RT  区域    Y  休息点    A  标记",
            "十字键  选择    A  切换"
        };

        [SerializeField] private GameMenuTheme theme;
        [SerializeField] private CanvasGroup overlay;
        [SerializeField] private RectTransform composition;
        [SerializeField] private RectTransform[] pageRoots = Array.Empty<RectTransform>();
        [SerializeField] private bool rememberLastPage = true;
        [SerializeField, Min(0f)] private float openingSeconds = .12f;
        [SerializeField] private MenuCharacterPresentationProfile presentationProfile;
        [SerializeField, Min(0f)] private float focusSeconds = .30f;
        [SerializeField, Min(0f)] private float darkenSeconds = .30f;
        [SerializeField, Min(0f)] private float blackSeconds = .05f;
        [SerializeField, Min(0f)] private float revealSeconds = .32f;

        private const int OverviewPage = 0;
        private const int EquipmentPage = 2;
        private const float LeftDetailShift = 1012f;
        private const string PresentationResource = "GameMenu/CharacterPresentation";
        private static readonly int CurtainShapeId = Shader.PropertyToID("_StageShape");

        private readonly GameMenuPageNavigation[] pages = new GameMenuPageNavigation[Titles.Length];
        private readonly Text[] tabLabels = new Text[Titles.Length];
        private readonly Image[] nodes = new Image[Titles.Length];
        private readonly Image[] tabLights = new Image[Titles.Length];
        private const int DebugPage = 7;
        private MenuGameplayDebug debugPage;
        private Text previousHint, nextHint, footerHint, closeHint;
        private Text soundHint, saveHint;
        private RectTransform footer, characterChoices;
        private Func<bool> saveAndReturn;
        private GameObject previousFocus;
        private CharacterControlCoordinator party;
        private Canvas rootCanvas;
        private readonly MenuDetailTransition detailTransition = new MenuDetailTransition();
        private MenuCharacterStage characterStage;
        private RectTransform legacyBackdrop;
        private Image transitionCurtain, surface;
        private Material curtainMaterial;
        private Color surfaceColor;
        private Text heroChoice, partnerChoice, equippedHands;
        private Action focusHeroChoice, focusPartnerChoice;
        private bool displayedPartner, showingTarget;
        private bool detailShell, leftDetailShell;
        private Vector2 equipmentPageOrigin;
        private string currentDetailActorId;
        private static string lastDetailActorId;
        private bool built, externalOverlay = true, gamepad;
        private static GameMenuRoot displayedMenu;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPresentationSession()
        {
            lastDetailActorId = null;
            displayedMenu = null;
        }

        // 调试面板的 OnGUI 在 Canvas 之后绘制，菜单期间只让出可视和指针范围。
        internal static bool IsDisplaying => displayedMenu != null && displayedMenu.IsOpen;

        public event Action AudioRequested;
        public event Action Closed;
        public void BindSaveAndReturn(Func<bool> action) => saveAndReturn = action;
        internal void BindPresentationParty(CharacterControlCoordinator source) => party = source;

        public bool IsConfigured => theme != null && overlay != null && composition != null &&
            pageRoots != null && pageRoots.Length == pages.Length && Array.TrueForAll(pageRoots, page => page != null);
        public bool IsOpen { get; private set; }
        public bool OwnsGameplayInput => IsOpen;
        public int CurrentPage { get; private set; }

        private bool HasCharacterStage => characterStage != null;
        private bool CanNavigate => IsOpen && externalOverlay && !detailTransition.IsActive;

        private void Awake()
        {
            if (overlay != null) overlay.gameObject.SetActive(false);
        }

        public bool Open()
        {
            if (!isActiveAndEnabled || IsOpen || !EnsureBuilt()) return false;
            if (presentationProfile != null || !rememberLastPage) CurrentPage = OverviewPage;
            if (presentationProfile != null)
            {
                characterStage = new MenuCharacterStage(composition, presentationProfile);
                characterStage.OverviewCharacterClicked += OpenOverviewCharacter;
                characterStage.Root.SetAsLastSibling();
                characterStage.Root.SetSiblingIndex(legacyBackdrop.GetSiblingIndex() + 1);
            }
            previousFocus = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            IsOpen = true;
            displayedMenu = this;
            externalOverlay = true;
            overlay.alpha = openingSeconds > 0f ? 0f : 1f;
            SetOverlayVisible(true);
            ShowPage();
            return true;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (displayedMenu == this) displayedMenu = null;
            detailTransition.Cancel();
            showingTarget = false;
            currentDetailActorId = null;
            SetCurtain(0f);
            characterStage?.Dispose();
            characterStage = null;
            if (legacyBackdrop != null) legacyBackdrop.gameObject.SetActive(true);
            if (surface != null) surface.color = surfaceColor;
            foreach (var page in pages)
                if (page != null) page.ResetSession();
            if (overlay != null) overlay.gameObject.SetActive(false);
            if (EventSystem.current != null && previousFocus != null && previousFocus.activeInHierarchy)
                EventSystem.current.SetSelectedGameObject(previousFocus);
            previousFocus = null;
            Closed?.Invoke();
        }

        public bool Cancel()
        {
            if (!IsOpen) return false;
            if (!externalOverlay) return false;
            if (detailTransition.IsActive)
            {
                AbortDetailTransition(coverPreview: true);
                return true;
            }
            if (pages[CurrentPage] != null && pages[CurrentPage].Cancel()) return true;
            if (HasCharacterStage && CurrentPage == EquipmentPage)
            {
                SelectPage(OverviewPage);
                return true;
            }
            Close();
            return true;
        }

        public void SetOverlayVisible(bool visible)
        {
            if (externalOverlay != visible) characterStage?.ResetClock();
            externalOverlay = visible;
            if (overlay == null) return;
            overlay.gameObject.SetActive(IsOpen && visible);
            RefreshOverviewInteraction();
            if (!IsOpen || !visible || !built) return;
            if (!detailTransition.IsActive) pages[CurrentPage]?.RefreshFocus();
        }

        public void MovePage(int step)
        {
            if (!IsOpen || !externalOverlay) return;
            int source = detailTransition.IsActive ? EquipmentPage : CurrentPage;
            SelectPage((source + step % Titles.Length + Titles.Length) % Titles.Length);
        }

        public void Navigate(Vector2Int direction)
        {
            if (CanNavigate) pages[CurrentPage]?.Step(direction);
        }

        public void Submit()
        {
            if (CanNavigate) pages[CurrentPage]?.Submit();
        }

        public void ChangeContext(int step)
        {
            if (!CanNavigate) return;
            if (step < 0) pages[CurrentPage]?.PreviousContext();
            else if (step > 0) pages[CurrentPage]?.NextContext();
        }

        public void Auxiliary(string command)
        {
            if (CanNavigate) pages[CurrentPage]?.Auxiliary(command);
        }

        public void SetDevice(bool useGamepad)
        {
            if (gamepad == useGamepad) return;
            gamepad = useGamepad;
            if (gamepad) characterStage?.SetPointer(0f);
            if (built) UpdateHints(showingTarget ? EquipmentPage : CurrentPage);
        }

        internal void SetPresentationPointer(Vector2 screenPoint, bool valid, bool snap)
        {
            if (!HasCharacterStage || !externalOverlay) return;
            var surfaceRect = (RectTransform)overlay.transform;
            var bounds = surfaceRect.rect;
            var eventCamera = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera : null;
            // 全屏菜单接收横向坐标，越过画面边缘时仍保留同侧最大位移。
            if (valid && !gamepad && bounds.width > 0f &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(surfaceRect, screenPoint, eventCamera, out var local))
            {
                float target = Mathf.Clamp((local.x - bounds.center.x) / (bounds.width * .5f), -1f, 1f);
                characterStage.SetPointer(target, snap);
            }
            else if (snap)
                characterStage.SetPointer(0f, snap: true);
        }

        private void SelectPage(int index)
        {
            if (!IsOpen || !externalOverlay) return;
            if (detailTransition.IsActive)
            {
                if (index == EquipmentPage) return;
                AbortDetailTransition();
            }
            if (index == CurrentPage) return;
            if (HasCharacterStage && index == EquipmentPage)
            {
                bool partner = HasPartner() && string.Equals(lastDetailActorId, presentationProfile.partnerActorId,
                    StringComparison.Ordinal);
                StartDetailTransition(partner, CurrentPage == OverviewPage);
                return;
            }
            CurrentPage = index;
            ShowPage();
        }

        internal bool StepCharacter(int direction)
        {
            if (direction == 0) return false;
            return RequestCharacter(!displayedPartner);
        }

        private void OpenOverviewCharacter(bool partner)
        {
            // 明确点选覆盖默认角色与浏览记忆，只改变菜单，不切换游戏主控。
            if (!CanNavigate || !HasCharacterStage || CurrentPage != OverviewPage ||
                (partner && !HasPartner())) return;
            StartDetailTransition(partner, zoom: true);
        }

        private void RefreshOverviewInteraction()
        {
            characterStage?.SetOverviewInteraction(CanNavigate &&
                CurrentPage == OverviewPage && !showingTarget);
        }

        private bool RequestCharacter(bool partner)
        {
            if (!CanNavigate || !HasCharacterStage || CurrentPage != EquipmentPage ||
                partner == displayedPartner || (partner && !HasPartner()))
                return false;
            StartDetailTransition(partner, zoom: false);
            return true;
        }

        private bool HasPartner()
            => ResolvePresentationActor(presentationProfile != null ? presentationProfile.partnerActorId : null) != null;

        private Ossastra.Characters.CharacterRoot ResolvePresentationActor(string actorId)
        {
            if (party == null || string.IsNullOrWhiteSpace(actorId)) return null;
            foreach (var member in party.Characters)
                if (member != null && member.gameObject.activeInHierarchy &&
                    member.gameObject.scene == gameObject.scene &&
                    string.Equals(member.ActorId, actorId, StringComparison.Ordinal))
                    return member;
            return null;
        }

        private void StartDetailTransition(bool partner, bool zoom)
        {
            showingTarget = false;
            characterStage.SetParallaxFrozen(true);
            detailTransition.Begin(partner, zoom, focusSeconds, darkenSeconds, blackSeconds, revealSeconds);
            RefreshOverviewInteraction();
        }

        private void AbortDetailTransition(bool coverPreview = false)
        {
            if (coverPreview && detailTransition.IsReturning) return;
            if (coverPreview && showingTarget)
            {
                detailTransition.ReturnToSource();
                return;
            }
            detailTransition.Cancel();
            showingTarget = false;
            characterStage?.SetParallaxFrozen(false);
            SetCurtain(0f);
            ShowPage();
        }

        private void UpdateTransition(float delta)
        {
            if (!detailTransition.IsActive) return;
            if (!detailTransition.IsReturning && detailTransition.Partner && !HasPartner())
            {
                AbortDetailTransition(coverPreview: true);
                if (!detailTransition.IsActive) return;
            }
            detailTransition.Tick(delta);
            if (detailTransition.IsCovered) overlay.alpha = 1f;
            SetCurtain(detailTransition.Density, detailTransition.Elapsed);
            if (CurrentPage == OverviewPage && !showingTarget && !detailTransition.IsReturning)
                characterStage.SetZoom(detailTransition.Partner, detailTransition.Zoom);

            // 进出使用同一密度场。只在完全遮挡时换图，散雾结束后才提交浏览记忆。
            if (detailTransition.IsCovered && showingTarget != detailTransition.PresentsDetail)
            {
                showingTarget = detailTransition.PresentsDetail;
                if (showingTarget) PresentPage(EquipmentPage, detailTransition.Partner, restoreFocus: false);
                else ShowPage();
            }
            if (detailTransition.IsActive) return;
            characterStage.SetParallaxFrozen(false);
            if (detailTransition.IsReturning)
            {
                RefreshOverviewInteraction();
                return;
            }
            CurrentPage = EquipmentPage;
            currentDetailActorId = detailTransition.Partner ? presentationProfile.partnerActorId : presentationProfile.protagonistActorId;
            lastDetailActorId = currentDetailActorId;
            showingTarget = false;
            ShowPage();
            if (displayedPartner) focusPartnerChoice?.Invoke();
            else focusHeroChoice?.Invoke();
        }

        private void SetCurtain(float density, float elapsed = 0f)
        {
            if (transitionCurtain == null) return;
            if (curtainMaterial != null)
                curtainMaterial.SetVector(CurtainShapeId, new Vector4(density, elapsed, .09f, 0f));
            transitionCurtain.color = new Color(0f, 0f, 0f, curtainMaterial != null ? 1f : density);
            transitionCurtain.enabled = density > 0f;
            transitionCurtain.raycastTarget = detailTransition.IsActive && density > 0f;
        }

        private void ShowPage() => PresentPage(CurrentPage,
            HasCharacterStage && HasPartner() && string.Equals(currentDetailActorId,
                presentationProfile.partnerActorId, StringComparison.Ordinal), restoreFocus: true);

        private void PresentPage(int index, bool partner, bool restoreFocus)
        {
            bool stagePage = HasCharacterStage && (index == OverviewPage || index == EquipmentPage);
            legacyBackdrop.gameObject.SetActive(!stagePage);
            if (surface != null) surface.color = stagePage ? Color.black : surfaceColor;
            LayoutShell(stagePage && index == EquipmentPage, partner);
            if (characterChoices != null)
                characterChoices.gameObject.SetActive(stagePage && index == EquipmentPage);
            if (HasCharacterStage)
            {
                characterStage.SetVisible(stagePage);
                if (index == OverviewPage) characterStage.ShowOverview(HasPartner());
                else if (index == EquipmentPage) characterStage.ShowDetail(partner);
            }
            displayedPartner = partner;
            if (heroChoice != null)
            {
                heroChoice.color = partner ? theme.Text : theme.Accent;
                partnerChoice.color = partner ? theme.Accent : theme.Text;
                bool hasPartner = HasPartner();
                partnerChoice.transform.parent.gameObject.SetActive(hasPartner);
                if (characterChoices != null)
                    characterChoices.sizeDelta = new Vector2(hasPartner ? 400f : 194f, 49f);
                if (index == EquipmentPage)
                {
                    GameMenuPages.SetPresentationCharacter(pageRoots[EquipmentPage], partner);
                    var actor = ResolvePresentationActor(partner ? presentationProfile.partnerActorId : presentationProfile.protagonistActorId);
                    var equipment = actor != null ? actor.GetComponent<CharacterEquipment>() : null;
                    equippedHands.text = equipment == null ? "" :
                        "当前装备    主手 " + (equipment.RightDefinition?.displayName ?? "空") +
                        "    副手 " + (equipment.LeftDefinition?.displayName ?? "空");
                }
            }
            for (int i = 0; i < Titles.Length; i++)
            {
                bool current = i == index;
                pageRoots[i].gameObject.SetActive(current);
                tabLabels[i].color = current ? theme.Text : theme.Muted;
                nodes[i].sprite = theme.Get(current ? "tabs.diamond" : "tabs.inactive") ?? theme.Get("tabs.diamond");
                nodes[i].color = current ? theme.Accent : theme.Muted;
                tabLights[i].gameObject.SetActive(current);
            }
            if (index == DebugPage) debugPage.Refresh();
            UpdateHints(index);
            if (restoreFocus) pages[index]?.RefreshFocus();
            RefreshOverviewInteraction();
        }

        private void UpdateHints(int index)
        {
            SetKeySprite(previousHint, gamepad ? "key.lb" : "key.q", gamepad ? "LB" : "Q");
            SetKeySprite(nextHint, gamepad ? "key.rb" : "key.e", gamepad ? "RB" : "E");
            closeHint.text = gamepad ? "B   返回" : "Esc   返回";
            footerHint.text = gamepad ? PadDirections[index] : Directions[index];
            if (!gamepad && index == EquipmentPage && HasCharacterStage && HasPartner())
                footerHint.text += "    [ / ]  角色";
        }

        private void SetKeySprite(Text label, string key, string fallback)
        {
            var image = label.transform.parent.GetComponent<Image>();
            image.sprite = theme.Get(key);
            image.preserveAspect = true;
            label.text = image.sprite == null ? fallback : "";
        }

        private void Update()
        {
            if (!IsOpen || !externalOverlay || overlay == null) return;
            overlay.alpha = openingSeconds <= 0f ? 1f :
                Mathf.MoveTowards(overlay.alpha, 1f, Time.unscaledDeltaTime / openingSeconds);
            UpdateTransition(Time.unscaledDeltaTime);
            characterStage?.Tick(Time.unscaledTime);
            Image light = tabLights[CurrentPage];
            if (light != null)
            {
                var c = light.color;
                c.a = .75f + .15f * Mathf.Sin(Time.unscaledTime * 2.3f);
                light.color = c;
            }
        }

        private void OnDisable() => Close();

        private void OnDestroy()
        {
            if (curtainMaterial == null) return;
            if (Application.isPlaying) Destroy(curtainMaterial);
            else DestroyImmediate(curtainMaterial);
            curtainMaterial = null;
        }

        private bool EnsureBuilt()
        {
            if (built) return true;
            if (theme == null || overlay == null || composition == null || pageRoots.Length != Titles.Length)
                return false;
            foreach (var root in pageRoots)
                if (root == null) return false;
            if (presentationProfile == null)
                presentationProfile = Resources.Load<MenuCharacterPresentationProfile>(PresentationResource);
            BuildShell();
            for (int i = 0; i < Titles.Length; i++)
            {
                if (i == DebugPage)
                    debugPage = new MenuGameplayDebug(new MenuPageBuilder(pageRoots[i], theme), () => party, presentationProfile);
                else
                    GameMenuPages.Build(i, pageRoots[i], theme, presentationProfile != null);
                pages[i] = pageRoots[i].GetComponent<GameMenuPageNavigation>();
            }
            if (presentationProfile != null) BuildCharacterPresentationControls();
            built = true;
            return true;
        }

        private void BuildShell()
        {
            var bg = NewRect("Backdrop layers", composition, 0, 0, 1920, 1080);
            bg.SetAsFirstSibling();
            legacyBackdrop = bg;
            Sprite art = theme.Get("background.base");
            Sprite lines = theme.Get("background.lines");
            Sprite vignette = theme.Get("background.vignette");
            Draw(bg, "Matte", 0, 0, 1920, 1080, null, theme.Background);
            if (art != null) Draw(bg, "Base", 160, -260, 1600, 1600, art, new Color(.55f,.57f,.62f,1f));
            if (lines != null) Draw(bg, "Insignia and lines", 160, -260, 1600, 1600, lines, new Color(.19f,.42f,.49f,.11f));
            Sprite fog = theme.Get("background.fog");
            if (fog != null) Draw(bg, "Mist", 0, 422, 1920, 658, fog, new Color(.29f,.47f,.52f,.28f));
            if (vignette != null) Draw(bg, "Vignette", 0, 0, 1920, 1080, vignette, new Color(0f,0f,0f,.36f));

            var top = NewRect("Top tabs", composition, 0, 0, 1920, 118);
            Sprite line = theme.Get("tabs.line");
            if (line == null)
            {
                Draw(top, "Upper rule", 54, 89, 1812, 1, null, theme.Muted);
                Draw(top, "Lower rule", 54, 105, 1812, 1, null, theme.Muted);
            }
            else
            {
                Draw(top, "Top rail", 43, 56, 1834, 55, line, new Color(1,1,1,.8f)).type = Image.Type.Sliced;
            }

            for (int i = 0; i < Titles.Length; i++)
            {
                int index = i;
                float x = Mathf.Lerp(296f, 1622f, (float)i / (Titles.Length - 1));
                var tab = NewRect(Titles[i], top, x - 80, 22, 160, 91);
                var hit = tab.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                var button = tab.gameObject.AddComponent<Button>();
                button.targetGraphic = hit;
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => SelectPage(index));

                Sprite glow = theme.Get("tabs.glow");
                tabLights[i] = Draw(tab, "Selected haze", 20, -2, 120, 86, glow, glow != null ? new Color(.42f,.88f,1f,1f) : new Color(.12f,.53f,.64f,.21f));
                tabLabels[i] = Label(tab, "Title", 0, 9, 160, 55, Titles[i], 30, theme.Text);
                Sprite dot = theme.Get("tabs.diamond");
                nodes[i] = Draw(tab, "Diamond", 71, 69, 18, 18, dot, theme.Accent);
                if (dot == null) nodes[i].rectTransform.localEulerAngles = new Vector3(0, 0, 45);
            }

            previousHint = Key(top, "Previous tab", 124, 41, -1);
            nextHint = Key(top, "Next tab", 1749, 41, 1);
            footer = NewRect("Footer", composition, 0, 1018, 1920, 62);
            soundHint = ClickableLabel(footer, "Sound settings", 44, 8, 146, 38, "声音设置", () => AudioRequested?.Invoke(), theme.Muted);
            if (saveAndReturn != null)
                saveHint = ClickableLabel(footer, "Save and return", 198, 8, 214, 38, "保存并返回标题",
                    () => { if (saveAndReturn()) Close(); }, theme.Muted);
            closeHint = ClickableLabel(footer, "Close", 1715, 8, 153, 38, "", () => Cancel(), theme.Text);
            footerHint = Label(footer, "Context shortcuts", 425, 6, 1279, 40, "", 23, theme.Text);
            footerHint.alignment = TextAnchor.MiddleRight;
        }

        private void LayoutShell(bool detail, bool partner)
        {
            bool left = detail && !partner;
            if (detailShell == detail && leftDetailShell == left) return;
            detailShell = detail;
            leftDetailShell = left;

            // 详情只移动装备内容；全局导航沿用 BuildShell 的总览布局。
            // 角色切换栏独立挂在 composition 上，不继承装备内容的位移。
            float shift = left ? LeftDetailShift : 0f;
            pageRoots[EquipmentPage].anchoredPosition = equipmentPageOrigin - new Vector2(shift, 0f);

            Place(footer, detail ? 1070 - shift : 0, detail ? 976 : 1018, detail ? 794 : 1920, detail ? 104 : 62);
            Place((RectTransform)soundHint.transform.parent, detail ? 0 : 44, detail ? 50 : 8, 146, 38);
            if (saveHint != null) Place((RectTransform)saveHint.transform.parent, detail ? 158 : 198, detail ? 50 : 8, 214, 38);
            Place((RectTransform)closeHint.transform.parent, detail ? 641 : 1715, detail ? 50 : 8, 153, 38);
            Place(footerHint.rectTransform, detail ? 0 : 425, 6, detail ? 794 : 1279, 40);
        }

        private void BuildCharacterPresentationControls()
        {
            surface = overlay.GetComponent<Image>();
            if (surface != null) surfaceColor = surface.color;
            var equipment = pageRoots[EquipmentPage];
            equipmentPageOrigin = equipment.anchoredPosition;
            // 全局顶部导航下方的一整组角色按钮，始终相对菜单画面水平居中。
            // y=128 是首轮间距：总览导航高 118，下面留 10 个设计像素。
            characterChoices = NewRect("Character choices", composition, 0, 0, 400, 49);
            characterChoices.anchorMin = characterChoices.anchorMax = characterChoices.pivot = new Vector2(.5f, 1f);
            characterChoices.anchoredPosition = new Vector2(0f, -128f);
            characterChoices.gameObject.SetActive(false);
            heroChoice = ClickableLabel(characterChoices, "Protagonist choice", 0, 0, 194, 49, "主角",
                () => RequestCharacter(false), theme.Accent);
            partnerChoice = ClickableLabel(characterChoices, "Partner choice", 206, 0, 194, 49, "芙蕾茜娅",
                () => RequestCharacter(true), theme.Text);
            equippedHands = Label(equipment, "Equipped hands", 1100, 343, 745, 45, "", 22, theme.Text);
            equippedHands.alignment = TextAnchor.MiddleLeft;
            focusHeroChoice = RegisterChoice(heroChoice, false);
            focusPartnerChoice = RegisterChoice(partnerChoice, true);

            rootCanvas = composition.GetComponentInParent<Canvas>()?.rootCanvas;
            transitionCurtain = Draw(overlay.transform as RectTransform, "Character detail black fog",
                0, 0, 1920, 1080, null, Color.clear);
            var curtainShader = Resources.Load<Shader>("MenuCharacterStageArt");
            if (curtainShader != null && curtainShader.isSupported)
            {
                curtainMaterial = new Material(curtainShader)
                {
                    name = "Menu detail shaped curtain",
                    hideFlags = HideFlags.HideAndDontSave
                };
                curtainMaterial.SetFloat("_StageMode", 4f);
                transitionCurtain.material = curtainMaterial;
            }
            var rect = transitionCurtain.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.SetAsLastSibling();
            SetCurtain(0f);
        }

        private Action RegisterChoice(Text label, bool partner)
        {
            var root = (RectTransform)label.transform.parent;
            var focus = Draw(root, "Focus", 4, 46, 186, 2, null, theme.Accent);
            return pages[EquipmentPage].Add(root, focus.gameObject, null, () => RequestCharacter(partner));
        }

        private Text Key(RectTransform parent, string name, float x, float y, int step)
        {
            var result = ClickableLabel(parent, name, x, y, 46, 36, "", () => MovePage(step), new Color32(29,52,61,255));
            result.transform.parent.GetComponent<Image>().color = Color.white;
            Sprite key = theme.Get("keycap");
            if (key != null) result.transform.parent.GetComponent<Image>().sprite = key;
            return result;
        }

        private Text ClickableLabel(RectTransform parent, string name, float x, float y, float width,
            float height, string label, Action action, Color color)
        {
            var root = NewRect(name, parent, x, y, width, height);
            var hit = root.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var button = root.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => action());
            return Label(root, "Label", 0, 0, width, height, label, 24, color);
        }

        private Text Label(RectTransform parent, string name, float x, float y, float width, float height,
            string label, int size, Color color)
        {
            var t = NewRect(name, parent, x, y, width, height).gameObject.AddComponent<Text>();
            t.font = theme.Font;
            t.supportRichText = false;
            t.text = label;
            t.color = color;
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        private Image Asset(RectTransform parent, string name, float x, float y, float width, float height, string key, Color color)
        {
            Sprite sprite = theme.Get(key);
            return sprite != null ? Draw(parent, name, x, y, width, height, sprite, color) : null;
        }

        private static Image Draw(RectTransform parent, string name, float x, float y, float width, float height,
            Sprite sprite, Color color)
        {
            var image = NewRect(name, parent, x, y, width, height).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static RectTransform NewRect(string name, RectTransform parent, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            Place(rect, x, y, width, height);
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}

