Shader "Hidden/Ossastra/SideView/VisualExperimentPixel"
{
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

        float4 _SvPixelGrid;           // 逻辑宽、高，源图宽、高
        float4 _SvPixelRule;           // 覆盖门限，色差门限，单点对照，显示网格
        float4 _SvPixelPhase;          // 按逻辑像素计的相机投影偏移

        float4 ReadSource(float2 uv)
        {
            float2 first = _BlitScaleBias.zw;
            float2 last = first + _BlitScaleBias.xy;
            float2 inset = .5 / _SvPixelGrid.zw;
            uv = clamp(uv, min(first, last) + inset, max(first, last) - inset);
            return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
        }

        float3 EvidenceTone(float3 rgb)
        {
            float3 nonNegative = max(0, rgb);
            return sqrt(nonNegative / (1 + nonNegative));
        }

        float Chroma(float3 rgb)
        {
            return max(rgb.r, max(rgb.g, rgb.b)) - min(rgb.r, min(rgb.g, rgb.b));
        }

        float4 ResolveCoverage(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 stepUv = _BlitScaleBias.xy / _SvPixelGrid.xy;
            float2 centerUv = input.texcoord + _SvPixelPhase.xy * stepUv;
            if (_SvPixelRule.z > .5)
                return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, centerUv);

            float4 samples[9];
            float3 tones[9];
            [unroll] for (int i = 0; i < 9; ++i)
            {
                float2 offset = float2(i % 3 - 1, i / 3 - 1);
                samples[i] = ReadSource(centerUv + offset * (.38 * stepUv));
                // 先比较可感知色差。对 HDR 压缩只用于分类，输出仍取受光后的原样本。
                tones[i] = EvidenceTone(samples[i].rgb);
            }

            float3 sideA = tones[0];
            float3 sideB = tones[8];
            float3 axis = sideB - sideA;
            float peak = dot(axis, axis);
            [unroll] for (int j = 1; j < 4; ++j)
            {
                float3 difference = tones[8 - j] - tones[j];
                float distance = dot(difference, difference);
                if (distance > peak)
                {
                    peak = distance;
                    sideA = tones[j];
                    sideB = tones[8 - j];
                    axis = difference;
                }
            }

            if (peak < _SvPixelRule.y * _SvPixelRule.y)
                return samples[4];

            // 对径两端都亮、只有格心很暗时，有证据表明格心是细墨线而非单侧轮廓。
            // 孤立的低亮小色斑同理保留，例如浅发与脸部之间既有的眼睛色。
            float4 centerPoint = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, centerUv);
            float3 pointTone = EvidenceTone(centerPoint.rgb);
            const float3 luma = float3(.2126, .7152, .0722);
            float centerLight = dot(pointTone, luma);
            float centerChroma = Chroma(pointTone);
            float ink = 0;
            float accent = 0;
            [unroll] for (int pair = 0; pair < 4; ++pair)
            {
                float3 a = tones[pair];
                float3 b = tones[8 - pair];
                ink = max(ink, min(dot(a, luma), dot(b, luma)) - centerLight);
                accent = max(accent, centerChroma - max(Chroma(a), Chroma(b)));
            }
            if ((centerLight < .40 && ink > .115) ||
                (centerLight > .12 && centerLight < .55 && centerChroma > .22 && accent > .115))
                return centerPoint;

            // 在整幅已经完成透明合成的图上裁决覆盖。用所选侧的原样本保留硬边，避免跨边均色。
            // 中心决定平局和模糊带的归向，两侧不依赖亮暗极性或上帧随机数。
            float3 middle = (sideA + sideB) * .5;
            float centerSide = dot(tones[4] - middle, axis) >= 0 ? 1 : -1;
            float oppositeCoverage = 0;
            [unroll] for (int k = 0; k < 9; ++k)
            {
                float distance = dot(tones[k] - middle, axis) * centerSide;
                oppositeCoverage += saturate(.5 - distance / max(peak * .36, .00001));
            }
            float sign = oppositeCoverage > 9 * _SvPixelRule.x ? -centerSide : centerSide;
            float strongest = -1e8;
            float4 result = samples[4];
            [unroll] for (int index = 0; index < 9; ++index)
            {
                float projection = dot(tones[index] - middle, axis) * sign;
                // 取所选侧离混合带最远的样本。仅在色差近乎相等时优先格心。
                float strength = projection + (index == 4 ? peak * .0001 : 0);
                if (strength > strongest)
                {
                    strongest = strength;
                    result = samples[index];
                }
            }
            return result;
        }

        float4 PointPresent(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, input.texcoord);
            if (_SvPixelRule.w > .5)
            {
                float2 grid = (input.texcoord - _BlitScaleBias.zw) / _BlitScaleBias.xy * _SvPixelGrid.xy;
                float2 gridLine = step(frac(grid), abs(fwidth(grid)) * .85);
                color.rgb = lerp(color.rgb, float3(.035, .18, .23), max(gridLine.x, gridLine.y) * .38);
            }
            return color;
        }
        ENDHLSL

        Pass
        {
            Name "ResolveCoverage"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment ResolveCoverage
            ENDHLSL
        }

        Pass
        {
            Name "PointPresent"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment PointPresent
            ENDHLSL
        }
    }
    Fallback Off
}
