/*
 * 横版场景接收材质候选。保留已移植画片的纹理、顶点色、混合和 UV。
 * 元数据 Pass 为同相机旧 WorldLook 提供真实透明顺序中的表面类型与设备深度。
 * D 启用世界光域时按表面身份在背景和玩法图件之间插入光域。
 * 本文件在 Unity 工程外，交接后由正式场 GPU 对照确定导入版本。
 */
Shader "Ossastra/SideView/ComparisonCard"
{
    Properties
    {
        [PerRendererData] _MainTex ("Source texture", 2D) = "white" {}
        _Color ("Source tint", Color) = (1,1,1,1)
        [HideInInspector] _SrcBlend ("Source blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination blend", Float) = 10
        [HideInInspector] _Premultiply ("Multiply RGB by alpha", Float) = 1
        [HideInInspector] _WorkshopWorldAmbientResponse ("World ambient response", Range(0,1)) = 1
        [HideInInspector] _WorkshopBlur1080 ("Workshop layer blur", Float) = -1
        [HideInInspector] _BlurPixels ("Original per-card blur radius", Float) = 0
        [HideInInspector] _SideViewEnvironmentRole ("Ground / decoration / optical", Float) = 1
        [HideInInspector] _SideViewMetadataRole ("Ignore / protected / eligible", Float) = 1
        [HideInInspector] _SideViewOriginalAmbient ("B source ambient participation", Float) = 0
        [HideInInspector] _SideViewOriginalColorScale ("B original vertex tint", Vector) = (1,1,1,1)
        [HideInInspector] _SideViewFarBackground ("B far background", Float) = 0
        [HideInInspector] _SvWorkshopFocusGroup ("Workshop sharp / far / near", Float) = -1
        [HideInInspector] _SideViewBelowActors ("B draw before actors", Float) = 0
        [HideInInspector] _SvAtmosphereLayerPasses ("Separate atmosphere stages", Float) = 1
        [HideInInspector] _SideViewReplacementCoverage ("Source One Zero replacement", Float) = 0
        [HideInInspector] _SideViewAceSurfaceResponse ("C surface response", Float) = 0
        [HideInInspector] _EnvironmentResponseOverride ("Surface response multiplier", Float) = 1
        [HideInInspector] _EnvironmentReceiveShadow ("Receive main shadow", Float) = 1
        [HideInInspector] _EnvironmentMinimumOverride ("Surface minimum", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/OSSASTRA/Scripts/EnvironmentSimulation/Rendering/EnvironmentLighting.hlsl"
        #include "SideViewComparisonColor.hlsl"
        #include "SideViewAceLightMaps.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        float4 _Color, _SideViewOriginalColorScale;
        float _WorkshopWorldAmbientResponse, _Premultiply, _WorkshopBlur1080, _BlurPixels, _SideViewEnvironmentRole, _SideViewMetadataRole, _SideViewOriginalAmbient;
        float _SideViewRenderMode, _SideViewSplitBackground, _SideViewFarBackground, _SideViewBelowActors, _SideViewReplacementCoverage;
        float _SideViewAceSurfaceResponse, _SvOSLightCandidate;
        float _SvWorkshopFocusGroup, _SvFocusCaptureGroup;
        float4 _SvLayerFocusRouting;
        bool SeparateFocusCard()
        {
            return (_SvWorkshopFocusGroup == 1 && _SvLayerFocusRouting.y > .5) ||
                   (_SvWorkshopFocusGroup == 2 && _SvLayerFocusRouting.z > .5);
        }
        float4x4 _SvWorldToLightClip;
        float4 _SvWorldLightClear;
        float4 _SideViewAmbientGamma;
        struct Attributes { float4 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
        struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; float3 world : TEXCOORD1; };
        Varyings Vert(Attributes input)
        {
            Varyings output;
            output.world = TransformObjectToWorld(input.position.xyz);
            output.position = TransformWorldToHClip(output.world);
            output.uv = input.uv;
            output.color = input.color * _Color;
            if (_SideViewRenderMode > 1.5 && _SideViewRenderMode < 2.5) output.color *= _SideViewOriginalColorScale;
            return output;
        }
        // Equal-weight samples from a Gaussian disk (sigma 0.5, truncated at 3 sigma).
        // Golden-angle spacing avoids repeating the outline along the screen axes.
        static const float2 CardBlurDisk[64] = {
            float2(0.062272, 0.000000), float2(-0.079844, 0.073143), float2(0.012270, -0.139809), float2(0.101445, 0.132316),
            float2(-0.186923, -0.033064), float2(0.177803, -0.113104), float2(-0.059721, 0.222160), float2(-0.114380, -0.220231),
            float2(0.249230, 0.091018), float2(-0.260419, 0.107497), float2(0.126098, -0.269464), float2(0.093604, 0.298426),
            float2(-0.283420, -0.164248), float2(0.334035, -0.073437), float2(-0.204823, 0.291339), float2(-0.047547, -0.366915),
            float2(0.293321, 0.247212), float2(-0.396687, 0.016404), float2(0.290821, -0.289405), float2(-0.019558, 0.422950),
            float2(-0.279609, -0.335065), float2(0.445306, 0.059915), float2(-0.379368, 0.263955), float2(0.104243, -0.463370),
            float2(0.242478, 0.423157), float2(-0.476772, -0.152103), float2(0.465867, -0.215242), float2(-0.203047, 0.485170),
            float2(-0.182336, -0.506941), float2(0.488248, 0.256610), float2(-0.545835, 0.143880), float2(0.312315, -0.485722),
            float2(0.100025, 0.582018), float2(-0.477339, -0.369678), float2(0.614977, -0.050950), float2(-0.428207, 0.462879),
            float2(0.003143, -0.644221), float2(0.442155, 0.487411), float2(-0.669282, -0.062029), float2(0.546807, -0.415007),
            float2(-0.125475, 0.689721), float2(-0.381303, -0.605929), float2(0.705131, 0.193247), float2(-0.664340, 0.340928),
            float2(0.265129, -0.715139), float2(0.293774, 0.721648), float2(-0.719412, -0.340943), float2(0.777531, -0.239721),
            float2(-0.420590, 0.717663), float2(-0.178615, -0.831777), float2(0.709658, 0.504108), float2(-0.884338, 0.110213),
            float2(0.591766, -0.695231), float2(0.034113, 0.935447), float2(-0.674314, -0.684255), float2(0.985827, 0.050406),
            float2(-0.783063, 0.647006), float2(0.144705, -1.037175), float2(0.613756, 0.891364), float2(-1.093425, -0.251595),
            float2(1.016608, -0.575969), float2(-0.377993, 1.165169), float2(-0.538928, -1.181551), float2(1.297339, 0.550398)
        };

        float4 SampleCard(Varyings input, bool applyCardBlur)
        {
            float blur = _WorkshopBlur1080 >= 0 ? _WorkshopBlur1080 : (applyCardBlur ? _BlurPixels : 0);
            if (blur <= 0) return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);

            float radius = blur * _ScreenParams.y / 1080.0;
            float2 dx = ddx(input.uv);
            float2 dy = ddy(input.uv);
            float4 sum = 0;
            [loop] for (int i = 0; i < 64; ++i)
            {
                float2 offset = CardBlurDisk[i] * radius;
                float4 tap = SAMPLE_TEXTURE2D_GRAD(_MainTex, sampler_MainTex, input.uv + dx * offset.x + dy * offset.y, dx, dy);
                sum += float4(tap.rgb * tap.a, tap.a);
            }
            return float4(sum.rgb / max(sum.a, 1e-6), sum.a / 64.0);
        }
        float4 ShadeOriginal(Varyings input, bool applyCardBlur)
        {
            float4 sample = SampleCard(input, applyCardBlur);
            sample.rgb = SideViewOriginalWorldColor(sample.rgb, input.color.rgb, _SideViewAmbientGamma.rgb, _SideViewOriginalAmbient);
            if (_SvOSLightCandidate > .5 && _SideViewAceLightMapsReady > .5 && _SideViewAceSurfaceResponse > 0 && sample.a * input.color.a > 0)
            {
                float4 projected = mul(_SvWorldToLightClip, float4(input.world, 1));
                float2 uv = projected.xy / projected.w * .5 + .5;
                #if UNITY_UV_STARTS_AT_TOP
                    uv.y = 1 - uv.y;
                #endif
                float4 lightMap = SAMPLE_TEXTURE2D(_SideViewAceWorldAmbient, sampler_LinearClamp, uv);
                float3 baseColor = AceRegionBase(_SvWorldLightClear.rgb,input.world,false);
                float3 local = lightMap.rgb + (baseColor - _SvWorldLightClear.rgb) * lightMap.a;
                // 绿洞标定底光对应原画曝光。底光变暗时仍保留局部灯写入的光量。
                float3 reference = SideViewAceDecode(f16tof32(f32tof16(float3(.4, .5294118, .50159097))));
                float3 ambient = SideViewAceDecode(f16tof32(f32tof16(baseColor)));
                float3 localLinear = SideViewAceDecode(local);
                // 中性底光只改变亮度；绿洞标定色保留原有的逐通道曝光。
                float peak = max(ambient.r, max(ambient.g, ambient.b));
                float chroma = peak - min(ambient.r, min(ambient.g, ambient.b));
                float refPeak = max(reference.r, max(reference.g, reference.b));
                float refChroma = refPeak - min(reference.r, min(reference.g, reference.b));
                float tintWeight = smoothstep(0, refChroma / refPeak, chroma / max(peak, 1e-5));
                float neutralReference = dot(reference, float3(.2126, .7152, .0722));
                float3 exposure = ambient / lerp(neutralReference.xxx, reference, tintWeight);
                exposure = lerp(float3(1,1,1), exposure, _WorkshopWorldAmbientResponse);
                float3 lampDelta = clamp(localLinear - ambient, -.65, 1.25);
                float3 gain = max(0, exposure + lampDelta * saturate(_SideViewAceSurfaceResponse));
                gain += SAMPLE_TEXTURE2D(_SideViewAceWorldExposure, sampler_LinearClamp, uv).rgb;
                sample.rgb *= gain;
            }
            sample.a *= input.color.a;
            sample.rgb *= lerp(1, sample.a, _Premultiply);
            return sample;
        }
        float4 UnderActorCard(Varyings input) : SV_Target
        {
            clip(_SideViewBelowActors - .5);
            if (SeparateFocusCard() || (_SideViewFarBackground > .5 && (_SvWorkshopFocusGroup < 0 || _SvLayerFocusRouting.x < .5))) discard;
            return ShadeOriginal(input, true);
        }
        ENDHLSL
        Pass
        {
            Name "SideViewCard"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            float4 Frag(Varyings input) : SV_Target
            {
                if (_SideViewRenderMode > 1.5 && _SideViewRenderMode < 2.5)
                {
                    clip(.5 - _SideViewSplitBackground * _SideViewBelowActors);
                    if (SeparateFocusCard()) discard;
                    return ShadeOriginal(input, true);
                }
                float4 sample = SampleCard(input, true);
                sample.a *= input.color.a;
                if (_SideViewRenderMode > 2.5 && _SideViewAceSurfaceResponse > 0)
                {
                    // SourceSprite mesh colors retain the original authored Gamma tint. Keep them
                    // apart from the sRGB texture sample, which is already linear at this point.
                    float3 regionBase = AceRegionBase(_SvWorldLightClear.rgb,input.world,false);
                    sample.rgb = SideViewAceWorldColor(sample.rgb, input.color.rgb, sample.a, input.position, _SideViewAceSurfaceResponse, (1 - _WorkshopWorldAmbientResponse) * (1 - regionBase), regionBase - _SvWorldLightClear.rgb);
                }
                else
                {
                    sample.rgb *= input.color.rgb;
                    if (_SideViewRenderMode > .5 && _SideViewRenderMode < 1.5 && _SideViewEnvironmentRole >= 0)
                    {
                        float3 normal = TransformObjectToWorldNormal(float3(0,0,-1));
                        sample.rgb = EnvironmentShadeLegacy(sample.rgb, input.world, normal, _SideViewEnvironmentRole);
                    }
                }
                sample.rgb *= lerp(1, sample.a, _Premultiply);
                return sample;
            }
            ENDHLSL
        }
        Pass
        {
            Name "SideViewFarCard"
            Tags { "LightMode"="SideViewFarCard" }
            ZWrite Off ZTest Always
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FarCard
            float4 FarCard(Varyings input) : SV_Target
            {
                clip(_SideViewFarBackground - .5);
                if (_SvWorkshopFocusGroup >= 0 && _SvLayerFocusRouting.x > .5) discard;
                return ShadeOriginal(input, false);
            }
            ENDHLSL
        }
        Pass
        {
            Name "SideViewUnderActorCard"
            Tags { "LightMode"="SideViewUnderActorCard" }
            ZWrite Off
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment UnderActorCard
            ENDHLSL
        }
        Pass
        {
            Name "SideViewAtmosphereFarUnderActor"
            Tags { "LightMode"="SideViewAtmosphereFarUnderActor" }
            ZWrite Off
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment UnderActorCard
            ENDHLSL
        }
        Pass
        {
            Name "SideViewAtmosphereNearBackdrop"
            Tags { "LightMode"="SideViewAtmosphereNearBackdrop" }
            ZWrite Off
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment UnderActorCard
            ENDHLSL
        }
        Pass
        {
            Name "SideViewAtmosphereTerrain"
            Tags { "LightMode"="SideViewAtmosphereTerrain" }
            ZWrite Off
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment UnderActorCard
            ENDHLSL
        }
        Pass
        {
            Name "SideViewFocusCard"
            Tags { "LightMode"="SideViewFocusCard" }
            ZWrite Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FocusCard
            float4 FocusCard(Varyings input) : SV_Target
            {
                if (_SvWorkshopFocusGroup != _SvFocusCaptureGroup) discard;
                float4 color = ShadeOriginal(input, false);
                // 工坊图的源纹理是 straight alpha。已有 ShadeOriginal 路径可能已经预乘。
                color.rgb *= lerp(color.a, 1.0, _Premultiply);
                return color;
            }
            ENDHLSL
        }
        Pass
        {
            Name "SideViewVisibleSurface"
            Tags { "LightMode"="SideViewVisibleSurface" }
            // 重放当前透明顺序，只写本候选专用的颜色标签与深度；不写 CameraDepth。
            ZWrite On
            ZTest Always
            Blend One Zero
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment SurfaceTag
            #include "SideViewComparisonOpaqueDepth.hlsl"
            float4 SurfaceTag(Varyings input) : SV_Target
            {
                clip(_SideViewMetadataRole + .5);
                SideViewRespectOpaqueDepth(input.position);
                float alpha = max(_SideViewReplacementCoverage, SampleCard(input, true).a * input.color.a);
                clip(alpha - 1.0 / 255.0);
                // 横版前景在人物后提交，承担洞顶黑幕与人物遮挡，沿用 WorldLook 的保护标签。
                float permitted = step(.5, _SideViewMetadataRole) * _SideViewBelowActors;
                return float4(smoothstep(.04, .99, alpha) * permitted, permitted, 0, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
