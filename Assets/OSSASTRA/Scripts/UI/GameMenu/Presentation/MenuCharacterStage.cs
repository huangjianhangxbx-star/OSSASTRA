/*
 * 脚本：MenuCharacterStage
 * 功能：在现有 Canvas 内摆放独立肖像、总览石墙和详情景深图层。
 * 边界：肖像仅报告指针选择；菜单切页、黑幕时序和全局角色身份由调用者处理。
 */
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using DetailMode = Ossastra.UI.GameMenu.MenuCharacterPresentationProfile.DetailMode;
using Object = UnityEngine.Object;

namespace Ossastra.UI.GameMenu
{
    internal sealed class MenuCharacterStage : IDisposable
    {
        private static readonly int ShapeId = Shader.PropertyToID("_StageShape");
        private static readonly int ModeId = Shader.PropertyToID("_StageMode");
        private static readonly Color DetailMatte = new(.015f, .014f, .027f);
        private readonly MenuCharacterPresentationProfile profile;
        private readonly List<Material> materials = new();
        private readonly RectTransform overview;
        private readonly RectTransform overviewPair;
        private readonly RectTransform detail;
        private readonly RectTransform farDepth;
        private readonly RawImage overviewWall, overviewHero, overviewPartner, overviewMatte;
        private readonly MenuPortraitPointer heroPointer, partnerPointer;
        private readonly RawImage detailMatte, light, seam, farWall, midFarWall, midNearWall, nearWall;
        private readonly RawImage farFlowers, midFlowers, farFog, midFog, nearFog, detailPortrait, rim, staticDetail;
        private readonly Material wallMask, lightField;
        private readonly Material farFogField, midFogField, nearFogField, portraitEdge;
        private bool overviewShowing = true, hasPartner, partnerDetail;
        private float ambientTime, lightTime, lastTick = float.NaN, zoomWeight;
        private float targetPointer, appliedPointer;
        private bool parallaxFrozen;
        private bool zoomPartner, overviewInteractionRequested;

        internal RectTransform Root { get; }
        internal DetailMode ActiveDetailMode { get; private set; }
        internal string DetailFallbackReason { get; private set; }
        internal event Action<bool> OverviewCharacterClicked;

        internal MenuCharacterStage(RectTransform parent, MenuCharacterPresentationProfile profile)
        {
            this.profile = profile;
            Root = NewLayer(parent, "Character stage");
            Root.SetAsFirstSibling();
            Root.gameObject.AddComponent<RectMask2D>();

            var shader = Resources.Load<Shader>("MenuCharacterStageArt");
            wallMask = MakeMaterial(shader, 0f);
            lightField = MakeMaterial(shader, 1f, new Vector4(.5f, .51f, .40f, .56f));
            farFogField = MakeMaterial(shader, 2f, new Vector4(.49f, .48f, .57f, .20f));
            midFogField = MakeMaterial(shader, 2f, new Vector4(.52f, .38f, .71f, .16f));
            nearFogField = MakeMaterial(shader, 2f, new Vector4(.44f, .20f, .87f, .12f));
            portraitEdge = MakeMaterial(shader, 3f);

            overview = NewLayer(Root, "Overview");
            overviewMatte = Art(overview, "Black", solid: true);
            overviewWall = Art(overview, "Closed stone wall", wallMask);
            overviewPair = NewLayer(overview, "Overview portrait pair");
            overviewHero = Art(overviewPair, "Protagonist", portraitEdge);
            overviewPartner = Art(overviewPair, "Freycia", portraitEdge);
            // 命中沿用肖像本身的 UI 图像，不新增覆盖整幅舞台的透明按钮。
            heroPointer = overviewHero.gameObject.AddComponent<MenuPortraitPointer>();
            heroPointer.Configure(overviewPair, false, profile?.hero?.overviewHitPolygon,
                OnOverviewPortraitClicked, RefreshOverviewHover);
            partnerPointer = overviewPartner.gameObject.AddComponent<MenuPortraitPointer>();
            partnerPointer.Configure(overviewPair, true, profile?.partner?.overviewHitPolygon,
                OnOverviewPortraitClicked, RefreshOverviewHover);

            detail = NewLayer(Root, "Character detail");
            detailMatte = Art(detail, "Black", solid: true);
            farDepth = NewLayer(detail, "Far depth");
            farWall = Art(farDepth, "Far door wall");
            // 色光位于远墙前方，后续的近处门壁仍会遮住它。
            light = Art(farDepth, "Backlight", lightField);
            seam = Art(farDepth, "Seam light response");
            farFlowers = Art(detail, "Far blue flower sea");
            farFog = Art(detail, "Far fog");
            midFarWall = Art(detail, "Middle far door wall");
            midFlowers = Art(detail, "Middle blue flower sea");
            midFog = Art(detail, "Middle fog");
            midNearWall = Art(detail, "Middle near door wall");
            nearFog = Art(detail, "Near fog");
            nearWall = Art(detail, "Foreground wall");
            var portraitDepth = NewLayer(detail, "Portrait depth");
            detailPortrait = Art(portraitDepth, "Detail portrait", portraitEdge);
            rim = Art(portraitDepth, "Portrait rim light", portraitEdge);
            staticDetail = Art(detail, "Full detail art");

            ShowOverview(false);
            SetVisible(false);
        }

