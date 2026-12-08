using System;
using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Ossastra.WorldRendering.SideView
{
    internal sealed class SideViewHybridSurfaces : IDisposable
    {
        private const string SurfacePass = "SideViewHybridSurface";
        private static readonly int CoverageId = Shader.PropertyToID("_SvHybridCoverage");
        private static readonly int CoverageEnabledId = Shader.PropertyToID("_SvHybridCoverageEnabled");
        private static readonly int WorldToMapId = Shader.PropertyToID("_SvHybridWorldToMap");
        private static readonly int SurfacePolicyId = Shader.PropertyToID("_SvHybridSurfacePolicy");
        private static readonly int AirDepthId = Shader.PropertyToID("_SvHybridAirDepth");
        private static readonly int AirStyleId = Shader.PropertyToID("_SvHybridAirStyle");
        private static readonly int GroundRevealId = Shader.PropertyToID("_SvHybridGroundReveal");
        private static readonly int GroundStyleId = Shader.PropertyToID("_SvHybridGroundStyle");
        private static readonly int CoreColorId = Shader.PropertyToID("_SvHybridCoreColor");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

        private readonly Plane[] frustum = new Plane[6];
        private readonly List<Material> materials = new();
        private readonly SideViewHybridExcavationReveal excavation = new();
        private RTHandle coverage;

        internal bool Prepare(SideViewHybridLighting hybrid, in RenderTextureDescriptor descriptor)
        {
            if (hybrid == null || descriptor.msaaSamples != 1)
            {
                Dispose();
                return false;
            }

            var maskDescriptor = descriptor;
            maskDescriptor.graphicsFormat = GraphicsFormat.R8G8B8A8_UNorm;
            RenderingUtils.ReAllocateIfNeeded(ref coverage, maskDescriptor, FilterMode.Point, TextureWrapMode.Clamp,
                name: "Side view hybrid visible surfaces");
            return coverage?.rt != null;
        }

        internal bool Record(CommandBuffer cmd, Camera camera, Material layers, SideViewHybridLighting hybrid,
            RTHandle worldColor, RTHandle worldDepth, RTHandle scratch)
        {
            if (hybrid == null || coverage?.rt == null || worldDepth == null) return false;
            int compositePass = layers.FindPass("HybridSurfaceComposite");
            if (compositePass < 0) return false;

            CoreUtils.SetRenderTarget(cmd, coverage, worldDepth, ClearFlag.Color, Color.clear);
            var workshop = hybrid.workshop != null ? hybrid.workshop : TerrainAtmosphereRuntime.Find(camera);
            var worldToMap = workshop == null ? Matrix4x4.identity : workshop.transform.worldToLocalMatrix;
            float gridSize = workshop != null && workshop.map != null ? TerrainScale.Cell(workshop.map) : 1;
            worldToMap = Matrix4x4.Scale(new Vector3(1 / gridSize, 1 / gridSize, 1)) * worldToMap;
            cmd.SetGlobalMatrix(WorldToMapId, worldToMap);
            Vector2 air = hybrid.airDepth;
            cmd.SetGlobalVector(AirDepthId, new Vector4(air.x, Mathf.Max(air.x + .01f, air.y)));
            var tint = QualitySettings.activeColorSpace == ColorSpace.Linear ? hybrid.airTint.linear : hybrid.airTint;
            cmd.SetGlobalVector(AirStyleId, new Vector4(tint.r, tint.g, tint.b, Mathf.Max(0, hybrid.backgroundBlur)));
            Rect reveal = hybrid.groundReveal;
            cmd.SetGlobalVector(GroundRevealId, new Vector4(reveal.xMin, reveal.yMin, reveal.xMax, reveal.yMax));
            bool authoredReveal = reveal.width > 0 && reveal.height > 0;
            var study = workshop != null ? workshop.GetComponent<RuntimeTerrainStudy>() : null;
            var state = study != null && study.isActiveAndEnabled ? study.State : null;
            hybrid.LastExcavatedCellCount = excavation.Prepare(state?.Snapshot, workshop?.map?.modification?.interior);
            hybrid.LastRevealRevision = state?.Revision ?? -1;
            excavation.Bind(cmd);
            bool coreEnabled = hybrid.groundMask && hybrid.Diagnostics?.groundMask != false;
            cmd.SetGlobalVector(GroundStyleId, new Vector4(Mathf.Max(.01f, hybrid.groundFeather), authoredReveal ? 1 : 0));
            Color core = QualitySettings.activeColorSpace == ColorSpace.Linear ? hybrid.groundCoreColor.linear : hybrid.groundCoreColor;
            cmd.SetGlobalVector(CoreColorId, (Vector4)core);

            GeometryUtility.CalculateFrustumPlanes(camera, frustum);
            int count = 0, exempt = 0;
            bool hasCore = false;
            foreach (var instance in TerrainMeshInstance.ActiveInstances)
            {
                if (instance == null || instance.gameObject.scene != camera.gameObject.scene) continue;
                bool participates = hybrid.surfaceEffects && instance.ParticipatesInAtmosphere;
                float airWeight = AirWeight(instance.Kind);
                float airAmount = hybrid.airEffects && hybrid.Diagnostics?.air != false && participates ?
                    airWeight * hybrid.airOpacity : 0;
                bool coreSurface = coreEnabled && instance.Kind == TerrainLayerKind.Body;
                cmd.SetGlobalVector(SurfacePolicyId, new Vector4(participates ? 1 : 0, airAmount, coreSurface ? 1 : 0,
                    .55f + .45f * airWeight));
                foreach (var renderer in instance.Renderers)
                {
                    if (!Drawable(renderer, camera) || !RecordRenderer(cmd, renderer)) continue;
                    ++count;
                    if (!participates) ++exempt;
                    hasCore |= coreSurface;
                }
            }

            hybrid.LastSurfaceFrame = Time.frameCount;
            hybrid.LastSurfaceRendererCount = count;
            hybrid.LastSurfaceExemptCount = exempt;
            cmd.SetGlobalTexture(CoverageId, coverage.nameID);
            cmd.SetGlobalFloat(CoverageEnabledId, 1);
            if ((hasCore || count > exempt) && (hybrid.Diagnostics == null || hybrid.Diagnostics.view == SideViewHybridDiagnosticView.Shaded))
            {
                Blitter.BlitCameraTexture(cmd, worldColor, scratch);
                Blitter.BlitCameraTexture(cmd, scratch, worldColor, layers, compositePass);
            }
            CoreUtils.SetRenderTarget(cmd, worldColor, worldDepth);
            return true;
        }

        internal static void ClearBindings(CommandBuffer cmd)
        {
            cmd.SetGlobalFloat(CoverageEnabledId, 0);
            cmd.SetGlobalTexture(CoverageId, Texture2D.blackTexture);
            SideViewHybridExcavationReveal.ClearBindings(cmd);
        }

        private bool Drawable(MeshRenderer renderer, Camera camera) =>
            renderer != null && renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy &&
            (camera.cullingMask & 1 << renderer.gameObject.layer) != 0 &&
            renderer.shadowCastingMode != ShadowCastingMode.ShadowsOnly &&
            GeometryUtility.TestPlanesAABB(frustum, renderer.bounds);

        private bool RecordRenderer(CommandBuffer cmd, MeshRenderer renderer)
        {
            if (!renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null ||
                filter.sharedMesh.subMeshCount == 0) return false;
            renderer.GetSharedMaterials(materials);
            bool drawn = false;
            for (int slot = 0; slot < materials.Count; ++slot)
            {
                var material = materials[slot];
                if (material == null || material.renderQueue > (int)RenderQueue.GeometryLast ||
                    !material.HasProperty(ZWriteId) || material.GetFloat(ZWriteId) < .5f) continue;
                int pass = material.FindPass(SurfacePass);
                if (pass < 0) continue;
                cmd.DrawRenderer(renderer, material, Mathf.Min(slot, filter.sharedMesh.subMeshCount - 1), pass);
                drawn = true;
            }
            return drawn;
        }

        private static float AirWeight(TerrainLayerKind kind) => kind switch
        {
            TerrainLayerKind.Near => .45f,
            TerrainLayerKind.Middle => .72f,
            TerrainLayerKind.Far => 1,
            _ => 0
        };

        public void Dispose()
        {
            coverage?.Release();
            coverage = null;
            excavation.Dispose();
        }
    }
}
