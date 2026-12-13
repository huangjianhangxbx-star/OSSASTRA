// 主花原画与首次激活的双藤、星露和花潮，共用一张透明卡片。
Shader "Ossastra/SideView/SaveFlower"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("主花四格原画", 2D) = "black" {}
        _Phase ("演出阶段", Range(0,3)) = 0
        _Resonance ("回光", Range(0,1)) = 0
        _Light ("光效强度", Range(0,2)) = 1
        _WindStrength ("风摆强度", Range(0,2)) = 1
        _WindSpeed ("风速", Range(0,2)) = 1
        [HideInInspector] _WindOffset ("风摆时间偏移（秒）", Float) = 0
        [HideInInspector] _Tide ("时间、光环、金色、光尘", Vector) = (0,1,.72,1)
        [HideInInspector] _RingSpan ("扩散距离", Float) = 3.58
        _Glint ("花蕊闪光", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Phase, _Resonance, _Light, _RingSpan;
                float4 _Tide;
                float _WindStrength, _WindSpeed, _WindOffset, _Glint;
            CBUFFER_END
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float clock : TEXCOORD1; float4 wind : TEXCOORD2; };
            // 16 秒循环，四秒一阵。以根部世界坐标错开风相，茎、花托、花瓣依次跟随。
            float breeze(float u, float x)
            {
                return .57*sin(4*u-.75*x+.2) + .30*sin(5*u-.46*x+.8) + .18*cos(7*u-.93*x+.28)
                    + .10*sin(9*u-1.03*x+.28) + .13*sin(u-.2);
            }
            Varyings Vert(float3 pos : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                if (_Tide.x > 3.85 && _Tide.x < 6.85)
                {
                    float width = max(1.,_RingSpan*1.46);
                    pos.x *= width;
                    uv.x = .5+(uv.x-.5)*width;
                }
                o.position = TransformObjectToHClip(pos);
                o.uv = uv;
                float x = TransformObjectToWorld(float3(0,0,0)).x;
                o.clock = _Time.y + x * .77;
                float u = (_Time.y*_WindSpeed + _WindOffset) * (TWO_PI/16);
                float stem = breeze(u-.10,x);
                float head = breeze(u-.19,x);
                float nod = .046*breeze(u-.31,x) + .021*sin(5*u-.46*x-1);
                float edge = .012*sin(6*u-.4*x-1.2) + .004*sin(15*u-.24*x);
                o.wind = float4(.081*stem,.081*head,nod,edge)*(_WindStrength*smoothstep(.1,.92,_Phase));
                return o;
            }
            float glow(float2 p, float2 size)
            {
                p /= size;
                return exp2(-dot(p,p));
            }
            half4 plant(float2 p, float2 root)
            {
                // 根部下沉约 6 像素。整株从土中露出，底部渐隐，采样不会串入相邻帧。
                float2 px = root + float2(p.x,-p.y)*500;
                float2 cell = floor(root/627)*627;
                float2 pick = clamp(px,cell+2,cell+625);
                half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,float2(pick.x,1254-pick.y)/1254,0);
                c.a *= smoothstep(-.014,.01,p.y) * (abs(p.x)<.552);
                c.rgb *= c.a;
                return c;
            }
            #include "SaveFlowerGrowth.hlsl"
            #include "SaveFlowerTide.hlsl"
            half4 Frag(Varyings i) : SV_Target
            {
                float2 local = (i.uv - float2(.5,.125))*1.52;
                float phase = _Phase, t = i.clock, seconds = _Tide.x;
                float aa = max(fwidth(local.x),fwidth(local.y));
                float breathing = .68+.24*sin(2*t)+.08*sin(3.6*t);
                float open = smoothstep(3.27,3.92,seconds);
                float release = seconds - 3.85;
                float flash = sfBell((release+.09)/.198)+_Resonance*.83;
                float2 p = local;
                float h = smoothstep(.01,.71,p.y);
                float bend = h*lerp(i.wind.x,i.wind.y,h);
                float crown = smoothstep(.40,.70,p.y);
                float tilt = crown*i.wind.z;
                p.x -= bend + tilt*(p.y-.68);
                float side = p.x-.032;
                p.y += .8*bend*bend + tilt*side + crown*i.wind.w*saturate(5*side*side);
                // 演出时临时横向扩展绘制范围。主花纹理和呼吸光仍限制在原卡片内。
                half4 plantColor = 0;
                float3 light = 0;
                if (abs(local.x)<.76)
                {
                    float idle = 1-smoothstep(.32,2.21,seconds);
                    float2 foot = local-float2(0,.017);
                    float rootLight = (.17+.41*breathing)*idle + .14 + .75*sfBell((seconds-1.09)/.34);
                    rootLight += .21*_Glint*(1-open);
                    float ground = rootLight * (1.55*glow(foot,float2(.047,.016))+.63*glow(foot,float2(.16,.046))
                        +.13*glow(foot,float2(.25,.11))+.28*glow(foot,float2(.22,.006)));
                    float mist = .32*idle*breathing*glow(foot-float2(0,.052),float2(.068,.095));
                    float3 growth;
                    plantColor = GrowFlower(p,seconds,growth);
                    light = growth + ground*float3(.14,.46,1.33)+mist*float3(.04,.46,1.55);
                    light += _Tide.w*flowerBurst(p,seconds-2.8,aa);
                    float2 center = p-float2(.032,.78);
                    float heart = smoothstep(2.83,3.21,seconds)*(1-open)*.55 + flash + .18*open*_Glint;
                    float halo = 1 - smoothstep(.19,.50,length(center));
                    light += heart*halo*(float3(.14,.46,1.02)*glow(center,float2(.22,.19)) + float3(.79,.95,1.09)*glow(center,float2(.079,.095)));
                    float2 star = p-float2(.032,.835);
                    light += open*float3(1,.72,.26)*(.24*breathing+flash+.55*_Glint)
                        *(glow(star,float2(.028,.036))+glow(star,float2(.009,.13))+glow(star,float2(.16,.007)));
                    [unroll] for (int n=0;n<7;n++)
                    {
                        float id = frac(.61803*(n+1));
                        float a = frac(t*(.24+.13*id)+id);
                        float2 q = p-float2((id-.5)*(.38+.47*saturate(phase)) + .048*sin(6*a+21*id),
                            .022+(.27+id*.13+.72*saturate(phase))*a);
                        float f = sin(a*3.14159);
                        light += float3(.27,.78,1.35)*f*f*(.7+flash)*(.87*glow(q,float2(.007,.009))+.32*glow(q,float2(.025,.025)));
                    }
                    light *= 1-smoothstep(.66,.76,abs(local.x));
                }
                if (release>0 && release<3)
                {
                    float2 center = float2(.026+lerp(i.wind.x,i.wind.y,.96),.628);
                    light += flowerHalo(local-center,release,plantColor.a,aa);
                    float wings = 1-smoothstep(.85,1.08,abs(local.x)/_RingSpan);
                    light += wings*_Tide.w*(flowerDust(local,release,aa,1,5.55)
                        + .74*flowerDust(local,release,aa,2,4.86));
                }
                float fade = 1-smoothstep(.88,1,abs(i.uv.y*2-1));
                return half4(plantColor.rgb + light*_Light*fade,plantColor.a);
            }
            ENDHLSL
        }
    }
}
