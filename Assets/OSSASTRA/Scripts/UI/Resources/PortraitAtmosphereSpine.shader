Shader "Hidden/Ossastra/UI/PortraitAtmosphereSpine"
{
    Properties
    {
        [PerRendererData] _MainTex ("图集", 2D) = "white" {}
        _Color ("颜色", Color) = (1,1,1,1)
        _Black ("暗部颜色", Color) = (0,0,0,0)
        [Toggle(_STRAIGHT_ALPHA_INPUT)] _StraightAlphaInput ("直通透明度图集", Float) = 1
        [Toggle(_CANVAS_GROUP_COMPATIBLE)] _CanvasGroupCompatible ("支持 CanvasGroup", Float) = 1
        [Toggle(_DARK_COLOR_ALPHA_ADDITIVE)] _DarkColorAlphaAdditive ("暗部加色", Float) = 0
        [HideInInspector] _SvPortraitResponse ("立绘响应", Vector) = (0,0,0,0)
        [HideInInspector] _SrcBlend ("源混合", Float) = 1
        [HideInInspector] _DstBlend ("目标混合", Float) = 10
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Fog { Mode Off }
        Blend [_SrcBlend] [_DstBlend]
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment PortraitFragment
            #pragma multi_compile_local _ _STRAIGHT_ALPHA_INPUT
            #pragma multi_compile_local _ _CANVAS_GROUP_COMPATIBLE
            #pragma multi_compile_local _ _DARK_COLOR_ALPHA_ADDITIVE
            #pragma multi_compile_local _ _SV_PORTRAIT_TINT_BLACK

            #ifdef _SV_PORTRAIT_TINT_BLACK
            #include "Assets/Spine/Runtime/spine-unity/Shaders/SkeletonGraphic/CGIncludes/Spine-SkeletonGraphic-TintBlack-NormalPass.cginc"
            #else
            #include "Assets/Spine/Runtime/spine-unity/Shaders/SkeletonGraphic/CGIncludes/Spine-SkeletonGraphic-NormalPass.cginc"
            #endif
            #include "PortraitAtmosphereGrade.cginc"

            half4 PortraitFragment(VertexOutput input) : SV_Target
            {
                half4 color = frag(input);
                // Zero-alpha RGB is also how Spine encodes an additive slot. Keep that emission intact.
                if (color.a > 0 && _SvPortraitGrade.x > 0.5 && any(_SvPortraitResponse.xyz > 0))
                    color.rgb = SvPortraitColor((float3)color.rgb / color.a) * color.a;
                return color;
            }
            ENDCG
        }
    }
}