        internal void ShowOverview(bool hasPartner)
        {
            this.hasPartner = hasPartner;
            overviewShowing = true;
            zoomWeight = 0f;
            overview.gameObject.SetActive(true);
            detail.gameObject.SetActive(false);
            RefreshOverview();
        }

        internal void ShowDetail(bool partner)
        {
            partnerDetail = partner;
            overviewShowing = false;
            overview.gameObject.SetActive(false);
            detail.gameObject.SetActive(true);
            RefreshOverviewInteraction();
            RefreshDetail();
        }

        internal void SetZoom(bool partner, float weight)
        {
            zoomPartner = partner;
            zoomWeight = Mathf.Clamp01(weight);
            RefreshZoom();
            RefreshOverviewInteraction();
        }

        internal void SetPointer(float targetX, bool snap = false)
        {
            float deadZone = Mathf.Clamp(profile != null ? profile.pointerDeadZone : 0f, 0f, .99f);
            float clamped = Mathf.Clamp(targetX, -1f, 1f);
            targetPointer = Mathf.Sign(clamped) * Mathf.InverseLerp(deadZone, 1f, Mathf.Abs(clamped));
            if (!snap || parallaxFrozen) return;
            appliedPointer = profile != null && profile.parallaxEnabled ? targetPointer : 0f;
            if (overviewShowing) RefreshOverview();
            else RefreshDetail();
        }

        // 冻结的是当前实际画面位置。持续接收目标值，解冻后从当前位置平滑接回。
        internal void SetParallaxFrozen(bool frozen) => parallaxFrozen = frozen;
        internal void ResetClock() => lastTick = float.NaN;

        // Root 根据当前页、外部面板和转场状态决定是否接受总览点击。
        internal void SetOverviewInteraction(bool enabled)
        {
            overviewInteractionRequested = enabled;
            RefreshOverviewInteraction();
        }

        internal void Tick(float unscaledTime)
        {
            if (Root == null || !Root.gameObject.activeInHierarchy) return;
            float elapsed = float.IsNaN(lastTick) ? 0f : Mathf.Max(0f, unscaledTime - lastTick);
            lastTick = unscaledTime;
            if (profile != null)
            {
                float dt = Mathf.Min(elapsed, .1f);
                if (profile.motionEnabled) ambientTime += dt;
                if (profile.lightingEnabled && profile.lightFlickerEnabled) lightTime += dt;
                if (!parallaxFrozen)
                {
                    float response = Mathf.Max(.01f, profile.pointerResponseTime);
                    float wanted = profile.parallaxEnabled ? targetPointer : 0f;
                    appliedPointer = Mathf.Lerp(appliedPointer, wanted, 1f - Mathf.Exp(-dt / response));
                }
            }
            if (overviewShowing) RefreshOverview();
            else RefreshDetail();
        }

        internal void SetVisible(bool visible)
        {
            if (Root == null) return;
            if (Root.gameObject.activeSelf != visible)
            {
                ResetClock();
                Root.gameObject.SetActive(visible);
            }
            RefreshOverviewInteraction();
        }

