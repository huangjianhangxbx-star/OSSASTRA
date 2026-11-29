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

            float CloudHash(float2 cell)
            {
                float2 value = frac(cell * float2(0.1031, 0.0973));
                value += dot(value, value.yx + 33.33);
                return frac((value.x + value.y) * value.x);
            }

            float CloudNoise(float2 coordinate)
            {
                float2 cell = floor(coordinate);
                float2 blend = frac(coordinate);
                blend = blend * blend * (3.0 - 2.0 * blend);
                float bottom = lerp(CloudHash(cell), CloudHash(cell + float2(1.0, 0.0)), blend.x);
                float top = lerp(CloudHash(cell + float2(0.0, 1.0)),
                    CloudHash(cell + float2(1.0, 1.0)), blend.x);
                return lerp(bottom, top, blend.y);
            }

            float CurtainDensity(float2 uv)
            {
                float density = saturate(_StageShape.x);
                // 遮挡及散尽的端点由时间轴明确给出，不依赖噪声有没有碰到阈值。
                if (density <= 0.0) return 0.0;
                if (density >= 1.0) return 1.0;

                float time = _StageShape.y;
                float softness = clamp(_StageShape.z, 0.025, 0.2);
                float2 coordinate = uv * float2(8.0, 4.5);
                float coarse = CloudNoise(coordinate + float2(time * 0.21, -time * 0.14));
                float fine = CloudNoise(coordinate * 2.3 + float2(-time * 0.29, time * 0.20) + 13.0);
                float sides = smoothstep(0.02, 0.92, abs(uv.x - 0.5) * 2.0);
                float field = 0.19 + (1.0 - sides) * 0.56 + (coarse * 0.8 + fine * 0.2 - 0.5) * 0.31;
                float threshold = lerp(-softness, 1.0 + softness, density);
                return smoothstep(field - softness, field + softness, threshold);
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
                else if (_StageMode < 3.5)
                {
                    // 静态半身稿已裁到画布底部，轻微收掉硬边。
                    color.a *= smoothstep(0.0, 0.045, input.uv.y);
                }
                else
                {
                    color.a *= CurtainDensity(input.uv);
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
