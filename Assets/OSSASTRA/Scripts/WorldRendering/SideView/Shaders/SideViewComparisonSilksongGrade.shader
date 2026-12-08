Shader "Hidden/Ossastra/SideView/ComparisonSilksongGrade"
{
    Properties
    {
        [NoScaleOffset] _SvRgbLut ("RGB 曲线", 2D) = "white" {}
        [NoScaleOffset] _SvNoiseTexture ("相机颗粒", 2D) = "gray" {}
        _SvBloomEnabled ("启用泛光", Float) = 1
        _SvBloomThreshold ("显示编码域泛光阈值", Float) = 0.35
        _SvBloomIntensity ("泛光强度", Float) = 0.43
        _SvBloomSize ("泛光半径", Float) = 2
        _SvBloomShape ("泛光水平比例", Float) = 0.5
        _SvGradeEnabled ("启用 RGB 曲线和饱和度", Float) = 1
        _SvWorldSaturation ("世界饱和度", Float) = 1.28
        _SvBrightness ("亮度", Float) = 1
        _SvContrast ("对比度", Float) = 1
        _SvNoiseStrength ("相机颗粒强度", Float) = 0
        _SvNoiseTimeSnap ("相机颗粒时间步长", Float) = 0.016666667
        _SvNoiseColor ("相机颗粒通道权重", Vector) = (0.8, 0.9, 1.1, 1)
        [HideInInspector] _SvAtmosFog ("场景薄雾（线性 RGB，密度）", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SvAtmosSoft ("柔化（混合量，最终像素半径）", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SvAtmosFar ("远景附加雾", Float) = 0
        [HideInInspector] _SvAtmosShadowFog ("薄雾暗部响应", Float) = 0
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
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        TEXTURE2D_X(_SvBloomTexture);
        TEXTURE2D_X(_SvExperimentGlowTexture);
        TEXTURE2D_X(_SvDarknessOverlaysTexture);
        TEXTURE2D(_SvRgbLut);
        TEXTURE2D(_SvNoiseTexture);

        // 由 RenderPass 用 CommandBuffer 每次绑定。材质参数保持跨 Blit 稳定。
        float4 _SvBloomTexelSize;
        float4 _SvSourceTexelSize;
        float4 _SvBloomScaleBias;
        float _SvBloomIteration;
        float _SvExperimentVivid;
        float4 _SvExperimentGlow; // Display threshold, soft knee, intensity, radius.
        float4 _SvExperimentGlowTint; // RGB multipliers and maximum additive signal.
        float _SvExperimentBlurRadius;

        float _SvAtmosphereVisibility;
        float4 _SvAtmosphereOutputPixelSize;
        float _SvSkipCandidateCurves;
        CBUFFER_START(UnityPerMaterial)
            float4 _SvNoiseColor;
            float4 _SvAtmosFog;
            float4 _SvAtmosSoft;
            float _SvAtmosFar;
            float _SvAtmosShadowFog;
            float _SvBloomEnabled;
            float _SvBloomThreshold;
            float _SvBloomIntensity;
            float _SvBloomSize;
            float _SvBloomShape;
            float _SvGradeEnabled;
            float _SvWorldSaturation;
            float _SvBrightness;
            float _SvContrast;
            float _SvNoiseStrength;
            float _SvNoiseTimeSnap;
        CBUFFER_END

        static const float2 BloomSampleOffsets[8] = {
            float2( 0.44051,  0.10892), float2( 0.47208,  0.49420),
            float2( 0.08946, -0.13972), float2(-0.37576, -0.38780),
            float2(-0.10927,  0.52164), float2(-0.53347, -0.17318),
            float2( 0.45605, -0.41069), float2( 0.16156,  0.63224)
        };
        static const float3 LuminanceWeights = float3(0.220, 0.707, 0.071);
        static const float3 ExperimentLuminanceWeights = float3(0.2126, 0.7152, 0.0722);
        float _SvHybridHdrHighlights;

        float3 EncodeDisplayRgb(float3 linearRgb)
        {
            // Smooth shoulder in linear space keeps distinction between bright 3D surfaces at the final display boundary.
            if (_SvHybridHdrHighlights > .5)
            {
                float3 excess = max(linearRgb - .75, 0);
                linearRgb = min(linearRgb, .75) + excess / (1 + 4 * excess);
            }
            linearRgb = saturate(linearRgb);
            float3 low = linearRgb * 12.92;
            float3 high = 1.055 * pow(linearRgb, 1.0 / 2.4) - 0.055;
            return lerp(low, high, step(0.0031308, linearRgb));
        }

        float3 DecodeDisplayRgb(float3 displayRgb)
        {
            displayRgb = saturate(displayRgb);
            float3 low = displayRgb / 12.92;
            float3 high = pow((displayRgb + 0.055) / 1.055, 2.4);
            return lerp(low, high, step(0.04045, displayRgb));
        }

        float2 ClampSourceUv(float2 uv)
        {
            float2 a = _BlitScaleBias.zw;
            float2 b = a + _BlitScaleBias.xy;
            float2 inset = 0.5 * _SvSourceTexelSize.xy;
            return clamp(uv, min(a, b) + inset, max(a, b) - inset);
        }

        float4 ExtractBloom(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float3 sum = 0.0;
            float2 sampleStep = _SvBloomTexelSize.xy * abs(_BlitScaleBias.xy);
            [unroll] for (int i = 0; i < 8; ++i)
            {
                float2 uv = ClampSourceUv(input.texcoord + BloomSampleOffsets[i] * sampleStep);
                float3 signal = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                sum += EncodeDisplayRgb(signal);
                if (_SvHybridHdrHighlights > .5)
                    sum += log2(max(signal, 1)) * .22;
            }

            float3 bright = max(sum * 0.125 - _SvBloomThreshold, 0.0) * _SvBloomIntensity;
            return float4(bright, 1.0);
        }

        float PeakChannel(float3 rgb)
        {
            return max(rgb.r, max(rgb.g, rgb.b));
        }

        float3 AtmosphereToLinear(float3 source)
        {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return SRGBToLinear(source);
            #else
                return source;
            #endif
        }

        float3 AtmosphereFromLinear(float3 linearRgb)
        {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return LinearToSRGB(linearRgb);
            #else
                return linearRgb;
            #endif
        }

        float AtmosphereVisibleCoverage(float2 uv)
        {
            if (_SvAtmosphereVisibility < .5)
                return 1.0;

            // 现有遮罩的 alpha 是覆盖。只读取 alpha，不把显示域预乘 RGB 当线性颜色。
            float2 viewportUv = (uv - _BlitScaleBias.zw) / _BlitScaleBias.xy;
            return saturate(1.0 - SAMPLE_TEXTURE2D_X(_SvDarknessOverlaysTexture, sampler_PointClamp, viewportUv).a);
        }

        void AccumulateAtmosphereTap(float2 uv, float centerAlpha, inout float3 sum, inout float weights)
        {
            uv = ClampSourceUv(uv);
            float weight = AtmosphereVisibleCoverage(uv);
            if (weight <= 0.0001)
                return;

            // 点采样使颜色和覆盖落在同一像素，不会在覆盖判断之前把遮蔽区混进邻居。
            float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
            weight *= saturate(1.0 - abs(source.a - centerAlpha));
            sum += AtmosphereToLinear(source.rgb) * weight;
            weights += weight;
        }

        float4 AtmosphereWorld(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = ClampSourceUv(input.texcoord);
            float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
            float centerCoverage = AtmosphereVisibleCoverage(uv);
            if (centerCoverage <= 0.0001)
                return source;

            float3 original = AtmosphereToLinear(source.rgb);
            float3 color = original;
            // 雾允许少量透入暗色。柔化与高光仍沿用原端点响应，遮罩覆盖在前面独立处理。
            float shadowTone = smoothstep(0.0, 0.025, PeakChannel(original));
            float highlightTone = 1.0 - smoothstep(0.72, 1.0, dot(original, ExperimentLuminanceWeights));
            if (_SvAtmosSoft.x > 0.0 && _SvAtmosSoft.y > 0.0)
            {
                float radius = clamp(_SvAtmosSoft.y, 0.0, 12.0);
                float2 pixelSize = _SvAtmosphereOutputPixelSize.xy * abs(_BlitScaleBias.xy);
                float2 delta = pixelSize * radius;
                float weights = 2.0 * centerCoverage;
                float3 sum = original * weights;
                AccumulateAtmosphereTap(uv + float2(delta.x, 0), source.a, sum, weights);
                AccumulateAtmosphereTap(uv - float2(delta.x, 0), source.a, sum, weights);
                AccumulateAtmosphereTap(uv + float2(0, delta.y), source.a, sum, weights);
                AccumulateAtmosphereTap(uv - float2(0, delta.y), source.a, sum, weights);
                color = lerp(original, sum / weights, saturate(_SvAtmosSoft.x) * (shadowTone * highlightTone));
            }
            float fogTone = lerp(saturate(_SvAtmosShadowFog), 1.0, shadowTone) * highlightTone;
            color = lerp(color, _SvAtmosFog.rgb, saturate(_SvAtmosFog.w) * fogTone);
            return float4(AtmosphereFromLinear(color), source.a);
        }

        float3 ExtractExperimentHighlight(float3 linearRgb)
        {
            float3 displayRgb = EncodeDisplayRgb(linearRgb);
            float level = lerp(dot(displayRgb, ExperimentLuminanceWeights), PeakChannel(displayRgb), 0.65);
            level += log2(max(PeakChannel(linearRgb), 1.0)) * 0.18;

            float difference = level - _SvExperimentGlow.x;
            float knee = max(_SvExperimentGlow.y, 1e-4);
            float shoulder = clamp(difference + knee, 0.0, 2.0 * knee);
            float excess = max(difference, shoulder * shoulder / (4.0 * knee));
            return displayRgb * (excess / max(level, 1e-4));
        }

        float4 ExtractExperimentBloom(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float3 sum = 0.0;
            float2 sampleStep = _SvBloomTexelSize.xy * abs(_BlitScaleBias.xy);
            [unroll] for (int i = 0; i < 8; ++i)
            {
                float2 uv = ClampSourceUv(input.texcoord + BloomSampleOffsets[i] * sampleStep);
                float3 signal = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                sum += ExtractExperimentHighlight(signal);
            }
            return float4(sum * 0.125, 1.0);
        }

        // 泛光 RT 存储原作显示编码域的数值，采样与卷积不做颜色空间转换。
        float3 SampleBloomSource(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, ClampSourceUv(uv)).rgb;
        }

        float4 BlurBloom(float2 uv, float2 sampleStep)
        {
            float3 color = SampleBloomSource(uv) * 0.324;
            color += (SampleBloomSource(uv + sampleStep) + SampleBloomSource(uv - sampleStep)) * 0.232;
            color += (SampleBloomSource(uv + 2.0 * sampleStep) + SampleBloomSource(uv - 2.0 * sampleStep)) * 0.0855;
            color += (SampleBloomSource(uv + 3.0 * sampleStep) + SampleBloomSource(uv - 3.0 * sampleStep)) * 0.0205;
            return float4(color, 1.0);
        }

        float4 BlurVertical(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float radius = _SvExperimentBlurRadius > 0.0
                ? _SvExperimentBlurRadius
                : _SvBloomSize * 0.5 + _SvBloomIteration;
            return BlurBloom(input.texcoord, float2(0.0, radius * _SvSourceTexelSize.y));
        }

        float4 BlurHorizontal(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float radius = _SvExperimentBlurRadius > 0.0
                ? _SvExperimentBlurRadius
                : (_SvBloomSize * 0.5 + _SvBloomIteration) * _SvBloomShape;
            return BlurBloom(input.texcoord, float2(radius * _SvSourceTexelSize.x, 0.0));
        }

        float3 ApplyCameraNoise(float3 displayRgb, float2 viewportUv)
        {
            float snap = max(_SvNoiseTimeSnap, 0.0001);
            float2 time = round(_Time.zx / snap) * snap;
            float2 seed = float2(dot(time, float2(127.1, 311.7)), dot(time, float2(269.5, 183.3)));
            float2 offset = (2.0 * frac(sin(seed) * 43758.546875) - 1.0) * 162.185;
            float noise = SAMPLE_TEXTURE2D(_SvNoiseTexture, sampler_LinearRepeat, viewportUv + offset).r - 0.5;
            return saturate(displayRgb * (1.0 + noise * _SvNoiseStrength * _SvNoiseColor.rgb));
        }

        float3 ApplyRgbCurves(float3 displayRgb)
        {
            float3 curved;
            curved.r = SAMPLE_TEXTURE2D(_SvRgbLut, sampler_PointClamp, float2(displayRgb.r, 0.125)).r;
            curved.g = SAMPLE_TEXTURE2D(_SvRgbLut, sampler_PointClamp, float2(displayRgb.g, 0.375)).g;
            curved.b = SAMPLE_TEXTURE2D(_SvRgbLut, sampler_PointClamp, float2(displayRgb.b, 0.625)).b;
            float luminance = dot(curved, LuminanceWeights);
            return lerp(luminance.xxx, curved, _SvWorldSaturation);
        }

        float3 ApplyExperimentVivid(float3 displayRgb)
        {
            displayRgb = saturate(displayRgb);
            float luminance = dot(displayRgb, ExperimentLuminanceWeights);
            float brightest = PeakChannel(displayRgb);
            float darkest = min(displayRgb.r, min(displayRgb.g, displayRgb.b));
            float chroma = brightest - darkest;

            float middleTones = smoothstep(0.035, 0.25, luminance) * (1.0 - smoothstep(0.72, 0.94, luminance));
            float colorWeight = smoothstep(0.012, 0.095, chroma) * (1.0 - 0.7 * smoothstep(0.35, 0.8, chroma));
            float gamutRoom = min((1.0 - brightest) / max(brightest - luminance, 1e-4),
                darkest / max(luminance - darkest, 1e-4));
            float gain = min(_SvExperimentVivid * middleTones * colorWeight, gamutRoom);
            return displayRgb + (displayRgb - luminance.xxx) * gain;
        }

        float3 ApplyExperimentGlow(float3 displayRgb, float2 viewportUv)
        {
            float2 bloomUv = viewportUv * _SvBloomScaleBias.xy + _SvBloomScaleBias.zw;
            float3 extra = SAMPLE_TEXTURE2D_X(_SvExperimentGlowTexture, sampler_LinearClamp, bloomUv).rgb;
            extra = max(extra * _SvExperimentGlow.z * _SvExperimentGlowTint.rgb, 0.0);
            extra *= min(1.0, max(_SvExperimentGlowTint.w, 0.0) / max(PeakChannel(extra), 1e-4));

            displayRgb = saturate(displayRgb);
            float3 headroom = 1.0 - displayRgb;
            return displayRgb + extra * headroom / max(headroom + extra, 1e-4);
        }

        float4 CompositeGrade(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float4 source = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, ClampSourceUv(input.texcoord));
            float2 viewportUv = (input.texcoord - _BlitScaleBias.zw) / _BlitScaleBias.xy;
            float3 displayRgb = EncodeDisplayRgb(source.rgb);
            if (_SvBloomEnabled > 0.5)
            {
                float2 bloomUv = viewportUv * _SvBloomScaleBias.xy + _SvBloomScaleBias.zw;
                float3 bloom = SAMPLE_TEXTURE2D_X(_SvBloomTexture, sampler_LinearClamp, bloomUv).rgb;
                displayRgb = saturate(displayRgb + bloom);
            }
            if (_SvNoiseStrength > 0.0)
                displayRgb = ApplyCameraNoise(displayRgb, viewportUv);
            if (_SvGradeEnabled > 0.5 && _SvSkipCandidateCurves < 0.5)
                displayRgb = ApplyRgbCurves(displayRgb);

            displayRgb = (displayRgb * _SvBrightness - 0.5) * _SvContrast + 0.5;
            if (_SvExperimentVivid > 0.0)
                displayRgb = ApplyExperimentVivid(displayRgb);
            if (_SvExperimentGlow.z > 0.0)
                displayRgb = ApplyExperimentGlow(displayRgb, viewportUv);
            return float4(DecodeDisplayRgb(displayRgb), source.a);
        }
        ENDHLSL

        Pass
        {
            Name "ExtractBloom"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment ExtractBloom
            ENDHLSL
        }

        Pass
        {
            Name "BlurVertical"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment BlurVertical
            ENDHLSL
        }

        Pass
        {
            Name "BlurHorizontal"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment BlurHorizontal
            ENDHLSL
        }

        Pass
        {
            Name "CompositeGrade"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment CompositeGrade
            ENDHLSL
        }

        Pass
        {
            Name "ExtractExperimentBloom"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment ExtractExperimentBloom
            ENDHLSL
        }

        Pass
        {
            Name "AtmosphereWorld"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment AtmosphereWorld
            ENDHLSL
        }
    }
    Fallback Off
}
