/*
 * 角色交互立绘的取景、显示资源与实时背景参数。
 * 资源用于交互 Canvas；角色世界模型和互动物品归原系统管理。
 */
using Spine.Unity;
using UnityEngine;
using System;

namespace Ossastra.Commerce.Presentation
{
    public enum PortraitAtmosphereMode
    {
        [InspectorName("A 原色")] Original,
        [InspectorName("B 共享场景调色")] Shared,
        [InspectorName("C 共享场景调色与环境色")] SharedWithAmbient
    }

    [Serializable]
    public struct PortraitAtmosphereResponse
    {
        [InspectorName("场景调色模式")] public PortraitAtmosphereMode mode;
        [Range(0, 1), InspectorName("颜色跟随强度")] public float colorStrength;
        [Range(0, 1), InspectorName("明暗跟随强度")] public float lightStrength;
        [Range(0, 1), InspectorName("环境色跟随强度（C 档）")] public float ambientStrength;

        public static PortraitAtmosphereResponse Recommended => new PortraitAtmosphereResponse
        {
            mode = PortraitAtmosphereMode.Shared, colorStrength = .65f, lightStrength = .30f, ambientStrength = .12f
        };

        internal Vector4 Weights => mode == PortraitAtmosphereMode.Original ? Vector4.zero : new Vector4(
            Mathf.Clamp01(colorStrength), Mathf.Clamp01(lightStrength),
            mode == PortraitAtmosphereMode.SharedWithAmbient ? Mathf.Clamp01(ambientStrength) : 0f, 0f);
    }

    [CreateAssetMenu(menuName = "OSSASTRA/交互/角色立绘")]
    public sealed class CharacterPortraitProfile : ScriptableObject
    {
        [Header("立绘资源")]
        [InspectorName("Spine UI 预制体")]
        public SkeletonGraphic skeletonGraphicPrefab;
        [InspectorName("备用原画")]
        public Texture2D fallbackImage;
        [InspectorName("皮肤")]
        public string skin;
        [InspectorName("待机动画")]
        public string idleAnimation = "animation";
        [InspectorName("取景参考骨骼")]
        public string referenceBone;

        [Header("屏幕取景")]
        [Tooltip("以画布左下为原点的归一化坐标。该点定位裁剪区域左下角。")]
        [InspectorName("屏幕锚点")]
        public Vector2 screenAnchor;
        [InspectorName("裁剪区域位置")]
        public Vector2 offset = new Vector2(60, 0);
        [InspectorName("裁剪范围")]
        public Vector2 cropSize = new Vector2(620, 755);
        [Tooltip("相对于裁剪区顶部中心的位置。")]
        [InspectorName("立绘偏移")]
        public Vector2 imageOffset = new Vector2(0, -24);
        [Min(.01f), InspectorName("立绘缩放")]
        public float scale = .62f;

        [Header("交互氛围")]
        [Min(0f), InspectorName("入场时间")]
        public float fadeSeconds = .16f;
        [Min(0f), InspectorName("退场时间")]
        public float fadeOutSeconds = .12f;
        [Range(0, 12), InspectorName("背景模糊")]
        public float blurStrength = 6f;
        [Range(1, 4), InspectorName("模糊降采样倍数")]
        public int blurDownsample = 2;
        [Range(0, 1), InspectorName("背景压暗")]
        public float backgroundDim = .28f;

        [InspectorName("立绘场景调色")]
        public PortraitAtmosphereResponse atmosphere = new PortraitAtmosphereResponse
            { mode = PortraitAtmosphereMode.Original, colorStrength = .65f, lightStrength = .30f, ambientStrength = .12f };

#if UNITY_EDITOR
        // Enter Play can preserve domain and asset instances. A new session expires their
        // previews without a registry retaining temporary profiles or art assets.
        private static int previewSession;
        [NonSerialized] private int previewGeneration;
        [NonSerialized] private bool previewing;
        [NonSerialized] private PortraitAtmosphereResponse preview;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPreviews() => previewSession++;

        public void SetAtmospherePreview(PortraitAtmosphereResponse value)
        {
            if (!Application.isPlaying) return;
            preview = value;
            previewing = true;
            previewGeneration = previewSession;
        }

        public void ClearAtmospherePreview() => previewing = false;
        public bool HasAtmospherePreview => Application.isPlaying && previewing && previewGeneration == previewSession;
        public PortraitAtmosphereResponse EffectiveAtmosphere => HasAtmospherePreview ? preview : atmosphere;
#else
        public PortraitAtmosphereResponse EffectiveAtmosphere => atmosphere;
#endif
    }
}
