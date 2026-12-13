// 地形蓝花保留原画明暗。避免彩窗的局部曝光把花瓣压成白色或让阴影侧消失。
Shader "Ossastra/SideView/SaveFlowerPetals"
{
    Properties
    {
        [PerRendererData] _MainTex ("花簇图集", 2D) = "white" {}
        _Color ("花色", Color) = (.83,.87,.96,1)
        _WindStrength ("风摆强度", Range(0,2)) = 1
        _WindSpeed ("风速", Range(0,2)) = 1
        [HideInInspector][PerRendererData] _FlowerWave ("主花位置、时间、距离倒数、是否联动", Vector) = (0,0,0,0)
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
            // SpriteRenderer 按实例接收波形，避免批处理沿用共享材质的默认值。
            float4 _FlowerWave;
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; float dx : TEXCOORD1; };
            Varyings Vert(float3 pos:POSITION,float2 uv:TEXCOORD0,half4 tint:COLOR)
            {
                Varyings o;
                // 保留每簇的局部原点。只弯折地上顶点，图集坐标随网格一起移动。
                float3 world = TransformObjectToWorld(pos);
                float height = max(0,world.y-TransformObjectToWorld(float3(pos.x,0,pos.z)).y);
                float h = saturate(pos.y*.85);
                float x = world.x;
                float offset = x - _FlowerWave.x;
                float dist = saturate(abs(offset)*_FlowerWave.z);
                // 与光环共用速度曲线。每株受风后略向外倾，随后回摆。
                float lag = _FlowerWave.y-3.85 - dist*1248/(471+sqrt(221841-104832*dist));
                float push = smoothstep(-.04,.135,lag) * exp2(-4.8*max(lag-.14,0))
                    * cos(9.6*(lag-.14)) * step(lag,1.34) * _FlowerWave.w;
                float u = (_Time.y*_WindSpeed + _WindOffset) * (TWO_PI/16) - .09 - .10*h;
                float wind = .57*sin(4*u-.75*x+.2) + .30*sin(5*u-.46*x+.8) + .18*cos(7*u-.93*x+.28)
                    + .10*sin(9*u-1.03*x+.28) + .13*sin(u-.2);
                float leaf = sin(10*u-2.1*x);
                float lean = _WindStrength*((.078+.054*h)*wind + .018*leaf);
                lean += .164*sign(offset)*push;
                world.x += height*lean;
                world.y += height*(.013*_WindStrength*h*sin(6*u-1.7*x) - .5*lean*lean);
                o.position=TransformWorldToHClip(world);
                o.uv=uv;
                o.dx = offset;
                o.color=tint*_Color;
                return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv)*i.color;
                if (_FlowerWave.w == 0 || _FlowerWave.y >= 6.1) return c;
                float dist = saturate(abs(i.dx)*_FlowerWave.z);
                float age = _FlowerWave.y-3.85 - dist*1248/(471+sqrt(221841-104832*dist));
                half3 sleeping = dot(c.rgb,half3(.23,.41,.36))*half3(.070,.120,.219);
                float crest = exp2(-86*(age-.103)*(age-.103))+.29*exp2(-14*(age-.22)*(age-.22));
                half3 lit = half3(.40,.99,1.24)*c.b*crest;
                c.rgb = lerp(sleeping,c.rgb,smoothstep(-.046,.115,age))+lit;
                return c;
            }
            ENDHLSL
        }
    }
}
