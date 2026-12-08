Shader "Hidden/Ossastra/SideView/ComparisonSilksongLayers"
{
    Properties
    {
        [HideInInspector] _SvAtmosphereTexture ("Atmosphere texture", 2D) = "white" {}
        [HideInInspector] _SvAtmosphereMask ("Atmosphere mask", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        TEXTURE2D(_SvHeroLightTexture);
        TEXTURE2D(_SvVignetteTexture);
        TEXTURE2D_X(_SvDarknessCutoutTexture);
        TEXTURE2D_X(_SvHybridCoverage);
        TEXTURE2D(_SvAtmosphereTexture);
        TEXTURE2D(_SvAtmosphereMask);

        // RenderPass 按当前相机写入。Rect 为 Unity viewport 左下原点 (x,y,w,h)。
        float2 _SvLayerTexelStep;
        float4 _SvHeroLightViewportRect;
        float4 _SvHeroLightTintGamma;
        float4 _SvVignetteViewportRect;
        float4 _SvVignetteTintGamma;
        float4 _SvDarknessCutoutScaleBias;
        float _SvDarknessCutoutEnabled;
        float2 _SvFocusRadiusUV;
        float4 _SvAtmosphereTint;
        float4 _SvAtmosphereShape;
        float4 _SvAtmosphereCrop;
        float4x4 _SvAtmosphereAuthorMatrix;
        float4 _SvHybridAirStyle;
        float4 _SvHybridCoreColor;
        float _SvHybridCoverageEnabled;
        float _SvAtmosphereCoreOcclusion;
        float _SvHybridHdrHighlights;
        float _SvHybridPreview;
        float4 _SvAtmosphereFarColorDensity;

        float2 ViewportSampleUv(float2 sourceUv)
        {
            return (sourceUv - _BlitScaleBias.zw) / _BlitScaleBias.xy;
        }

        float2 BottomLeftViewportUv(float2 viewportUv)
        {
            #if UNITY_UV_STARTS_AT_TOP
                viewportUv.y = 1.0 - viewportUv.y;
            #endif
            return viewportUv;
        }

        bool IsSpriteUvInside(float2 uv)
        {
            return all(uv >= 0.0) && all(uv <= 1.0);
        }

        float3 FarDisplaySample(float2 uv)
        {
            float3 linearRgb = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
            return LinearToSRGB(saturate(linearRgb));
        }

        float4 FarBlur(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            float2 stepUv = _SvLayerTexelStep;
            // 原作 Hollow Knight/Light Blur 有偏移的 5 抽头核。横向之后纵向。
            float3 blurred = FarDisplaySample(uv) * 0.227027;
            blurred += (FarDisplaySample(uv + 1.384615 * stepUv) + FarDisplaySample(uv - 0.615385 * stepUv)) * 0.316261;
            blurred += (FarDisplaySample(uv + 3.230769 * stepUv) + FarDisplaySample(uv - 2.769231 * stepUv)) * 0.070270;
            return float4(SRGBToLinear(saturate(blurred)), 1.0);
        }

        float4 HeroLight(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
            if (any(_SvHeroLightViewportRect.zw <= 0.0))
                return source;

            float2 viewportUv = BottomLeftViewportUv(ViewportSampleUv(input.texcoord));
            float2 spriteUv = (viewportUv - _SvHeroLightViewportRect.xy) / _SvHeroLightViewportRect.zw;
            if (!IsSpriteUvInside(spriteUv))
                return source;

            float4 sprite = SAMPLE_TEXTURE2D(_SvHeroLightTexture, sampler_LinearClamp, spriteUv);
            float coverage = saturate(sprite.a * _SvHeroLightTintGamma.a);
            if (_SvHybridCoverageEnabled > .5)
            {
                float2 worldUv = ViewportSampleUv(input.texcoord);
                float4 surface = SAMPLE_TEXTURE2D_X(_SvHybridCoverage, sampler_PointClamp, worldUv);
                float rawDepth = SampleSceneDepth(worldUv);
                #if UNITY_REVERSED_Z
                    float opaque = step(0.000001, rawDepth);
                #else
                    float opaque = 1 - step(0.999999, rawDepth);
                #endif
                coverage *= surface.a > .5 ? surface.r * (1 - surface.b) : 1 - opaque;
            }
            if (coverage < 0.01)
                return source;

            float3 world = LinearToSRGB(saturate(source.rgb));
            float3 light = LinearToSRGB(saturate(sprite.rgb)) * _SvHeroLightTintGamma.rgb;
            // 原作 LDR UNorm 输出合并在混合前钳制片元值。
            float3 over = saturate(world + 2.0 * light - 1.0);
            float3 result = SRGBToLinear(lerp(world, over, coverage));
            if (_SvHybridCoverageEnabled > .5)
                result += max(source.rgb - 1, 0);
            return float4(result, source.a);
        }

        void SampleHybridBlur(float2 uv, float4 surface, inout float3 rgb, inout float sampleCount)
        {
            float4 adjacent = SAMPLE_TEXTURE2D_X(_SvHybridCoverage, sampler_PointClamp, ViewportSampleUv(uv));
            if (adjacent.r > .5 && abs(surface.a - adjacent.a) < .01 && abs(surface.g - adjacent.g) < .035)
            {
                rgb += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv).rgb;
                sampleCount += 1;
            }
        }

        float4 HybridSurfaceComposite(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
            float4 surface = SAMPLE_TEXTURE2D_X(_SvHybridCoverage, sampler_PointClamp, ViewportSampleUv(uv));
            if (surface.a < .5) return source;

            float3 rgb = source.rgb;
            if (surface.g > 0 && _SvHybridAirStyle.w > 0)
            {
                float2 delta = _SvHybridAirStyle.w / GetScaledScreenParams().xy * abs(_BlitScaleBias.xy);
                float sampleCount = 1;
                SampleHybridBlur(uv + float2(delta.x, 0), surface, rgb, sampleCount);
                SampleHybridBlur(uv - float2(delta.x, 0), surface, rgb, sampleCount);
                SampleHybridBlur(uv + float2(0, delta.y), surface, rgb, sampleCount);
                SampleHybridBlur(uv - float2(0, delta.y), surface, rgb, sampleCount);
                rgb /= sampleCount;
            }
            rgb = lerp(rgb, _SvHybridAirStyle.rgb, surface.g);
            return float4(lerp(rgb, _SvHybridCoreColor.rgb, surface.b), source.a);
        }

        float4 HybridSurfacePreview(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = ViewportSampleUv(input.texcoord);
            float rawDepth = SampleSceneDepth(uv);
            if (_SvHybridPreview > 1.5)
            {
                float eyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float depth = 1 - saturate(log2(1 + eyeDepth) / log2(1 + _ProjectionParams.z));
                return float4(depth.xxx, 1);
            }
            float4 coverage = SAMPLE_TEXTURE2D_X(_SvHybridCoverage, sampler_PointClamp, uv);
            if (coverage.a > .5) return coverage.r > .5 ? float4(.04, .78, .54, 1) : float4(.84, .12, .30, 1);
            #if UNITY_REVERSED_Z
                float opaque = step(0.000001, rawDepth);
            #else
                float opaque = 1 - step(0.999999, rawDepth);
            #endif
            return float4(float3(.14, .22, .32) * opaque, 1);
        }

        float4 Vignette(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
            if (any(_SvVignetteViewportRect.zw <= 0.0))
                return source;

            float2 sampleUv = ViewportSampleUv(input.texcoord);
            float2 viewportUv = BottomLeftViewportUv(sampleUv);
            float2 spriteUv = (viewportUv - _SvVignetteViewportRect.xy) / _SvVignetteViewportRect.zw;
            if (!IsSpriteUvInside(spriteUv))
                return source;

            float4 sprite = SAMPLE_TEXTURE2D(_SvVignetteTexture, sampler_LinearClamp, spriteUv);
            float coverage = saturate(sprite.a * _SvVignetteTintGamma.a);
            if (_SvDarknessCutoutEnabled > 0.5)
            {
                float2 cutoutUv = sampleUv * _SvDarknessCutoutScaleBias.xy + _SvDarknessCutoutScaleBias.zw;
                float cutout = SAMPLE_TEXTURE2D_X(_SvDarknessCutoutTexture, sampler_LinearClamp, cutoutUv).r;
                coverage *= 1.0 - 0.8 * saturate(cutout);
            }
            if (coverage <= 0.0)
                return source;

            float3 world = LinearToSRGB(saturate(source.rgb));
            float3 darkness = saturate(LinearToSRGB(saturate(sprite.rgb)) * _SvVignetteTintGamma.rgb);
            float3 result = SRGBToLinear(lerp(world, darkness, coverage));
            if (_SvHybridHdrHighlights > .5)
                result += max(source.rgb - 1, 0) * (1 - coverage);
            return float4(result, source.a);
        }

        float4 FarBackdropCopy(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float3 background = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord).rgb;
            return float4(background, 1.0);
        }
        float4 FarFogBackdropCopy(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float3 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord).rgb;
            #if defined(UNITY_COLORSPACE_GAMMA)
                color = SRGBToLinear(color);
            #endif
            // 远景增量只混合空气颜色，沿用原回填的深度和覆盖。
            float peak = max(color.r, max(color.g, color.b));
            float tone = smoothstep(0.0, 0.025, peak) *
                (1.0 - smoothstep(0.72, 1.0, dot(color, float3(0.2126, 0.7152, 0.0722))));
            color = lerp(color, _SvAtmosphereFarColorDensity.rgb, saturate(_SvAtmosphereFarColorDensity.w) * tone);
            #if defined(UNITY_COLORSPACE_GAMMA)
                color = LinearToSRGB(color);
            #endif
            return float4(color, 1.0);
        }

        float4 FocusComposite(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            float2 x = float2(_SvFocusRadiusUV.x, 0);
            float2 y = float2(0, _SvFocusRadiusUV.y);
            float4 sum = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv) * .20;
            sum += .08 * (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + .45*x)
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - .45*x)
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + .45*y)
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - .45*y));
            sum += .08 * (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + .54*(x+y))
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - .54*(x+y))
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + .54*(x-y))
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - .54*(x-y)));
            sum += .04 * (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + x)
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - x)
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + y)
                        + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - y));
            return sum;
        }
        Varyings FarBackdropVertex(Attributes input)
        {
            Varyings output = Vert(input);
            output.positionCS.z = UNITY_RAW_FAR_CLIP_VALUE * output.positionCS.w;
            return output;
        }

        struct AtmosphereCardAttributes
        {
            float3 positionOS : POSITION;
            float2 uv : TEXCOORD0;
        };

        struct AtmosphereCardVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float2 author : TEXCOORD1;
        };

        AtmosphereCardVaryings AtmosphereCardVertex(AtmosphereCardAttributes input)
        {
            AtmosphereCardVaryings output;
            output.positionCS = TransformObjectToHClip(input.positionOS);
            output.uv = input.uv;
            output.author = mul(_SvAtmosphereAuthorMatrix, float4(input.positionOS, 1)).xy;
            return output;
        }

        float4 AtmosphereCard(AtmosphereCardVaryings input) : SV_Target
        {
            if (_SvAtmosphereShape.z > .5)
            {
                float2 lower = input.author - _SvAtmosphereCrop.xy;
                float2 upper = _SvAtmosphereCrop.zw - input.author;
                clip(min(min(lower.x, lower.y), min(upper.x, upper.y)));
            }

            float2 centeredUv = input.uv * 2 - 1;
            float edge = 1 - length(centeredUv);
            float along = 1;
            if (_SvAtmosphereShape.x > 1.5)
            {
                edge = 1 - max(abs(centeredUv.x), abs(centeredUv.y));
            }
            else if (_SvAtmosphereShape.x > .5)
            {
                // +Y 是光束入口。长向逐渐展宽，尾端衰减。
                float distanceDown = 1 - input.uv.y;
                edge = 1 - abs(centeredUv.x) / lerp(.15, .98, distanceDown);
                along = smoothstep(0, .09, distanceDown) * (1 - smoothstep(.45, 1, distanceDown));
            }

            float feather = clamp(_SvAtmosphereShape.y, .01, 1);
            float4 sprite = SAMPLE_TEXTURE2D(_SvAtmosphereTexture, sampler_LinearClamp, input.uv);
            float4 mask = SAMPLE_TEXTURE2D(_SvAtmosphereMask, sampler_LinearClamp, input.uv);
            float maskCoverage = min(mask.a, max(mask.r, max(mask.g, mask.b)));
            float alpha = saturate(_SvAtmosphereTint.a * smoothstep(0, feather, edge) * along * sprite.a * maskCoverage);
            if (_SvAtmosphereCoreOcclusion > .5 && _SvHybridCoverageEnabled > .5)
            {
                float2 screenUv = GetNormalizedScreenSpaceUV(input.positionCS);
                float4 surface = SAMPLE_TEXTURE2D_X(_SvHybridCoverage, sampler_PointClamp, screenUv);
                alpha *= 1 - surface.b;
            }
            return float4(sprite.rgb * _SvAtmosphereTint.rgb * alpha, alpha);
        }
        ENDHLSL

        Pass
        {
            Name "FarBlur"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FarBlur
            ENDHLSL
        }

        Pass
        {
            Name "HeroLight"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment HeroLight
            ENDHLSL
        }

        Pass
        {
            Name "Vignette"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Vignette
            ENDHLSL
        }

        Pass
        {
            Name "FarBackdropCopy"
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FarBackdropVertex
            #pragma fragment FarBackdropCopy
            ENDHLSL
        }
        Pass
        {
            Name "FocusComposite"
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FocusComposite
            ENDHLSL
        }
        Pass
        {
            Name "AtmosphereFarCard"
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex AtmosphereCardVertex
            #pragma fragment AtmosphereCard
            ENDHLSL
        }
        Pass
        {
            Name "AtmosphereWorldCard"
            ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex AtmosphereCardVertex
            #pragma fragment AtmosphereCard
            ENDHLSL
        }
        Pass
        {
            Name "HybridSurfaceComposite"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment HybridSurfaceComposite
            ENDHLSL
        }
        Pass
        {
            Name "HybridSurfacePreview"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment HybridSurfacePreview
            ENDHLSL
        }

        Pass
        {
            Name "FarFogBackdropCopy"
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FarBackdropVertex
            #pragma fragment FarFogBackdropCopy
            ENDHLSL
        }
    }
    Fallback Off
}
