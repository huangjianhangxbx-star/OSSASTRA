using UnityEngine;
using Ossastra.Characters.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    // 一个候选文件只拥有一个正式角色或共同成片设置。Play 内仅编辑临时副本。
    public sealed class SideViewOSLightSettings : ScriptableObject
    {
        [System.Serializable]
        public sealed class SourceLook
        {
            [Range(0f, 1f)] public float lightResponse = 1f;
            [Range(0f, 1f)] public float readabilityFloor = .06f;
            public bool protectDimColor;
            public bool trilinear;
            [Range(-1f, 0f)] public float lodBias = -.5f;
            public bool environmentEnabled = true, highlightEnabled = true;
            public float environmentTint = .25f, highlightProtection = .65f;
            public bool innerEnabled = true, outerEnabled = true;
            public float innerWidth = 2.5f, innerStrength = .65f, outerWidth = 3f, outerStrength = .28f;
            [Range(1f, SideViewCharacterRendering.DNewMaximumRimWidth)]
            public float backlightRimWidth = SideViewCharacterRendering.DNewDefaultBacklightWidth;
            [Range(0f, 2f)] public float backlightRimStrength = 1f;
            public bool exteriorContour;
            public bool softHighlight;
            [Range(0f, 1f)] public float softHighlightStrength = .75f;
            [Range(0f, 1f)] public float brightColorProtection = .35f;
        }

        // 兼容旧配置快照，正式 2D 配方固定使用 D-New。
        [HideInInspector] public SideViewActorLook actorLook = SideViewActorLook.DNew;
        public SourceLook newLook = new SourceLook();
        [System.NonSerialized] internal uint revision;
        public float midtone = 1, environmentTint = .32f, highlightProtection = .65f;
        public bool innerEnabled = true, outerEnabled = true;
        public float innerWidth = 2.5f, innerStrength = .8f, outerWidth = 3.8f, outerStrength = .48f;
        public bool hardRimEnabled;
        public float hardRimWidth = 2, hardRimStrength = .8f;
        public bool bloom = true, grade = true, heroLight;
    }
}
