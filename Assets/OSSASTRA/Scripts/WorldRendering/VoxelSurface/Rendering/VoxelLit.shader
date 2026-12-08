// Adapted from Unity URP14.2.0-t1, Unity Companion License; see docs/ossastra/ENV-01.
Shader "Ossastra/WorldRendering/VoxelLit"
{
    Properties
{

        // Specular vs Metallic workflow
        _WorkflowMode("WorkflowMode", Float) = 1.0

        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)

        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5

        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.5
        _SmoothnessTextureChannel("Smoothness texture channel", Float) = 0

        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
        _MetallicGlossMap("Metallic", 2D) = "white" {}

        _SpecColor("Specular", Color) = (0.2, 0.2, 0.2)
        _SpecGlossMap("Specular", 2D) = "white" {}

        [ToggleOff] _SpecularHighlights("Specular Highlights", Float) = 1.0
        [ToggleOff] _EnvironmentReflections("Environment Reflections", Float) = 1.0

        _BumpScale("Scale", Float) = 1.0
        _BumpMap("Normal Map", 2D) = "bump" {}

        _Parallax("Scale", Range(0.005, 0.08)) = 0.005
        _ParallaxMap("Height Map", 2D) = "black" {}

        _OcclusionStrength("Strength", Range(0.0, 1.0)) = 1.0
        _OcclusionMap("Occlusion", 2D) = "white" {}

        [HDR] _EmissionColor("Color", Color) = (0,0,0)
        _EmissionMap("Emission", 2D) = "white" {}

        _DetailMask("Detail Mask", 2D) = "white" {}
        _DetailAlbedoMapScale("Scale", Range(0.0, 2.0)) = 1.0
        _DetailAlbedoMap("Detail Albedo x2", 2D) = "linearGrey" {}
        _DetailNormalMapScale("Scale", Range(0.0, 2.0)) = 1.0
        [Normal] _DetailNormalMap("Normal Map", 2D) = "bump" {}

        // SRP batching compatibility for Clear Coat (Not used in Lit)
        [HideInInspector] _ClearCoatMask("_ClearCoatMask", Float) = 0.0
        [HideInInspector] _ClearCoatSmoothness("_ClearCoatSmoothness", Float) = 0.0

        // Blending state
        _Surface("__surface", Float) = 0.0
        _Blend("__blend", Float) = 0.0
        _Cull("__cull", Float) = 2.0
        [ToggleUI] _AlphaClip("__clip", Float) = 0.0
        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _SrcBlendAlpha("__srcA", Float) = 1.0
        [HideInInspector] _DstBlendAlpha("__dstA", Float) = 0.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _BlendModePreserveSpecular("_BlendModePreserveSpecular", Float) = 1.0
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0.0

        [ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1.0
        // Editmode props
        _QueueOffset("Queue offset", Float) = 0.0

        // ObsoleteProperties
        [HideInInspector] _MainTex("BaseMap", 2D) = "white" {}
        [HideInInspector] _Color("Base Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _GlossMapScale("Smoothness", Float) = 0.0
        [HideInInspector] _Glossiness("Smoothness", Float) = 0.0
        [HideInInspector] _GlossyReflections("EnvironmentReflections", Float) = 0.0

        [HideInInspector][NoScaleOffset]unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset]unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset]unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}

        [HideInInspector] _RoomSightRoofMode("Roof display role",Float)=0
        [HideInInspector] _RoomSightCutRoof("Legal roof pixel cutaway",Float)=0

        [Header(Voxel Surface Response)]
        _VoxelMainShape("Main light shape",Range(0,1))=0
        _VoxelLitFaceBoost("C lit face boost",Range(0,0.5))=0
        _VoxelBackFaceDarkening("C back face darkening",Range(0,0.5))=0
        _VoxelIndirectDiffuse("Indirect diffuse",Range(0,2))=1
        _VoxelEnvironmentSpecular("Environment reflection",Range(0,2))=1
        _VoxelDirectSpecular("Direct specular",Range(0,2))=1
        _VoxelHighlightStrength("Highlight protection",Range(0,1))=0
        _VoxelHighlightKnee("Highlight knee",Range(0.01,16))=4
        _VoxelHighlightCeiling("Highlight ceiling",Range(0.02,32))=8
        [Enum(Final,0,Albedo,1,WorldNormal,2,MainDiffuse,3,IndirectDiffuse,4,DirectSpecular,5,Reflection,6,Shadow,7)]
        _VoxelDiagnostic("Diagnostic",Float)=0
        [ToggleUI] _VoxelVertexColors("Multiply vertex RGB",Float)=0
        [Header(Finite LookDev Candidate)]
        [ToggleUI] _LookDevToonMain("Three-band main diffuse (registered 3D only)",Float)=0
}

