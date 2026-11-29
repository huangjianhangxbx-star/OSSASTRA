/*
 * 脚本：MenuCharacterPresentationProfile
 * 功能：保存双人总览、角色详情和共用舞台的图层、取景与色光。
 * 边界：仅保存美术表现，不读取或修改队伍、装备和菜单会话。
 */
using System;
using UnityEngine;

namespace Ossastra.UI.GameMenu
{
    [CreateAssetMenu(menuName = "OSSASTRA/UI/菜单角色舞台", fileName = "MenuCharacterPresentationProfile")]
    public sealed class MenuCharacterPresentationProfile : ScriptableObject
    {
        public static readonly Vector2 ProtagonistDetailAnchor = new(.17f, -.53f);
        public const float ProtagonistDetailHeight = 1.48f;

        [Serializable]
        public sealed class CharacterLook
        {
            public Texture2D overviewPortrait;
            public Texture2D detailPortrait;
            [Tooltip("已有完整构图时优先平铺此图，保留它的原色和取景。")]
            public Texture2D preferredDetail;
            [Tooltip("缺少完整独立图层时采用的整幅静态详情，若包含人物则不重复叠加肖像。")]
            public Texture2D staticDetail;
            public Texture2D rimMask;
            public Vector2 overviewAnchor;
            public Vector2 detailAnchor;
            [Tooltip("总览归一化坐标中的拉近焦点；拉近时保持该点原来的屏幕位置。")]
            public Vector2 zoomFocus;
            [Tooltip("总览肖像命中轮廓：相对肖像矩形归一化，左下为 (0,0)，按边界顺序填写至少三点；留空采用保守粗轮廓，不读取贴图像素。")]
            public Vector2[] overviewHitPolygon = Array.Empty<Vector2>();
            [Range(0.1f, 1.5f)] public float overviewHeight = .76f;
            [Range(0.1f, 1.5f)] public float detailHeight = .80f;
            public Color lightColor;
            public Color fogColor;
        }

        [Header("总览")]
        public Texture2D overviewWall;
        [Range(.05f, 1f)] public float overviewWallWidth = .36f;
        [Range(.001f, .45f)] public float overviewWallFeather = .095f;
        [Range(0f, 1f)] public float overviewWallBrightness = .36f;
        [Range(1f, 3f)] public float overviewZoom = 1.62f;

        [Header("共用详情图层")]
        public Texture2D wallFar;
        public Texture2D wallMidFar;
        public Texture2D wallMidNear;
        public Texture2D wallNear;
        public Texture2D flowersFar;
        public Texture2D flowersMid;
        public Texture2D fogFar;
        public Texture2D fogMid;
        public Texture2D fogNear;

        [Header("色光与气流")]
        public bool motionEnabled = true;
        public bool lightingEnabled = true;
        [Range(0f, 16f)] public float parallaxPixels = 4f;
        [Range(0f, 1f)] public float lightStrength = .68f;
        [Range(0f, 1f)] public float fogStrength = .46f;
        [Range(0f, 1f)] public float rimStrength = .42f;

        [Header("主角与芙蕾")]
        public string protagonistActorId = "temporary-a";
        public string partnerActorId = "temporary-b";
        public CharacterLook hero = new()
        {
            overviewAnchor = new Vector2(.415f, .05f),
            detailAnchor = ProtagonistDetailAnchor,
            zoomFocus = new Vector2(.416f, .56f),
            detailHeight = ProtagonistDetailHeight,
            lightColor = new Color(.18f, .42f, .91f, 1f),
            fogColor = new Color(.23f, .34f, .53f, 1f)
        };
        public CharacterLook partner = new()
        {
            overviewAnchor = new Vector2(.585f, .05f),
            detailAnchor = new Vector2(.49f, .005f),
            zoomFocus = new Vector2(.584f, .56f),
            lightColor = new Color(.82f, .16f, .22f, 1f),
            fogColor = new Color(.46f, .28f, .38f, 1f)
        };

        internal bool HasDetailWalls => wallFar != null || wallMidFar != null || wallMidNear != null || wallNear != null;
    }
}
