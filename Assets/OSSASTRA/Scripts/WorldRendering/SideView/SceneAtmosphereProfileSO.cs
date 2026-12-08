/* 脚本：SceneAtmosphereProfileSO
 * 功能：保存可被场景相机引用的颜色、薄雾、柔化和颗粒参数。
 * 边界：资产仅保存作者值，材质及过渡状态归相机实例。
 */
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    [CreateAssetMenu(menuName = "OSSASTRA/横版渲染/场景氛围预设", fileName = "SceneAtmosphereProfile")]
    public sealed class SceneAtmosphereProfileSO : ScriptableObject
    {
        [Range(0f, 1f), Tooltip("相对于基础画面的色彩保留比例。")]
        public float colorRetention = .7f;

        [Range(0f, 1f), Tooltip("指定 UI 装饰的饱和度，1 保留原色。")]
        public float uiSaturation = .9f;
        [Range(.5f, 1.5f), Tooltip("指定 UI 装饰的对比度，1 保留原对比度。")]
        public float uiContrast = 1f;

        [Tooltip("用颜色选择器设置雾色。透明度由下方雾量决定。")]
        public Color fogColor = new Color(.47f, .52f, .50f);
        [Range(0f, 1f)] public float fogDensity = .06f;
        [Range(0f, 1f), Tooltip("近黑色像素获分配的全景雾比例，包含描边与剪影。")]
        public float shadowFogResponse = .25f;
        [Range(0f, 1f)] public float farFogDensity = .035f;
        [Range(0f, 1f)] public float softAmount = .075f;
        [Range(0f, 12f), Tooltip("以最终画面像素为单位。")]
        public float softRadius = 2f;

        [Range(0f, 2f)] public float bloomIntensityMultiplier = 1f;
        [Range(0f, 2f)] public float bloomRadiusMultiplier = 1f;
        public bool overrideGrain = true;
        [Range(0f, 1f)] public float grainStrength = .09f;
        [Range(0f, 1f), Tooltip("0 保留基础颗粒的通道权重，1 使用单色颗粒。")]
        public float grainMonochrome = 1f;
        [Tooltip("基础材质未绑定颗粒纹理时使用。预设保存的纹理不替换基础材质资产。")]
        public Texture2D fallbackGrainTexture;
    }
}
