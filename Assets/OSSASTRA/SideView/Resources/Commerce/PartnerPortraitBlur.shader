Shader "Hidden/Ossastra/PartnerPortraitBlur"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _PartnerPortraitBlurSettings;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float2 delta = _PartnerPortraitBlurSettings.xy * 0.65;
                half4 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv) * 0.204164;
                c += (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + delta) +
                      SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - delta)) * 0.180174;
                c += (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + delta * 2) +
                      SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - delta * 2)) * 0.123832;
                c += (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + delta * 3) +
                      SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - delta * 3)) * 0.066282;
                c += (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + delta * 4) +
                      SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - delta * 4)) * 0.027630;
                c.rgb *= 1.0 - _PartnerPortraitBlurSettings.z;
                return c;
            }
            ENDHLSL
        }
    }
}
