Shader "Hidden/Ossastra/UI/PortraitAtmosphereImage"
{
    Properties
    {
        [PerRendererData] _MainTex ("立绘贴图", 2D) = "white" {}
        _Color ("颜色", Color) = (1,1,1,1)
        [HideInInspector] _SvPortraitResponse ("立绘响应", Vector) = (0,0,0,0)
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
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex PortraitVertex
            #pragma fragment PortraitFragment
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "PortraitAtmosphereGrade.cginc"

            struct Attributes
            {
                float4 position : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 mask : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            half4 _Color, _TextureSampleAdd;
            float4 _MainTex_ST, _ClipRect;
            float _UIMaskSoftnessX, _UIMaskSoftnessY;
            int _UIVertexColorAlwaysGammaSpace, _UIAlwaysInGammaSpace, _UITexSRGBSkipDecode;

            Varyings PortraitVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.position);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                float4 rect = clamp(_ClipRect, -2e10, 2e10);
                float2 pixelSize = output.position.w / abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                output.mask = float4(input.position.xy * 2 - rect.xy - rect.zw,
                    0.25 / (0.25 * half2(_UIMaskSoftnessX, _UIMaskSoftnessY) + abs(pixelSize)));

                if (_UIVertexColorAlwaysGammaSpace && !_UIAlwaysInGammaSpace && !IsGammaSpace())
                    input.color.rgb = UIGammaToLinear(input.color.rgb);
                output.color = input.color * (_UIAlwaysInGammaSpace && !IsGammaSpace()
                    ? half4(LinearToGammaSpace(_Color.rgb), _Color.a) : _Color);
                return output;
            }

            half4 PortraitFragment(Varyings input) : SV_Target
            {
                half4 texel = tex2D(_MainTex, input.uv) + _TextureSampleAdd;
                if (_UIAlwaysInGammaSpace && !_UITexSRGBSkipDecode && !IsGammaSpace())
                    texel.rgb = LinearToGammaSpace(texel.rgb);
                input.color.a = round(input.color.a * 255.0h) * (1.0h / 255.0h);
                half4 color = input.color * texel;
                #ifdef UNITY_UI_CLIP_RECT
                    half2 mask = saturate((_ClipRect.zw - _ClipRect.xy - abs(input.mask.xy)) * input.mask.zw);
                    color.a *= mask.x * mask.y;
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                    clip(color.a - 0.001);
                #endif
                if (_UIAlwaysInGammaSpace && !IsGammaSpace())
                    color.rgb = GammaToLinearSpace(color.rgb);
                color.rgb = SvPortraitColor(color.rgb) * color.a;
                return color;
            }
            ENDCG
        }
    }
}
