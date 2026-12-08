#if UNITY_EDITOR
/*
 * 脚本：SideViewVisualExperimentProbe
 * 功能：用正式像素 Shader 检查固定网格、斜边覆盖和逐格位移，再对同一运行机位抓取四态。
 * 边界：GPU 夹具不加载场景，实景抓取只临时切换视觉实验，不写灯、相机、角色或场景资产。
 */
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.WorldRendering.SideView
{
    public static class SideViewVisualExperimentProbe
    {
        private const int LogicalWidth = 48;
        private const int LogicalHeight = 24;
        private const int Scale = 6;
        private const int Width = LogicalWidth * Scale;
        private const int Height = LogicalHeight * Scale;
        private static readonly int GridId = Shader.PropertyToID("_SvPixelGrid");
        private static readonly int RuleId = Shader.PropertyToID("_SvPixelRule");
        private static readonly int PhaseId = Shader.PropertyToID("_SvPixelPhase");

        public static string VerifyPixelGpu()
        {
            var shader = Resources.Load<Shader>("SideViewVisualExperimentPixel");
            if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("像素实验 Shader 未完成原生编译。");

            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var pattern = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
            var logicalRead = new Texture2D(LogicalWidth, LogicalHeight, TextureFormat.RGBA32, false, true);
            var fullRead = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
            var source = Allocate(Width, Height, "Pixel QA source");
            var logic = Allocate(LogicalWidth, LogicalHeight, "Pixel QA logical cells");
            var result = Allocate(Width, Height, "Pixel QA integer presentation");
            var cmd = CommandBufferPool.Get("Verify pixel coverage and integral translation");
            var previous = RenderTexture.active;
            try
            {
                var p0Mixed = 0;
                var p1Mixed = 0;
                var reversals = 0;
                Color32[] first = null;
                Color32[] last = null;
                for (int step = 0; step <= 16; step++)
                {
                    FillPattern(pattern, step);
                    Graphics.Blit(pattern, source.rt);
                    var p0 = Resolve(material, source, logic, cmd, logicalRead, true);
                    var p1 = Resolve(material, source, logic, cmd, logicalRead, false);
                    p0Mixed += CountMixed(p0);
                    p1Mixed += CountMixed(p1);
                    if (last != null)
                    {
                        for (int i = 0; i < p1.Length; i++)
                            if (last[i].r >= 125 && p1[i].r < 125) reversals++;
                    }
                    else first = p1;
                    last = p1;
                }

                var repeated = Resolve(material, source, logic, cmd, logicalRead, false);
                if (Difference(last, repeated) != 0)
                    throw new InvalidOperationException("同一输入重复渲染时，像素格发生变化。");

                int translated = 0;
                // 左右两端可能钳到图边，比较范围避开边缘钳制。
                for (int y = 0; y < LogicalHeight; y++)
                    for (int x = 2; x < LogicalWidth - 2; x++)
                        if (!first[y * LogicalWidth + x - 1].Equals(last[y * LogicalWidth + x])) translated++;

                cmd.Clear();
                cmd.SetGlobalVector(GridId, new Vector4(LogicalWidth, LogicalHeight, Width, Height));
                cmd.SetGlobalVector(RuleId, Vector4.zero);
                Blitter.BlitCameraTexture(cmd, logic, result, material, 1);
                Graphics.ExecuteCommandBuffer(cmd);
                var expanded = Read(result.rt, fullRead);
                int irregular = CountBrokenBlocks(expanded);
                if (p0Mixed == 0 || p1Mixed * 2 >= p0Mixed || reversals > 2 || translated != 0 || irregular != 0)
                    throw new InvalidOperationException($"斜边失败：单点/覆盖过渡格 {p0Mixed}/{p1Mixed}；反跳 {reversals}；整格误差 {translated}；不整齐块 {irregular}。");
                return $"DX/当前 GPU {SystemInfo.graphicsDeviceName}；17 帧 1/16 格斜边；单点/覆盖过渡格 {p0Mixed}/{p1Mixed}；反跳 {reversals}；静止误差 0；整格误差 {translated}；6×6 放大异常块 {irregular}。";
            }
            finally
            {
                cmd.Clear();
                cmd.SetGlobalVector(GridId, Vector4.zero);
                cmd.SetGlobalVector(RuleId, Vector4.zero);
                cmd.SetGlobalVector(PhaseId, Vector4.zero);
                Graphics.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
                RenderTexture.active = previous;
                source.Release();
                logic.Release();
                result.Release();
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(pattern);
                Object.DestroyImmediate(logicalRead);
                Object.DestroyImmediate(fullRead);
            }
        }

        public static string CaptureSceneMatrix(int width, int height)
        {
            var camera = Camera.main;
            if (!Application.isPlaying || !camera || camera.gameObject.scene != SceneManager.GetActiveScene())
                throw new InvalidOperationException("需在原横版或岩洞的正式游戏镜头中运行。");
            var state = SideViewVisualExperiment.Open(camera);
            if (state == null || state.PixelEnabled || state.VividEnabled || state.GlowEnabled)
                throw new InvalidOperationException("请使用空闲的 D 原样比较状态。");
            if (width < 128 || height < 128 || width > 2560 || height > 1440)
                throw new ArgumentOutOfRangeException(nameof(width), "支持 128 到 2560×1440 的验收尺寸。");
            string folder = Path.Combine(Path.GetTempPath(), "Ossastra-VisualExperimentProbes", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var readback = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var original = RenderTexture.active;
            var captures = new List<string>();
            var centerOnly = state.CenterOnly;
            var phase = state.WorldPhase;
            var grid = state.ShowGrid;
            state.SetModes(false, true);
            bool color = state.VividEnabled;
            bool glow = state.GlowEnabled;
            state.SetModes(false, false);
            int baseDifferences;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request))
                    throw new InvalidOperationException("当前渲染管线不能按固定原机位抓取相机画面。");
                state.SetPixelReferenceMode(false, phase, false);
                state.SetModes(false, false);
                var baseline = Shoot(camera, request, target, readback, Path.Combine(folder, "00-原样.png"));
                captures.Add($"00:{state.ExtraBuffers}");
                for (int mode = 1; mode <= 3; mode++)
                {
                    state.SetModes((mode & 1) != 0, (mode & 2) != 0);
                    string label = mode == 1 ? "10-像素" : mode == 2 ? "01-艳色辉光" : "11-同时开启";
                    var image = Shoot(camera, request, target, readback, Path.Combine(folder, label + ".png"));
                    captures.Add($"{label}:{Difference(baseline, image)} px/{state.LogicalSize.x}×{state.LogicalSize.y}/{state.ExtraBuffers} RT");
                }

                state.SetPixelReferenceMode(true, phase, false);
                state.SetModes(true, false);
                var reference = Shoot(camera, request, target, readback, Path.Combine(folder, "P0-单点对照.png"));
                captures.Add($"P0 单点对照:{Difference(baseline, reference)} px/{state.ExtraBuffers} RT");
                state.SetPixelReferenceMode(false, phase, false);
                state.SetModes(false, true);
                state.SetVividParts(true, false);
                var colorOnly = Shoot(camera, request, target, readback, Path.Combine(folder, "V-仅色彩.png"));
                captures.Add($"V 仅色彩:{Difference(baseline, colorOnly)} px/{state.ExtraBuffers} RT");
                state.SetVividParts(false, true);
                var glowOnly = Shoot(camera, request, target, readback, Path.Combine(folder, "V-仅辉光.png"));
                captures.Add($"V 仅辉光:{Difference(baseline, glowOnly)} px/{state.ExtraBuffers} RT");

                state.SetModes(false, false);
                var restored = Shoot(camera, request, target, readback, Path.Combine(folder, "00-返回原样.png"));
                baseDifferences = Difference(baseline, restored);
                captures.Add($"返回原样:{baseDifferences} px/{state.ExtraBuffers} RT");
            }
            finally
            {
                state.SetModes(false, false);
                state.SetVividParts(color, glow);
                state.SetPixelReferenceMode(centerOnly, phase, grid);
                RenderTexture.active = original;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback);
            }
            string report = $"{camera.gameObject.scene.name} 原游戏相机，同帧 {width}×{height}，{SystemInfo.graphicsDeviceName}\n{string.Join("\n", captures)}";
            File.WriteAllText(Path.Combine(folder, "矩阵.txt"), report);
            return folder + "\n" + report;
        }

        private static RTHandle Allocate(int width, int height, string name) =>
            RTHandles.Alloc(width, height, colorFormat: GraphicsFormat.R8G8B8A8_UNorm, filterMode: FilterMode.Point,
                wrapMode: TextureWrapMode.Clamp, name: name);

        private static void FillPattern(Texture2D texture, int step)
        {
            var pixels = new Color32[Width * Height];
            for (int y = 0; y < Height; y++)
            {
                float xEdge = Scale * (14 + step / 16f) + .601f * (y + .5f);
                for (int x = 0; x < Width; x++)
                {
                    float coverage = Mathf.Clamp01((xEdge - (x + .5f) + .95f) / 1.9f);
                    byte shade = (byte)Mathf.RoundToInt(Mathf.Lerp(12, 237, coverage));
                    pixels[y * Width + x] = new Color32(shade, shade, shade, 255);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        private static Color32[] Resolve(Material material, RTHandle source, RTHandle logic, CommandBuffer cmd, Texture2D read, bool p0)
        {
            cmd.Clear();
            cmd.SetGlobalVector(GridId, new Vector4(LogicalWidth, LogicalHeight, Width, Height));
            cmd.SetGlobalVector(RuleId, new Vector4(.5f, .16f, p0 ? 1 : 0, 0));
            cmd.SetGlobalVector(PhaseId, Vector4.zero);
            Blitter.BlitCameraTexture(cmd, source, logic, material, 0);
            Graphics.ExecuteCommandBuffer(cmd);
            return Read(logic.rt, read);
        }

        private static Color32[] Read(RenderTexture texture, Texture2D read)
        {
            RenderTexture.active = texture;
            read.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0, false);
            return read.GetPixels32();
        }

        private static int CountMixed(Color32[] pixels)
        {
            int count = 0;
            foreach (var pixel in pixels)
                if (pixel.r > 23 && pixel.r < 225) count++;
            return count;
        }

        private static int Difference(Color32[] a, Color32[] b)
        {
            int count = 0;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].Equals(b[i])) count++;
            return count;
        }

        private static int CountBrokenBlocks(Color32[] pixels)
        {
            int broken = 0;
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    if (!pixels[y * Width + x].Equals(pixels[y / Scale * Scale * Width + x / Scale * Scale])) broken++;
            return broken;
        }

        private static Color32[] Shoot(Camera camera, RenderPipeline.StandardRequest request, RenderTexture target,
            Texture2D read, string path)
        {
            RenderPipeline.SubmitRenderRequest(camera, request);
            var pixels = Read(target, read);
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(read));
            return pixels;
        }
    }
}
#endif
