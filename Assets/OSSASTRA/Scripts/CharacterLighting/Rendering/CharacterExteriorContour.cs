using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Ossastra.CharacterLighting.Rendering
{
    public enum CharacterExteriorContourView { Final, Coverage, Shape, ExteriorAir, Boundary, WhiteBand }

    // Per-game-camera work over the existing character Alpha coverage sprites. No scene depth is sampled here.
    public sealed class CharacterExteriorContour : IDisposable
    {
        private const int Tile = CharacterCoverageCache.TileSize;
        private const int Slots = CharacterCoverageCache.MaxActors;
        private const GraphicsFormat FieldFormat = GraphicsFormat.R16G16B16A16_SFloat;
        private const GraphicsFormat PreviewFormat = GraphicsFormat.R8G8B8A8_UNorm;
        private const float ShapeThreshold = .08f;
        private static readonly int CoverageId = Shader.PropertyToID("_Coverage");
        private static readonly int ParentsId = Shader.PropertyToID("_Parents");
        private static readonly int RowSeedsId = Shader.PropertyToID("_RowSeeds");
        private static readonly int RasterSizeId = Shader.PropertyToID("_RasterSize");
        private static readonly int ActiveTilesId = Shader.PropertyToID("_ActiveTiles");
        private static readonly int ShapeThresholdId = Shader.PropertyToID("_ShapeThreshold");
        private static readonly int ModesId = Shader.PropertyToID("_ContourModes");
        private static readonly int FieldOutputId = Shader.PropertyToID("_ContourOutput");
        private static readonly int FieldInputId = Shader.PropertyToID("_ContourField");
        private static readonly int PreviewId = Shader.PropertyToID("_ContourPreview");

        private readonly Vector4[] rasterSizes = new Vector4[Slots];
        private readonly Vector4[] controls = new Vector4[Slots];
        private readonly int[] physicalSlots = new int[Slots];
        private ComputeShader compute;
        private GraphicsBuffer parents, rowSeeds;
        private RenderTexture field, preview;
        private int initialize, connect, rows, columns, showPreview;

        public RenderTexture Preview => preview;
        public RenderTexture Field => field;
        public string Status { get; private set; } = "使用原边光";
        public long AllocatedBytes =>
            (parents != null ? (long)parents.count * parents.stride : 0) +
            (rowSeeds != null ? (long)rowSeeds.count * rowSeeds.stride : 0) +
            (field != null ? (long)Tile * Tile * Slots * 8 : 0) +
            (preview != null ? (long)Tile * Tile * Slots * 4 : 0);

        public static int FieldShaderId { get; } = Shader.PropertyToID("_SvExteriorContourField");
        public static int ControlsShaderId { get; } = Shader.PropertyToID("_SvExteriorContourControls");

        public int Record(CommandBuffer cmd, Texture coverage, CharacterCoverageBinding[] bindings, int requested,
            CharacterExteriorContourView[] views, Vector4 widths)
        {
            Array.Clear(rasterSizes, 0, rasterSizes.Length);
            Array.Clear(controls, 0, controls.Length);
            int physicalMask = 0, readyMask = 0;
            var modes = Vector4.zero;
            bool previewRequested = false;
            for (int actor = 0; actor < Slots; actor++)
            {
                CharacterCoverageBinding binding = bindings[actor];
                if ((requested & (1 << actor)) == 0 || binding.Owner == null) continue;
                Vector2 size = new Vector2(binding.ScreenRect.z * binding.ScreenSize.x, binding.ScreenRect.w * binding.ScreenSize.y);
                int physical = binding.Slot;
                if (physical < 0 || physical >= Slots || !(size.x > 0) || !(size.y > 0)) continue;
                physicalSlots[actor] = physical;
                physicalMask |= 1 << physical;
                readyMask |= 1 << actor;
                rasterSizes[physical] = new Vector4(size.x, size.y, 0, 0);
                modes[physical] = (int)views[actor];
                previewRequested |= views[actor] >= CharacterExteriorContourView.Coverage &&
                    views[actor] <= CharacterExteriorContourView.Boundary;
                controls[actor] = new Vector4(1, views[actor] == CharacterExteriorContourView.WhiteBand ? 1 : 0,
                    widths[actor], physical);
            }
            if (physicalMask == 0)
            {
                Dispose();
                Status = "等待当前角色覆盖";
                Reset(cmd);
                return 0;
            }
            if (coverage == null || coverage.width != Tile * Slots || coverage.height != Tile || !EnsureResources())
            {
                if (coverage == null) Status = "角色 Alpha 缓存未就绪";
                Reset(cmd);
                return 0;
            }

            cmd.BeginSample("D-New exterior contour");
            cmd.SetComputeIntParam(compute, ActiveTilesId, physicalMask);
            cmd.SetComputeFloatParam(compute, ShapeThresholdId, ShapeThreshold);
            cmd.SetComputeVectorArrayParam(compute, RasterSizeId, rasterSizes);
            cmd.SetComputeTextureParam(compute, initialize, CoverageId, coverage);
            cmd.SetComputeBufferParam(compute, initialize, ParentsId, parents);
            cmd.DispatchCompute(compute, initialize, Tile / 32, 1, Slots);
            cmd.SetComputeBufferParam(compute, connect, ParentsId, parents);
            cmd.DispatchCompute(compute, connect, Tile / 16, Tile / 16, Slots);
            cmd.SetComputeBufferParam(compute, rows, ParentsId, parents);
            cmd.SetComputeBufferParam(compute, rows, RowSeedsId, rowSeeds);
            cmd.DispatchCompute(compute, rows, Tile / 32, 1, Slots);
            cmd.SetComputeBufferParam(compute, columns, ParentsId, parents);
            cmd.SetComputeBufferParam(compute, columns, RowSeedsId, rowSeeds);
            cmd.SetComputeTextureParam(compute, columns, FieldOutputId, field);
            cmd.DispatchCompute(compute, columns, Tile / 4, 1, Slots);
            if (!previewRequested) ReleaseTexture(ref preview);
            else if (EnsurePreview())
            {
                cmd.SetComputeVectorParam(compute, ModesId, modes);
                cmd.SetComputeTextureParam(compute, showPreview, CoverageId, coverage);
                cmd.SetComputeTextureParam(compute, showPreview, FieldInputId, field);
                cmd.SetComputeTextureParam(compute, showPreview, PreviewId, preview);
                cmd.DispatchCompute(compute, showPreview, Tile / 16, Tile / 16, Slots);
            }
            cmd.SetGlobalTexture(FieldShaderId, field);
            cmd.SetGlobalVectorArray(ControlsShaderId, controls);
            cmd.EndSample("D-New exterior contour");
            Status = previewRequested && preview == null ? "外轮廓已就绪，预览纹理不可用" : "外轮廓已就绪";
            return readyMask;
        }

        public Rect PreviewUv(int actor) => actor >= 0 && actor < Slots
            ? new Rect((float)physicalSlots[actor] / Slots, 0, 1f / Slots, 1) : default;

        public static void Reset(CommandBuffer cmd)
        {
            // Keep previously bound texture untouched. These flags prevent reads before any candidate render.
            cmd.SetGlobalVectorArray(ControlsShaderId, EmptyControls);
        }

        private static readonly Vector4[] EmptyControls = new Vector4[Slots];
        public static void ResetGlobals() => Shader.SetGlobalVectorArray(ControlsShaderId, EmptyControls);

        private bool EnsureResources()
        {
            if (field != null && field.IsCreated()) return true;
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.IsFormatSupported(FieldFormat, FormatUsage.LoadStore))
            {
                Status = "当前渲染设备无法计算外轮廓，沿用原边光";
                return false;
            }
            if (compute == null)
            {
                compute = Resources.Load<ComputeShader>("CharacterExteriorContour");
                if (compute == null || !compute.HasKernel("NearestInColumns"))
                {
                    Status = "外轮廓计算 Shader 未就绪，沿用原边光";
                    return false;
                }
                initialize = compute.FindKernel("InitializeRows");
                connect = compute.FindKernel("ConnectRows");
                rows = compute.FindKernel("NearestInRows");
                columns = compute.FindKernel("NearestInColumns");
                showPreview = compute.FindKernel("Preview");
            }

            Dispose();
            field = CreateTexture(FieldFormat, "D-New exterior contour field");
            if (field == null)
            {
                Status = "外轮廓纹理创建失败，沿用原边光";
                return false;
            }
            parents = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Slots * (Tile * Tile + 1), sizeof(uint));
            rowSeeds = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Slots * Tile * Tile, sizeof(int));
            return true;
        }

        private bool EnsurePreview()
        {
            if (preview != null && preview.IsCreated()) return true;
            if (!SystemInfo.IsFormatSupported(PreviewFormat, FormatUsage.LoadStore)) return false;
            ReleaseTexture(ref preview);
            preview = CreateTexture(PreviewFormat, "D-New exterior contour preview");
            return preview != null;
        }

        private static RenderTexture CreateTexture(GraphicsFormat format, string name)
        {
            var texture = new RenderTexture(new RenderTextureDescriptor(Tile * Slots, Tile, format, 0)
            {
                enableRandomWrite = true
            }) { name = name, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            if (texture.Create()) return texture;
            ReleaseTexture(ref texture);
            return null;
        }

        private static void ReleaseTexture(ref RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
            else UnityEngine.Object.DestroyImmediate(texture);
            texture = null;
        }

        public void Dispose()
        {
            parents?.Dispose();
            rowSeeds?.Dispose();
            parents = null;
            rowSeeds = null;
            ReleaseTexture(ref field);
            ReleaseTexture(ref preview);
        }
    }
}
