// 地形蓝花保留原画明暗。避免彩窗的局部曝光把花瓣压成白色或让阴影侧消失。
Shader "Ossastra/SideView/SaveFlowerPetals"
{
    Properties
    {
        [PerRendererData] _MainTex ("花簇图集", 2D) = "white" {}
        _Color ("花色", Color) = (.83,.87,.96,1)
        _WindStrength ("风摆强度", Range(0,2)) = 1
        _WindSpeed ("风速", Range(0,2)) = 1
        [HideInInspector] _WindOffset ("风摆时间偏移（秒）", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "CanUseSpriteAtlas"="True" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _WindStrength, _WindSpeed, _WindOffset;
            CBUFFER_END
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            Varyings Vert(float3 pos:POSITION,float2 uv:TEXCOORD0,half4 tint:COLOR)
            {
                Varyings o;
                // 保留每簇的局部原点。只弯折地上顶点，图集坐标随网格一起移动。
                float3 world = TransformObjectToWorld(pos);
                float height = max(0,world.y-TransformObjectToWorld(float3(pos.x,0,pos.z)).y);
                float h = saturate(pos.y*.85);
                float x = world.x;
                float u = (_Time.y*_WindSpeed + _WindOffset) * (TWO_PI/16) - .09 - .10*h;
                float wind = .57*sin(4*u-.75*x+.2) + .30*sin(5*u-.46*x+.8) + .18*cos(7*u-.93*x+.28)
                    + .10*sin(9*u-1.03*x+.28) + .13*sin(u-.2);
                float leaf = sin(10*u-2.1*x);
                float lean = _WindStrength*((.078+.054*h)*wind + .018*leaf);
                world.x += height*lean;
                world.y += height*(.013*_WindStrength*h*sin(6*u-1.7*x) - .5*lean*lean);
                o.position=TransformWorldToHClip(world);
                o.uv=uv;
                o.color=tint*_Color;
                return o;
            }
            half4 Frag(Varyings i):SV_Target { return SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv)*i.color; }
            ENDHLSL
        }
    }
}
