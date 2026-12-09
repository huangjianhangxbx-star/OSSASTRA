Shader "Ossastra/Interaction/StainedGlassFlame"
{
    Properties
    {
        [PerRendererData] _MainTex ("Flame", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            sampler2D _MainTex;

            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                // The white orb stays still while waves travel up the leaded glass.
                float plume = smoothstep(.18, .94, uv.y);
                float wave = sin(_Time.y * 2.4 - uv.y * 5.5);
                float ripple = sin(_Time.y * 3.9 - uv.y * 9.5);
                uv.x -= plume * (.075 * wave + .02 * ripple);
                uv.y -= .012 * plume * ripple;
                half4 color = tex2D(_MainTex, saturate(uv));
                color.rgb *= 1 + .065 * plume * ripple;
                return color;
            }
            ENDCG
        }
    }
}
