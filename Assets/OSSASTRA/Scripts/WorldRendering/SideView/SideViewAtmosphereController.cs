/* 脚本：SideViewAtmosphereController
 * 功能：按场景默认或同场请求求值，与原成片材质合并成当前相机的一帧有效值。
 * 边界：只拥有本相机的运行材质，场景选择、基础成片和预设资产均不被回写。
 */
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    [AddComponentMenu("OSSASTRA/横版/场景氛围")]
    public sealed class SideViewAtmosphereController : MonoBehaviour
    {
        private static readonly int SaturationId = Shader.PropertyToID("_SvWorldSaturation");
        private static readonly int BloomIntensityId = Shader.PropertyToID("_SvBloomIntensity");
        private static readonly int BloomRadiusId = Shader.PropertyToID("_SvBloomSize");
        private static readonly int GrainStrengthId = Shader.PropertyToID("_SvNoiseStrength");
        private static readonly int GrainChannelsId = Shader.PropertyToID("_SvNoiseColor");
        private static readonly int GrainTextureId = Shader.PropertyToID("_SvNoiseTexture");
        private static readonly int FogId = Shader.PropertyToID("_SvAtmosFog");
        private static readonly int ShadowFogId = Shader.PropertyToID("_SvAtmosShadowFog");
        private static readonly int SoftId = Shader.PropertyToID("_SvAtmosSoft");
        private static readonly int FarId = Shader.PropertyToID("_SvAtmosFar");
        private static readonly Vector4 NeutralUiGrade = new Vector4(1f, 1f, 0f, 0f);

        [SerializeField] private SceneAtmosphereProfileSO sceneDefaultProfile = null;
        [SerializeField, Range(0f, 1f)] private float sceneStrength = 1f;
        [SerializeField, Min(0f)] private float defaultTransitionSeconds = .8f;

        private bool hasProfileOverride;
        private SceneAtmosphereProfileSO profileOverride;
        private bool previewBase;
        private Material ownedGrade;
        private Snapshot transitionStart;
        private double transitionStartTime;
        private float transitionSeconds;
        private Vector4 uiGrade = NeutralUiGrade;

        public SceneAtmosphereProfileSO SceneDefaultProfile => sceneDefaultProfile;
        public float SceneStrength => Mathf.Clamp01(sceneStrength);
        public float DefaultTransitionSeconds => Mathf.Max(0f, defaultTransitionSeconds);
        public SceneAtmosphereProfileSO TargetProfile => hasProfileOverride ? profileOverride : sceneDefaultProfile;
        public bool IsPreviewingBase => previewBase;
        public bool IsApplied => ownedGrade != null && EffectiveMaterial == ownedGrade;
        public float TransitionProgress { get; private set; } = 1f;
        public Material EffectiveMaterial { get; private set; }
        internal Color PortraitAmbient { get; private set; }
        public string Status { get; private set; } = "等待相机绘制";

        public void SetProfile(SceneAtmosphereProfileSO profile, float seconds = -1f)
        {
            ChangeTarget(true, profile, seconds);
        }

        public void RestoreSceneDefault(float seconds = -1f)
        {
            ChangeTarget(false, null, seconds);
        }

        public void SetBasePreview(bool enabled)
        {
            previewBase = enabled;
        }

        private void ChangeTarget(bool useOverride, SceneAtmosphereProfileSO profile, float seconds)
        {
            float duration = seconds < 0f ? DefaultTransitionSeconds : seconds;
            if (duration > 0f && useOverride == hasProfileOverride && profile == profileOverride)
                return;

            double now = Time.unscaledTimeAsDouble;
            transitionStart = CurrentSnapshot(now);
            transitionStartTime = now;
            transitionSeconds = duration;
            hasProfileOverride = useOverride;
            profileOverride = profile;
        }

        // The caller shares this result with role-light protection and all passes of this camera render.
        public Material PrepareFrame(Material baseGrade, bool supported)
        {
            if (!isActiveAndEnabled || !supported)
                return UseBase(baseGrade, "当前相机或渲染方案未启用氛围");
            if (baseGrade == null)
                return UseBase(null, "缺少基础成片材质");

            Snapshot snapshot = CurrentSnapshot(Time.unscaledTimeAsDouble);
            if (previewBase)
                return UseBase(baseGrade, "临时预览基础画面");
            if (!baseGrade.HasProperty(FogId) || !baseGrade.HasProperty(SoftId) || !baseGrade.HasProperty(FarId))
                return UseBase(baseGrade, "基础成片材质缺少氛围参数");

            if (snapshot.IsWorldNeutral)
            {
                UseBase(baseGrade, "基础画面");
                uiGrade = snapshot.UiGrade;
                PortraitAmbient = snapshot.PortraitAmbient;
                return baseGrade;
            }

            if (ownedGrade != null && ownedGrade.shader != baseGrade.shader)
                ReleaseFrame();
            if (ownedGrade == null)
            {
                ownedGrade = new Material(baseGrade)
                {
                    name = "横版相机氛围成片",
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
            else
                ownedGrade.CopyPropertiesFromMaterial(baseGrade);

            snapshot.Apply(ownedGrade);
            uiGrade = snapshot.UiGrade;
            PortraitAmbient = snapshot.PortraitAmbient;
            EffectiveMaterial = ownedGrade;
            Status = TransitionProgress < 1f ? "正在过渡" : "氛围已生效";
            return ownedGrade;
        }

        internal bool TryGetUiGrade(out Vector4 grade)
        {
            grade = uiGrade;
            return grade.x != 1f || grade.y != 1f;
        }

        public void ReleaseFrame()
        {
            if (ownedGrade != null)
            {
                if (Application.isPlaying) Destroy(ownedGrade);
                else DestroyImmediate(ownedGrade);
                ownedGrade = null;
            }
            EffectiveMaterial = null;
            uiGrade = NeutralUiGrade;
            PortraitAmbient = Color.clear;
        }

        private Material UseBase(Material baseGrade, string status)
        {
            ReleaseFrame();
            EffectiveMaterial = baseGrade;
            Status = status;
            return baseGrade;
        }

        private Snapshot CurrentSnapshot(double now)
        {
            Snapshot target = Snapshot.FromProfile(TargetProfile, SceneStrength);
            TransitionProgress = transitionSeconds > 0f
                ? Mathf.Clamp01((float)((now - transitionStartTime) / transitionSeconds))
                : 1f;
            return TransitionProgress >= 1f
                ? target
                : Snapshot.Lerp(transitionStart, target, TransitionProgress);
        }

        private void OnDisable()
        {
            ReleaseFrame();
            hasProfileOverride = false;
            profileOverride = null;
            previewBase = false;
            transitionSeconds = 0f;
            TransitionProgress = 1f;
            Status = "相机氛围已停用";
        }

        // Relative to the base grade, so even an interrupted transition follows live edits to the base.
        private struct Snapshot
        {
            private float saturation;
            private float bloomIntensity;
            private float bloomRadius;
            private float fogDensity;
            private float farFogDensity;
            private float weightedShadowFog;
            private Vector4 weightedFogColor;
            // 借用作者选择的雾色色相作为环境参考。权重仅取场景强度，与雾密度、距离无关。
            private Vector4 weightedPortraitTint;
            private float uiDesaturation;
            private float uiContrastDelta;
            private Vector2 weightedSoft;
            private Vector2 weightedGrain;
            private float monochrome;
            private Texture2D fallbackGrainTexture;

            public bool IsWorldNeutral => saturation == 1f && bloomIntensity == 1f && bloomRadius == 1f &&
                fogDensity == 0f && farFogDensity == 0f && weightedSoft.x == 0f && weightedGrain.x == 0f;
            public Vector4 UiGrade => new Vector4(1f - uiDesaturation, 1f + uiContrastDelta, 0f, 0f);
            public Color PortraitAmbient => weightedPortraitTint.w > 0f
                ? new Color(weightedPortraitTint.x / weightedPortraitTint.w, weightedPortraitTint.y / weightedPortraitTint.w,
                    weightedPortraitTint.z / weightedPortraitTint.w, weightedPortraitTint.w) : Color.clear;

            public static Snapshot FromProfile(SceneAtmosphereProfileSO profile, float strength)
            {
                if (profile == null || strength == 0f)
                    return new Snapshot { saturation = 1f, bloomIntensity = 1f, bloomRadius = 1f };

                float fog = Mathf.Clamp01(profile.fogDensity) * strength;
                float far = Mathf.Clamp01(profile.farFogDensity) * strength;
                float tintWeight = Mathf.Max(fog, far);
                Color tint = profile.fogColor.linear;
                float saturation = Mathf.Lerp(1f, Mathf.Clamp01(profile.colorRetention), strength);
                float soft = profile.softRadius > 0f ? Mathf.Clamp01(profile.softAmount) * strength : 0f;
                float grain = profile.overrideGrain ? strength : 0f;
                return new Snapshot
                {
                    saturation = saturation,
                    bloomIntensity = Mathf.Lerp(1f, Mathf.Clamp(profile.bloomIntensityMultiplier, 0f, 2f), strength),
                    bloomRadius = Mathf.Lerp(1f, Mathf.Clamp(profile.bloomRadiusMultiplier, 0f, 2f), strength),
                    fogDensity = fog,
                    farFogDensity = far,
                    weightedShadowFog = fog * Mathf.Clamp01(profile.shadowFogResponse),
                    weightedFogColor = new Vector4(tint.r * tintWeight, tint.g * tintWeight, tint.b * tintWeight, tintWeight),
                    weightedPortraitTint = new Vector4(profile.fogColor.r, profile.fogColor.g, profile.fogColor.b, 1f) * strength,
                    uiDesaturation = (1f - Mathf.Clamp01(profile.uiSaturation)) * strength,
                    uiContrastDelta = (Mathf.Clamp(profile.uiContrast, .5f, 1.5f) - 1f) * strength,
                    weightedSoft = new Vector2(soft, soft * Mathf.Clamp(profile.softRadius, 0f, 12f)),
                    weightedGrain = new Vector2(grain, grain * Mathf.Clamp01(profile.grainStrength)),
                    monochrome = grain * Mathf.Clamp01(profile.grainMonochrome),
                    fallbackGrainTexture = grain > 0f ? profile.fallbackGrainTexture : null
                };
            }

            public static Snapshot Lerp(Snapshot from, Snapshot to, float t)
            {
                return new Snapshot
                {
                    saturation = Mathf.Lerp(from.saturation, to.saturation, t),
                    bloomIntensity = Mathf.Lerp(from.bloomIntensity, to.bloomIntensity, t),
                    bloomRadius = Mathf.Lerp(from.bloomRadius, to.bloomRadius, t),
                    fogDensity = Mathf.Lerp(from.fogDensity, to.fogDensity, t),
                    farFogDensity = Mathf.Lerp(from.farFogDensity, to.farFogDensity, t),
                    weightedShadowFog = Mathf.Lerp(from.weightedShadowFog, to.weightedShadowFog, t),
                    weightedFogColor = Vector4.Lerp(from.weightedFogColor, to.weightedFogColor, t),
                    weightedPortraitTint = Vector4.Lerp(from.weightedPortraitTint, to.weightedPortraitTint, t),
                    uiDesaturation = Mathf.Lerp(from.uiDesaturation, to.uiDesaturation, t),
                    uiContrastDelta = Mathf.Lerp(from.uiContrastDelta, to.uiContrastDelta, t),
                    weightedSoft = Vector2.Lerp(from.weightedSoft, to.weightedSoft, t),
                    weightedGrain = Vector2.Lerp(from.weightedGrain, to.weightedGrain, t),
                    monochrome = Mathf.Lerp(from.monochrome, to.monochrome, t),
                    fallbackGrainTexture = to.fallbackGrainTexture != null ? to.fallbackGrainTexture : from.fallbackGrainTexture
                };
            }

            public void Apply(Material grade)
            {
                grade.SetFloat(SaturationId, grade.GetFloat(SaturationId) * saturation);
                grade.SetFloat(BloomIntensityId, grade.GetFloat(BloomIntensityId) * bloomIntensity);
                grade.SetFloat(BloomRadiusId, grade.GetFloat(BloomRadiusId) * bloomRadius);
                if (weightedGrain.x > 0f && grade.GetTexture(GrainTextureId) == null && fallbackGrainTexture != null)
                    grade.SetTexture(GrainTextureId, fallbackGrainTexture);
                if (weightedGrain.x > 0f && grade.GetTexture(GrainTextureId) != null)
                {
                    float baseGrain = grade.GetFloat(GrainStrengthId);
                    grade.SetFloat(GrainStrengthId, baseGrain * (1f - weightedGrain.x) + weightedGrain.y);
                    grade.SetVector(GrainChannelsId, Vector4.Lerp(grade.GetVector(GrainChannelsId), Vector4.one, monochrome));
                }

                float tintScale = weightedFogColor.w > 0f ? 1f / weightedFogColor.w : 0f;
                grade.SetVector(FogId, new Vector4(weightedFogColor.x * tintScale, weightedFogColor.y * tintScale,
                    weightedFogColor.z * tintScale, fogDensity));
                if (grade.HasProperty(ShadowFogId))
                    grade.SetFloat(ShadowFogId, fogDensity > 0f ? weightedShadowFog / fogDensity : 0f);
                float radius = weightedSoft.x > 0f ? weightedSoft.y / weightedSoft.x : 0f;
                grade.SetVector(SoftId, new Vector4(weightedSoft.x, radius, 0f, 0f));
                grade.SetFloat(FarId, farFogDensity);
            }
        }
    }
}
