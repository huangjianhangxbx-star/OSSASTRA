/*
 * 在独立的 uGUI 裁剪区内展示交互立绘。
 * Spine 仅在资源或取景骨骼变化时重新校准；逐帧播放不会改写取景。
 */
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace Ossastra.Commerce.Presentation
{
    [RequireComponent(typeof(Canvas))]
    public sealed class CharacterPortraitView : MonoBehaviour
    {
        private Canvas viewCanvas;
        private CharacterPortraitProfile profile;
        private CanvasGroup opacity;
        private RectTransform crop;
        private RectTransform artwork;
        private SkeletonGraphic graphic;
        private SkeletonGraphic prefab;
        private Texture2D image;
        private string skin, animationName, referenceBone;
        private bool showing;
        private MaskableGraphic colorTarget;
        private PortraitAtmosphereMaterials atmosphereMaterials;

        public bool HasSpine => graphic != null && graphic.IsValid;

        private void Awake()
        {
            viewCanvas = GetComponent<Canvas>();
            viewCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            viewCanvas.sortingOrder = 174;
            viewCanvas.enabled = false;

            var cropObject = new GameObject("Portrait Crop", typeof(RectTransform), typeof(RectMask2D), typeof(CanvasGroup));
            crop = (RectTransform)cropObject.transform;
            crop.SetParent(transform, false);
            crop.pivot = Vector2.zero;
            opacity = cropObject.GetComponent<CanvasGroup>();
            opacity.alpha = 0;
            opacity.blocksRaycasts = false;
            opacity.interactable = false;
            artwork = (RectTransform)new GameObject("Artwork", typeof(RectTransform)).transform;
            artwork.SetParent(crop, false);
            artwork.anchorMin = artwork.anchorMax = artwork.pivot = new Vector2(.5f, 1f);
            enabled = false;
        }

        public void Show(CharacterPortraitProfile value, float canvasScale)
        {
            if (value == null) { Hide(true); return; }
            bool reveal = !showing || profile != value;
            profile = value;
            showing = true;
            enabled = true;
            viewCanvas.enabled = true;
            viewCanvas.scaleFactor = canvasScale;
            if (reveal)
            {
                RefreshArtwork();
                UpdateAtmosphere();
                ApplyPlacement();
            }
        }

        public void Hide(bool immediate)
        {
            showing = false;
            if (immediate || !viewCanvas.enabled)
            {
                opacity.alpha = 0;
                SuspendRendering();
            }
        }

        private void SuspendRendering()
        {
            viewCanvas.enabled = false;
            artwork.gameObject.SetActive(false);
            enabled = false;
        }

        private void OnDisable()
        {
            if (viewCanvas == null) return;
            ReleaseAtmosphere();
            viewCanvas.enabled = false;
            artwork.gameObject.SetActive(false);
            opacity.alpha = 0;
            showing = false;
        }

        private void Update()
        {
            if (profile == null) { Hide(true); return; }
            if (showing)
            {
                RefreshArtwork();
                ApplyPlacement();
            }
            UpdateAtmosphere();
            float duration = showing ? profile.fadeSeconds : profile.fadeOutSeconds;
            float target = showing ? 1f : 0f;
            opacity.alpha = duration <= 0 ? target : Mathf.MoveTowards(opacity.alpha, target, Time.unscaledDeltaTime / duration);
            if (!showing && opacity.alpha <= 0) SuspendRendering();
        }

        private void ApplyPlacement()
        {
            crop.anchorMin = crop.anchorMax = profile.screenAnchor;
            crop.anchoredPosition = profile.offset;
            crop.sizeDelta = new Vector2(Mathf.Max(1f, profile.cropSize.x), Mathf.Max(1f, profile.cropSize.y));
            artwork.anchoredPosition = profile.imageOffset;
            artwork.localScale = Vector3.one * Mathf.Max(.01f, profile.scale);
        }

        private void RefreshArtwork()
        {
            if (!artwork.gameObject.activeSelf) artwork.gameObject.SetActive(true);
            if (prefab == profile.skeletonGraphicPrefab && image == profile.fallbackImage &&
                skin == profile.skin && animationName == profile.idleAnimation && referenceBone == profile.referenceBone) return;
            ReleaseAtmosphere();
            colorTarget = null;
            foreach (Transform child in artwork)
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            graphic = null;
            prefab = profile.skeletonGraphicPrefab;
            image = profile.fallbackImage;
            skin = profile.skin;
            animationName = profile.idleAnimation;
            referenceBone = profile.referenceBone;

            if (prefab != null && PrepareSpine()) { colorTarget = graphic; return; }
            if (image == null) return;
            var art = new GameObject("Portrait Source Image", typeof(RectTransform), typeof(RawImage));
            var rect = (RectTransform)art.transform;
            rect.SetParent(artwork, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(image.width, image.height);
            var fallback = art.GetComponent<RawImage>();
            fallback.texture = image;
            fallback.raycastTarget = false;
            colorTarget = fallback;
        }

        private void UpdateAtmosphere()
        {
            if (colorTarget == null) return;
            if (atmosphereMaterials == null) atmosphereMaterials = new PortraitAtmosphereMaterials(colorTarget);
            atmosphereMaterials.Update(profile.EffectiveAtmosphere);
        }

        private void ReleaseAtmosphere()
        {
            atmosphereMaterials?.Release();
            atmosphereMaterials = null;
        }

        private bool PrepareSpine()
        {
            graphic = Instantiate(prefab, artwork, false);
            graphic.gameObject.SetActive(true);
            graphic.raycastTarget = false;
            graphic.layoutScaleMode = SkeletonGraphic.LayoutMode.None;
            graphic.Initialize(false, true);
            if (!graphic.IsValid || graphic.Skeleton == null)
            {
                graphic.gameObject.SetActive(false);
                Destroy(graphic.gameObject);
                graphic = null;
                return false;
            }

            var skeleton = graphic.Skeleton;
            if (!string.IsNullOrEmpty(skin) && skeleton.Data.FindSkin(skin) != null)
                skeleton.SetSkin(skin);
            skeleton.SetupPose();
            skeleton.UpdateWorldTransform(Spine.Physics.None);
            float[] scratch = null;
            skeleton.GetBounds(out float x, out float y, out float width, out float height, ref scratch);
            if (width > 0f && height > 0f && !float.IsInfinity(width) && !float.IsInfinity(height))
            {
                var bone = string.IsNullOrWhiteSpace(referenceBone) ? null : skeleton.FindBone(referenceBone);
                var reference = bone == null ? new Vector2(x + width * .5f, y + height) : new Vector2(bone.AppliedPose.WorldX, bone.AppliedPose.WorldY);
                float units = graphic.CanvasReferencePixelsPerUnit;
                graphic.SetScaledPivotOffset(-reference * units);
                var rect = graphic.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
                rect.pivot = new Vector2((reference.x - x) / width, (reference.y - y) / height);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(width, height) * units;
            }
            var anim = graphic.GetComponent<SkeletonAnimation>();
            if (anim != null)
            {
                anim.unscaledTime = true;
                anim.Initialize(false, true);
                if (!string.IsNullOrEmpty(animationName) && skeleton.Data.FindAnimation(animationName) != null)
                    anim.AnimationState?.SetAnimation(0, animationName, true);
            }
            return true;
        }
    }
}
