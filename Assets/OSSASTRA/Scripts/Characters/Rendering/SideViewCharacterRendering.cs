using System;
using System.Collections.Generic;
using Ossastra.CharacterLighting;
using Ossastra.CharacterLighting.Rendering;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.Characters.Rendering
{
    public enum SideViewActorLook { DCurrent, DBase, DNew }

    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class SideViewCharacterRendering : MonoBehaviour
    {
        public CharacterControlCoordinator session;
        public CharacterRoot[] actors = Array.Empty<CharacterRoot>();
        public Transform[] replicaArt = Array.Empty<Transform>();
        public CharacterLightingSystem lighting;
        public Shader outerShader;
        public Transform solidGeometry;
        [SerializeField] private Shader aceSpineShader;
        [SerializeField] private Shader aceSpriteShader;
        [SerializeField] private Texture2D aceStraightAtlas;
        [SerializeField] private Shader aceCoverageShader;
        [SerializeField] private Vector4 aceRim = new Vector4(2.5f, .9f, .8f, .32f);
        [SerializeField] private Vector4 aceCalibratedRim = new Vector4(4.5f, .9f, 2.4f, .55f);
        [SerializeField] private bool startWithCalibratedAceRim;
        [SerializeField] private Vector4 aceOuter = new Vector4(3.8f, .48f, .26f, 1.25f);
        [SerializeField] private Vector4 aceShoulder = new Vector4(.85f, 1.2f, .016f, .14f);

        // 参数顺序与联合剪影的正式角色槽一致，只在 D 生效。
        private readonly Vector4[] candidateBody = { new Vector4(1, .32f, .65f, 0), new Vector4(1, .32f, .65f, 0) };
        private readonly Vector4[] candidateEdges = { new Vector4(2.5f, .8f, 3.8f, .48f), new Vector4(2.5f, .8f, 3.8f, .48f) };
        private readonly Vector4[] candidateBacklight = new Vector4[2];
        internal const float DNewMaximumRimWidth = 24f;
        internal const float DNewDefaultBacklightWidth = 8f;
        private readonly float[] dNewBacklightWidths = { DNewDefaultBacklightWidth, DNewDefaultBacklightWidth };
        private readonly Vector4[] dNewBacklightShape = { new Vector4(1, 0, 0, 0), new Vector4(1, 0, 0, 0) };
        private readonly Vector4[] candidateHardRim = new Vector4[2];
        // x 是角色自己的配方，y/z 是新配方的受色和高光保护开关；默认保留旧 D。
        private readonly Vector4[] candidateLooks = new Vector4[2];
        private readonly Vector4[] candidateLightResponse = { new Vector4(1f, .06f, 0f, 0f), new Vector4(1f, .06f, 0f, 0f) };
        private Vector4 legacyDiagnostics;
        private readonly bool[] candidateSampling = new bool[2];
        private readonly float[] candidateLodBias = new float[2];
        private readonly Vector4[] look03Highlight = new Vector4[2];
        private readonly bool[] exteriorContourEnabled = new bool[2];
        private readonly CharacterExteriorContourView[] exteriorContourViews = new CharacterExteriorContourView[2];
        private readonly float[] exteriorContourReferenceWidths = new float[2];
        private CharacterExteriorContour exteriorContour;
        private int exteriorContourReady;
        private int exteriorContourHeight;

        public Texture ExteriorContourPreview => exteriorContour?.Preview;
        public long ExteriorContourBytes => exteriorContour?.AllocatedBytes ?? 0;
        public string ExteriorContourStatus => exteriorContour?.Status ?? "使用原边光";

        public void SetExteriorContour(int slot, bool enabled, CharacterExteriorContourView view = CharacterExteriorContourView.Final,
            float referenceWidth = 0f)
        {
            if ((uint)slot >= exteriorContourEnabled.Length) return;
            exteriorContourEnabled[slot] = enabled;
            exteriorContourViews[slot] = view;
            exteriorContourReferenceWidths[slot] = float.IsNaN(referenceWidth) ? 0f : Mathf.Clamp(referenceWidth, 0, DNewMaximumRimWidth);
        }

        public bool GetExteriorContourEnabled(int slot) => (uint)slot < exteriorContourEnabled.Length && exteriorContourEnabled[slot];
        public bool ExteriorContourReady(int slot) => (uint)slot < exteriorContourEnabled.Length && (exteriorContourReady & (1 << slot)) != 0;
        public Rect ExteriorContourPreviewUv(int slot) => exteriorContour?.PreviewUv(slot) ?? default;
        public float ExteriorContourActualWidth(int slot)
        {
            if ((uint)slot >= exteriorContourEnabled.Length) return 0;
            float width = exteriorContourReferenceWidths[slot] > 0 ? exteriorContourReferenceWidths[slot] : candidateEdges[slot].x;
            return ActualRimPixels(width);
        }

        internal float ActualRimPixels(float referenceWidth) => referenceWidth * exteriorContourHeight / 1080f;

        public void SetLook03Highlight(int slot, float highlight, float chroma)
        {
            if ((uint)slot >= look03Highlight.Length) return;
            look03Highlight[slot] = new Vector4(Mathf.Clamp01(highlight), Mathf.Clamp01(chroma), 0, 0);
        }

        public bool WantsOriginalHeroTint => GetCandidateLook(0) != SideViewActorLook.DCurrent ||
            GetCandidateLook(1) != SideViewActorLook.DCurrent;

        public void SetCandidateLook(int slot, SideViewActorLook mode, bool environmentEnabled, bool highlightProtectionEnabled)
        {
            if ((uint)slot >= candidateLooks.Length) return;
            candidateLooks[slot] = new Vector4((int)mode, environmentEnabled ? 1 : 0, highlightProtectionEnabled ? 1 : 0, 0);
        }

        public SideViewActorLook GetCandidateLook(int slot) => (uint)slot < candidateLooks.Length
            ? (SideViewActorLook)(int)candidateLooks[slot].x : SideViewActorLook.DCurrent;

        public void SetCandidateDimColorProtection(int slot, bool enabled)
        {
            if ((uint)slot >= candidateLightResponse.Length) return;
            candidateLightResponse[slot].z = enabled ? 1f : 0f;
        }

        public void SetCandidateLightResponse(int slot, float response, float readabilityFloor)
        {
            if ((uint)slot >= candidateLightResponse.Length) return;
            candidateLightResponse[slot].x = Mathf.Clamp01(response);
            candidateLightResponse[slot].y = Mathf.Clamp01(readabilityFloor);
        }

        public void SetCandidateLegacyDiagnostics(bool bypassHighlightCompression, bool bypassNeutralBalance)
        {
            legacyDiagnostics = new Vector4(bypassHighlightCompression ? 1 : 0, bypassNeutralBalance ? 1 : 0, 0, 0);
        }

        public string GetCharacterMaterialLabel(int slot)
        {
            var material = GetCharacterBodyMaterial(slot);
            return material && material.shader ? material.shader.name : "未绑定身体材质";
        }

        internal bool TryGetCandidateNormalMap(int slot, out Texture texture, out float strength)
        {
            texture = null;
            strength = 0f;
            var material = GetCharacterBodyMaterial(slot);
            if (!material || !material.HasProperty("_NormalStrength") || !material.HasProperty("_BumpMap")) return false;
            texture = material.GetTexture("_BumpMap");
            strength = material.GetFloat("_NormalStrength");
            return texture != null && strength > 0f;
        }

        internal void SetCandidateNormalComparison(int slot, bool active, bool normalsEnabled)
        {
            // w 区分临时对照和正常受光。只修改选中角色的槽，不写材质。
            if ((uint)slot < candidateLightResponse.Length)
                candidateLightResponse[slot].w = active ? (normalsEnabled ? 2f : 1f) : 0f;
        }

        private Material GetCharacterBodyMaterial(int slot)
        {
            if ((uint)slot >= actors.Length || !actors[slot] ||
                !actors[slot].TryGetComponent<CharacterUprightDepth>(out var owner) || !owner.bodySkeleton ||
                !owner.bodySkeleton.TryGetComponent<MeshRenderer>(out var bodyRenderer)) return null;
            return bodyRenderer.sharedMaterial;
        }

        public void SetCandidateSampling(int slot, bool trilinear, float lodBias)
        {
            if ((uint)slot >= candidateSampling.Length) return;
            candidateSampling[slot] = trilinear;
            candidateLodBias[slot] = float.IsNaN(lodBias) ? -.5f : Mathf.Clamp(lodBias, -1f, 0f);
        }

        public string GetCandidateSamplingStatus(int slot)
        {
            return (uint)slot < actors.Length && actors[slot] &&
                actors[slot].TryGetComponent<CharacterUprightDepth>(out var owner)
                ? owner.SideViewSamplingStatus : "未绑定身体材质";
        }

        public void SetCandidateHardRim(int slot, float width, float strength)
        {
            if ((uint)slot >= candidateHardRim.Length) return;
            candidateHardRim[slot] = new Vector4(Mathf.Clamp(width, 1, 6), Mathf.Clamp(strength, 0, 2), 0, 0);
        }

        public void SetDNewBacklightRim(int slot, float width, float strength)
        {
            if ((uint)slot >= dNewBacklightWidths.Length) return;
            bool hasWidth = float.IsFinite(width) && width > 0f;
            dNewBacklightWidths[slot] = hasWidth ? Mathf.Clamp(width, 1f, DNewMaximumRimWidth) : DNewDefaultBacklightWidth;
            dNewBacklightShape[slot] = new Vector4(hasWidth && float.IsFinite(strength) ? Mathf.Clamp(strength, 0f, 2f) : 1f, 0, 0, 0);
        }

        public void SetCandidateActor(int slot, Vector3 body, Vector4 edges)
        {
            if (slot < 0 || slot >= candidateBody.Length) return;
            candidateBody[slot] = new Vector4(Mathf.Clamp(body.x, .5f, 1.5f), Mathf.Clamp01(body.y), Mathf.Clamp01(body.z), 0);
            float limit = GetCandidateLook(slot) == SideViewActorLook.DNew ? DNewMaximumRimWidth : 8f;
            candidateEdges[slot] = new Vector4(Mathf.Clamp(edges.x, 1f, limit), Mathf.Clamp(edges.y, 0, 3),
                Mathf.Clamp(edges.z, 1, 4), Mathf.Clamp(edges.w, 0, 2));
        }

        private static readonly int PresentationOffsetId = Shader.PropertyToID("_SideViewPresentationOffset");
        private static readonly int OriginalTintId = Shader.PropertyToID("_SideViewOriginalHeroTint");
        private static readonly int FusionActorId = Shader.PropertyToID("_SideViewAceFusionActor");
        private static readonly int AceBacklightId = Shader.PropertyToID("_SideViewAceBacklight");
        private static readonly Vector2 PreviewBacklightDirection = new Vector2(.84f, -.54f).normalized;
        private MaterialPropertyBlock block;
        private readonly List<Material> slots = new List<Material>(8);
        private readonly Dictionary<Renderer, Vector3> presentationOffsets = new Dictionary<Renderer, Vector3>(8);
        private readonly HashSet<Renderer> bound = new HashSet<Renderer>();
        private readonly List<Renderer> stale = new List<Renderer>(8);
        private readonly RaycastHit[] rayHits = new RaycastHit[16];
        private readonly Dictionary<CharacterRoot, SideViewOuterLight> outer = new Dictionary<CharacterRoot, SideViewOuterLight>(2);
        private CharacterCoverageCache coverage;
        private Shader coverageShader;
        private Camera camera;
        private SideViewRenderComparison comparison;
        private readonly CharacterCoverageBinding[] fusionBindings = new CharacterCoverageBinding[2];
        private readonly Vector4[] fusionRects = new Vector4[2];
        private readonly Vector4[] fusionTiles = new Vector4[2];
        private bool innerEnabled = true, outerEnabled = true, wasFusion, useCalibratedAceRim;
        private Vector4 aceColorDiagnostic;
        private Vector4 aceBacklight;
        public int LastCoverageActors => coverage == null ? 0 : coverage.ActiveActorCount;
        public int LastCoverageDraws => coverage == null ? 0 : coverage.DrawCount;
        public Texture CoveragePreview => coverage?.Atlas;
        public int LastBoundRenderers { get; private set; }
        public bool CanUseAceCharacterMaterial => aceSpineShader != null && aceSpineShader.isSupported &&
            aceSpriteShader != null && aceSpriteShader.isSupported;
        public bool CanUseAceFusion => CanUseAceCharacterMaterial && aceCoverageShader != null && aceCoverageShader.isSupported &&
            outerShader != null && outerShader.isSupported;
        public bool UsesCalibratedAceRim => useCalibratedAceRim;
        public void SelectAceRimCalibrated() => useCalibratedAceRim = true;
        public void SelectAceRimRestrained() => useCalibratedAceRim = false;
        public void EnableAceInner(bool enabled) => innerEnabled = enabled;
        public void EnableAceOuter(bool enabled) => outerEnabled = enabled;
        public void SetAceColorDiagnostic(Vector4 setting) => aceColorDiagnostic = setting;
        public int AceBacklightPreview { get; private set; }
        public void SetAceBacklightPreview(int mode) => AceBacklightPreview = Mathf.Clamp(mode, 0, 3);

        /// <summary>Sets a separate directional edge light. Screen X points right and screen Y down.</summary>
        public void SetAceBacklight(Vector2 screenDirection, float widthAt1080)
        {
            Vector2 direction = screenDirection.normalized;
            aceBacklight = new Vector4(direction.x, direction.y, 0, Mathf.Clamp(widthAt1080, 0, 8));
        }

#if UNITY_EDITOR
        public void BeginEditorPreview()
        {
            Awake();
            foreach (var actor in actors)
            {
                if (!actor) continue;
                if (actor.TryGetComponent<CharacterUprightDepth>(out var depth))
                {
                    depth.Initialize(actor.transform);
                    if (depth.bodySkeleton && depth.bodySkeleton.TryGetComponent<Spine.Unity.SkeletonAnimation>(out var body))
                    {
                        body.Initialize(false);
                        actor.PoseEditorPreview();
                        body.Update(0f);
                        depth.bodySkeleton.LateUpdate();
                    }
                    depth.Prepare(camera);
                }
                if (actor.TryGetComponent<CharacterLightingReceiver>(out var receiver))
                    receiver.Initialize(new Ossastra.CharacterLighting.PlayerCharacterLightingSource(actor));
            }
            OnEnable();
        }

        public void PrepareEditorPreviewMeshes()
        {
            PublishMaterialStrategy(comparison.UsesAceCharacterMaterial);
            foreach (var actor in actors)
            {
                if (!actor || !actor.TryGetComponent<CharacterUprightDepth>(out var depth) ||
                    !(depth.bodySkeleton && depth.bodySkeleton.TryGetComponent<Spine.Unity.SkeletonAnimation>(out var body))) continue;
                body.Update(0f);
                depth.bodySkeleton.LateUpdate();
            }
            LateUpdate();
            PublishPresentation(default, camera);
        }

        public void EndEditorPreview()
        {
            OnDisable();
            foreach (var actor in actors)
                if (actor && actor.TryGetComponent<CharacterLightingReceiver>(out var receiver))
                    receiver.DisposeReceiver();
        }
#endif

        private void Awake()
        {
            useCalibratedAceRim = startWithCalibratedAceRim;
            camera = GetComponent<Camera>();
            comparison = GetComponent<SideViewRenderComparison>();
            block = new MaterialPropertyBlock();
        }

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += PublishPresentation;
            RenderPipelineManager.endCameraRendering += ClearAceCameraInputs;
        }

        private bool TryGetReceiver(CharacterRoot actor, out CharacterLightingReceiver receiver)
        {
            receiver = null;
            return actor != null && actor.TryGetComponent(out receiver) &&
                receiver.SourceAvailable && receiver.gameplayCamera == camera;
        }

        private void PublishPresentation(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (renderingCamera != camera) return;
            Shader.SetGlobalVector("_SideViewAceColorDiagnostic", comparison != null && comparison.UsesAceCharacterMaterial && !comparison.IsOSLightCandidate
                ? aceColorDiagnostic : Vector4.zero);
            PublishMaterialStrategy(comparison != null && comparison.UsesAceCharacterMaterial);
            // URP snapshots renderer properties for drawing before the coverage pass runs.
            stale.Clear();
            stale.AddRange(presentationOffsets.Keys);
            presentationOffsets.Clear();
            bool fusion = comparison != null && comparison.UsesAceFusionMaterial;
            if (!fusion && wasFusion)
            {
                foreach (var glow in outer.Values) glow.Dispose();
                outer.Clear();
            }
            wasFusion = fusion;
            for (int i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                if (!TryGetReceiver(actor, out var receiver)) continue;
                var move = actor.GetComponent<CharacterMovement>();
                Vector3 offset = move == null ? Vector3.zero : move.PresentationOffset;
                bool useOriginal = comparison != null && (comparison.IsSilksong ||
                    comparison.IsOSLightCandidate && GetCandidateLook(i) != SideViewActorLook.DCurrent);
                Color originalTint = useOriginal ? comparison.HeroTint(actor) : Color.white;
                foreach (var renderer in receiver.Members)
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    presentationOffsets[renderer] = offset;
                    WritePresentationOffset(renderer, offset, originalTint, fusion && i < fusionBindings.Length ? i + 1 : 0, actor.transform.position + offset);
                    stale.Remove(renderer);
                }
                if (fusion && i < fusionBindings.Length && (comparison.IsOSLightCandidate
                    ? GetCandidateLook(i) != SideViewActorLook.DBase && candidateEdges[i].w > 0
                    : outerEnabled && aceOuter.y > 0 && aceOuter.z > 0))
                    GetOuter(actor).ArmFusion(camera, i);
            }
            foreach (var renderer in stale)
                if (renderer != null) WritePresentationOffset(renderer, Vector3.zero, Color.white);
        }

        internal void PublishMaterialStrategy(bool useAce)
        {
            useAce &= CanUseAceCharacterMaterial;
            for (int i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                if (actor != null && actor.TryGetComponent<CharacterUprightDepth>(out var owner))
                {
                    bool original = comparison != null && comparison.IsOSLightCandidate && GetCandidateLook(i) != SideViewActorLook.DCurrent;
                    owner.SetSideViewAceMaterial(useAce && !original, aceSpineShader, aceSpriteShader, aceStraightAtlas);
                    bool sample = useAce && original && GetCandidateLook(i) == SideViewActorLook.DNew && candidateSampling[i];
                    owner.SetSideViewSampling(sample, sample ? candidateLodBias[i] : 0f);
                }
            }
        }

        private void LateUpdate()
        {
            foreach (var actor in actors)
            {
                if (actor == null || !actor.TryGetComponent<SortingGroup>(out var group)) continue;
                var order = session != null && session.Current == actor ? 2 : 1;
                if (group.sortingOrder != order) group.sortingOrder = order;
            }
        }

        internal void Prepare(CommandBuffer cmd, Camera renderingCamera, Matrix4x4 gpuViewProjection, int width, int height,
            RTHandle colorTarget, RTHandle depthTarget)
        {
            if (renderingCamera != camera) return;
            bool lit = (comparison == null || !comparison.IsSilksong && !comparison.UsesAceCharacterMaterial) &&
                CharacterLightingSystem.TryGet(camera, out var active) && active == lighting;
            bool fusion = comparison != null && comparison.UsesAceFusionMaterial;
            var shader = fusion ? aceCoverageShader : lit && lighting.WantsCoverage ? lighting.coverageShader : null;
            if (shader != null)
            {
                if (coverage == null || coverageShader != shader)
                {
                    ReleaseCoverage();
                    coverageShader = shader;
                    coverage = new CharacterCoverageCache(coverageShader);
                }
                coverage.Append(cmd, camera, gpuViewProjection, width, height, ReadOffset);
                // A D3D11 texture cannot serve as input to the contour dispatch while bound as the color target.
                CoreUtils.SetRenderTarget(cmd, colorTarget, depthTarget);
                if (lighting != null) lighting.ReportCoverage(coverage);
            }
            else ReleaseCoverage();
            if (fusion) PublishFusionCoverage(cmd, gpuViewProjection, width, height);
            else ReleaseExteriorContour(cmd);

            stale.Clear();
            stale.AddRange(bound);
            foreach (var actor in actors)
            {
                if (!TryGetReceiver(actor, out var receiver))
                {
                    if (actor != null && outer.TryGetValue(actor, out var hidden)) hidden.Hide();
                    continue;
                }
                var parameters = ReadLighting(receiver, lit);
                CharacterCoverageBinding outerBinding = default;
                foreach (var renderer in receiver.Members)
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    CharacterCoverageBinding silhouette = default;
                    if (!fusion && coverage != null && coverage.TryGet(renderer, out silhouette)) outerBinding = silhouette;
                    WriteBlocks(renderer, parameters, silhouette);
                    stale.Remove(renderer);
                    bound.Add(renderer);
                }
                if (!fusion) SetOuter(actor, parameters, outerBinding);
            }
            foreach (var renderer in stale)
            {
                if (renderer != null) WriteBlocks(renderer, default, default);
                bound.Remove(renderer);
            }
            LastBoundRenderers = bound.Count;
        }

        private void PublishFusionCoverage(CommandBuffer cmd, Matrix4x4 gpuViewProjection, int width, int height)
        {
            SideViewOuterLight.ResetFusion(cmd);
            var atlas = coverage?.Atlas;
            for (int i = 0; i < fusionBindings.Length; i++)
            {
                CharacterCoverageBinding binding = default;
                if (atlas != null && i < actors.Length && TryGetReceiver(actors[i], out var receiver))
                    foreach (var member in receiver.Members)
                        if (coverage.TryGet(member, out binding)) break;
                fusionBindings[i] = binding;
                fusionRects[i] = binding.ScreenRect;
                fusionTiles[i] = binding.AtlasRect;
            }
            cmd.SetGlobalTexture("_SideViewAceFusionCoverage", atlas != null ? (Texture)atlas : Texture2D.blackTexture);
            cmd.SetGlobalVectorArray("_SideViewAceFusionRect", fusionRects);
            cmd.SetGlobalVectorArray("_SideViewAceFusionTile", fusionTiles);
            cmd.SetGlobalVector("_SideViewAceFusionScreen", new Vector4(width, height, 1f / width, 1f / height));
            cmd.SetGlobalVector("_SideViewAceFusionTexel", atlas != null ? new Vector4(1f / atlas.width, 1f / atlas.height, 0, 0) : Vector4.zero);
            bool candidate = comparison.IsOSLightCandidate;
            bool candidateEdgesEnabled = comparison.HybridLighting?.Diagnostics?.roleEdges != false;
            PrepareExteriorContour(cmd, atlas, candidate && candidateEdgesEnabled, height);
            Vector4 rim = !candidate && useCalibratedAceRim ? aceCalibratedRim : aceRim;
            if (!innerEnabled) rim.z = 0;
            cmd.SetGlobalVector("_SideViewAceFusionRim", rim);
            cmd.SetGlobalVector("_SideViewAceFusionShoulder", aceShoulder);
            Vector4 backlight = aceBacklight;
            if (AceBacklightPreview != 0)
            {
                float horizontal = AceBacklightPreview == 2 ? -PreviewBacklightDirection.x : PreviewBacklightDirection.x;
                backlight = new Vector4(horizontal, PreviewBacklightDirection.y, .24f, AceBacklightPreview == 1 ? 0 : 4.5f);
            }
            if (candidate)
            {
                for (int i = 0; i < candidateBacklight.Length; i++)
                {
                    candidateBacklight[i] = Vector4.zero;
                    if (!candidateEdgesEnabled || i >= actors.Length || !actors[i]) continue;
                    Vector3 center = SideViewRenderComparison.PresentedPosition(actors[i]) + Vector3.up * 1.35f;
                    var state = SideViewBacklight.Sample(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), center);
                    if (state.z <= 0) continue;
                    var worldDirection = new Vector3(state.x, state.y, 0);
                    if (GetCandidateLook(i) == SideViewActorLook.DNew)
                    {
                        // 与剪影图使用同一 GPU 投影，兼容中间纹理和直接出图的翻转。
                        var raster = ProjectBacklight(gpuViewProjection, center, worldDirection, width, height);
                        candidateBacklight[i] = new Vector4(raster.x, raster.y, state.z, dNewBacklightWidths[i]);
                    }
                    else
                    {
                        var viewDirection = camera.transform.InverseTransformDirection(worldDirection);
                        candidateBacklight[i] = new Vector4(viewDirection.x, viewDirection.y, state.z, 0);
                    }
                }
                cmd.SetGlobalVectorArray("_SvCandidateBacklight", candidateBacklight);
                cmd.SetGlobalVectorArray("_SvCandidateBacklightShape", dNewBacklightShape);
                cmd.SetGlobalVectorArray("_SvCandidateActorBody", candidateBody);
                cmd.SetGlobalVectorArray("_SvCandidateActorEdges", candidateEdges);
                cmd.SetGlobalVectorArray("_SvCandidateHardRim", candidateHardRim);
                cmd.SetGlobalVectorArray("_SvCandidateLooks", candidateLooks);
                cmd.SetGlobalVectorArray("_SvLook03Highlight", look03Highlight);
                cmd.SetGlobalVectorArray("_SvSourceLighting", candidateLightResponse);
                cmd.SetGlobalVector("_SvLegacyLookDiagnostics", legacyDiagnostics);
            }
            cmd.SetGlobalVector(AceBacklightId, candidate ? Vector4.zero : backlight);
            for (int i = 0; i < Mathf.Min(actors.Length, fusionBindings.Length); i++)
                if (actors[i] != null && outer.TryGetValue(actors[i], out var glow))
                {
                    var binding = fusionBindings[i];
                    Vector4 settings = aceOuter;
                    if (candidate)
                    {
                        settings.x = candidateEdges[i].z;
                        // 剪影越深，越收住轮廓外的柔光，让朝灯的实边读得清楚。
                        settings.y = candidateEdgesEnabled && GetCandidateLook(i) != SideViewActorLook.DBase
                            ? candidateEdges[i].w * Mathf.Lerp(1f, .2f, candidateBacklight[i].z) : 0;
                    }
                    bool whiteBand = ExteriorContourReady(i) && exteriorContourViews[i] == CharacterExteriorContourView.WhiteBand;
                    if (!whiteBand && (candidate ? settings.y > 0 : outerEnabled && aceColorDiagnostic.x < .5f) &&
                        atlas != null && binding.Owner != null)
                        glow.PresentFusion(cmd, binding, atlas, settings, fusionBindings[1 - i]);
                    else glow.Hide();
                }
        }

        private void PrepareExteriorContour(CommandBuffer cmd, Texture atlas, bool eligible, int height)
        {
            exteriorContourHeight = height;
            int requested = 0;
            for (int slot = 0; slot < exteriorContourEnabled.Length; slot++)
                if (eligible && GetExteriorContourEnabled(slot) && GetCandidateLook(slot) == SideViewActorLook.DNew)
                    requested |= 1 << slot;
            if (requested == 0)
            {
                ReleaseExteriorContour(cmd);
                return;
            }

            exteriorContour ??= new CharacterExteriorContour();
            var widths = new Vector4(ExteriorContourActualWidth(0), ExteriorContourActualWidth(1), 0, 0);
            exteriorContourReady = exteriorContour.Record(cmd, atlas, fusionBindings, requested, exteriorContourViews, widths);
        }

        private void ReleaseExteriorContour(CommandBuffer cmd = null)
        {
            exteriorContourReady = 0;
            if (exteriorContour == null) return;
            exteriorContour.Dispose();
            exteriorContour = null;
            if (cmd != null) CharacterExteriorContour.Reset(cmd);
            else CharacterExteriorContour.ResetGlobals();
        }

        private static Vector2 ProjectBacklight(Matrix4x4 projection, Vector3 center, Vector3 direction, int width, int height)
        {
            Vector3 target = center + direction;
            Vector4 origin = projection * new Vector4(center.x, center.y, center.z, 1);
            Vector4 destination = projection * new Vector4(target.x, target.y, target.z, 1);
            if (origin.w <= .00001f || destination.w <= .00001f) return Vector2.zero;

            return new Vector2(
                (destination.x / destination.w - origin.x / origin.w) * width,
                (origin.y / origin.w - destination.y / destination.w) * height).normalized;
        }

        private Vector3 ReadOffset(Renderer renderer) =>
            presentationOffsets.TryGetValue(renderer, out var offset) ? offset : Vector3.zero;

        private SurfaceLighting ReadLighting(CharacterLightingReceiver receiver, bool lit)
        {
            if (!lit) return default;
            var settings = receiver.Settings;
            settings.Sanitize();
            var sky = lighting.environment;
            var frame = sky.environment.Current;
            var tintA = sky.ResolveStylizedSkyTint(frame);
            var tintB = sky.ResolveCharacterEnvironmentTint(frame);
            float tint = settings.environmentTint ? settings.tintStrength : 0;
            tintA.w *= tint;
            tintB.w = Mathf.Clamp01(tintB.w * tint * Mathf.Max(1, settings.environmentBlend));
            var result = new SurfaceLighting
            {
                controls = new Vector4(1, settings.rim ? settings.rimStrength : 0,
                    settings.highlightProtection ? 1 : 0, settings.maxRimGain),
                shoulder = new Vector4(settings.knee, settings.ceiling, 0, 0),
                tintA = tintA,
                tintB = tintB,
                tintBlend = settings.environmentTint && settings.enhancedEnvironmentTint ? Mathf.Clamp01(settings.environmentBlend) : 0,
                rim = new Vector4(settings.innerWidth, settings.softness, 0, 0),
                outer = settings.outerGlow && !settings.outerDiagnostic
                    ? new Vector4(settings.outerWidth, settings.outerStrength, settings.maxOuterGain, settings.outerSoftness) : Vector4.zero
            };
            BindLocalLamp(receiver, ref result);
            return result;
        }

        private void BindLocalLamp(CharacterLightingReceiver receiver, ref SurfaceLighting result)
        {
            if (solidGeometry == null) return;
            var center = receiver.Owner.transform.position + Vector3.up
                + (receiver.Owner.TryGetComponent<CharacterMovement>(out var move) ? move.PresentationOffset : Vector3.zero);
            float bestScore = 0;
            foreach (var light in lighting.environment.localLights)
            {
                if (light == null || !light.isActiveAndEnabled || light.type != LightType.Point || light.range <= 0) continue;
                var position = light.transform.position;
                float distance = (position - center).sqrMagnitude;
                float falloff = Mathf.Clamp01(1 - distance / (light.range * light.range));
                var color = light.color.linear * light.intensity;
                float score = color.grayscale * falloff * falloff;
                if (score <= bestScore || !ClearToLight(center, position) ||
                    !ClearToLight(center + Vector3.up * .2f, position) || !ClearToLight(center - Vector3.up * .2f, position)) continue;
                bestScore = score;
                result.lightPosition = new Vector4(position.x, position.y, position.z, light.range);
                result.lightColor = new Vector4(color.r, color.g, color.b, 1);
            }
        }

        private bool ClearToLight(Vector3 from, Vector3 to)
        {
            var delta = to - from;
            float length = delta.magnitude;
            if (length < .001f) return true;
            var physics = gameObject.scene.GetPhysicsScene();
            int count = physics.Raycast(from, delta / length, rayHits, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count >= rayHits.Length) return false;
            for (int i = 0; i < count; i++)
                if (rayHits[i].collider != null && rayHits[i].collider.transform.IsChildOf(solidGeometry)) return false;
            return true;
        }

        private void WritePresentationOffset(Renderer renderer, Vector3 offset, Color originalTint, int fusionActor = 0, Vector3? regionFoot = null)
        {
            renderer.GetPropertyBlock(block);
            block.SetVector("_AceActorRegionAnchor", regionFoot.HasValue ? new Vector4(regionFoot.Value.x,regionFoot.Value.y,regionFoot.Value.z,1) : Vector4.zero);
            block.SetVector(PresentationOffsetId, offset);
            block.SetVector(OriginalTintId, originalTint);
            block.SetFloat(FusionActorId, fusionActor);
            renderer.SetPropertyBlock(block);
            renderer.GetSharedMaterials(slots);
            for (int index = 0; index < slots.Count; index++)
            {
                renderer.GetPropertyBlock(block, index);
                if (block.isEmpty) continue;
                block.SetVector("_AceActorRegionAnchor", regionFoot.HasValue ? new Vector4(regionFoot.Value.x,regionFoot.Value.y,regionFoot.Value.z,1) : Vector4.zero);
            block.SetVector(PresentationOffsetId, offset);
                block.SetVector(OriginalTintId, originalTint);
                block.SetFloat(FusionActorId, fusionActor);
                renderer.SetPropertyBlock(block, index);
            }
        }

        private void WriteBlocks(Renderer renderer, SurfaceLighting parameters, CharacterCoverageBinding silhouette)
        {
            renderer.GetPropertyBlock(block);
            WriteBlock(parameters, silhouette);
            renderer.SetPropertyBlock(block);
            renderer.GetSharedMaterials(slots);
            for (int index = 0; index < slots.Count; index++)
            {
                renderer.GetPropertyBlock(block, index);
                if (block.isEmpty) continue;
                WriteBlock(parameters, silhouette);
                renderer.SetPropertyBlock(block, index);
            }
        }

        private void WriteBlock(SurfaceLighting light, CharacterCoverageBinding silhouette)
        {
            // 由本场 EnvironmentRoot 的角色可读性保底；材质模板的默认 1 会抹平洞窟底光。
            block.SetFloat("_EnvironmentMinimumOverride", 0f);
            block.SetVector("_EnvironmentStylizedSkyTint", light.tintA);
            block.SetVector("_CharacterEnvironmentTint", light.tintB);
            block.SetFloat("_CharacterEnvironmentBlend", light.tintBlend);
            block.SetVector("_CharacterLightControls", light.controls);
            block.SetVector("_CharacterLightShoulder", light.shoulder);
            block.SetVector("_CharacterRimShape", light.rim);
            block.SetVector("_CharacterRimLocalPosition", light.lightPosition);
            block.SetVector("_CharacterRimLocalColor", light.lightColor);
            bool hasCoverage = silhouette.Owner != null && coverage != null && coverage.Atlas != null;
            block.SetFloat("_CharacterCoverageReady", hasCoverage ? 1 : 0);
            block.SetTexture("_CharacterCoverageTexture", hasCoverage ? coverage.Atlas : Texture2D.blackTexture);
            block.SetVector("_CharacterCoverageRect", silhouette.ScreenRect);
            block.SetVector("_CharacterCoverageAtlasRect", silhouette.AtlasRect);
            block.SetVector("_CharacterCoverageScreenSize", silhouette.ScreenSize);
            block.SetVector("_CharacterCoverageTexelSize", hasCoverage
                ? new Vector4(1f / coverage.Atlas.width, 1f / coverage.Atlas.height, 0, 0) : Vector4.zero);
        }

        private void SetOuter(CharacterRoot actor, SurfaceLighting light, CharacterCoverageBinding silhouette)
        {
            if (outerShader == null || !outerShader.isSupported || silhouette.Owner == null || light.outer.y <= 0 ||
                light.outer.z <= 0 || light.lightColor.w == 0)
            {
                if (outer.TryGetValue(actor, out var existing)) existing.Hide();
                return;
            }
            block.Clear();
            WriteBlock(light, silhouette);
            block.SetVector("_SideViewOuter", light.outer);
            GetOuter(actor).Present(camera, silhouette, block);
        }

        private SideViewOuterLight GetOuter(CharacterRoot actor)
        {
            if (!outer.TryGetValue(actor, out var glow))
            {
                glow = new SideViewOuterLight(actor.transform, outerShader);
                outer.Add(actor, glow);
            }
            return glow;
        }

        private void ReleaseCoverage()
        {
            if (coverage == null) return;
            coverage.Dispose();
            coverage = null;
            coverageShader = null;
            if (lighting != null) lighting.ReportCoverage(null);
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= PublishPresentation;
            RenderPipelineManager.endCameraRendering -= ClearAceCameraInputs;
            ClearAceCameraInputs(default, camera);
            ReleaseExteriorContour();
            PublishMaterialStrategy(false);
            foreach (var renderer in presentationOffsets.Keys)
                if (renderer != null) WritePresentationOffset(renderer, Vector3.zero, Color.white);
            presentationOffsets.Clear();
            ReleaseCoverage();
            foreach (var renderer in bound) if (renderer != null) WriteBlocks(renderer, default, default);
            bound.Clear();
            foreach (var glow in outer.Values) glow.Dispose();
            outer.Clear();
            LastBoundRenderers = 0;
        }

        private void ClearAceCameraInputs(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (renderingCamera != camera) return;
            Shader.SetGlobalVector("_SideViewAceColorDiagnostic", Vector4.zero);
            Shader.SetGlobalVector(AceBacklightId, Vector4.zero);
            Shader.SetGlobalTexture("_SideViewAceFusionCoverage", Texture2D.blackTexture);
            CharacterExteriorContour.ResetGlobals();
        }

        private struct SurfaceLighting
        {
            public Vector4 controls, shoulder, tintA, tintB, rim, outer, lightPosition, lightColor;
            public float tintBlend;
        }
    }
}
