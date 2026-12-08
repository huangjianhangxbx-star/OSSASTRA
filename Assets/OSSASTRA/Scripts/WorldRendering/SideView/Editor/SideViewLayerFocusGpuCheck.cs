#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    public static class SideViewLayerFocusGpuCheck
    {
        // Render only a synthetic premultiplied red edge; no scene, game camera or persistent asset is edited.
        public static string Verify()
        {
            var shader = Shader.Find("Hidden/Ossastra/SideView/ComparisonSilksongLayers");
            var card = Shader.Find("Ossastra/SideView/ComparisonCard");
            if (!shader || !card || ShaderUtil.ShaderHasError(shader) || ShaderUtil.ShaderHasError(card))
                throw new InvalidOperationException("失焦着色器未就绪。");
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                int pass = material.FindPass("FocusComposite");
                if (pass < 0) throw new InvalidOperationException("缺失 FocusComposite Pass。");
                int first = ReadProfile(material, pass, 960, 540, true);
                int second = ReadProfile(material, pass, 1920, 1080, true);
                int transparent = ReadProfile(material, pass, 1920, 1080, false);
                if (first < 3 || Math.Abs(second - first * 2) > 2 || transparent != second)
                    throw new InvalidOperationException($"半径随分辨率变化不符预期，过渡宽度 {first}, {second}, {transparent}。");
                return $"分层失焦 GPU 检查通过。8px@1080，540p/1080p 半透明过渡宽度 {first}/{second}px；透明底和蓝色不透明底合成通过。";
            }
            finally { UnityEngine.Object.DestroyImmediate(material); }
        }

        private static int ReadProfile(Material material, int pass, int width, int height, bool blueBackground)
        {
            // A horizontal step is invariant under the graphics API's vertical UV convention.
            var pattern = new Texture2D(width, 1, TextureFormat.RGBA32, false, true)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var result = new Texture2D(width, 1, TextureFormat.RGBAFloat, false, true);
            var capture = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var cmd = CommandBufferPool.Get("Verify independent focus alpha and radius");
            try
            {
                var pixels = new Color32[width];
                for (int x = 0; x < width / 2; x++) pixels[x] = new Color32(255, 0, 0, 255);
                pattern.SetPixels32(pixels);
                pattern.Apply(false, false);
                var properties = new MaterialPropertyBlock();
                properties.SetTexture("_BlitTexture", pattern);
                properties.SetVector("_BlitScaleBias", new Vector4(1, 1, 0, 0));
                Vector2 uv = SideViewLayerFocus.RadiusUV(8, width, height);
                properties.SetVector("_SvFocusRadiusUV", new Vector4(uv.x, uv.y, 0, 0));
                cmd.SetRenderTarget(capture);
                cmd.ClearRenderTarget(false, true, blueBackground ? Color.blue : Color.clear);
                cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3, 1, properties);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = capture;
                result.ReadPixels(new Rect(0, height / 2, width, 1), 0, 0, false);
                Color[] row = result.GetPixels();
                if (row[width / 4].r < .99f || row[3 * width / 4].r > .01f)
                    throw new InvalidOperationException("GPU 源边未按原坐标绘出。");
                int transition = 0;
                foreach (var pixel in row)
                {
                    float expectedAlpha = blueBackground ? 1 : pixel.r;
                    float expectedBlue = blueBackground ? 1 - pixel.r : 0;
                    if (Math.Abs(pixel.a - expectedAlpha) > .004 || Math.Abs(pixel.b - expectedBlue) > .004 || pixel.g > .004)
                        throw new InvalidOperationException("检测到透明边黑边或颜色泄漏。");
                    if (pixel.r > .01 && pixel.r < .99) transition++;
                }
                return transition;
            }
            finally
            {
                CommandBufferPool.Release(cmd);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(capture);
                UnityEngine.Object.DestroyImmediate(result);
                UnityEngine.Object.DestroyImmediate(pattern);
            }
        }
    }
}
#endif