        public void Dispose()
        {
            SetOverviewInteraction(false);
            OverviewCharacterClicked = null;
            if (Root != null)
            {
                Root.gameObject.SetActive(false);
                Release(Root.gameObject);
            }
            foreach (var material in materials)
                Release(material);
            materials.Clear();
        }

        private void RefreshOverview()
        {
            Colorize(overviewMatte, Color.black);
            if (profile == null) return;

            float width = Mathf.Clamp(profile.overviewWallWidth, .05f, 1f);
            float feather = Mathf.Clamp(profile.overviewWallFeather, .001f, width * .5f);
            SetArt(overviewWall, profile.overviewWall, new Color(profile.overviewWallBrightness,
                profile.overviewWallBrightness, profile.overviewWallBrightness, 1f));
            if (wallMask != null)
                wallMask.SetVector(ShapeId, new Vector4(width, feather, 0f, 0f));
            else
            {
                var rect = overviewWall.rectTransform;
                rect.anchorMin = new Vector2((1f - width) * .5f, 0f);
                rect.anchorMax = new Vector2((1f + width) * .5f, 1f);
                overviewWall.uvRect = new Rect((1f - width) * .5f, 0f, width, 1f);
            }

            PlacePortrait(overviewHero, profile.hero, true, OverviewTint(profile.hero, heroPointer.IsHovered));
            PlacePortrait(overviewPartner, hasPartner ? profile.partner : null, true,
                OverviewTint(profile.partner, partnerPointer.IsHovered));
            SetPosition(overviewWall.rectTransform, new Vector2(PointerOffset(profile.overviewWallPointerPixels), 0f));
            SetPosition(overviewPair, new Vector2(PointerOffset(profile.overviewPairPointerPixels), 0f));
            RefreshOverviewInteraction();
            RefreshZoom();
        }

        private void RefreshOverviewInteraction()
        {
            bool enabled = overviewInteractionRequested && overviewShowing && zoomWeight <= 0f &&
                Root != null && Root.gameObject.activeInHierarchy;
            bool heroVisible = overviewHero.enabled && overviewHero.texture != null;
            bool partnerVisible = hasPartner && overviewPartner.enabled && overviewPartner.texture != null;
            // 双人总览分别占据左右舞台；贴图透明区域重叠时也不会互抢点击。
            bool splitAtCenter = heroVisible && partnerVisible;
            heroPointer.SetInteraction(enabled && heroVisible, splitAtCenter);
            partnerPointer.SetInteraction(enabled && partnerVisible, splitAtCenter);
        }

        private void OnOverviewPortraitClicked(bool partner)
        {
            if (!overviewInteractionRequested || !overviewShowing || zoomWeight > 0f ||
                Root == null || !Root.gameObject.activeInHierarchy || (partner && !hasPartner)) return;
            // 只把显式目标交给 Root，不能改动当前操控角色或真实装备。
            OverviewCharacterClicked?.Invoke(partner);
        }

        private void RefreshOverviewHover()
        {
            Colorize(overviewHero, OverviewTint(profile?.hero, heroPointer != null && heroPointer.IsHovered));
            Colorize(overviewPartner, OverviewTint(profile?.partner, partnerPointer != null && partnerPointer.IsHovered));
        }

        private static Color OverviewTint(MenuCharacterPresentationProfile.CharacterLook look, bool hovered)
        {
            if (!hovered || look == null) return Color.white;
            // 只叠加轻微角色色调，不改变取景、位移、缩放或命中轮廓。
            Color tint = Color.Lerp(Color.white, look.lightColor, .16f);
            tint.a = 1f;
            return tint;
        }

        private void RefreshZoom()
        {
            if (Root == null) return;
            var target = zoomPartner ? profile?.partner : profile?.hero;
            Vector2 focus = target?.zoomFocus ?? new Vector2(.5f, .5f);
            float scale = Mathf.Lerp(1f, profile != null ? Mathf.Max(1f, profile.overviewZoom) : 1f, zoomWeight);
            // 视差已移动的焦点也参与补偿，因此推近第一帧和整个冻结期都不换屏幕位置。
            Vector2 shiftedFocus = Vector2.Scale(focus - new Vector2(.5f, .5f), Root.rect.size) +
                overviewPair.anchoredPosition;
            Vector2 position = shiftedFocus * (1f - scale);
            SetPosition(overview, position);
            Vector3 zoom = new(scale, scale, 1f);
            if (overview.localScale != zoom) overview.localScale = zoom;
        }

