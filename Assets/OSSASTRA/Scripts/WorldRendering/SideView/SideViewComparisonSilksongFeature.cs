/*
 * 脚本：SideViewComparisonSilksongFeature
 * 功能：为正式横版相机安排 B 方案的远景、角色光图和最终颜色处理。
 * 边界：只消费该相机的剔除结果和颜色附件，普通角色与前景仍走原透明绘制。
 * 协作：后台阶段成功提交后抑制同一批画片的常规透明 Pass。D 的地图光域分别插入远景、玩法前和成片前。
 * 世界雾与弱柔化在暗区合成前读取本相机的有效氛围。现有视觉实验继续在暗区和暗角后处理。
 */
using System;
using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Ossastra.WorldRendering.SideView
{
    public sealed class SideViewComparisonSilksongFeature : ScriptableRendererFeature
    {
        private static readonly int AtmosphereFogId = Shader.PropertyToID("_SvAtmosFog");
        private static readonly int AtmosphereSoftId = Shader.PropertyToID("_SvAtmosSoft");
        private static readonly int AtmosphereFarId = Shader.PropertyToID("_SvAtmosFar");
        private readonly Dictionary<int, CameraPasses> cameras = new();

        public override void Create()
        {
            ReleaseAll();
            SideViewRenderComparison.Released += Release;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            var camera = data.cameraData.camera;
            if (camera == null || camera.cameraType != CameraType.Game) return;
            SideViewPortraitBlur.Enqueue(renderer, in data);
            int id = camera.GetInstanceID();
            if (data.cameraData.renderType == CameraRenderType.Base)
                SideViewHybridLighting.FindActive(camera)?.Publish(in data);
            if (!camera.TryGetComponent<SideViewRenderComparison>(out var comparison) || !comparison.UsesLayeredWorld ||
                data.cameraData.postProcessEnabled || data.cameraData.renderType != CameraRenderType.Base)
            {
                SideViewPortraitGrade.Skip(camera, comparison, "当前相机未使用横版共享成片");
                Release(id);
                return;
            }
            if (!cameras.TryGetValue(id, out var passes))
            {
                passes = new CameraPasses(comparison);
                cameras.Add(id, passes);
            }
            camera.TryGetComponent<SideViewLayerFocus>(out var focus);
            passes.Focus.Begin(focus, comparison.HasFocusFar, comparison.HasFocusNear);
            passes.Background.ConfigureInput(comparison.IsOSLightCandidate && comparison.HybridLighting != null
                ? ScriptableRenderPassInput.Depth : ScriptableRenderPassInput.None);
            renderer.EnqueuePass(passes.Background);
            if (passes.Focus.NearRadius > 0) renderer.EnqueuePass(passes.Focus);
            renderer.EnqueuePass(passes.Grade);
        }

        public override void SetupRenderPasses(ScriptableRenderer renderer, in RenderingData data)
        {
            var camera = data.cameraData.camera;
            SideViewPortraitBlur.SetTarget(renderer, camera);
            if (camera == null || !cameras.TryGetValue(camera.GetInstanceID(), out var passes)) return;
            passes.Background.SetTargets(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
            passes.Focus.SetTargets(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
            passes.Grade.SetTargets(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
        }

        private void Release(int id)
        {
            if (!cameras.TryGetValue(id, out var passes)) return;
            cameras.Remove(id);
            passes.Dispose();
        }

        private void ReleaseAll()
        {
            SideViewRenderComparison.Released -= Release;
            foreach (var passes in cameras.Values) passes.Dispose();
            cameras.Clear();
        }

        protected override void Dispose(bool disposing) => ReleaseAll();
        private void OnDisable() => ReleaseAll();

        private static RenderTextureDescriptor ColorDescriptor(ref RenderingData data)
        {
            var desc = data.cameraData.cameraTargetDescriptor;
            desc.msaaSamples = 1;
            desc.bindMS = false;
            desc.depthBufferBits = 0;
            desc.depthStencilFormat = GraphicsFormat.None;
            desc.useMipMap = false;
            desc.autoGenerateMips = false;
            desc.memoryless = RenderTextureMemoryless.None;
            return desc;
        }

        private static Vector4 TexelSize(RTHandle target) => new(1f / target.rt.width, 1f / target.rt.height, target.rt.width, target.rt.height);

        private sealed class CameraPasses : IDisposable
        {
            internal readonly BackgroundPass Background;
            internal readonly GradePass Grade;
            internal readonly FocusPass Focus;
            private readonly AtmosphereCards atmosphere = new();

            internal CameraPasses(SideViewRenderComparison comparison)
            {
                Focus = new FocusPass(comparison, atmosphere);
                Background = new BackgroundPass(comparison, Focus, atmosphere);
                Grade = new GradePass(comparison, atmosphere);
            }

            public void Dispose()
            {
                Background.Dispose();
                Focus.Dispose();
                Grade.Dispose();
                atmosphere.Dispose();
            }
        }

        // Far and near share one transparent, full-resolution target. Capturing only the marked
        // cards preserves texture-crop boundaries and the sharp actor, ground and HUD.
        private sealed class FocusPass : ScriptableRenderPass, IDisposable
        {
            private static readonly ShaderTagId FocusTag = new("SideViewFocusCard");
            private readonly SideViewRenderComparison comparison;
            private readonly AtmosphereCards atmosphere;
            private SideViewLayerFocus settings;
            private RTHandle cameraColor, cameraDepth, capture;
            private RenderTextureDescriptor captureDescriptor;
            private float farRadius;
            internal bool BackgroundSubmitted { private get; set; }
            internal float NearRadius { get; private set; }
            internal bool RoutesWorkshopCards => settings != null;
            internal bool HasFarCapture => farRadius > 0 && capture != null;
            internal Vector4 Routing => new(settings != null ? 1 : 0, farRadius > 0 && capture != null ? 1 : 0,
                NearRadius > 0 && capture != null ? 1 : 0, 0);

            internal FocusPass(SideViewRenderComparison comparison, AtmosphereCards atmosphere)
            {
                this.comparison = comparison;
                this.atmosphere = atmosphere;
                // Composite in front of the character and its outer light, before vignette and grading.
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents + 2;
            }

            internal void Begin(SideViewLayerFocus current, bool hasFar, bool hasNear)
            {
                settings = current != null && current.isActiveAndEnabled ? current : null;
                BackgroundSubmitted = false;
                settings?.ResetCounters();
                bool enabled = settings != null && !settings.PreviewSuppressed;
                farRadius = enabled && hasFar ? settings.FarRadius1080 : 0;
                NearRadius = enabled && hasNear ? settings.NearRadius1080 : 0;
            }

            internal void SetTargets(RTHandle color, RTHandle depth)
            {
                cameraColor = color;
                cameraDepth = depth;
            }

            internal void Prepare(ref RenderingData data)
            {
                var desc = ColorDescriptor(ref data);
                bool hdr = data.cameraData.isHdrEnabled;
                var format = hdr ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_UNorm;
                if ((farRadius <= 0 && NearRadius <= 0) || data.cameraData.cameraTargetDescriptor.msaaSamples != 1 ||
                    !SystemInfo.IsFormatSupported(format, FormatUsage.Blend))
                {
                    ReleaseCapture();
                    return;
                }
                // Explicit alpha channel even when the camera HDR format uses packed RGB.
                desc.graphicsFormat = format;
                if (capture?.rt == null || !capture.rt.IsCreated() || !desc.Equals(captureDescriptor))
                {
                    ReleaseCapture();
                    capture = RTHandles.Alloc(desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view independent depth cards");
                    captureDescriptor = desc;
                }
                settings.CaptureTextureBytes = desc.width * desc.height * (hdr ? 8 : 4);
            }

            internal int Far(ScriptableRenderContext context, CommandBuffer cmd, ref RenderingData data, TerrainWorkshopRoot root) =>
                HasFarCapture ? DrawGroup(context, cmd, ref data, 1, farRadius, root) : 0;

            public override void Execute(ScriptableRenderContext context, ref RenderingData data)
            {
                if (capture == null || NearRadius <= 0 || !BackgroundSubmitted) return;
                var cmd = CommandBufferPool.Get("Side view near depth cards");
                DrawGroup(context, cmd, ref data, 2, NearRadius, null);
                CommandBufferPool.Release(cmd);
            }

            private int DrawGroup(ScriptableRenderContext context, CommandBuffer cmd, ref RenderingData data, int group,
                float radius, TerrainWorkshopRoot atmosphereRoot)
            {
                CoreUtils.SetRenderTarget(cmd, capture, cameraDepth, ClearFlag.Color, Color.clear);
                cmd.SetGlobalFloat(SideViewLayerFocus.CaptureGroupId, group);
                context.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                var drawing = CreateDrawingSettings(FocusTag, ref data, SortingCriteria.CommonTransparent);
                var filtering = new FilteringSettings(RenderQueueRange.transparent, data.cameraData.camera.cullingMask);
                context.DrawRenderers(data.cullResults, ref drawing, ref filtering);
                int opticalDraws = atmosphere.Record(cmd, comparison.SilksongLayers, atmosphereRoot,
                    data.cameraData.camera, TerrainAtmosphereSpace.Far);

                var desc = data.cameraData.cameraTargetDescriptor;
                Vector2 uv = SideViewLayerFocus.RadiusUV(radius, desc.width, desc.height);
                cmd.SetGlobalVector(SideViewLayerFocus.RadiusId, new Vector4(uv.x, uv.y, 0, 0));
                CoreUtils.SetRenderTarget(cmd, cameraColor, cameraDepth);
                Blitter.BlitTexture(cmd, capture, new Vector4(1, 1, 0, 0), comparison.SilksongLayers, 4);
                cmd.SetGlobalFloat(SideViewLayerFocus.CaptureGroupId, 0);
                cmd.SetGlobalVector(SideViewLayerFocus.RadiusId, Vector4.zero);
                context.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                settings.CaptureCount++;
                return opticalDraws;
            }

            public void Dispose()
            {
                settings?.ResetCounters();
                ReleaseCapture();
                cameraColor = cameraDepth = null;
                SideViewLayerFocus.ClearRouting();
            }

            private void ReleaseCapture()
            {
                // Destroy is deferred in Play. Release the GPU surface immediately on resize or disable.
                if (capture?.rt != null) capture.rt.Release();
                capture?.Release();
                capture = null;
            }
        }

        // 光域共用相机的一张四边形。实例参数随绘制命令提交，不修改场景材质或创建独占缓冲。
        private sealed class AtmosphereCards : IDisposable
        {
            private static readonly int TintId = Shader.PropertyToID("_SvAtmosphereTint");
            private static readonly int TextureId = Shader.PropertyToID("_SvAtmosphereTexture");
            private static readonly int MaskId = Shader.PropertyToID("_SvAtmosphereMask");
            private static readonly int ShapeId = Shader.PropertyToID("_SvAtmosphereShape");
            private static readonly int CropId = Shader.PropertyToID("_SvAtmosphereCrop");
            private static readonly int AuthorMatrixId = Shader.PropertyToID("_SvAtmosphereAuthorMatrix");
            private static readonly int CoreOcclusionId = Shader.PropertyToID("_SvAtmosphereCoreOcclusion");
            private readonly MaterialPropertyBlock properties = new();
            private Mesh quad;

            private static bool Drawable(TerrainAtmosphereLight light, TerrainAtmosphereSpace space, bool showAir)
                => light != null && light.visible && light.space == space &&
                    (showAir || light.shape != TerrainAtmosphereShape.Air) &&
                    float.IsFinite(light.position.x) && float.IsFinite(light.position.y) &&
                    float.IsFinite(light.rotation) && float.IsFinite(light.size.x) && float.IsFinite(light.size.y) &&
                    light.size.x > 0 && light.size.y > 0;

            private static float EffectiveOpacity(TerrainWorkshopRoot root, TerrainAtmosphereLight light, float opacity,
                SideViewAirDiagnostics diagnostics)
            {
                if (light.shape == TerrainAtmosphereShape.Air && diagnostics != null)
                    opacity *= diagnostics.AirOpacityScale;
                return opacity * SideViewAtmosphereLights.VisibilityMultiplier(root, light);
            }

            internal bool HasDraws(TerrainWorkshopRoot root, Material material, Camera camera, TerrainAtmosphereSpace space)
            {
                var atmosphere = root == null ? null : root.EffectiveAtmosphere;
                if (atmosphere?.lights == null || !SideViewRenderComparison.IsAtmosphereSpaceVisible(root, space) ||
                    material.FindPass("AtmosphereWorldCard") < 0) return false;
                var diagnostics = SideViewAirDiagnostics.Find(camera, root);
                bool showAir = diagnostics?.ShowAirCards != false;
                foreach (var light in atmosphere.lights)
                {
                    if (!Drawable(light, space, showAir)) continue;
                    float opacity = EffectiveOpacity(root, light, atmosphere.ResolveLight(light).opacity, diagnostics);
                    if (float.IsFinite(opacity) && opacity > 0) return true;
                }
                return false;
            }

            internal int Record(CommandBuffer cmd, Material material, TerrainWorkshopRoot root, Camera camera,
                TerrainAtmosphereSpace space, bool testDepth = true)
            {
                var atmosphere = root == null ? null : root.EffectiveAtmosphere;
                if (atmosphere?.lights == null || atmosphere.lights.Count == 0 ||
                    !SideViewRenderComparison.IsAtmosphereSpaceVisible(root, space)) return 0;
                int pass = material.FindPass(testDepth ? "AtmosphereWorldCard" : "AtmosphereFarCard");
                if (pass < 0) return 0;
                var plane = TerrainAtmosphereRuntime.Plane(root, space, camera);
                bool protectsCore = false;
                var hybrid = testDepth && space == TerrainAtmosphereSpace.Behind ? SideViewHybridLighting.FindActive(camera) : null;
                if (hybrid != null)
                {
                    protectsCore = true;
                    plane = TerrainLayerSpace.DisplayMatrix(root.transform, hybrid.behindLightDepth, Vector2.zero);
                }
                var diagnostics = SideViewAirDiagnostics.Find(camera, root);
                bool showAir = diagnostics?.ShowAirCards != false;
                int drawn = 0;
                foreach (var light in atmosphere.lights)
                {
                    if (!Drawable(light, space, showAir)) continue;
                    var effective = atmosphere.ResolveLight(light);
                    float opacity = EffectiveOpacity(root, light, effective.opacity, diagnostics);
                    if (!float.IsFinite(opacity) || opacity <= 0) continue;
                    if (quad == null)
                    {
                        quad = new Mesh { name = "Terrain atmosphere optical card", hideFlags = HideFlags.HideAndDontSave };
                        quad.vertices = new[] { new Vector3(-.5f, -.5f, 0), new Vector3(-.5f, .5f, 0),
                            new Vector3(.5f, .5f, 0), new Vector3(.5f, -.5f, 0) };
                        quad.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
                        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                        quad.UploadMeshData(true);
                    }

                    var author = Matrix4x4.TRS(light.position, Quaternion.Euler(0, 0, light.rotation),
                        new Vector3(light.size.x, light.size.y, 1));
                    var tint = QualitySettings.activeColorSpace == ColorSpace.Linear ? effective.tint.linear : effective.tint;
                    tint.a = Mathf.Clamp01(opacity);
                    var crop = light.crop;
                    properties.SetVector(TintId, tint);
                    properties.SetTexture(TextureId, light.texture != null ? light.texture : Texture2D.whiteTexture);
                    properties.SetTexture(MaskId, light.mask != null ? light.mask : Texture2D.whiteTexture);
                    properties.SetVector(ShapeId, new Vector4((int)light.shape, light.softness, light.useCrop ? 1 : 0, 0));
                    properties.SetVector(CropId, new Vector4(crop.xMin, crop.yMin, crop.xMax, crop.yMax));
                    properties.SetMatrix(AuthorMatrixId, author);
                    properties.SetFloat(CoreOcclusionId, protectsCore ? 1 : 0);
                    cmd.DrawMesh(quad, plane * author, material, 0, pass, properties);
                    drawn++;
                    if (light.shape == TerrainAtmosphereShape.Air) diagnostics?.RecordAir(space);
                }
                return drawn;
            }

            public void Dispose()
            {
                CoreUtils.Destroy(quad);
                quad = null;
            }
        }

        private sealed class BackgroundPass : ScriptableRenderPass, IDisposable
        {
            private static readonly ShaderTagId FarTag = new("SideViewFarCard");
            private static readonly ShaderTagId NearTag = new("SideViewUnderActorCard");
            private static readonly ShaderTagId FarUnderActorTag = new("SideViewAtmosphereFarUnderActor");
            private static readonly ShaderTagId NearBackdropTag = new("SideViewAtmosphereNearBackdrop");
            private static readonly ShaderTagId TerrainTag = new("SideViewAtmosphereTerrain");
            private static readonly int SplitId = Shader.PropertyToID("_SideViewSplitBackground");
            private static readonly int BlurStepId = Shader.PropertyToID("_SvLayerTexelStep");
            private static readonly int LightRectId = Shader.PropertyToID("_SvHeroLightViewportRect");
            private static readonly int LightTextureId = Shader.PropertyToID("_SvHeroLightTexture");
            private static readonly int LightTintId = Shader.PropertyToID("_SvHeroLightTintGamma");
            private readonly SideViewRenderComparison comparison;
            private readonly FocusPass focus;
            private readonly AtmosphereCards atmosphere;
            private static readonly int FarFogId = Shader.PropertyToID("_SvAtmosphereFarColorDensity");
            private readonly SideViewHybridSurfaces surfaces = new();
            private RTHandle cameraColor, cameraDepth, far, farScratch, backdrop;

            internal BackgroundPass(SideViewRenderComparison comparison, FocusPass focus, AtmosphereCards atmosphere)
            {
                this.comparison = comparison;
                this.focus = focus;
                this.atmosphere = atmosphere;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            }

            internal void SetTargets(RTHandle color, RTHandle depth)
            {
                cameraColor = color;
                cameraDepth = depth;
            }

            public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
            {
                focus.Prepare(ref data);
                if (cameraColor == null || cameraDepth == null) return;
                var desc = ColorDescriptor(ref data);
                RenderingUtils.ReAllocateIfNeeded(ref backdrop, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view B near background");
                surfaces.Prepare(comparison.IsOSLightCandidate ? comparison.HybridLighting : null, desc);
                desc.width = Mathf.Max(1, Mathf.RoundToInt(360f * desc.width / desc.height));
                desc.height = 360;
                desc.useDynamicScale = false;
                RenderingUtils.ReAllocateIfNeeded(ref far, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view B far 360p");
                RenderingUtils.ReAllocateIfNeeded(ref farScratch, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view B far blur");
                ConfigureTarget(cameraColor, cameraDepth);
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData data)
            {
                if (cameraColor?.rt == null || cameraDepth == null || far?.rt == null || farScratch?.rt == null || backdrop?.rt == null) return;
                var material = comparison.SilksongLayers;
                var camera = data.cameraData.camera;
                var filtering = new FilteringSettings(RenderQueueRange.transparent, camera.cullingMask);
                var cmd = CommandBufferPool.Get("Side view B background and hero light");

                // 远层与近层用同一次剔除和最终相机矩阵。固定 Z 透明顺序保持 Screen 水流在应有层次。
                Color background = camera.backgroundColor;
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) background = background.linear;
                CoreUtils.SetRenderTarget(cmd, far, ClearFlag.Color, background);
                cmd.SetGlobalVector(SideViewLayerFocus.RoutingId, focus.Routing);
                context.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                var farDrawing = CreateDrawingSettings(FarTag, ref data, SortingCriteria.CommonTransparent);
                context.DrawRenderers(data.cullResults, ref farDrawing, ref filtering);
                var atmosphereRoot = comparison.FindAtmosphereRoot(camera);
                SideViewAirDiagnostics.Find(camera, atmosphereRoot)?.BeginCards();
                var hybrid = comparison.HybridLighting;
                var diagnostic = hybrid?.Diagnostics;
                bool beams = diagnostic == null || diagnostic.beams && diagnostic.view == SideViewHybridDiagnosticView.Shaded;
                var lightRoot = hybrid?.atmosphereLights == false || !beams ? null : atmosphereRoot;
                int opticalDraws = focus.RoutesWorkshopCards ? 0 :
                    atmosphere.Record(cmd, material, lightRoot, camera, TerrainAtmosphereSpace.Far, testDepth: false);

                for (int iteration = 0; iteration < 2; iteration++)
                {
                    cmd.SetGlobalVector(BlurStepId, new Vector4(1f / far.rt.width, 0, 0, 0));
                    Blitter.BlitCameraTexture(cmd, far, farScratch, material, 0);
                    cmd.SetGlobalVector(BlurStepId, new Vector4(0, 1f / far.rt.height, 0, 0));
                    Blitter.BlitCameraTexture(cmd, farScratch, far, material, 0);
                }
                CoreUtils.SetRenderTarget(cmd, cameraColor, cameraDepth);
                // 回填落在背景深度，保留原来已提交的不透明对象及其深度。
                // 可选远景雾用同一个回填步骤，不另建远景 RT。
                var grade = comparison.SilksongGrade;
                float farDensity = grade != null && grade.HasProperty(AtmosphereFarId) && grade.HasProperty(AtmosphereFogId)
                    ? grade.GetFloat(AtmosphereFarId) : 0;
                int farPass = farDensity > 0 && (diagnostic == null || diagnostic.grade && diagnostic.view == SideViewHybridDiagnosticView.Shaded)
                    ? material.FindPass("FarFogBackdropCopy") : -1;
                if (farPass >= 0)
                {
                    Vector4 fog = grade.GetVector(AtmosphereFogId);
                    fog.w = farDensity;
                    cmd.SetGlobalVector(FarFogId, fog);
                    Blitter.BlitTexture(cmd, far, new Vector4(1, 1, 0, 0), material, farPass);
                    cmd.SetGlobalVector(FarFogId, Vector4.zero);
                }
                else Blitter.BlitTexture(cmd, far, new Vector4(1, 1, 0, 0), material, 3);
                if (comparison.IsOSLightCandidate)
                    surfaces.Record(cmd, camera, material, comparison.HybridLighting, cameraColor, cameraDepth, backdrop);
                context.ExecuteCommandBuffer(cmd);
                cmd.Clear();
                opticalDraws += focus.Far(context, cmd, ref data, lightRoot);
                bool canRoute = comparison.CanSplitAtmosphereBackground;
                bool sharpFar = canRoute && focus.RoutesWorkshopCards && !focus.HasFarCapture &&
                    atmosphere.HasDraws(lightRoot, material, camera, TerrainAtmosphereSpace.Far);
                if (sharpFar)
                {
                    DrawUnderActorStage(context, cmd, ref data, ref filtering, FarUnderActorTag);
                    opticalDraws += atmosphere.Record(cmd, material, lightRoot, camera, TerrainAtmosphereSpace.Far);
                }
                if (atmosphere.HasDraws(lightRoot, material, camera, TerrainAtmosphereSpace.Behind))
                {
                    if (canRoute)
                        DrawUnderActorStage(context, cmd, ref data, ref filtering, NearBackdropTag, sharpFar ? null : FarUnderActorTag);
                    opticalDraws += atmosphere.Record(cmd, material, lightRoot, camera, TerrainAtmosphereSpace.Behind);
                    DrawUnderActorStage(context, cmd, ref data, ref filtering, canRoute ? TerrainTag : NearTag);
                }
                else if (sharpFar)
                    DrawUnderActorStage(context, cmd, ref data, ref filtering, NearBackdropTag, TerrainTag);
                else
                    DrawUnderActorStage(context, cmd, ref data, ref filtering, NearTag);

                float compensationOpacity = 0;
                if (comparison.TryGetAtmosphereCompensation(atmosphereRoot, out var compensation, out var rect))
                {
                    Blitter.BlitCameraTexture(cmd, cameraColor, backdrop);
                    cmd.SetGlobalTexture(LightTextureId, compensation.texture);
                    cmd.SetGlobalVector(LightRectId, rect);
                    var tint = compensation.tint;
                    tint.a = compensationOpacity = Mathf.Clamp01(compensation.opacity);
                    cmd.SetGlobalVector(LightTintId, tint);
                    Blitter.BlitCameraTexture(cmd, backdrop, cameraColor, material, 1);
                }
                comparison.LastAtmosphereFrame = atmosphereRoot == null ? -1 : Time.frameCount;
                comparison.LastAtmosphereLightCount = opticalDraws;
                comparison.LastAtmosphereCompensationOpacity = atmosphereRoot == null ? 0 : compensationOpacity;
                CoreUtils.SetRenderTarget(cmd, cameraColor, cameraDepth);
                cmd.SetGlobalFloat(SplitId, 1);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
                comparison.LastBackgroundFrame = Time.frameCount;
                focus.BackgroundSubmitted = true;
            }

            private void DrawUnderActorStage(ScriptableRenderContext context, CommandBuffer cmd, ref RenderingData data,
                ref FilteringSettings filtering, ShaderTagId tag, ShaderTagId? alternative = null)
            {
                if (cmd.sizeInBytes > 0)
                {
                    context.ExecuteCommandBuffer(cmd);
                    cmd.Clear();
                }
                var drawing = CreateDrawingSettings(tag, ref data, SortingCriteria.CommonTransparent);
                if (alternative.HasValue) drawing.SetShaderPassName(1, alternative.Value);
                context.DrawRenderers(data.cullResults, ref drawing, ref filtering);
            }

            // URP submits the camera before endCameraRendering. Queue the reset in the final
            // cleanup of this same camera, after transparents and grading and before submission.
            public override void OnCameraCleanup(CommandBuffer cmd)
            {
                SideViewLayerFocus.ClearRouting(cmd);
                SideViewHybridSurfaces.ClearBindings(cmd);
            }

            public void Dispose()
            {
                far?.Release();
                farScratch?.Release();
                backdrop?.Release();
                surfaces.Dispose();
                far = farScratch = backdrop = cameraColor = cameraDepth = null;
            }
        }

        private sealed class GradePass : ScriptableRenderPass, IDisposable
        {
            private static readonly int SourceSizeId = Shader.PropertyToID("_SvSourceTexelSize");
            private static readonly int BloomSizeId = Shader.PropertyToID("_SvBloomTexelSize");
            private static readonly int IterationId = Shader.PropertyToID("_SvBloomIteration");
            private static readonly int BloomId = Shader.PropertyToID("_SvBloomTexture");
            private static readonly int BloomScaleId = Shader.PropertyToID("_SvBloomScaleBias");
            private static readonly int VignetteTextureId = Shader.PropertyToID("_SvVignetteTexture");
            private static readonly int VignetteRectId = Shader.PropertyToID("_SvVignetteViewportRect");
            private static readonly int VignetteTintId = Shader.PropertyToID("_SvVignetteTintGamma");
            private static readonly int HybridHdrId = Shader.PropertyToID("_SvHybridHdrHighlights");
            private static readonly int HybridPreviewId = Shader.PropertyToID("_SvHybridPreview");
            private static readonly int PixelGridId = Shader.PropertyToID("_SvPixelGrid");
            private static readonly int PixelRuleId = Shader.PropertyToID("_SvPixelRule");
            private static readonly int PixelPhaseId = Shader.PropertyToID("_SvPixelPhase");
            private static readonly int VividId = Shader.PropertyToID("_SvExperimentVivid");
            private static readonly int ExtraGlowId = Shader.PropertyToID("_SvExperimentGlow");
            private static readonly int ExtraGlowTintId = Shader.PropertyToID("_SvExperimentGlowTint");
            private static readonly int ExtraGlowTextureId = Shader.PropertyToID("_SvExperimentGlowTexture");
            private static readonly int ExtraBlurId = Shader.PropertyToID("_SvExperimentBlurRadius");
            private static readonly int AtmosphereVisibilityId = Shader.PropertyToID("_SvAtmosphereVisibility");
            private static readonly int AtmospherePixelSizeId = Shader.PropertyToID("_SvAtmosphereOutputPixelSize");
            private static readonly ProfilingSampler WorldAtmosphereSample = new("Side view scene atmosphere");
            private static readonly ProfilingSampler PixelSample = new("Side view pixel coverage");
            private static readonly ProfilingSampler ExtraGlowSample = new("Side view extra glow");
            private readonly SideViewRenderComparison comparison;
            private readonly SideViewComparisonDarkness darkness;
            private readonly AtmosphereCards atmosphere;
            private RTHandle cameraColor, cameraDepth, source, bloom, bloomScratch;
            private RTHandle pixelGrid, extraGlow, extraBlur;
            private Material pixelMaterial;

            internal GradePass(SideViewRenderComparison comparison, AtmosphereCards atmosphere)
            {
                this.comparison = comparison;
                this.atmosphere = atmosphere;
                darkness = comparison.CreateDarkness();
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents + 3;
            }

            internal void SetTargets(RTHandle color, RTHandle depth) => (cameraColor, cameraDepth) = (color, depth);

            public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
            {
                if (cameraColor == null) return;
                var desc = ColorDescriptor(ref data);
                RenderingUtils.ReAllocateIfNeeded(ref source, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view B color before grade");
                desc.width = Mathf.Max(1, desc.width / 4);
                desc.height = Mathf.Max(1, desc.height / 4);
                desc.graphicsFormat = GraphicsFormat.R8G8B8A8_UNorm;
                desc.useDynamicScale = false;
                RenderingUtils.ReAllocateIfNeeded(ref bloom, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view B bloom");
                RenderingUtils.ReAllocateIfNeeded(ref bloomScratch, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Side view B bloom blur");
                ConfigureTarget(cameraColor);
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData data)
            {
                if (cameraColor?.rt == null || source?.rt == null || bloom?.rt == null || bloomScratch?.rt == null) return;
                var material = comparison.SilksongGrade;
                var cmd = CommandBufferPool.Get("Side view B bloom and RGB curves");
                var camera = data.cameraData.camera;
                var experiment = comparison.IsOSLightCandidate ? SideViewVisualExperiment.Find(camera) : null;
                if (experiment == null || !experiment.PixelEnabled) ReleasePixel();
                if (experiment == null || !experiment.GlowEnabled) ReleaseExtraGlow();
                var root = comparison.FindAtmosphereRoot(camera);
                var hybrid = comparison.IsOSLightCandidate ? comparison.HybridLighting : null;
                var diagnostic = hybrid?.Diagnostics;
                if (diagnostic != null && diagnostic.view != SideViewHybridDiagnosticView.Shaded)
                {
                    SideViewPortraitGrade.Skip(camera, comparison, "诊断视图绕过成片");
                    ClearExperiment(experiment);
                    int preview = comparison.SilksongLayers.FindPass("HybridSurfacePreview");
                    if (preview >= 0 && diagnostic.view is SideViewHybridDiagnosticView.Coverage or SideViewHybridDiagnosticView.Depth)
                    {
                        cmd.SetGlobalFloat(HybridPreviewId, diagnostic.view == SideViewHybridDiagnosticView.Coverage ? 1 : 2);
                        Blitter.BlitCameraTexture(cmd, cameraColor, source);
                        Blitter.BlitCameraTexture(cmd, source, cameraColor, comparison.SilksongLayers, preview);
                        cmd.SetGlobalFloat(HybridPreviewId, 0);
                        context.ExecuteCommandBuffer(cmd);
                    }
                    CommandBufferPool.Release(cmd);
                    comparison.LastGradeFrame = Time.frameCount;
                    return;
                }
                bool hybridHdr = hybrid?.preserveHdrHighlights == true;
                cmd.SetGlobalFloat(HybridHdrId, hybridHdr ? 1 : 0);
                if (root != null && cameraDepth != null && comparison.LastAtmosphereFrame == Time.frameCount &&
                    hybrid?.atmosphereLights != false && diagnostic?.beams != false)
                {
                    CoreUtils.SetRenderTarget(cmd, cameraColor, cameraDepth);
                    comparison.LastAtmosphereLightCount += atmosphere.Record(cmd, comparison.SilksongLayers, root, camera, TerrainAtmosphereSpace.Front);
                }
                if (diagnostic?.grade == false)
                {
                    SideViewPortraitGrade.Skip(camera, comparison, "成片已在光照诊断中关闭");
                    ClearExperiment(experiment);
                    cmd.SetGlobalFloat(HybridHdrId, 0);
                    context.ExecuteCommandBuffer(cmd);
                    CommandBufferPool.Release(cmd);
                    comparison.LastGradeFrame = Time.frameCount;
                    return;
                }
                Blitter.BlitCameraTexture(cmd, cameraColor, source);
                bool hasDarkness = darkness.Prepare(source.rt.width, source.rt.height);
                if (hasDarkness)
                {
                    darkness.RecordCutout(cmd, data.cameraData.GetGPUProjectionMatrix() * data.cameraData.GetViewMatrix());
                    darkness.RecordSceneBorders(cmd);
                    darkness.BindOverlays(cmd);
                }

                int atmospherePass = WorldAtmospherePass(material);
                if (atmospherePass >= 0)
                {
                    RecordWorldAtmosphere(cmd, material, atmospherePass, camera, hasDarkness);
                    if (hasDarkness)
                        Blitter.BlitCameraTexture(cmd, cameraColor, source, darkness.Material, SideViewComparisonDarkness.CompositePass);
                    else
                        Blitter.BlitCameraTexture(cmd, cameraColor, source);
                }
                else if (hasDarkness)
                {
                    Blitter.BlitCameraTexture(cmd, source, cameraColor, darkness.Material, SideViewComparisonDarkness.CompositePass);
                    Blitter.BlitCameraTexture(cmd, cameraColor, source);
                }
                if (hasDarkness) comparison.LastDarknessFrame = Time.frameCount;
                if (comparison.TryGetHeroPosition(out var position) && comparison.TryGetVignetteRect(darkness.VignetteScale(position), out var rect))
                {
                    cmd.SetGlobalTexture(VignetteTextureId, comparison.Vignette);
                    cmd.SetGlobalVector(VignetteRectId, rect);
                    cmd.SetGlobalVector(VignetteTintId, new Vector4(0, 0, 0, 1));
                    if (hasDarkness) darkness.BindVignetteCutout(cmd);
                    Blitter.BlitCameraTexture(cmd, source, cameraColor, comparison.SilksongLayers, 2);
                    Blitter.BlitCameraTexture(cmd, cameraColor, source);
                }
                SideViewComparisonDarkness.ClearBindings(cmd);
                var frameSize = new Vector2Int(source.rt.width, source.rt.height);
                var logical = Vector2Int.zero;
                if (experiment != null && experiment.PixelEnabled)
                    logical = RecordPixel(cmd, camera, ColorDescriptor(ref data), experiment, frameSize);

                cmd.SetGlobalVector(SourceSizeId, TexelSize(source));
                cmd.SetGlobalVector(BloomSizeId, TexelSize(bloom));
                if (!comparison.IsOSLightCandidate || comparison.CandidateBloomEnabled)
                {
                    Blitter.BlitCameraTexture(cmd, source, bloom, material, 0);
                    for (int iteration = 0; iteration < 2; iteration++)
                    {
                        cmd.SetGlobalFloat(IterationId, iteration);
                        cmd.SetGlobalVector(SourceSizeId, TexelSize(bloom));
                        Blitter.BlitCameraTexture(cmd, bloom, bloomScratch, material, 1);
                        cmd.SetGlobalVector(SourceSizeId, TexelSize(bloomScratch));
                        Blitter.BlitCameraTexture(cmd, bloomScratch, bloom, material, 2);
                    }
                    cmd.SetGlobalTexture(BloomId, bloom.nameID);
                }
                else cmd.SetGlobalTexture(BloomId, Texture2D.blackTexture);
                bool addGlow = experiment != null && experiment.GlowEnabled;
                bool addVivid = experiment != null && experiment.VividEnabled;
                if (addGlow)
                    RecordExtraGlow(cmd, material, experiment);
                if (addVivid)
                    cmd.SetGlobalFloat(VividId, experiment.VividParameters.x);
                bool skipCurves = comparison.IsOSLightCandidate && !comparison.CandidateGradeEnabled;
                cmd.SetGlobalFloat("_SvSkipCandidateCurves", skipCurves ? 1 : 0);
                cmd.SetGlobalVector(BloomScaleId, new Vector4(1, 1, 0, 0));
                cmd.SetGlobalVector(SourceSizeId, TexelSize(source));
                Blitter.BlitCameraTexture(cmd, source, cameraColor, material, 3);
                SideViewPortraitGrade.Publish(cmd, camera, comparison, material, skipCurves);
                if (addVivid)
                    cmd.SetGlobalFloat(VividId, 0);
                if (addGlow)
                {
                    cmd.SetGlobalVector(ExtraGlowId, Vector4.zero);
                    cmd.SetGlobalVector(ExtraGlowTintId, Vector4.zero);
                    cmd.SetGlobalTexture(ExtraGlowTextureId, Texture2D.blackTexture);
                }
                cmd.SetGlobalTexture(BloomId, Texture2D.blackTexture);
                cmd.SetGlobalFloat(HybridHdrId, 0);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
                comparison.LastGradeFrame = Time.frameCount;
                experiment?.ReportFrame(frameSize, logical, (pixelGrid != null ? 1 : 0) + (extraGlow != null ? 2 : 0));
            }

            private static int WorldAtmospherePass(Material material)
            {
                if (material == null || !material.HasProperty(AtmosphereFogId) || !material.HasProperty(AtmosphereSoftId))
                    return -1;

                Vector4 fog = material.GetVector(AtmosphereFogId);
                Vector4 soft = material.GetVector(AtmosphereSoftId);
                return fog.w > 0 || (soft.x > 0 && soft.y > 0) ? material.FindPass("AtmosphereWorld") : -1;
            }

            private void RecordWorldAtmosphere(CommandBuffer cmd, Material material, int pass, Camera camera, bool hasDarkness)
            {
                // 用最终相机视口像素解释半径。源 RT 的采样范围由 shader 按当次 Blit 的比例钳制。
                using (new ProfilingScope(cmd, WorldAtmosphereSample))
                {
                    cmd.SetGlobalFloat(AtmosphereVisibilityId, hasDarkness ? 1 : 0);
                    cmd.SetGlobalVector(AtmospherePixelSizeId,
                        new Vector4(1f / Mathf.Max(1, camera.pixelWidth), 1f / Mathf.Max(1, camera.pixelHeight), 0, 0));
                    cmd.SetGlobalVector(SourceSizeId, TexelSize(source));
                    Blitter.BlitCameraTexture(cmd, source, cameraColor, material, pass);
                    cmd.SetGlobalVector(AtmospherePixelSizeId, Vector4.zero);
                    cmd.SetGlobalFloat(AtmosphereVisibilityId, 0);
                }
            }

            // 在原 Bloom 提取前先还原到原尺寸。用 Point 呈现逻辑格，后续 Bloom 在完整视口平滑扩散。
            private Vector2Int RecordPixel(CommandBuffer cmd, Camera camera, RenderTextureDescriptor descriptor,
                SideViewVisualExperiment experiment, Vector2Int frameSize)
            {
                if (pixelMaterial == null)
                {
                    var shader = Resources.Load<Shader>("SideViewVisualExperimentPixel");
                    if (shader == null || !shader.isSupported) return Vector2Int.zero;
                    pixelMaterial = CoreUtils.CreateEngineMaterial(shader);
                }

                int height = Mathf.Clamp(experiment.LogicalHeight, 1, frameSize.y);
                int width = Mathf.Max(1, Mathf.RoundToInt(frameSize.x * (float)height / frameSize.y));
                descriptor.width = width;
                descriptor.height = height;
                descriptor.useDynamicScale = false;
                RenderingUtils.ReAllocateIfNeeded(ref pixelGrid, descriptor, FilterMode.Point,
                    TextureWrapMode.Clamp, name: "Side view experiment pixel grid");

                var phase = Vector4.zero;
                if (experiment.WorldPhase)
                {
                    // 同一画面只能以一个深度当相位锚。通过投影偏移样本，输出格和物理坐标都保持原样。
                    Vector3 anchor = camera.WorldToViewportPoint(Vector3.zero);
                    if (anchor.z > 0)
                    {
                        float x = anchor.x * width;
                        float y = anchor.y * height;
                        phase = new Vector4(x - Mathf.Floor(x + .5f), y - Mathf.Floor(y + .5f), 0, 0);
                    }
                }

                using (new ProfilingScope(cmd, PixelSample))
                {
                    cmd.SetGlobalVector(PixelGridId, new Vector4(width, height, frameSize.x, frameSize.y));
                    cmd.SetGlobalVector(PixelRuleId, new Vector4(experiment.Coverage, experiment.EdgeThreshold,
                        experiment.CenterOnly ? 1 : 0, experiment.ShowGrid ? 1 : 0));
                    cmd.SetGlobalVector(PixelPhaseId, phase);
                    Blitter.BlitCameraTexture(cmd, source, pixelGrid, pixelMaterial, 0);
                    Blitter.BlitCameraTexture(cmd, pixelGrid, cameraColor, pixelMaterial, 1);
                    Blitter.BlitCameraTexture(cmd, cameraColor, source);
                    cmd.SetGlobalVector(PixelGridId, Vector4.zero);
                    cmd.SetGlobalVector(PixelRuleId, Vector4.zero);
                    cmd.SetGlobalVector(PixelPhaseId, Vector4.zero);
                }
                return new Vector2Int(width, height);
            }

            private void RecordExtraGlow(CommandBuffer cmd, Material material, SideViewVisualExperiment experiment)
            {
                var desc = bloom.rt.descriptor;
                desc.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                RenderingUtils.ReAllocateIfNeeded(ref extraGlow, desc, FilterMode.Bilinear,
                    TextureWrapMode.Clamp, name: "Side view experiment glow");
                RenderingUtils.ReAllocateIfNeeded(ref extraBlur, desc, FilterMode.Bilinear,
                    TextureWrapMode.Clamp, name: "Side view experiment glow blur");
                using (new ProfilingScope(cmd, ExtraGlowSample))
                {
                    Vector4 parameters = experiment.GlowParameters;
                    cmd.SetGlobalVector(ExtraGlowId, parameters);
                    cmd.SetGlobalVector(ExtraGlowTintId, experiment.GlowColor);
                    cmd.SetGlobalFloat(ExtraBlurId, parameters.w);
                    cmd.SetGlobalVector(BloomSizeId, TexelSize(extraGlow));
                    cmd.SetGlobalVector(SourceSizeId, TexelSize(source));
                    Blitter.BlitCameraTexture(cmd, source, extraGlow, material, 4);
                    for (int iteration = 0; iteration < 2; iteration++)
                    {
                        cmd.SetGlobalFloat(IterationId, iteration);
                        cmd.SetGlobalVector(SourceSizeId, TexelSize(extraGlow));
                        Blitter.BlitCameraTexture(cmd, extraGlow, extraBlur, material, 1);
                        cmd.SetGlobalVector(SourceSizeId, TexelSize(extraBlur));
                        Blitter.BlitCameraTexture(cmd, extraBlur, extraGlow, material, 2);
                    }
                    cmd.SetGlobalFloat(ExtraBlurId, 0);
                    cmd.SetGlobalTexture(ExtraGlowTextureId, extraGlow.nameID);
                }
            }

            private void ClearExperiment(SideViewVisualExperiment experiment)
            {
                ReleasePixel();
                ReleaseExtraGlow();
                experiment?.ReportFrame(Vector2Int.zero, Vector2Int.zero, 0);
            }

            private void ReleasePixel()
            {
                pixelGrid?.Release();
                pixelGrid = null;
                CoreUtils.Destroy(pixelMaterial);
                pixelMaterial = null;
            }

            private void ReleaseExtraGlow()
            {
                extraGlow?.Release();
                extraBlur?.Release();
                extraGlow = extraBlur = null;
            }

            public void Dispose()
            {
                ClearExperiment(null);
                source?.Release();
                bloom?.Release();
                bloomScratch?.Release();
                darkness.Dispose();
                source = bloom = bloomScratch = cameraColor = cameraDepth = null;
            }
        }
    }
}
