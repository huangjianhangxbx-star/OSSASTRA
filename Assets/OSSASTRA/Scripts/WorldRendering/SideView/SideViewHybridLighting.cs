using Ossastra.SideView.TerrainWorkshop;
using Ossastra.WorldRendering.VoxelSurface;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Ossastra.WorldRendering.SideView
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class SideViewHybridLighting : MonoBehaviour
    {
        public TerrainWorkshopRoot workshop;
        public Light keyLight;
        public Light directionalFill;
        public bool surfaceEffects = true;
        public bool groundMask = true;
        public bool airEffects = true;
        public bool atmosphereLights = true;
        public bool preserveHdrHighlights = true;
        [Tooltip("附着在地图空间的后方光束平面深度。三维不透明面以实际深度遮挡光束。")]
        public float behindLightDepth = 2;
        [Tooltip("地图局部 Z，起点到终点之间逐渐添加空气色。")]
        public Vector2 airDepth = new(3, 18);
        public Color airTint = new(.21f, .34f, .48f);
        [Range(0, 1)] public float airOpacity = .4f;
        [Range(0, 6)] public float backgroundBlur = 2;
        [Tooltip("可选的手填地块显露区，单位为地图格。实际挖开的格另按地块改造规则显露。")]
        public Rect groundReveal;
        [Min(.01f)] public float groundFeather = 1;
        [Tooltip("未显露的三维土块主体颜色，独立于三维灯强度和背景光斑。")]
        public Color groundCoreColor = new(.018f, .024f, .04f);

        public bool KeyValid { get; private set; }
        public int FillIndex { get; private set; } = -1;
        public int LastLightContextFrame { get; private set; } = -1;
        public int LastSurfaceFrame { get; internal set; } = -1;
        public int LastSurfaceRendererCount { get; internal set; }
        public int LastSurfaceExemptCount { get; internal set; }
        public int LastExcavatedCellCount { get; internal set; }
        public int LastRevealRevision { get; internal set; } = -1;
        public SideViewHybridDiagnostics Diagnostics { get; private set; }

        private Camera ownedCamera;
        private SideViewHybridLightPreview lightPreview;
        private bool ownsScope;

        public bool OwnsActiveScene => isActiveAndEnabled && (!Application.isPlaying || ownedCamera != null && ownedCamera.isActiveAndEnabled) &&
            workshop != null && workshop.isActiveAndEnabled && workshop.map != null &&
            workshop.gameObject.scene == gameObject.scene && gameObject.scene == SceneManager.GetActiveScene();

        internal static SideViewHybridLighting FindActive(Camera camera) => Application.isPlaying && camera != null &&
            camera.TryGetComponent<SideViewHybridLighting>(out var hybrid) && hybrid.OwnsActiveScene ? hybrid : null;

        public void SetDiagnostics(SideViewHybridDiagnostics settings)
        {
            if (!Application.isPlaying) return;
            Diagnostics = settings;
            lightPreview?.Unsubscribe();
            if (settings != null && ownsScope && OwnsActiveScene) SubscribePreview();
        }

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            ownedCamera = GetComponent<Camera>();
            SceneManager.activeSceneChanged += ActiveSceneChanged;
            RefreshScope();
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= ActiveSceneChanged;
            Diagnostics = null;
            ReleaseScope();
        }

        private void ActiveSceneChanged(Scene before, Scene after) => RefreshScope();

        private void LateUpdate() => RefreshScope();

        private void RefreshScope()
        {
            bool shouldOwnScope = OwnsActiveScene;
            if (shouldOwnScope == ownsScope) return;
            if (!shouldOwnScope)
            {
                ReleaseScope();
                return;
            }
            ownsScope = true;
            VoxelLightContext.RegisterNativeCamera(ownedCamera, this);
            if (Diagnostics != null) SubscribePreview();
        }

        private void SubscribePreview()
        {
            lightPreview ??= new SideViewHybridLightPreview(this);
            lightPreview.Subscribe();
        }

        private void ReleaseScope()
        {
            lightPreview?.Unsubscribe();
            if (ownsScope) VoxelLightContext.UnregisterNativeCamera(ownedCamera, this);
            ownsScope = false;
            KeyValid = false;
            FillIndex = LastLightContextFrame = LastSurfaceFrame = -1;
            LastSurfaceRendererCount = LastSurfaceExemptCount = LastExcavatedCellCount = 0;
            LastRevealRevision = -1;
        }

        internal void Publish(in RenderingData data)
        {
            if (!OwnsActiveScene) return;
            var result = VoxelLightContext.PublishNative(ownedCamera, this, keyLight, directionalFill, in data,
                Diagnostics?.VoxelDiagnostic ?? 0);
            KeyValid = result.keyValid;
            FillIndex = result.fillIndex;
            LastLightContextFrame = Time.frameCount;
        }
    }
}
