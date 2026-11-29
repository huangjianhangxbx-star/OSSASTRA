Shader "Hidden/Ossastra/UI/Menu Character Stage Art"
{
    Properties
    {
        [PerRendererData] _MainTex ("Art", 2D) = "white" {}
        _StageMode ("Effect", Float) = 0
        _StageShape ("Shape", Vector) = (0.36, 0.095, 0, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="False" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Pixel
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct Attributes
            {
                float4 position : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 panelPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float _StageMode;
            float4 _StageShape, _ClipRect, _TextureSampleAdd;

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.position);
                output.color = input.color;
                output.uv = input.uv;
                output.panelPosition = input.position.xy;
                return output;
            }

            half4 Pixel(Varyings input) : SV_Target
            {
                half4 color = (tex2D(_MainTex, input.uv) + _TextureSampleAdd) * input.color;
                if (_StageMode < 0.5)
                {
                    // 完整总览墙仅在中心开窗，装饰本身没有透光孔。
                    float edge = _StageShape.x * 0.5;
                    float inner = max(edge - _StageShape.y, 0.0);
                    color.a *= 1.0 - smoothstep(inner, edge, abs(input.uv.x - 0.5));
                }
                else if (_StageMode < 2.5)
                {
                    // 场景遮挡由上面的墙、花和肖像图层提供，色光与雾留在其各自深度。
                    float2 p = (input.uv - _StageShape.xy) / max(_StageShape.zw, 0.001);
                    float coverage = saturate(1.0 - dot(p, p));
                    color.a *= coverage * coverage;
                }
                else
                {
                    // 静态半身稿已裁到画布底部，轻微收掉硬边。
                    color.a *= smoothstep(0.0, 0.045, input.uv.y);
                }
                #ifdef UNITY_UI_CLIP_RECT
                    color.a *= UnityGet2DClipping(input.panelPosition, _ClipRect);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
