/*
 * 功能：角色专属互动期间在正式横版相机的世界颜色上执行实时低分辨率模糊。
 * 边界：仅指定相机和 UI 持有者生效。Overlay Canvas 在本 Pass 之后仍以原分辨率绘制。
 */
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Ossastra.WorldRendering.SideView
{
    public static class SideViewPortraitBlur
    {
        private static Object owner;
        private static Camera camera;
        private static float radius, dim;
        private static int downsample = 2;
        private static BlurPass pass;
        public static int LastRenderedFrame { get; private set; } = -1;

        public static void SetVisible(Camera target, Object requester, float strength, float backgroundDim, int qualityDownsample = 2)
        {
            if (!requester || !target)
            {
                Release(requester);
                return;
            }

            if (camera != target) DisposePass();
            camera = target;
            owner = requester;
            radius = Mathf.Clamp(strength, 0, 12);
            dim = Mathf.Clamp01(backgroundDim);
            downsample = Mathf.Clamp(qualityDownsample, 1, 4);
            if (radius <= 0 && dim <= 0) DisposePass();
        }

        public static void Release(Object requester)
        {
            if (!ReferenceEquals(owner, requester)) return;
            Reset();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            camera = null;
            owner = null;
            radius = dim = 0;
            DisposePass();
        }

        private static void DisposePass()
        {
            pass?.Dispose();
            pass = null;
            LastRenderedFrame = -1;
        }

        internal static void Enqueue(ScriptableRenderer renderer, in RenderingData data)
        {
            if (!owner || !camera)
            {
                Reset();
                return;
            }

            if (camera != data.cameraData.camera || data.cameraData.renderType != CameraRenderType.Base ||
                radius <= 0 && dim <= 0) return;

            if (pass == null)
            {
                var shader = Resources.Load<Shader>("Commerce/PartnerPortraitBlur");
                if (shader == null || !shader.isSupported) return;
                pass = new BlurPass(shader);
            }
            renderer.EnqueuePass(pass);
        }

        internal static void SetTarget(ScriptableRenderer renderer, Camera target)
        {
            if (pass != null && owner && camera && target == camera)
                pass.SetTarget(renderer.cameraColorTargetHandle);
        }

        private sealed class BlurPass : ScriptableRenderPass, IDisposable
        {
            private static readonly int Settings = Shader.PropertyToID("_PartnerPortraitBlurSettings");
            private readonly Material material;
            private RTHandle color, low, scratch;

            public BlurPass(Shader shader)
            {
                material = CoreUtils.CreateEngineMaterial(shader);
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                ConfigureInput(ScriptableRenderPassInput.Color);
            }

            public void SetTarget(RTHandle target) => color = target;

            public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
            {
                var desc = data.cameraData.cameraTargetDescriptor;
                desc.depthBufferBits = 0;
                desc.depthStencilFormat = GraphicsFormat.None;
                desc.msaaSamples = 1;
                desc.bindMS = false;
                desc.useMipMap = false;
                desc.autoGenerateMips = false;
                desc.memoryless = RenderTextureMemoryless.None;
                if (radius > 0)
                {
                    desc.width = Mathf.Max(1, (desc.width + downsample - 1) / downsample);
                    desc.height = Mathf.Max(1, (desc.height + downsample - 1) / downsample);
                    RenderingUtils.ReAllocateIfNeeded(ref scratch, desc, FilterMode.Bilinear, TextureWrapMode.Clamp,
                        name: "Partner portrait blur scratch");
                }
                RenderingUtils.ReAllocateIfNeeded(ref low, desc, FilterMode.Bilinear, TextureWrapMode.Clamp,
                    name: "Partner portrait live scene");
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData data)
            {
                if (color == null || low == null || !owner || camera != data.cameraData.camera) return;
                var cmd = CommandBufferPool.Get("Partner portrait background");
                var size = data.cameraData.cameraTargetDescriptor;
                Blitter.BlitCameraTexture(cmd, color, low, 0, true);
                var input = low;
                if (radius > 0 && scratch != null)
                {
                    cmd.SetGlobalVector(Settings, new Vector4(radius / Mathf.Max(1, size.width), 0, 0, 0));
                    Blitter.BlitCameraTexture(cmd, low, scratch, material, 0);
                    input = scratch;
                }
                cmd.SetGlobalVector(Settings, new Vector4(0, radius / Mathf.Max(1, size.height), dim, 0));
                Blitter.BlitCameraTexture(cmd, input, color, material, 0);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
                LastRenderedFrame = Time.frameCount;
            }

            public void Dispose()
            {
                low?.Release();
                scratch?.Release();
                CoreUtils.Destroy(material);
                color = low = scratch = null;
            }
        }
    }
}