        private void RefreshDetail()
        {
            Colorize(detailMatte, DetailMatte);
            if (profile == null) return;
            var look = partnerDetail ? profile.partner : profile.hero;
            if (look == null) return;
            bool registered = look.layeredBackdrop != null;
            bool hasPortrait = look.detailPortrait != null || look.overviewPortrait != null;
            bool wallsReady = registered ? look.middleWall != null && look.foregroundWall != null :
                profile.wallFar != null && profile.wallNear != null &&
                (profile.wallMidFar != null || profile.wallMidNear != null);
            var reference = look.preferredDetail != null ? look.preferredDetail : look.staticDetail;
            var fullArt = look.detailMode == DetailMode.CompositeReference || !hasPortrait || !wallsReady ? reference : null;
            bool useLayers = fullArt == null;
            ActiveDetailMode = useLayers ? DetailMode.Layered : DetailMode.CompositeReference;
            DetailFallbackReason = look.detailMode == DetailMode.Layered && !hasPortrait ? "缺少独立肖像" :
                look.detailMode == DetailMode.Layered && !wallsReady ? "缺少无人物底图或远、中、近景墙" :
                look.detailMode == DetailMode.CompositeReference && useLayers ? "缺少批准整图" : null;
            SetArt(staticDetail, fullArt, Color.white);

            float gain = LightGain();
            float time = profile.motionEnabled ? ambientTime : 0f;
            float amplitude = profile.motionEnabled ? profile.parallaxPixels : 0f;
            float lightAmount = profile.lightingEnabled ? profile.lightStrength * gain : 0f;
            // 已批准底图自带基础照明，只调对应遮罩，避免第二层整屏色罩改变原构图。
            SetArt(light, useLayers && !registered && lightField != null && lightAmount > 0f ? Texture2D.whiteTexture : null,
                WithAlpha(look.lightColor, lightAmount));
            SetPulse(seam, useLayers ? look.seamMask : null, look.lightColor, (gain - 1f) * .85f);
            SetArt(farWall, useLayers ? registered ? look.layeredBackdrop : profile.wallFar : null,
                registered ? Color.white : new Color(.45f, .43f, .53f));
            SetArt(midFarWall, useLayers && !registered ? profile.wallMidFar : null, new Color(.64f, .60f, .70f));
            SetArt(midNearWall, useLayers ? registered ? look.middleWall : profile.wallMidNear : null,
                registered ? Color.white : new Color(.76f, .73f, .81f));
            SetArt(nearWall, useLayers ? registered ? look.foregroundWall : profile.wallNear : null, Color.white);
            bool independentFlowers = useLayers && !registered && !partnerDetail;
            float flowerResponse = Mathf.Clamp01(.93f + (gain - 1f) * .16f);
            SetArt(farFlowers, independentFlowers ? profile.flowersFar : null, new Color(.62f, .74f, .92f, .76f * flowerResponse));
            SetArt(midFlowers, independentFlowers ? profile.flowersMid : null, WithAlpha(Color.white, flowerResponse));

            float fogStrength = useLayers ? profile.fogStrength * (registered ? .32f : 1f) * (1f + (gain - 1f) * .22f) : 0f;
            SetFog(farFog, profile.fogFar, farFogField, look.fogColor, fogStrength * .63f);
            SetFog(midFog, profile.fogMid, midFogField, look.fogColor, fogStrength * .43f);
            SetFog(nearFog, profile.fogNear, nearFogField, look.fogColor, fogStrength * .28f);

            MoveLayer(farDepth, profile.farPointerPixels, time, amplitude * .24f, .23f, 1.7f, keepCovered: true);
            MoveLayer(midFarWall.rectTransform, profile.midPointerPixels * .8f, time, amplitude * .48f, .29f, .9f);
            MoveLayer(midNearWall.rectTransform, profile.midPointerPixels, time, amplitude * .71f, .41f, 1.4f);
            MoveLayer(nearWall.rectTransform, profile.nearPointerPixels, time, amplitude, .34f, .2f);
            // 注册近墙和中景贴着画幅边缘。扩展边缘采样，保持原画的取景比例。
            SetArtBleed(midNearWall, registered ? new Vector2(0f, EdgeReserve(0f, amplitude * .71f * .37f)) : Vector2.zero);
            SetArtBleed(nearWall, registered ? new Vector2(EdgeReserve(profile.nearPointerPixels, amplitude),
                EdgeReserve(0f, amplitude * .37f)) : Vector2.zero);
            MoveLayer(farFlowers.rectTransform, profile.farPointerPixels * 1.25f, time, amplitude * .21f, .26f, 1.4f);
            MoveLayer(midFlowers.rectTransform, profile.midPointerPixels, time, amplitude * .44f, .32f, 2.3f);
            MoveLayer(farFog.rectTransform, profile.farPointerPixels * 1.4f, time, amplitude * 1.06f, .13f, 2.1f, keepCovered: true);
            MoveLayer(midFog.rectTransform, profile.midPointerPixels * 1.4f, time, amplitude * 1.35f, .17f, .9f, keepCovered: true);
            MoveLayer(nearFog.rectTransform, profile.nearFogPointerPixels, time, amplitude * 1.63f, .21f, 1.2f, keepCovered: true);

            var portraitMaterial = look.detailPortraitUsesCanvas ? null : portraitEdge;
            SetMaterial(detailPortrait, portraitMaterial);
            SetMaterial(rim, portraitMaterial);
            PlacePortrait(detailPortrait, useLayers ? look : null, false, Color.white);
            SetPulse(rim, useLayers && detailPortrait.enabled ? look.rimMask : null, look.lightColor,
                (gain - 1f) * .48f * Mathf.Clamp01(profile.rimStrength * 2f));
            if (rim.enabled) PlaceDetailPortrait(rim.rectTransform, detailPortrait.texture, look);
        }

