/*
 * 脚本：MenuCharacterStage
 * 功能：在现有 Canvas 内摆放独立肖像、总览石墙和详情景深图层。
 * 边界：肖像仅报告指针选择；菜单切页、黑幕时序和全局角色身份由调用者处理。
 */
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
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
        private readonly RectTransform detail;
        private readonly RawImage overviewWall, overviewHero, overviewPartner, overviewMatte;
        private readonly MenuPortraitPointer heroPointer, partnerPointer;
        private readonly RawImage detailMatte, light, farWall, midFarWall, midNearWall, nearWall;
        private readonly RawImage farFlowers, midFlowers, farFog, midFog, nearFog, detailPortrait, rim, staticDetail;
        private readonly Material wallMask, lightField;
        private readonly Material farFogField, midFogField, nearFogField, portraitEdge;
        private bool overviewShowing = true, hasPartner, partnerDetail;
        private float ambientTime, lastTick = float.NaN, zoomWeight;
        private bool zoomPartner, overviewInteractionRequested;

        internal RectTransform Root { get; }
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
            overviewHero = Art(overview, "Protagonist", portraitEdge);
            overviewPartner = Art(overview, "Freycia", portraitEdge);
            // 命中沿用肖像本身的 UI 图像，不新增覆盖整幅舞台的透明按钮。
            heroPointer = overviewHero.gameObject.AddComponent<MenuPortraitPointer>();
            heroPointer.Configure(Root, false, profile?.hero?.overviewHitPolygon,
                OnOverviewPortraitClicked, RefreshOverviewHover);
            partnerPointer = overviewPartner.gameObject.AddComponent<MenuPortraitPointer>();
            partnerPointer.Configure(Root, true, profile?.partner?.overviewHitPolygon,
                OnOverviewPortraitClicked, RefreshOverviewHover);

            detail = NewLayer(Root, "Character detail");
            detailMatte = Art(detail, "Black", solid: true);
            farWall = Art(detail, "Far door wall");
            // 色光位于远墙前方，后续的近处门壁仍会遮住它。
            light = Art(detail, "Backlight", lightField);
            farFlowers = Art(detail, "Far blue flower sea");
            farFog = Art(detail, "Far fog");
            midFarWall = Art(detail, "Middle far door wall");
            midFlowers = Art(detail, "Middle blue flower sea");
            midFog = Art(detail, "Middle fog");
            midNearWall = Art(detail, "Middle near door wall");
            nearFog = Art(detail, "Near fog");
            nearWall = Art(detail, "Foreground wall");
            detailPortrait = Art(detail, "Detail portrait", portraitEdge);
            rim = Art(detail, "Portrait rim light", portraitEdge);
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

        // Root 根据当前页、外部面板和转场状态决定是否接受总览点击。
        internal void SetOverviewInteraction(bool enabled)
        {
            overviewInteractionRequested = enabled;
            RefreshOverviewInteraction();
        }

        internal void Tick(float unscaledTime)
        {
            if (Root == null || !Root.gameObject.activeInHierarchy) return;
            if (!float.IsNaN(lastTick) && profile != null && profile.motionEnabled)
                ambientTime += Mathf.Clamp(unscaledTime - lastTick, 0f, .06f);
            lastTick = unscaledTime;
            if (overviewShowing) RefreshOverview();
            else RefreshDetail();
        }

        internal void SetVisible(bool visible)
        {
            if (Root == null) return;
            if (Root.gameObject.activeSelf != visible)
            {
                lastTick = float.NaN;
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
            // 只抵消围绕中心缩放造成的焦点漂移，保持 focus 原来的屏幕位置。
            Vector2 position = Vector2.Scale(new Vector2(.5f, .5f) - focus, Root.rect.size) * (scale - 1f);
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
            var fullArt = look.preferredDetail;
            if (fullArt == null && (!profile.HasDetailWalls || (look.detailPortrait == null && look.overviewPortrait == null)))
                fullArt = look.staticDetail;
            bool fullStill = fullArt != null;
            // 整图铺满画布，角色和墙雾已经包含在画面内。
            SetArt(staticDetail, fullArt, Color.white);

            float time = profile.motionEnabled ? ambientTime : 0f;
            float amplitude = profile.motionEnabled ? profile.parallaxPixels : 0f;
            float cycle = profile.motionEnabled ? 1f + .055f * Mathf.Sin(time * 1.23f) +
                .028f * Mathf.Sin(time * 2.77f + 1.2f) : 1f;
            float lightAmount = profile.lightingEnabled ? profile.lightStrength * cycle : 0f;
            SetArt(light, !fullStill && lightField != null && lightAmount > 0f ? Texture2D.whiteTexture : null,
                WithAlpha(look.lightColor, lightAmount));

            SetArt(farWall, fullStill ? null : profile.wallFar, new Color(.45f, .43f, .53f));
            SetArt(midFarWall, fullStill ? null : profile.wallMidFar, new Color(.64f, .60f, .70f));
            SetArt(midNearWall, fullStill ? null : profile.wallMidNear, new Color(.76f, .73f, .81f));
            SetArt(nearWall, fullStill ? null : profile.wallNear, Color.white);
            SetArt(farFlowers, fullStill || partnerDetail ? null : profile.flowersFar, new Color(.62f, .74f, .92f, .76f));
            SetArt(midFlowers, fullStill || partnerDetail ? null : profile.flowersMid, Color.white);

            float fogStrength = fullStill ? 0f : profile.fogStrength;
            SetFog(farFog, profile.fogFar, farFogField, look.fogColor, fogStrength * .63f);
            SetFog(midFog, profile.fogMid, midFogField, look.fogColor, fogStrength * .43f);
            SetFog(nearFog, profile.fogNear, nearFogField, look.fogColor, fogStrength * .28f);

            MoveLayer(farWall, time, amplitude * .24f, .23f, 1.7f);
            MoveLayer(midFarWall, time, amplitude * .48f, .29f, .9f);
            MoveLayer(midNearWall, time, amplitude * .71f, .41f, 1.4f);
            MoveLayer(nearWall, time, amplitude, .34f, .2f);
            MoveLayer(farFlowers, time, amplitude * .21f, .26f, 1.4f);
            MoveLayer(midFlowers, time, amplitude * .44f, .32f, 2.3f);
            MoveLayer(farFog, time, amplitude * 1.06f, .13f, 2.1f);
            MoveLayer(midFog, time, amplitude * 1.35f, .17f, .9f);
            MoveLayer(nearFog, time, amplitude * 1.63f, .21f, 1.2f);

            PlacePortrait(detailPortrait, fullStill ? null : look, false, Color.white);
            var rimTexture = fullStill || !profile.lightingEnabled ? null : look.rimMask;
            SetArt(rim, rimTexture, WithAlpha(look.lightColor, profile.rimStrength * cycle));
            if (rimTexture != null && detailPortrait.enabled)
                FitPortrait(rim.rectTransform, detailPortrait.texture, look.detailAnchor, look.detailHeight);
        }

        private void PlacePortrait(RawImage image, MenuCharacterPresentationProfile.CharacterLook look, bool isOverview, Color tint)
        {
            var texture = isOverview ? look?.overviewPortrait : look?.detailPortrait ?? look?.overviewPortrait;
            SetArt(image, texture, tint);
            if (texture != null)
                FitPortrait(image.rectTransform, texture, isOverview ? look.overviewAnchor : look.detailAnchor,
                    isOverview ? look.overviewHeight : look.detailHeight);
        }

        private void FitPortrait(RectTransform rect, Texture texture, Vector2 anchor, float heightFraction)
        {
            float height = Root.rect.height * heightFraction;
            Vector2 size = new(height * texture.width / Mathf.Max(1, texture.height), height);
            if (rect.anchorMin != anchor) rect.anchorMin = rect.anchorMax = anchor;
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
            if (image.material != (material ?? image.defaultMaterial)) image.material = material;
            SetArt(image, source, WithAlpha(tint, strength));
        }

        private static Color WithAlpha(Color color, float amount)
        {
            color.a *= Mathf.Clamp01(amount);
            return color;
        }

        private static void MoveLayer(RawImage image, float time, float amplitude, float rate, float phase)
        {
            if (!image.enabled) return;
            float margin = amplitude * 2f;
            Vector2 shift = new(amplitude * Mathf.Sin(time * rate + phase),
                amplitude * .37f * Mathf.Sin(time * rate * .73f + phase + 1.2f));
            var rect = image.rectTransform;
            var extent = new Vector2(margin * 2f, margin * 2f);
            if (rect.sizeDelta != extent) rect.sizeDelta = extent;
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
