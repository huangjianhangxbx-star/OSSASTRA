/* 在已运行的混合岩洞采集原生 URP 画面，同时检查正式改格、模型以及物理碰撞。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainHybridFix01Acceptance
    {
        private const int Width = 1600;
        private const int Height = 900;
        public const string Evidence = "E:/WORLDCREATOR/XingHaiHuiLang/研究/OS-HYBRID-01-FIX01/验收";

        public static string Run()
        {
            var camera = Camera.main;
            var hybrid = camera != null ? camera.GetComponent<SideViewHybridLighting>() : null;
            var terrain = hybrid?.workshop != null ? hybrid.workshop.GetComponent<RuntimeTerrainStudy>() : null;
            Require(Application.isPlaying && camera != null && camera.gameObject.scene.path == TerrainHybridCaveSample.ScenePath &&
                hybrid != null && terrain?.State != null, "请等混合岩洞正常进入 Play 并完成地块加载。");
            var state = terrain.State;
            Require(state.Snapshot.Changed.Count == 0, "当前 Play 有改造记录，验收需要原始地形。");
            Require(hybrid.groundMask && hybrid.groundReveal.width == 0 && hybrid.Diagnostics == null,
                "请恢复冷蓝参考，启用黑芯且关闭画面诊断与手填显露。");
            var root = terrain.workshop.transform;
            float cell = TerrainScale.Cell(terrain.workshop.map);
            var body = terrain.workshop.map.Layer(TerrainLayerKind.Body);
            var originalPosition = camera.transform.position;
            float originalAspect = camera.aspect;
            var originalLocal = root.InverseTransformPoint(originalPosition);
            var uShape = new[] { new TerrainPoint(3, -1), new TerrainPoint(4, -1),
                new TerrainPoint(3, -2), new TerrainPoint(4, -2) };
            var crossChunk = new[] { new TerrainPoint(11, -1), new TerrainPoint(12, -1) };
            var farCell = new TerrainPoint(44, -2);
            var deep = new TerrainPoint(0, -3);
            var fringe = new[] { new TerrainPoint(2, -1), new TerrainPoint(5, -1),
                new TerrainPoint(3, -3), new TerrainPoint(4, -3) };

            Vector3 ProbePoint(TerrainPoint point) => root.TransformPoint((point.x + .5f) * cell, (point.y + .5f) * cell,
                body.localDepth - cell * .501f);
            void RequireSolids(TerrainPoint[] points, bool occupied)
            {
                Physics.SyncTransforms();
                foreach (var point in points)
                {
                    int expected = occupied ? 1 : 0;
                    Require(terrain.Occupied(point) == occupied &&
                        VisibleModels(terrain, point).Length == expected &&
                        CollisionsAt(terrain, point, cell) == expected,
                        $"格 {point} 的占格、可见三维方块或正式碰撞不一致。");
                }
            }

            var distantModel = VisibleModels(terrain, farCell).SingleOrDefault();
            Require(distantModel != null, "缺少可比较的远处保留模型。");
            string result;
            try
            {
                camera.transform.position = root.TransformPoint(1.5f * cell, 3f * cell, originalLocal.z);
                camera.aspect = Width / (float)Height;
                RequireSolids(uShape, true);
                var deepSample = Pixel(camera, ProbePoint(deep));
                var fringeSamples = fringe.Select(point => Pixel(camera, ProbePoint(point))).ToArray();
                var openingSample = Pixel(camera, ProbePoint(new TerrainPoint(3, -2)));
                var dark = Capture(camera, Path.Combine(Evidence, "01-unmined.png"));
                Require(hybrid.LastSurfaceRendererCount > 0 && hybrid.LastExcavatedCellCount == 0 &&
                    hybrid.LastRevealRevision == state.Revision, "未挖画面没有读取当前地形版本。");
                float darkCore = PatchBrightness(dark, deepSample);
                Require(darkCore < 48, $"完整内部未保持近黑，实际 RGB 均值 {darkCore:F1}/255。");

                Submit(terrain, TerrainModifyOperation.Dig, new[] { uShape[0] });
                RequireSolids(new[] { uShape[0] }, false);
                Capture(camera);
                Require(hybrid.LastExcavatedCellCount == 1 && hybrid.LastRevealRevision == state.Revision,
                    "一格挖掘没有发布一格实际开口。");
                Submit(terrain, TerrainModifyOperation.Dig, uShape.Skip(1).ToArray());
                RequireSolids(uShape, false);
                int dugChunks = terrain.RebuiltModelChunks;
                var dug = Capture(camera, Path.Combine(Evidence, "02-dug-u-shape.png"));
                Require(hybrid.LastExcavatedCellCount == uShape.Length && hybrid.LastRevealRevision == state.Revision,
                    "U 形开口的实际连通格数和画面显露版本不一致。");
                float localDifference = fringeSamples.Max(point => PatchDifference(dark, dug, point));
                float airDifference = PatchDifference(dark, dug, openingSample);
                float deepDifference = PatchDifference(dark, dug, deepSample);
                Require(localDifference > 2 && airDifference > 2 && deepDifference < 2,
                    $"开口附近、开口中心和深部的变化应有区别，实测 {localDifference:F2}／{airDifference:F2}／{deepDifference:F2}。");

                Submit(terrain, TerrainModifyOperation.Place, uShape);
                RequireSolids(uShape, true);
                Capture(camera);
                Require(hybrid.LastExcavatedCellCount == 0 && hybrid.LastRevealRevision == state.Revision,
                    "回填没有撤销显露。");

                RequireSolids(crossChunk, true);
                Submit(terrain, TerrainModifyOperation.Dig, crossChunk);
                RequireSolids(crossChunk, false);
                int crossChunks = terrain.RebuiltModelChunks;
                Require(crossChunks >= 2 && VisibleModels(terrain, farCell).SingleOrDefault() == distantModel,
                    "跨空间块没有更新两侧，或重建了远处未受影响的模型。");
                Submit(terrain, TerrainModifyOperation.Place, crossChunk);
                RequireSolids(crossChunk, true);
                Capture(camera);
                Require(hybrid.LastExcavatedCellCount == 0, "跨区块封口后仍残留显露格。");
                result = $"通过 · 1600×900 原生相机 · {SystemInfo.graphicsDeviceName}\n" +
                    $"黑芯均值 {darkCore:F1}/255。挖开后近洞、洞中心、深部 RGB 均差 {localDifference:F2}、{airDifference:F2}、{deepDifference:F2}/255。\n" +
                    $"一格和 U 形挖开、实际模型与碰撞撤销、回填后的显露撤销均通过。U 形更新 {dugChunks} 个模型块，跨区挖掘更新 {crossChunks} 个，远处模型保留。";
            }
            finally
            {
                camera.transform.position = originalPosition;
                camera.aspect = originalAspect;
                if (state.Snapshot.Changed.Count > 0)
                    Require(state.Reset().Success, "地块验收结束时恢复作者地图失败。");
            }
            File.WriteAllText(Path.Combine(Evidence, "地块实机验收.txt"), result);
            return result;
        }

        public static Color32[] Capture(Camera camera, string file = null, int width = Width, int height = Height)
        {
            Require(camera != null && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "验收需要真实图形后端和游戏相机。");
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "当前相机不支持原生画面采集。");
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                if (!string.IsNullOrWhiteSpace(file))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
                    File.WriteAllBytes(file, image.EncodeToPNG());
                }
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        private static void Submit(RuntimeTerrainStudy terrain, TerrainModifyOperation operation, TerrainPoint[] points)
        {
            var state = terrain.State;
            var receipt = state.Submit(new TerrainModificationRequest
            {
                actionId = Guid.NewGuid().ToString("N"), mapId = state.MapId, toolId = state.ToolId,
                revision = state.Revision, operation = operation, points = points
            });
            Require(receipt.Success && receipt.Results.Count == points.Length &&
                receipt.Results.All(item => item.Allowed),
                $"正式地块请求 {operation} 失败，{receipt.Reason} · {terrain.Status} · " +
                string.Join("、", receipt.Results.Where(item => !item.Allowed).Select(item => item.Point + " " + item.Reason)));
        }

        private static TerrainMeshInstance[] VisibleModels(RuntimeTerrainStudy terrain, TerrainPoint point)
        {
            string key = terrain.workshop.map.Layer(TerrainLayerKind.Body).Id + "|cell:" + point;
            return TerrainMeshInstance.ActiveInstances.Where(instance => instance != null && instance.FixedBody &&
                instance.Key == key && instance.transform.IsChildOf(terrain.workshop.transform) &&
                instance.Renderers.Any(renderer => renderer != null && renderer.enabled && !renderer.forceRenderingOff)).ToArray();
        }

        private static int CollisionsAt(RuntimeTerrainStudy terrain, TerrainPoint point, float cell)
        {
            var workshop = terrain.workshop.transform;
            var position = workshop.TransformPoint((point.x + .5f) * cell, (point.y + .5f) * cell, 0);
            return Physics.OverlapSphere(position, .11f * cell, -1, QueryTriggerInteraction.Ignore).OfType<BoxCollider>()
                .Count(collider => collider.transform.IsChildOf(workshop));
        }

        private static Vector2Int Pixel(Camera camera, Vector3 world)
        {
            var view = camera.WorldToViewportPoint(world);
            Require(view.z > 0 && view.x is > .01f and < .99f && view.y is > .01f and < .99f,
                $"采样点 {world:F2} 未在固定机位内。");
            return new Vector2Int(Mathf.RoundToInt(view.x * (Width - 1)), Mathf.RoundToInt(view.y * (Height - 1)));
        }

        private static float PatchBrightness(Color32[] pixels, Vector2Int point) => PatchValue(point,
            index => pixels[index].r + pixels[index].g + pixels[index].b);

        private static float PatchDifference(Color32[] first, Color32[] second, Vector2Int point) => PatchValue(point,
            index => Math.Abs(first[index].r - second[index].r) + Math.Abs(first[index].g - second[index].g) +
                Math.Abs(first[index].b - second[index].b));

        private static float PatchValue(Vector2Int point, Func<int, int> value)
        {
            const int radius = 3;
            int total = 0;
            for (int y = point.y - radius; y <= point.y + radius; y++)
            for (int x = point.x - radius; x <= point.x + radius; x++)
                total += value(x + y * Width);
            return total / (3f * (2 * radius + 1) * (2 * radius + 1));
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