        private float LightGain()
        {
            if (!profile.lightingEnabled || !profile.lightFlickerEnabled) return 1f;
            float sample = lightTime * profile.lightDetailHz;
            float index = Mathf.Floor(sample);
            float t = sample - index;
            t = t * t * (3f - 2f * t);
            float detail = Mathf.Lerp(LightNoise(index), LightNoise(index + 1f), t);
            float slow = Mathf.Sin(lightTime * profile.lightSlowHz * (2f * Mathf.PI));
            return Mathf.Clamp(1f + slow * profile.lightSlowAmount + detail * profile.lightDetailAmount, .85f, 1.15f);
        }

        private static float LightNoise(float index) =>
            Mathf.Repeat(Mathf.Sin(index * 12.9898f + 27.625f) * 43758.5453f, 1f) * 2f - 1f;

        private static void SetPulse(RawImage image, Texture2D mask, Color tint, float response)
        {
            Color color = response >= 0f ? Color.Lerp(tint, Color.white, .6f) : Color.black;
            color.a = Mathf.Clamp01(Mathf.Abs(response));
            SetArt(image, color.a > .0001f ? mask : null, color);
        }

        private void PlacePortrait(RawImage image, MenuCharacterPresentationProfile.CharacterLook look, bool isOverview, Color tint)
        {
            var texture = isOverview ? look?.overviewPortrait : look?.detailPortrait ?? look?.overviewPortrait;
            SetArt(image, texture, tint);
            if (texture == null) return;
            if (isOverview) FitPortrait(image.rectTransform, texture, look.overviewAnchor, look.overviewHeight);
            else PlaceDetailPortrait(image.rectTransform, texture, look);
        }

        private void PlaceDetailPortrait(RectTransform rect, Texture texture, MenuCharacterPresentationProfile.CharacterLook look)
        {
            if (!look.detailPortraitUsesCanvas || look.detailPortrait == null)
            {
                FitPortrait(rect, texture, look.detailAnchor, look.detailHeight);
                return;
            }
            if (rect.anchorMin != Vector2.zero || rect.anchorMax != Vector2.one)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
            }
            var center = new Vector2(.5f, .5f);
            if (rect.pivot != center) rect.pivot = center;
            if (rect.sizeDelta != Vector2.zero) rect.sizeDelta = Vector2.zero;
            SetPosition(rect, Vector2.zero);
        }

