/*
 * 脚本：SideViewRenderComparison
 * 功能：提交横版三套渲染方案，并保有 C 的角色材质选择与相机资源租约。
 * 边界：使用现有角色表现、世界与相机，只在显式登记的场景工作。
 * 协作：B 和 D 的光斑共用当前主控的呈现锚点。D 在地图启用氛围后读取作者配置。
 */
using System;
using System.Collections.Generic;
using Ossastra.CharacterLighting;
using Ossastra.Characters.Rendering;
using Ossastra.EnvironmentSimulation;
using Ossastra.EnvironmentSimulation.Rendering;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using SideViewActor = Ossastra.Characters.CharacterRoot;
using SideViewMovement = Ossastra.Characters.CharacterMovement;

namespace Ossastra.WorldRendering.SideView
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera), typeof(SideViewCharacterRendering))]
    public sealed class SideViewRenderComparison : MonoBehaviour
    {
        public enum Recipe { Legacy = 1, Silksong = 2, Ace = 3, OSLight = 4 }
        public enum AceCharacterMaterial { Original, Replica, Fusion }

        [Serializable]
        private struct TintRegion
        {
            public Rect worldArea;
            public Color gammaTint;
            [Min(0)] public float seconds;
        }

        private static readonly int CandidateId = Shader.PropertyToID("_SvOSLightCandidate");
        private static readonly int ModeId = Shader.PropertyToID("_SideViewRenderMode");
        private static readonly int SplitId = Shader.PropertyToID("_SideViewSplitBackground");
        private static readonly int FocusGroupId = Shader.PropertyToID("_SvWorkshopFocusGroup");
        private static readonly int AmbientId = Shader.PropertyToID("_SideViewAmbientGamma");
        private static readonly int LegacyCoverageId = Shader.PropertyToID("_SideViewWorldLookCoverage");
        private static readonly int AceSurfaceResponseId = Shader.PropertyToID("_SideViewAceSurfaceResponse");

        [SerializeField] private SideViewComparisonCardCatalog cards;
        [SerializeField] private Shader comparisonCard;
        [SerializeField] private SideViewComparisonLegacyWorldLook legacyWorldLook;
        [SerializeField] private SideViewComparisonLegacyEnvironment legacyEnvironment;
        [SerializeField] private EnvironmentRoot environment;
        [SerializeField] private EnvironmentSkyBinding sky;
        [SerializeField] private CharacterLightingReceiver blue;
        [SerializeField] private CharacterLightingReceiver freycia;
        [SerializeField] private Rect[] legacyInteriorRegions = Array.Empty<Rect>();
        [SerializeField] private BoxCollider[] legacyRainZones = Array.Empty<BoxCollider>();
        [SerializeField] private Material silksongLayers;
        [SerializeField] private Material silksongGrade;
        [SerializeField] private Texture2D heroLight;
        [SerializeField] private Texture2D vignette;
        [SerializeField] private Shader darknessShader;
        [SerializeField] private Texture2D ultrawideCutout;
        [SerializeField] private Texture2D whiteFader;
        [SerializeField] private Transform darknessSourceRoot;
        [SerializeField] private bool useAuthoredSilksongMasks = true;
        [SerializeField] private Text statusLabel;
        [SerializeField] private SideViewAceLighting aceLighting;
        [SerializeField] private GameObject aceCharacterControls;
        [SerializeField] private Recipe startupRecipe = Recipe.OSLight;
        [SerializeField] private AceCharacterMaterial startupAceMaterial = AceCharacterMaterial.Replica;
        [SerializeField] private Vector2 heroLightSize = new Vector2(18.52f, 17.53f);
        [SerializeField] private Vector2 heroLightOffset = new Vector2(0, -.60f);
        [SerializeField] private Color heroLightGamma = new Color(.850522f, .860294f, .816014f, .722f);
        [SerializeField] private TintRegion[] tintRegions = Array.Empty<TintRegion>();

        private readonly Dictionary<Renderer, (Material source, Material owned)> assignments = new();
        private readonly Dictionary<(Material source, float role, float meta, float ambient, Vector4 tint, bool far, bool below, bool replace, float aceResponse, int focusGroup, float layerBlur, float ambientResponse), Material> variants = new();
        internal bool HasFocusFar { get; private set; }
        internal bool HasFocusNear { get; private set; }
        private readonly Dictionary<SideViewActor, TintState> heroTints = new(2);
        private IReadOnlyList<SideViewComparisonCardCatalog.Entry> boundEntries;
        private bool boundEmptyCards;
        private Camera ownedCamera;
        private SideViewCharacterRendering characters;
        private SideViewOSLightControls osLightControls;
        private SideViewAtmosphereController sceneAtmosphere;
        private Material frameGrade;
        private Recipe requested = Recipe.OSLight;
        private Recipe aceReturnRecipe = Recipe.Legacy;
        private AceCharacterMaterial requestedAceMaterial = AceCharacterMaterial.Replica;
        private bool pendingAtmosphereStartup = true;
        private Action restoreLegacy;
        private Action restoreAceProfiles;
        private bool inRender;
        private bool silksongMsaaLease;
        private bool savedCameraMsaa;
        private bool aceRenderFailed;
        private bool aceEdgesFailed;

        internal static event Action<int> Released;

        public Recipe? Active { get; private set; }
        public AceCharacterMaterial ActiveAceMaterial { get; private set; } = AceCharacterMaterial.Replica;
        public string Status { get; private set; }
        public bool IsOSLightCandidate => Active == Recipe.OSLight;
        internal bool UsesLayeredWorld => IsSilksong || IsOSLightCandidate;
        internal bool IsSilksong => Active == Recipe.Silksong;
        internal bool CandidateBloomEnabled => osLightControls?.PreviewBeforeSharedGrade != true &&
            osLightControls?.WorldSettings?.bloom != false;
        internal bool CandidateGradeEnabled => osLightControls?.PreviewBeforeSharedGrade != true &&
            osLightControls?.WorldSettings?.grade != false;
        internal SideViewHybridLighting HybridLighting => SideViewHybridLighting.FindActive(ownedCamera);
        internal bool UsesAceCharacterMaterial => IsOSLightCandidate || Active == Recipe.Ace && ActiveAceMaterial != AceCharacterMaterial.Original;
        internal bool UsesAceFusionMaterial => IsOSLightCandidate || Active == Recipe.Ace && ActiveAceMaterial == AceCharacterMaterial.Fusion;
        internal Material SilksongLayers => silksongLayers;
        internal Material SilksongGrade => frameGrade != null ? frameGrade : silksongGrade;
        public SideViewAtmosphereController SceneAtmosphere => sceneAtmosphere;
        internal Texture2D Vignette => vignette;
        internal bool CanSplitAtmosphereBackground => comparisonCard != null &&
            comparisonCard.FindPropertyIndex("_SvAtmosphereLayerPasses") >= 0;
        public bool UsesAuthoredAtmosphere => FindAtmosphereRoot(ownedCamera) != null;
        public Recipe AtmosphereStartupRecipe => startupRecipe;
        internal SideViewComparisonDarkness CreateDarkness() =>
            new(darknessShader, ultrawideCutout, whiteFader, darknessSourceRoot, useAuthoredSilksongMasks);
        public int LastBackgroundFrame { get; internal set; } = -1;
        public int LastGradeFrame { get; internal set; } = -1;
        public int LastDarknessFrame { get; internal set; } = -1;
        public int LastAtmosphereFrame { get; internal set; } = -1;
        public int LastAtmosphereLightCount { get; internal set; }
        public float LastAtmosphereCompensationOpacity { get; internal set; }

        public void SetAtmosphereStartupRecipe(Recipe recipe) => startupRecipe = recipe;

        // 旧地图序列化的配方统一使用正式渲染。
        public static Recipe ResolvePlayableRecipe(Recipe recipe) => Recipe.OSLight;

        public void SelectLegacy() => RequestRecipe(Recipe.Legacy);
        public void SelectSilksong() => RequestRecipe(Recipe.Silksong);
        public void SelectOSLight() => RequestRecipe(Recipe.OSLight);
        public void SelectAce() => RequestRecipe(Recipe.Ace);

        private void RequestRecipe(Recipe recipe)
        {
            pendingAtmosphereStartup = false;
            requested = ResolvePlayableRecipe(recipe);
        }

        public void SelectAceOriginal() => requestedAceMaterial = AceCharacterMaterial.Original;
        public void SelectAceReplica() => requestedAceMaterial = AceCharacterMaterial.Replica;
        public void SelectAceFusion() => requestedAceMaterial = AceCharacterMaterial.Fusion;

#if UNITY_EDITOR
        private Vector3? editorObserver;
        public void BeginEditorPreview(Vector3 observer)
        {
            editorObserver = observer;
            OnEnable();
            osLightControls = SideViewOSLightControls.Attach(this, null, blue, freycia);
            if (!aceLighting || !aceLighting.gameObject.activeInHierarchy)
                throw new InvalidOperationException("请启用此地图的 SideViewAceLighting。");
            if (!TryPrepareCards()) throw new InvalidOperationException(Status);
            TrySelect(Recipe.OSLight);
            if (!IsOSLightCandidate) throw new InvalidOperationException(Status);
        }

        public void EndEditorPreview()
        {
            OnDisable();
            editorObserver = null;
        }
#endif
        private void Awake()
        {
            osLightControls = SideViewOSLightControls.Attach(this, statusLabel, blue, freycia);
            if (aceLighting != null) aceLighting.gameObject.SetActive(true);
            requested = ResolvePlayableRecipe(startupRecipe);
            requestedAceMaterial = startupAceMaterial;
        }

        private void OnEnable()
        {
            ownedCamera = GetComponent<Camera>();
            characters = GetComponent<SideViewCharacterRendering>();
            sceneAtmosphere = GetComponent<SideViewAtmosphereController>();
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        // A newly authored map can have a valid catalog before its first terrain stroke.
        private bool AllowsEmptyCards => HybridLighting != null || (cards != null && comparisonCard != null &&
            comparisonCard.isSupported && TerrainAtmosphereRuntime.Find(ownedCamera, requireAtmosphere: false) != null);

        private bool TryPrepareCards()
        {
            if (assignments.Count != 0) return true;
            if ((cards == null || cards.Entries.Count == 0) && AllowsEmptyCards)
            {
                boundEntries = cards?.Entries;
                boundEmptyCards = true;
                return true;
            }
            if (cards == null || cards.Entries.Count == 0 || comparisonCard == null || !comparisonCard.isSupported)
            {
                Status = "场景画片清单或对照 Shader 未就绪。";
                return false;
            }

            foreach (var card in cards.Entries)
            {
                if (card.Renderer == null || card.SourceMaterial == null || card.Renderer.sharedMaterial != card.SourceMaterial ||
                    card.Renderer.sharedMaterials.Length != 1 || assignments.ContainsKey(card.Renderer))
                {
                    Status = "画片绑定与作者清单不一致。";
                    ReleaseCards();
                    return false;
                }
                var decoration = card.Renderer.GetComponentInParent<TerrainSceneDecoration>();
                var targetLayer = card.Renderer.TryGetComponent<TerrainWorkshopCardPolicy>(out var layer)
                    ? layer.GetComponentInParent<TerrainWorkshopRoot>()?.map?.Layer(layer.LayerId)
                    : card.Renderer is SpriteRenderer sprite && decoration && decoration.RegistersComparisonRenderer(sprite)
                        ? decoration.AssignedLayer : null;
                var lightingSurface = card.SurfaceKind;
                if (targetLayer == null && card.Renderer.GetComponentInParent<TerrainPrefabPiece>()?.AssignedLayer is { } ownerLayer)
                {
                    targetLayer = ownerLayer;
                    lightingSurface = TerrainWorkshopCardPolicy.SurfaceKind(ownerLayer.kind);
                }
                float aceResponse = lightingSurface switch
                {
                    "Ground" or "Structure" => 1,
                    "Decoration" => .85f,
                    "NearBackground" => .55f,
                    "FarBackground" => .3f,
                    _ => 0
                };
                int focusGroup = layer ? (int)layer.FocusGroup : targetLayer != null ? (int)targetLayer.DisplayFocus(false) : -1;
                float ambientResponse = targetLayer?.worldAmbientResponse ?? 1f;
                if (targetLayer != null && targetLayer.overrideFxLighting &&
                    card.Renderer.TryGetComponent<TerrainSceneDecoration>(out var fxMember) && fxMember.layerFx)
                {
                    ambientResponse = targetLayer.fxLighting;
                    aceResponse = targetLayer.fxLighting;
                }
                float layerBlur = targetLayer?.blurRadius1080 ?? -1f;
                if (layerBlur >= 0) focusGroup = (int)TerrainFocusGroup.Sharp;
                HasFocusFar |= focusGroup == (int)TerrainFocusGroup.Far;
                HasFocusNear |= focusGroup == (int)TerrainFocusGroup.Near;
                var key = (card.SourceMaterial, card.EnvironmentRole, card.MetadataRole, card.OriginalAmbient,
                    card.OriginalColorScale, card.FarBackground, card.BelowActors, card.ReplacementCoverage, aceResponse, focusGroup, layerBlur, ambientResponse);
                if (!variants.TryGetValue(key, out var variant))
                {
                    variant = new Material(comparisonCard) { name = card.SourceMaterial.name + " (Side view comparison)", hideFlags = HideFlags.HideAndDontSave };
                    variants.Add(key, variant);
                    try
                    {
                        card.ConfigureVariant(variant);
                        variant.SetFloat(AceSurfaceResponseId, aceResponse);
                        variant.SetFloat(FocusGroupId, focusGroup);
                        variant.SetFloat("_WorkshopBlur1080", layerBlur);
                        variant.SetFloat("_WorkshopWorldAmbientResponse", ambientResponse);
                        variant.SetShaderPassEnabled("SideViewFocusCard", focusGroup > 0);
                        variant.SetShaderPassEnabled("SideViewFarCard", card.FarBackground);
                        variant.SetShaderPassEnabled("SideViewUnderActorCard", card.BelowActors && (!card.FarBackground || focusGroup >= 0));
                        bool nearBackground = card.SurfaceKind == "NearBackground";
                        variant.SetShaderPassEnabled("SideViewAtmosphereFarUnderActor", card.BelowActors && card.FarBackground && focusGroup >= 0);
                        variant.SetShaderPassEnabled("SideViewAtmosphereNearBackdrop", card.BelowActors && !card.FarBackground && nearBackground);
                        variant.SetShaderPassEnabled("SideViewAtmosphereTerrain", card.BelowActors && !card.FarBackground && !nearBackground);
                        variant.SetShaderPassEnabled("SideViewVisibleSurface", card.MetadataRole >= 0);
                    }
                    catch (ArgumentException error)
                    {
                        Status = error.Message;
                        ReleaseCards();
                        return false;
                    }
                }
                assignments.Add(card.Renderer, (card.SourceMaterial, variant));
            }

            foreach (var pair in assignments) pair.Key.sharedMaterial = pair.Value.owned;
            boundEntries = cards.Entries;
            return true;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != ownedCamera) return;
            if (sceneAtmosphere != null)
            {
                var diagnostic = IsOSLightCandidate ? HybridLighting?.Diagnostics : null;
                bool atmosphereSupported = UsesLayeredWorld && camera.cameraType == CameraType.Game &&
                    camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData) &&
                    cameraData.renderType == CameraRenderType.Base && !cameraData.renderPostProcessing &&
                    diagnostic?.grade != false && (diagnostic == null || diagnostic.view == SideViewHybridDiagnosticView.Shaded);
                // 先求值一次，角色浅色保护与后续世界 Pass 共享同帧成片材质。
                frameGrade = sceneAtmosphere.PrepareFrame(silksongGrade, atmosphereSupported);
            }
            if (Active == null) return;
            if (Active == Recipe.Legacy)
            {
                if (!TryPublishLegacy(out var reason))
                {
                    Status = reason;
                    legacyWorldLook.Release(this, ownedCamera);
                    return;
                }
            }
            var cmd = CommandBufferPool.Get("Side view comparison camera scope");
            if (UsesLayeredWorld)
            {
                // 原作横版相机为单采样。B 的颜色链反复读取同一相机颜色，避免 URP 的多采样解析中途丢弃透明层。
                savedCameraMsaa = camera.allowMSAA;
                silksongMsaaLease = true;
                camera.allowMSAA = false;
            }
            cmd.SetGlobalFloat(ModeId, UsesLayeredWorld ? (float)Recipe.Silksong : (float)Active.Value);
            cmd.SetGlobalFloat(CandidateId, IsOSLightCandidate ? 1 : 0);
            if (IsOSLightCandidate)
            {
                var gradeMaterial = SilksongGrade;
                bool hybridGrade = HybridLighting?.Diagnostics?.grade != false;
                bool grade = hybridGrade && CandidateGradeEnabled && gradeMaterial.GetFloat("_SvGradeEnabled") > .5f;
                var lut = gradeMaterial.GetTexture("_SvRgbLut");
                cmd.SetGlobalTexture("_SvCandidateGradeLut", lut ? lut : Texture2D.whiteTexture);
                cmd.SetGlobalVector("_SvCandidateGradeParams", new Vector4(grade && lut ? 1 : 0,
                    gradeMaterial.GetFloat("_SvBloomThreshold"),
                    hybridGrade && CandidateBloomEnabled && gradeMaterial.GetFloat("_SvBloomEnabled") > .5f
                        ? gradeMaterial.GetFloat("_SvBloomIntensity") : 0, gradeMaterial.GetFloat("_SvWorldSaturation")));
            }
            cmd.SetGlobalFloat(SplitId, 0);
            SideViewLayerFocus.ClearRouting(cmd);
            cmd.SetGlobalFloat(LegacyCoverageId, Active == Recipe.Legacy ? 1 : 0);
            cmd.SetGlobalVector(AmbientId, new Vector4(.469823548f, .511372566f, .527352956f, 1));
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
            inRender = true;
        }

        private void LateUpdate()
        {
            if (pendingAtmosphereStartup)
            {
                pendingAtmosphereStartup = false;
                var atmosphere = TerrainAtmosphereRuntime.Find(ownedCamera)?.EffectiveAtmosphere;
                if (atmosphere != null)
                    requested = ResolvePlayableRecipe((Recipe)atmosphere.startupRecipe);
            }

            if ((aceRenderFailed || aceEdgesFailed) && IsOSLightCandidate && requested == Active)
            {
                if (aceLighting != null && aceLighting.isActiveAndEnabled &&
                    !SideViewAceLighting.TryGet(ownedCamera, out _))
                {
                    if (!aceLighting.TryActivate(ownedCamera, allowMapOnly: true, out var reason))
                        Status = reason;
                }
                else Status = DescribeActive() + " · D 未生成本帧的分层、成片或方向灯图。";
            }
            else if (IsOSLightCandidate && aceLighting != null && aceLighting.LastLightMapFrame >= 0 && requested == Active) Status = DescribeActive();
            if (Active.HasValue && (!ReferenceEquals(boundEntries, cards?.Entries) ||
                boundEmptyCards && !AllowsEmptyCards || !boundEmptyCards && cards == null))
            {
                // 地编重铺替换整份登记表；先归还旧材质，随后只接管新登记对象。
                ReleaseCards();
                if (!TryPrepareCards())
                {
                    ReleaseMode();
                    Active = null;
                }
            }
            if (aceRenderFailed && requested == Recipe.Ace)
            {
                requested = aceReturnRecipe;
                TrySelect(requested);
                if (Active != Recipe.Ace) Status = "C 未生成当前相机的光图，已退出 C。";
            }
            aceRenderFailed = false;
            if (aceEdgesFailed && UsesAceFusionMaterial && requested == Recipe.Ace && requestedAceMaterial == AceCharacterMaterial.Fusion)
            {
                requestedAceMaterial = AceCharacterMaterial.Replica;
                ApplyAceMaterialRequest();
                Status = "方向光图不可用，C 已恢复基础材质。";
            }
            aceEdgesFailed = false;
            if (requested != Active && TryPrepareCards()) TrySelect(requested);
            if (Active == null) ReleaseCards();
            else if (IsSilksong || (IsOSLightCandidate && characters.WantsOriginalHeroTint)) UpdateHeroTints();
            else if (Active == Recipe.Ace && requested == Active && ActiveAceMaterial != requestedAceMaterial)
                ApplyAceMaterialRequest();
            if (aceCharacterControls != null && aceCharacterControls.activeSelf != (Active == Recipe.Ace))
                aceCharacterControls.SetActive(Active == Recipe.Ace);
            if (statusLabel != null && statusLabel.text != Status) statusLabel.text = Status;
        }

        private void TrySelect(Recipe recipe)
        {
            if (!CanSelect(recipe, out var reason))
            {
                Status = reason;
                if (Active.HasValue) requested = Active.Value;
                return;
            }

            var previous = Active;
            ReleaseMode();
            if (TryAcquire(recipe, out reason))
            {
                if (recipe == Recipe.Ace && previous.HasValue) aceReturnRecipe = previous.Value;
                Active = recipe;
                Status = string.IsNullOrEmpty(reason) ? DescribeActive() : DescribeActive() + " · " + reason;
                return;
            }
            // 提交失败后重新取得上一方案的实际输入，而不是只改回显示标签。
            ReleaseMode();
            Active = null;
            if (previous.HasValue)
            {
                if (TryAcquire(previous.Value, out var recovery, recovering: true))
                {
                    Active = previous;
                    requested = previous.Value;
                }
                else reason += "；恢复失败：" + recovery;
            }
            Status = reason;
        }

        private bool CanSelect(Recipe recipe, out string reason)
        {
            reason = string.Empty;
            switch (recipe)
            {
                case Recipe.Legacy:
                    if (legacyWorldLook != null && legacyEnvironment != null) return true;
                    reason = "A 的旧主场配方未绑定。";
                    return false;
                case Recipe.OSLight:
                    return CanSelect(Recipe.Silksong, out reason) && CanSelectAce(allowMapOnly: true, out reason)
                        && TryPrepareAceMaterial(AceCharacterMaterial.Fusion, out reason);
                case Recipe.Silksong:
                    if (silksongLayers != null && silksongLayers.shader.isSupported && silksongGrade != null &&
                        silksongGrade.shader.isSupported && heroLight != null && vignette != null && darknessShader != null &&
                        darknessShader.isSupported && ultrawideCutout != null && whiteFader != null && characters.session != null) return true;
                    reason = "B 的合成资源未绑定。";
                    return false;
                case Recipe.Ace:
                    return CanSelectAce(allowMapOnly: false, out reason);
                default:
                    reason = "未知渲染方案。";
                    return false;
            }
        }

        private bool CanSelectAce(bool allowMapOnly, out string reason)
        {
            if (aceLighting == null || !characters.CanUseAceCharacterMaterial)
            {
                reason = "C 的光图或角色材质未绑定。";
                return false;
            }
            return aceLighting.CanActivate(ownedCamera, allowMapOnly, out reason);
        }

        private bool TryAcquire(Recipe recipe, out string reason, bool recovering = false)
        {
            reason = string.Empty;
            switch (recipe)
            {
                case Recipe.Legacy:
                    if (!legacyEnvironment.TryApply(ownedCamera, environment, sky, blue, freycia, out restoreLegacy, out reason))
                        return false;
                    return TryPublishLegacy(out reason);
                case Recipe.OSLight:
                    return aceLighting.TryActivate(ownedCamera, allowMapOnly: true, out reason);
                case Recipe.Silksong:
                    return true;
                case Recipe.Ace:
                    if (!aceLighting.TryActivate(ownedCamera, out reason)) return false;
                    var next = recovering ? ActiveAceMaterial : requestedAceMaterial;
                    if (!TryPrepareAceMaterial(next, out reason))
                    {
                        // The base receiver is available independently of optional edge and legacy inputs.
                        next = AceCharacterMaterial.Replica;
                        requestedAceMaterial = next;
                    }
                    ActiveAceMaterial = next;
                    return true;
                default:
                    reason = "未知渲染方案。";
                    return false;
            }
        }

        private void ApplyAceMaterialRequest()
        {
            if (!TryPrepareAceMaterial(requestedAceMaterial, out var reason))
            {
                requestedAceMaterial = ActiveAceMaterial;
                Status = reason;
                return;
            }
            if (requestedAceMaterial != AceCharacterMaterial.Original) ReleaseAceProfiles();
            ActiveAceMaterial = requestedAceMaterial;
            Status = DescribeActive();
        }

        private bool TryPrepareAceMaterial(AceCharacterMaterial material, out string reason)
        {
            reason = string.Empty;
            switch (material)
            {
                case AceCharacterMaterial.Original:
                    if (legacyEnvironment != null)
                        return legacyEnvironment.TryApplyCharacterProfiles(ownedCamera, environment, blue, freycia,
                            out restoreAceProfiles, out reason);
                    reason = "旧材质参考缺少旧照明输入。";
                    return false;
                case AceCharacterMaterial.Replica:
                    if (characters.CanUseAceCharacterMaterial) return true;
                    reason = "ACE 基础材质未就绪。";
                    return false;
                case AceCharacterMaterial.Fusion:
                    if (characters.CanUseAceFusion && aceLighting.CanUseEdgeMaps) return true;
                    reason = "融合材质缺少联合轮廓或方向光图。";
                    return false;
                default:
                    reason = "未知角色材质。";
                    return false;
            }
        }

        private string DescribeActive() => Active switch
        {
            Recipe.Legacy => "A 旧主场完整渲染",
            Recipe.Silksong => "B 丝之歌渲染",
            Recipe.OSLight => HybridLighting != null ? "D OSLight · 实验场" : "D-New · OSLight",
            Recipe.Ace => ActiveAceMaterial switch
            {
                AceCharacterMaterial.Original => "C ACELight · 旧材质参考",
                AceCharacterMaterial.Fusion => "C ACELight · 融合材质",
                _ => "C ACELight · ACE 基础材质"
            },
            _ => string.Empty
        };

        private void ReleaseMode()
        {
            ReleaseLegacy();
            aceLighting?.Deactivate(ownedCamera);
            ReleaseAceProfiles();
        }

        private void ReleaseAceProfiles()
        {
            restoreAceProfiles?.Invoke();
            restoreAceProfiles = null;
        }

        private bool TryPublishLegacy(out string reason)
        {
            bool exterior = LegacyObserver(out var position);
            return legacyWorldLook.TryPublish(this, ownedCamera, position, exterior, out reason);
        }

        internal bool TryGetLegacyExteriorObserver(out Vector3 observer, out BoxCollider[] rainZones)
        {
            observer = default;
            rainZones = legacyRainZones;
            return Active == Recipe.Legacy && LegacyObserver(out observer);
        }

        private bool LegacyObserver(out Vector3 position)
        {
            var actor = characters.session == null ? null : characters.session.Current;
            position = actor == null ? ownedCamera.transform.position : PresentedPosition(actor);
            foreach (var region in legacyInteriorRegions)
                if (region.Contains(position)) return false;
            return true;
        }

        public SideViewAceLighting LightMapOwner => aceLighting;

        internal static Vector3 PresentedPosition(SideViewActor actor)
        {
            var movement = actor.GetComponent<SideViewMovement>();
            return actor.transform.position + (movement == null ? Vector3.zero : movement.PresentationOffset);
        }

        // 从旧路径读取真正参与画面的数值，包含 D 以前在绘制时覆盖的 Alpha。
        public TerrainAtmosphereCompensation CaptureAtmosphereReference() => CaptureAtmosphereReference(Active ?? ResolvePlayableRecipe(startupRecipe));

        public TerrainAtmosphereCompensation CaptureAtmosphereReference(Recipe mode)
        {
            return new TerrainAtmosphereCompensation
            {
                enabled = heroLight != null && (mode == Recipe.Silksong ||
                    mode == Recipe.OSLight && (Application.isPlaying ? osLightControls?.WorldSettings?.heroLight == true :
                        SideViewOSLightControls.SavedHeroLightEnabled)),
                tint = new Color(heroLightGamma.r, heroLightGamma.g, heroLightGamma.b, 1),
                opacity = mode == Recipe.OSLight ? .722f : heroLightGamma.a,
                texture = heroLight,
                size = heroLightSize,
                offset = heroLightOffset
            };
        }

        internal TerrainWorkshopRoot FindAtmosphereRoot(Camera camera)
        {
            if (!IsOSLightCandidate || !camera) return null;
            var hybrid = HybridLighting;
            var root = hybrid != null && hybrid.workshop != null ? hybrid.workshop : TerrainAtmosphereRuntime.Find(camera);
            return root != null && root.isActiveAndEnabled && root.gameObject.scene == camera.gameObject.scene &&
                root.EffectiveAtmosphere?.enabled == true ? root : null;
        }

        public static bool IsAtmosphereSpaceVisible(TerrainWorkshopRoot root, TerrainAtmosphereSpace space)
        {
            var map = root == null ? null : root.map;
            var kind = space switch
            {
                TerrainAtmosphereSpace.Far => TerrainLayerKind.Far,
                TerrainAtmosphereSpace.Front => TerrainLayerKind.Foreground,
                _ => TerrainLayerKind.Atmosphere
            };
            var layer = map?.Layer(kind);
            return layer == null || map.Visible(layer);
        }

        internal bool TryGetAtmosphereCompensation(TerrainWorkshopRoot root, out TerrainAtmosphereCompensation value, out Vector4 viewport)
        {
            value = default;
            viewport = default;
            var diagnostic = HybridLighting?.Diagnostics;
            if (diagnostic != null && (!diagnostic.spot || diagnostic.view != SideViewHybridDiagnosticView.Shaded) ||
                !TryGetHeroPosition(out var position)) return false;
            value = root == null ? CaptureAtmosphereReference() :
                root.EffectiveAtmosphere.Resolve(root.transform.InverseTransformPoint(position));
            if (!value.texture) value.texture = heroLight;
            return value.enabled && value.texture != null && float.IsFinite(value.opacity) && value.opacity > 0 &&
                TryGetHeroRect(position, value.offset, value.size, .0312f, out viewport);
        }

        internal bool TryGetVignetteRect(float scale, out Vector4 viewport)
        {
            viewport = default;
            return TryGetHeroPosition(out var position) &&
                TryGetHeroRect(position, new Vector2(0, -.58f), new Vector2(40.005868f, 26.625732f) * scale, -1, out viewport);
        }

        public bool TryGetHeroPosition(out Vector3 position)
        {
#if UNITY_EDITOR
            if (editorObserver.HasValue) { position = editorObserver.Value; return true; }
#endif
            position = default;
            var actor = characters == null || characters.session == null ? null : characters.session.Current;
            if (actor == null) return false;
            position = PresentedPosition(actor);
            return true;
        }

        private bool TryGetHeroRect(Vector3 position, Vector2 offset, Vector2 size, float depth, out Vector4 viewport)
        {
            viewport = default;
            Vector3 center = position + new Vector3(offset.x, offset.y, depth);
            Vector3 halfSize = (Vector3)size * .5f;
            var low = ownedCamera.WorldToViewportPoint(center - halfSize);
            var high = ownedCamera.WorldToViewportPoint(center + halfSize);
            if (low.z <= 0 || high.z <= 0) return false;
            viewport = new Vector4(Mathf.Min(low.x, high.x), Mathf.Min(low.y, high.y),
                Mathf.Abs(high.x - low.x), Mathf.Abs(high.y - low.y));
            return viewport.z > 0 && viewport.w > 0;
        }

        internal Color HeroTint(SideViewActor actor) => heroTints.TryGetValue(actor, out var state) ? state.color : Color.white;

        private void UpdateHeroTints()
        {
            foreach (var actor in characters.actors)
            {
                if (actor == null) continue;
                if (!heroTints.TryGetValue(actor, out var state)) state = new TintState { color = Color.white, region = -1 };
                Vector2 position = PresentedPosition(actor);
                int region = -1;
                // 序列中后列区域的优先级更高。退出全部作者区域时回到原作的白色。
                for (int i = 0; i < tintRegions.Length; i++)
                    if (tintRegions[i].worldArea.Contains(position)) region = i;
                if (region != state.region)
                {
                    state.seconds = region >= 0 ? tintRegions[region].seconds : state.seconds;
                    state.from = state.color;
                    state.target = region >= 0 ? tintRegions[region].gammaTint : Color.white;
                    state.region = region;
                    state.start = Time.unscaledTime;
                }
                if (state.seconds > 0)
                    state.color = Color.Lerp(state.from, state.target, (Time.unscaledTime - state.start) / state.seconds);
                else if (state.region >= 0 || state.target == Color.white)
                    state.color = state.target;
                heroTints[actor] = state;
            }
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != ownedCamera || !inRender) return;
            var cmd = CommandBufferPool.Get("Side view comparison camera cleanup");
            cmd.SetGlobalFloat(CandidateId, 0);
            cmd.SetGlobalVector("_SvCandidateGradeParams", Vector4.zero);
            cmd.SetGlobalTexture("_SvCandidateGradeLut", Texture2D.whiteTexture);
            cmd.SetGlobalFloat(ModeId, 0);
            cmd.SetGlobalFloat(SplitId, 0);
            SideViewLayerFocus.ClearRouting(cmd);
            cmd.SetGlobalFloat(LegacyCoverageId, 0);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
            if (IsOSLightCandidate && (LastBackgroundFrame != Time.frameCount || LastGradeFrame != Time.frameCount)) aceRenderFailed = true;
            else if ((Active == Recipe.Ace || IsOSLightCandidate) && aceLighting.LastLightMapFrame != Time.frameCount) aceRenderFailed = true;
            else if (UsesAceFusionMaterial && aceLighting.LastTextureCount != 10) aceEdgesFailed = true;
            RestoreCameraSampling();
            frameGrade = null;
            inRender = false;
        }

        private void RestoreCameraSampling()
        {
            if (!silksongMsaaLease) return;
            if (ownedCamera != null) ownedCamera.allowMSAA = savedCameraMsaa;
            silksongMsaaLease = false;
        }

        private void ReleaseLegacy()
        {
            legacyWorldLook?.Release(this, ownedCamera);
            restoreLegacy?.Invoke();
            restoreLegacy = null;
        }

        private void ReleaseCards()
        {
            foreach (var pair in assignments)
                if (pair.Key != null && pair.Key.sharedMaterial == pair.Value.owned) pair.Key.sharedMaterial = pair.Value.source;
            assignments.Clear();
            HasFocusFar = HasFocusNear = false;
            boundEntries = null;
            boundEmptyCards = false;
            foreach (var variant in variants.Values) CoreUtils.Destroy(variant);
            variants.Clear();
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            sceneAtmosphere?.ReleaseFrame();
            frameGrade = null;
            ReleaseMode();
            ReleaseCards();
            if (ownedCamera != null) Released?.Invoke(ownedCamera.GetInstanceID());
            heroTints.Clear();
            Active = null;
            aceRenderFailed = false;
            aceEdgesFailed = false;
            characters?.PublishMaterialStrategy(false);
            RestoreCameraSampling();
            if (aceCharacterControls != null) aceCharacterControls.SetActive(false);
            SideViewLayerFocus.ClearRouting();
            if (!inRender) return;
            ClearComparisonGlobals();
            inRender = false;
        }

        private static void ClearComparisonGlobals()
        {
            Shader.SetGlobalFloat(CandidateId, 0);
            Shader.SetGlobalVector("_SvCandidateGradeParams", Vector4.zero);
            Shader.SetGlobalTexture("_SvCandidateGradeLut", Texture2D.whiteTexture);
            Shader.SetGlobalFloat(ModeId, 0);
            Shader.SetGlobalFloat(SplitId, 0);
            Shader.SetGlobalFloat(LegacyCoverageId, 0);
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void IsolateEditorCameras()
        {
            RenderPipelineManager.beginCameraRendering -= BeginEditorCamera;
            RenderPipelineManager.beginCameraRendering += BeginEditorCamera;
            if (!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) ClearComparisonGlobals();
        }

        private static void BeginEditorCamera(ScriptableRenderContext context, Camera camera)
        {
            if (!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode &&
                !UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(camera.gameObject.scene))
                ClearComparisonGlobals();
        }

        public static void FinishEditorPreviewFrame() => ClearComparisonGlobals();
#endif

        private struct TintState
        {
            public Color color, from, target;
            public int region;
            public float seconds, start;
        }
    }
}
