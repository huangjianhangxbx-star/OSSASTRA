using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    // 与交互背景相同，Overlay 的颜色来源是输出到屏幕的主游戏相机。
    // 这些全局参数只由立绘变体读取。世界的成片材质和普通 UI 没有反向依赖。
    public static class SideViewPortraitGrade
    {
        private static readonly int GradeId = Shader.PropertyToID("_SvPortraitGrade");
        private static readonly int ContrastId = Shader.PropertyToID("_SvPortraitContrast");
        private static readonly int LutId = Shader.PropertyToID("_SvPortraitLut");
        private static readonly int AmbientId = Shader.PropertyToID("_SvPortraitAmbient");

        public readonly struct FrameState
        {
            public readonly Camera Camera;
            public readonly int Frame;
            public readonly bool Valid, Curves;
            public readonly SideViewRenderComparison.Recipe? Recipe;
            public readonly Texture Lut;
            public readonly float Saturation, Brightness, Contrast, Progress;
            public readonly Color Ambient;
            public readonly SceneAtmosphereProfileSO TargetProfile;
            public readonly string Status;

            internal FrameState(Camera camera, SideViewRenderComparison comparison, string reason,
                Material material = null, Texture lut = null, bool curves = false)
            {
                Camera = camera;
                Frame = Time.frameCount;
                Recipe = comparison != null ? comparison.Active : null;
                var atmosphere = comparison != null ? comparison.SceneAtmosphere : null;
                TargetProfile = atmosphere != null && !atmosphere.IsPreviewingBase ? atmosphere.TargetProfile : null;
                Progress = atmosphere != null ? atmosphere.TransitionProgress : 1f;
                Valid = material != null;
                Curves = curves;
                Lut = lut;
                Saturation = Valid ? material.GetFloat("_SvWorldSaturation") : 1f;
                Brightness = Valid ? material.GetFloat("_SvBrightness") : 1f;
                Contrast = Valid ? material.GetFloat("_SvContrast") : 1f;
                Ambient = Valid && atmosphere != null ? atmosphere.PortraitAmbient : Color.clear;
                Status = reason;
            }
        }

        public static FrameState Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            RenderPipelineManager.beginContextRendering -= BeginContext;
            RenderPipelineManager.beginContextRendering += BeginContext;
            SideViewRenderComparison.Released -= ReleaseCamera;
            SideViewRenderComparison.Released += ReleaseCamera;
            Current = default;
            Shader.SetGlobalVector(GradeId, Vector4.zero);
            Shader.SetGlobalTexture(LutId, null);
        }

        private static void ReleaseCamera(int id)
        {
            if (Current.Camera == null || Current.Camera.GetInstanceID() != id) return;
            Current = new FrameState(null, null, "来源相机已停用");
            Shader.SetGlobalVector(GradeId, Vector4.zero);
            Shader.SetGlobalTexture(LutId, null);
        }

        private static void BeginContext(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (!Application.isPlaying) return;
            var main = Camera.main;
            // 编辑器、试衣预览等独立相机上下文不会抹掉当帧已经提交的游戏画面。
            if (!cameras.Contains(main) && Current.Frame == Time.frameCount && main == Current.Camera) return;
            Current = new FrameState(main, null, main != null ? "当前相机未执行共享成片" : "没有主游戏相机");
            var cmd = CommandBufferPool.Get("Reset portrait grade");
            cmd.SetGlobalVector(GradeId, Vector4.zero);
            cmd.SetGlobalTexture(LutId, Texture2D.whiteTexture);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }

        private static bool IsSource(Camera camera) => Application.isPlaying && camera != null &&
            camera.cameraType == CameraType.Game && camera.targetTexture == null && camera == Camera.main;

        internal static void Skip(Camera camera, SideViewRenderComparison comparison, string reason)
        {
            if (IsSource(camera)) Current = new FrameState(camera, comparison, reason);
        }

        internal static void Publish(CommandBuffer cmd, Camera camera, SideViewRenderComparison comparison,
            Material material, bool skipCurves)
        {
            if (!IsSource(camera)) return;
            if (material == null || material.shader.name != "Hidden/Ossastra/SideView/ComparisonSilksongGrade")
            {
                Skip(camera, comparison, "当前成片材质未提供可共享的颜色运算");
                return;
            }

            bool curves = !skipCurves && material.GetFloat("_SvGradeEnabled") > .5f;
            Texture lut = curves ? material.GetTexture("_SvRgbLut") : null;
            if (lut != null && !(lut is Texture2D))
            {
                Skip(camera, comparison, "当前曲线使用临时或非二维纹理");
                return;
            }
            // 未绑定的纹理沿用世界 Shader 属性声明的 white 默认值。
            if (curves && lut == null) lut = Texture2D.whiteTexture;
            var atmosphere = comparison.SceneAtmosphere;
            var frame = new FrameState(camera, comparison, atmosphere != null ? atmosphere.Status : "基础成片",
                material, lut, curves);
            cmd.SetGlobalVector(GradeId, new Vector4(1f, curves ? 1f : 0f, frame.Saturation, frame.Brightness));
            cmd.SetGlobalFloat(ContrastId, frame.Contrast);
            cmd.SetGlobalTexture(LutId, curves ? lut : Texture2D.whiteTexture);
            cmd.SetGlobalVector(AmbientId, frame.Ambient);
            Current = frame;
        }
    }
}