        private void FitPortrait(RectTransform rect, Texture texture, Vector2 anchor, float heightFraction)
        {
            float height = Root.rect.height * heightFraction;
            Vector2 size = new(height * texture.width / Mathf.Max(1, texture.height), height);
            if (rect.anchorMin != anchor || rect.anchorMax != anchor) rect.anchorMin = rect.anchorMax = anchor;
            Vector2 pivot = new(.5f, 0f);
            if (rect.pivot != pivot) rect.pivot = pivot;
            if (rect.sizeDelta != size) rect.sizeDelta = size;
            SetPosition(rect, Vector2.zero);
        }

        private static void SetFog(RawImage image, Texture2D texture, Material field, Color tint, float strength)
        {
            Texture source = null;
            if (strength > 0f) source = texture != null ? texture : field != null ? Texture2D.whiteTexture : null;
            Material material = texture == null && field != null ? field : null;
            SetMaterial(image, material);
            SetArt(image, source, WithAlpha(tint, strength));
        }

        private static void SetMaterial(RawImage image, Material material)
        {
            if (image.material != (material ?? image.defaultMaterial)) image.material = material;
        }

        private static Color WithAlpha(Color color, float amount)
        {
            color.a *= Mathf.Clamp01(amount);
            return color;
        }

        private float PointerOffset(float pixels) => appliedPointer * profile.pointerDirection * pixels * (Root.rect.height / 1080f);

        private float EdgeReserve(float pointerPixels, float ambientPixels = 0f)
            => (pointerPixels * Mathf.Abs(profile.pointerDirection) + ambientPixels + 1f) * (Root.rect.height / 1080f);

        private void SetArtBleed(RawImage image, Vector2 margin)
        {
            var frame = Root.rect.size;
            var uvMargin = new Vector2(margin.x / Mathf.Max(1f, frame.x), margin.y / Mathf.Max(1f, frame.y));
            var uv = new Rect(-uvMargin, Vector2.one + 2f * uvMargin);
            var size = 2f * margin;
            if (image.rectTransform.sizeDelta != size) image.rectTransform.sizeDelta = size;
            if (image.uvRect != uv) image.uvRect = uv;
        }

        private void MoveLayer(RectTransform rect, float pointerPixels, float time, float amplitude, float rate, float phase,
            bool keepCovered = false)
        {
            var size = Root.rect.size;
            float pixels = size.y / 1080f;
            float drift = amplitude * pixels;
            Vector2 shift = new(PointerOffset(pointerPixels) + drift * Mathf.Sin(time * rate + phase),
                drift * .37f * Mathf.Sin(time * rate * .73f + phase + 1.2f));
            // 让底图和雾都覆盖视差极限，避免图层边界露到画幅内。
            if (keepCovered && size.x > 0f)
            {
                Vector2 extent = size * (2f * EdgeReserve(pointerPixels, amplitude) / size.x);
                if (rect.sizeDelta != extent) rect.sizeDelta = extent;
            }
            SetPosition(rect, shift);
        }

        private static void SetPosition(RectTransform rect, Vector2 position)
        {
            if (rect.anchoredPosition != position) rect.anchoredPosition = position;
        }

        private static void Colorize(RawImage image, Color color)
        {
            if (image.color != color) image.color = color;
        }

        private static void SetArt(RawImage image, Texture texture, Color color)
        {
            if (image.texture != texture) image.texture = texture;
            if (image.enabled != (texture != null)) image.enabled = texture != null;
            Colorize(image, color);
        }

        private Material MakeMaterial(Shader shader, float mode, Vector4? shape = null)
        {
            if (shader == null || !shader.isSupported) return null;
            var material = new Material(shader)
            {
                name = "Menu character stage",
                hideFlags = HideFlags.HideAndDontSave
            };
            material.SetFloat(ModeId, mode);
            if (shape.HasValue) material.SetVector(ShapeId, shape.Value);
            materials.Add(material);
            return material;
        }

        private static RawImage Art(RectTransform parent, string name, Material material = null, bool solid = false)
        {
            var image = NewLayer(parent, name).gameObject.AddComponent<RawImage>();
            image.material = material;
            image.raycastTarget = false;
            image.texture = solid ? Texture2D.whiteTexture : null;
            image.enabled = solid;
            return image;
        }

        private static RectTransform NewLayer(RectTransform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static void Release(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
