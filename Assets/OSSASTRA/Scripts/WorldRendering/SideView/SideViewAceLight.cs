/* 功能：登记横版二维投影光的形状、颜色、图层和世界锚点。
 * 边界：不拥有相机、角色、物理遮挡或可见叠层。工坊派生灯可以提供独立投影矩阵。 */
using System;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    [Flags]
    public enum SideViewAceLightGroups
    {
        World = 1,
        Character = 2,
        Both = World | Character
    }

    [DisallowMultipleComponent]
    public sealed class SideViewAceLight : MonoBehaviour
    {
        [SerializeField] private SideViewAceLightGroups groups = SideViewAceLightGroups.Both;
        [SerializeField] private Vector2 size = new Vector2(12f, 8f);
        [SerializeField, Range(0f, 4f)] private float intensity = 1f;
        [SerializeField, Range(.1f, 10f)] private float falloff = 2f;
        [SerializeField, Range(.1f, 10f)] private float innerScale = 1f;
        [SerializeField, Range(0f, 2f)] private float edgeOffset = 1f;
        [SerializeField, Range(0f, 1f)] private float emission = 0f;
        [SerializeField, ColorUsage(true, true)] private Color ambient = new Color(.7f, .8f, .9f, .75f);
        [SerializeField, ColorUsage(true, true)] private Color bright = new Color(.35f, .55f, .9f, .65f);
        [SerializeField, ColorUsage(true, true)] private Color highlight = new Color(.8f, .9f, 1f, .75f);
        [SerializeField] private Texture2D mask = null;
        [SerializeField, HideInInspector] private string atmosphereId, atmosphereSourceScene;
        private Matrix4x4? atmosphereTransform;

        public string AtmosphereId => atmosphereId;
        public string AtmosphereSourceScene => atmosphereSourceScene;

        // 工坊在作者明确绑定时写入稳定身份，播放和加载不生成新的引用键。
        public string EnsureAtmosphereId()
        {
            if (!string.IsNullOrEmpty(atmosphereId)) return atmosphereId;
            atmosphereId = Guid.NewGuid().ToString("N");
            atmosphereSourceScene = gameObject.scene.path;
            return atmosphereId;
        }

        public float Intensity
        {
            get => intensity;
            set => intensity = Mathf.Clamp(value, 0f, 4f);
        }

        // 单灯对照用较暖的局部光，使冷色背景前的受光侧容易辨认。
        internal void ConfigureComparisonLamp(SideViewAceLightGroups previewGroups = SideViewAceLightGroups.Both)
        {
            groups = previewGroups;
            ambient = new Color(1.08f, .81f, .52f, 1);
            highlight = new Color(.8f, .9f, 1f, 1f);
            intensity = 2;
        }

        internal void ConfigureWalkPreviewLamp()
        {
            ConfigureComparisonLamp(SideViewAceLightGroups.Character);
            ambient = new Color(.85f, .85f, .85f, 1f);
            highlight = new Color(.9f, .9f, .9f, 1f);
            intensity = 1f;
        }

        internal SideViewAceLightGroups Groups => groups;
        internal Vector2 Size => size;
        [SerializeField, InspectorName("局部曝光模式")] private bool localExposure;
        [SerializeField, Range(-4, 4), InspectorName("局部曝光（EV）")] private float exposureEV;
        internal bool LocalExposure => localExposure;
        internal float ExposureGain => Mathf.Pow(2f, exposureEV);
        internal Color Ambient => ambient;
        internal Color Bright => bright;
        internal Color Highlight => highlight;
        internal Texture2D AuthoredMask => mask;
        internal Texture2D Mask => mask != null ? mask : Texture2D.whiteTexture;
        internal Vector4 Shape => new Vector4(falloff, innerScale, edgeOffset, emission);
        internal Matrix4x4 Matrix => (atmosphereTransform ?? transform.localToWorldMatrix) *
            Matrix4x4.Scale(new Vector3(size.x, size.y, 1f));

        internal void ConfigureAtmosphere(TerrainAtmosphereLight effect, TerrainAtmosphereCompensation visible,
            SideViewAceLight source, Matrix4x4 world)
        {
            var lamp = effect.lamp;
            atmosphereTransform = world;
            localExposure = source && source.localExposure;
            exposureEV = source ? source.exposureEV : 0f;
            groups = lamp.groups;
            size = lamp.linkSize ? visible.size : source != null ? source.size : lamp.size;
            intensity = source != null ? source.intensity : lamp.intensity;
            if (lamp.linkOpacity) intensity *= Mathf.Clamp01(visible.opacity);

            falloff = source != null ? source.falloff : lamp.falloff;
            innerScale = source != null ? source.innerScale : lamp.innerScale;
            edgeOffset = source != null ? source.edgeOffset : lamp.edgeOffset;
            emission = source != null ? source.emission : lamp.emission;
            mask = source != null ? source.mask : lamp.mask;
            ambient = source != null ? source.ambient : lamp.ambient;
            bright = source != null ? source.bright : lamp.bright;
            highlight = source != null ? source.highlight : lamp.highlight;
            if (lamp.linkTint)
            {
                ambient = WithTint(ambient, visible.tint);
                bright = WithTint(bright, visible.tint);
                highlight = WithTint(highlight, visible.tint);
            }
        }

        private static Color WithTint(Color original, Color tint) => new Color(tint.r, tint.g, tint.b, original.a);

        internal bool HasValidSettings => groups != 0 && (groups & ~SideViewAceLightGroups.Both) == 0 &&
            Valid(size.x, .001f, 1000f) && Valid(size.y, .001f, 1000f) && Valid(intensity, 0f, 4f) &&
            Valid(falloff, .1f, 10f) && Valid(innerScale, .1f, 10f) && Valid(edgeOffset, 0f, 2f) &&
            Valid(emission, 0f, 1f) && ValidColor(ambient) && ValidColor(bright) && ValidColor(highlight);

        internal static bool Valid(float value, float minimum, float maximum) => value >= minimum && value <= maximum;
        internal static bool ValidColor(Color value) => Valid(value.r, 0f, 16f) && Valid(value.g, 0f, 16f) &&
            Valid(value.b, 0f, 16f) && Valid(value.a, 0f, 1f);
    }
}
