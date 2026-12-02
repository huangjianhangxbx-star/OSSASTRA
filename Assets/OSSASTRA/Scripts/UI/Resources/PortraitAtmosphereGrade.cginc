#ifndef OSSASTRA_PORTRAIT_ATMOSPHERE_GRADE
#define OSSASTRA_PORTRAIT_ATMOSPHERE_GRADE

// Camera globals are published alongside the world grade pass. Only the response belongs to this material.
float4 _SvPortraitGrade;
float _SvPortraitContrast;
float4 _SvPortraitAmbient;
float4 _SvPortraitResponse;
UNITY_DECLARE_TEX2D_NOSAMPLER(_SvPortraitLut);
#ifdef UNITY_SEPARATE_TEXTURE_SAMPLER
SamplerState sampler_SvPortraitPointClamp;
#endif

float SvPortraitCurve(float2 uv, int channel)
{
#ifdef UNITY_SEPARATE_TEXTURE_SAMPLER
    float3 rgb = _SvPortraitLut.Sample(sampler_SvPortraitPointClamp, uv).rgb;
#else
    float3 rgb = tex2D(_SvPortraitLut, uv).rgb;
#endif
    return rgb[channel];
}

float3 SvPortraitEncode(float3 rgb)
{
    rgb = saturate(rgb);
#if defined(UNITY_COLORSPACE_GAMMA)
    return rgb;
#else
    return lerp(12.92 * rgb, 1.055 * pow(rgb, 1.0 / 2.4) - 0.055, step(0.0031308, rgb));
#endif
}

float3 SvPortraitDecode(float3 rgb)
{
    rgb = saturate(rgb);
#if defined(UNITY_COLORSPACE_GAMMA)
    return rgb;
#else
    return lerp(rgb / 12.92, pow((rgb + 0.055) / 1.055, 2.4), step(0.04045, rgb));
#endif
}

float3 SvPortraitColor(float3 rgb)
{
    float colorWeight = _SvPortraitGrade.y * _SvPortraitResponse.x;
    float lightWeight = _SvPortraitResponse.y;
    float tintWeight = _SvPortraitAmbient.a * _SvPortraitResponse.z;
    if (_SvPortraitGrade.x < 0.5 || (colorWeight <= 0.0 && lightWeight <= 0.0 && tintWeight <= 0.0))
        return rgb;

    float3 display = SvPortraitEncode(rgb);
    if (colorWeight > 0.0)
    {
        float3 curved = float3(SvPortraitCurve(float2(display.r, 0.125), 0),
                               SvPortraitCurve(float2(display.g, 0.375), 1),
                               SvPortraitCurve(float2(display.b, 0.625), 2));
        float luminance = dot(curved, float3(0.220, 0.707, 0.071));
        display = lerp(display, lerp(luminance.xxx, curved, _SvPortraitGrade.z), colorWeight);
    }
    display = lerp(display, (display * _SvPortraitGrade.w - 0.5) * _SvPortraitContrast + 0.5, lightWeight);
    if (tintWeight > 0.0)
    {
        const float3 weights = float3(0.2126, 0.7152, 0.0722);
        float level = saturate(dot(display, weights));
        float midtones = smoothstep(0.02, 0.24, level) * (1.0 - smoothstep(0.65, 0.96, level));
        float3 tint = _SvPortraitAmbient.rgb;
        float3 gain = clamp(tint / max(dot(tint, weights), 0.005), 0.5, 1.5);
        display *= lerp(float3(1.0, 1.0, 1.0), gain, midtones * tintWeight);
    }
    return SvPortraitDecode(display);
}

#endif