SubShader {
Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "UniversalMaterialType"="Lit"}
Pass { Name "ForwardLit" Tags {"LightMode"="UniversalForwardOnly"}
Blend[_SrcBlend][_DstBlend],[_SrcBlendAlpha][_DstBlendAlpha]
ZWrite[_ZWrite] Cull[_Cull] AlphaToMask[_AlphaToMask]
HLSLPROGRAM
            #pragma target 4.5

            // -------------------------------------
            // Shader Stages
            #pragma vertex LitPassVertex
            #pragma fragment VoxelPassFragment


            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON
            #pragma shader_feature_local_fragment _EMISSION
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local_fragment _OCCLUSIONMAP
            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SPECULAR_SETUP

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTERED_LIGHTING
            // APS Keywords - use include_with_pragmas for Editor/Build dual-mode
            // Editor: shader_feature for faster compilation
            // Build: multi_compile for correct ShaderKeywordFilter control
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/Runtime/Lighting/AdaptiveProbeSystem/Shaders/APSKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"


            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fog
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile _ USE_LIGHTMAP_SINGLE

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer


#define REQUIRES_WORLD_SPACE_POS_INTERPOLATOR
#include "VoxelSurfaceInput.hlsl"
#include "VoxelSurfaceForward.hlsl"
ENDHLSL
}
Pass
        {
            Name "ShadowCaster"
            Tags
            {
                "LightMode" = "ShadowCaster"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing

            // -------------------------------------
            // Universal Pipeline keywords

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE

            // This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW


            // -------------------------------------
            // Includes
            #include "VoxelSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }
Pass
        {
            Name "DepthOnly"
            Tags
            {
                "LightMode" = "DepthOnly"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            ColorMask R
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing


            // -------------------------------------
            // Includes
            #include "VoxelSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }
Pass
        {
            Name "DepthNormals"
            Tags
            {
                "LightMode" = "DepthNormals"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE

            // -------------------------------------
            // Universal Pipeline keywords
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing


            // -------------------------------------
            // Includes
            #include "VoxelSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "SideViewHybridSurface"
            Tags { "LightMode" = "SideViewHybridSurface" }
            ZTest Equal
            ZWrite Off
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex HybridSurfaceVertex
            #pragma fragment HybridSurfaceFragment
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #include "VoxelSurfaceInput.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            float4x4 _SvHybridWorldToMap;
            float4 _SvHybridSurfacePolicy;
            float4 _SvHybridAirDepth;
            float4 _SvHybridGroundReveal;
            float2 _SvHybridGroundStyle;
            float4 _SvHybridDigBounds;
            float2 _SvHybridDigStyle;
            TEXTURE2D(_SvHybridDigReveal);

            struct HybridSurfaceAttributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct HybridSurfaceVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 mapPosition : TEXCOORD0;
                float2 uv : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            HybridSurfaceVaryings HybridSurfaceVertex(HybridSurfaceAttributes input)
            {
                HybridSurfaceVaryings output = (HybridSurfaceVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.mapPosition = mul(_SvHybridWorldToMap, float4(position.positionWS, 1)).xyz;
                // A side or top face is exactly on an integer grid line. Select its own solid cell, inset along the local normal.
                float3 worldNormal = TransformObjectToWorldNormal(input.normalOS);
                output.mapPosition.xy -= mul((float3x3)_SvHybridWorldToMap, worldNormal).xy * .0005;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            float ExcavatedReveal(float2 mapPosition)
            {
                float2 index = floor(mapPosition) - _SvHybridDigBounds.xy;
                if (any(index < 0) || any(index >= _SvHybridDigBounds.zw)) return 0;
                uint packed = (uint)round(LOAD_TEXTURE2D(_SvHybridDigReveal, (int2)index).r * 255);
                uint depth = packed & 15u;
                if (depth == 0u) return 0;

                // The first solid cell is exposed and the next fades along the nearest reachable face.
                float2 local = frac(mapPosition);
                float intoCell = 1;
                if ((packed & 16u) != 0u) intoCell = min(intoCell, local.x);
                if ((packed & 32u) != 0u) intoCell = min(intoCell, 1 - local.x);
                if ((packed & 64u) != 0u) intoCell = min(intoCell, local.y);
                if ((packed & 128u) != 0u) intoCell = min(intoCell, 1 - local.y);
                float distance = depth - 1u + intoCell;
                return 1 - smoothstep(_SvHybridDigStyle.x - _SvHybridDigStyle.y, _SvHybridDigStyle.x, distance);
            }

            float4 HybridSurfaceFragment(HybridSurfaceVaryings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                #if defined(_ALPHATEST_ON)
                    Alpha(SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a, _BaseColor, _Cutoff);
                #endif
                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif

                float hidden = 0;
                if (_SvHybridSurfacePolicy.z > 0)
                {
                    float2 boundsDistance = max(_SvHybridGroundReveal.xy - input.mapPosition.xy,
                        input.mapPosition.xy - _SvHybridGroundReveal.zw);
                    float outside = max(boundsDistance.x, boundsDistance.y);
                    float authored = _SvHybridGroundStyle.y * (1 - smoothstep(0, _SvHybridGroundStyle.x, outside));
                    hidden = 1 - max(authored, ExcavatedReveal(input.mapPosition.xy));
                }
                float air = _SvHybridSurfacePolicy.y * smoothstep(_SvHybridAirDepth.x, _SvHybridAirDepth.y, input.mapPosition.z);
                // Participation, air, black-core coverage, and the logical depth category.
                return float4(_SvHybridSurfacePolicy.x, air, hidden, _SvHybridSurfacePolicy.w);
            }
            ENDHLSL
        }
}
CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"
Fallback Off
}
