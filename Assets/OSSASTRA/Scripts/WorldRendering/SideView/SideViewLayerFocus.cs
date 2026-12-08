using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    /// <summary>横版 B/D 镜头的独立景片失焦。半径单位为输出高度 1080 时的像素。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class SideViewLayerFocus : MonoBehaviour
    {
        internal static readonly int RoutingId = Shader.PropertyToID("_SvLayerFocusRouting");
        internal static readonly int CaptureGroupId = Shader.PropertyToID("_SvFocusCaptureGroup");
        internal static readonly int RadiusId = Shader.PropertyToID("_SvFocusRadiusUV");

        internal static void ClearRouting(CommandBuffer cmd)
        {
            cmd.SetGlobalVector(RoutingId, Vector4.zero);
            cmd.SetGlobalFloat(CaptureGroupId, 0);
            cmd.SetGlobalVector(RadiusId, Vector4.zero);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ClearRouting()
        {
            Shader.SetGlobalVector(RoutingId, Vector4.zero);
            Shader.SetGlobalFloat(CaptureGroupId, 0);
            Shader.SetGlobalVector(RadiusId, Vector4.zero);
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void InitializeEditorCleanup()
        {
            ClearRouting();
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ClearRouting;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ClearRouting;
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode || state == UnityEditor.PlayModeStateChange.EnteredEditMode)
                ClearRouting();
        }
#endif
        [SerializeField, Range(0, 12)] private float farRadius1080;
        [SerializeField, Range(0, 12)] private float nearRadius1080;

        public float FarRadius1080 => farRadius1080;
        public float NearRadius1080 => nearRadius1080;
        public int CaptureCount { get; internal set; }
        public int CaptureTextureBytes { get; internal set; }
        public bool PreviewSuppressed { get; private set; }

        public void SetPreviewSuppressed(bool value) => PreviewSuppressed = value;

        public void Configure(float far, float near)
        {
            farRadius1080 = Mathf.Clamp(far, 0, 12);
            nearRadius1080 = Mathf.Clamp(near, 0, 12);
        }

        public static Vector2 RadiusUV(float pixelsAt1080, int width, int height)
        {
            float vertical = pixelsAt1080 / 1080f;
            return new Vector2(vertical * height / width, vertical);
        }

        internal void ResetCounters()
        {
            CaptureCount = 0;
            CaptureTextureBytes = 0;
        }

        private void OnDisable()
        {
            ResetCounters();
            ClearRouting();
        }
    }
}
