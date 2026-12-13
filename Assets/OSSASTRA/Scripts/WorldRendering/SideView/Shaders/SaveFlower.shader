// 蓝花四个独立手绘姿势按根部对齐。局部坐标按每 500 像素一单位换算，光带按深度交替穿过花茎前后。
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
                float _Phase, _Resonance, _Light;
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
            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = (i.uv - float2(.5,.125))*1.52;
                float phase = _Phase, t = i.clock;
                float breathing = .68+.24*sin(2*t)+.08*sin(3.6*t);
                float gather = saturate(phase);
                float lifting = smoothstep(.13,.89,gather);
                float open = smoothstep(1.35,1.94,phase);
                float flash = smoothstep(1.17,1.77,phase)*(1-smoothstep(1.8,2.94,phase)) + _Resonance*.83;
                float idle = 1-smoothstep(.12,.9,gather);
                float2 foot = p-float2(0,.017);
                float rootLight = (.17+.41*breathing)*idle + .14 + .86*sin(gather*3.14159);
                rootLight += .21*_Glint*(1-open);
                float ground = rootLight * (1.55*glow(foot,float2(.047,.016))+.63*glow(foot,float2(.16,.046))
                    +.13*glow(foot,float2(.25,.11))+.28*glow(foot,float2(.22,.006)));
                float mist = .32*idle*breathing*glow(foot-float2(0,.052),float2(.068,.095));
                // 先对整株与附着的光效反解弯曲，再在原图格内采样。地表光与根部保持不动。
                float h = smoothstep(.01,.71,p.y);
                float bend = h*lerp(i.wind.x,i.wind.y,h);
                float crown = smoothstep(.40,.70,p.y);
                float tilt = crown*i.wind.z;
                p.x -= bend + tilt*(p.y-.68);
                float side = p.x-.032;
                p.y += .8*bend*bend + tilt*side + crown*i.wind.w*saturate(5*side*side);
                half4 plantColor = 0;
                if (phase >= 1.94) plantColor = plant(p,float2(932,1157));
                else if (phase>.05)
                {
                    // 花苞随茎秆出土；从幼芽交接给长茎，再按真实绘制的花瓣轮廓切换。
                    float sprout = smoothstep(.05,.29,phase);
                    float2 youngP = float2(p.x,p.y+.20*(1-sprout));
                    float2 highP = float2(p.x+.048*(1-lifting),p.y+.58*(1-lifting));
                    half4 bud = plant(highP,float2(933,525))*smoothstep(-.01,.028,p.y);
                    half4 shoot = plant(youngP,float2(314,522))*sprout*smoothstep(-.01,.03,p.y);
                    plantColor = lerp(shoot,bud,smoothstep(.21,.41,phase));
                    plantColor = lerp(plantColor,plant(p,float2(309,1157)),smoothstep(1,1.38,phase));
                    plantColor = lerp(plantColor,plant(p,float2(932,1157)),open);
                }
                float3 light = ground*float3(.14,.46,1.33)+mist*float3(.04,.46,1.55);
                // 一条带尾迹的窄螺旋。由近到远衰减，背侧被不透明花茎挡住。
                if (phase>0 && phase<1.65)
                {
                    float head = .01 + .78*smoothstep(0,1,gather);
                    float trail = head - p.y;
                    float radius = (.34-.19*saturate(p.y))*(1-.89*smoothstep(.62,.83,p.y));
                    float angle = 15*p.y - 3.5*gather;
                    float dx = p.x + .05*sin(5*p.y) - radius*sin(angle);
                    float envelope = smoothstep(-.026,.007,trail)*(1-smoothstep(.04,.56,trail))
                        *smoothstep(-.018,.035,p.y)*smoothstep(0,.14,gather)*(1-smoothstep(1,1.65,phase));
                    float width = .011+.027*abs(cos(angle));
                    float depth = smoothstep(-.4,.4,cos(angle));
                    float ray = exp2(-dx*dx/(width*width));
                    float veil = exp2(-dx*dx/(7*width*width));
                    light += (float3(.74,1.4,1.7)*ray+float3(.04,.47,1.1)*veil)*envelope
                        * lerp(.48*(1-plantColor.a),1.,depth);
                    float2 tip = float2(p.x+.05*sin(5*head)-(.34-.19*head)*(1-.89*smoothstep(.62,.83,head))*sin(15*head-3.5*gather),-trail);
                    light += float3(.4,1.1,1.75)*glow(tip,float2(.046,.045))*smoothstep(0,.13,gather)*(1-smoothstep(1,1.6,phase));
                }
                float2 center = p-float2(.032,.78);
                float heart = smoothstep(.62,1.12,phase)*(1-open)*.65 + flash + .18*open*_Glint;
                // 在局部光晕边缘收至零，深色底上不会显出卡片的四条边。
                float halo = 1 - smoothstep(.19,.50,length(center));
                light += heart*halo*(float3(.14,.46,1.02)*glow(center,float2(.22,.19)) + float3(.79,.95,1.09)*glow(center,float2(.079,.095)));
                float2 star = p-float2(.032,.835);
                light += open*float3(1,.72,.26)*(.24*breathing+flash+.55*_Glint)
                    *(glow(star,float2(.028,.036))+glow(star,float2(.009,.13))+glow(star,float2(.16,.007)));
                [unroll] for (int n=0;n<7;n++)
                {
                    float id = frac(.61803*(n+1));
                    float a = frac(t*(.24+.13*id)+id);
                    float2 q = p-float2((id-.5)*(.38+.47*gather) + .048*sin(6*a+21*id),
                        .022+(.27+id*.13+.72*gather)*a);
                    float f = sin(a*3.14159);
                    light += float3(.27,.78,1.35)*f*f*(.7+flash)*(.87*glow(q,float2(.007,.009))+.32*glow(q,float2(.025,.025)));
                }
                float2 fade = 1-smoothstep(.88,1,abs(i.uv*2-1));
                return half4(plantColor.rgb + light*_Light*fade.x*fade.y,plantColor.a);
            }
            ENDHLSL
        }
    }
}
