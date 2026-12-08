Shader "BlackSquare/WhiteFluidPlane"
{
    Properties
    {
        _BaseColor ("Fluid Base Color", Color) = (0.85, 0.85, 0.9, 1)
        _CrestColor ("Ripple Crest Color", Color) = (1, 1, 1, 1)
        _HDRIntensity ("Glow Intensity", Range(1.0, 6.0)) = 2.4
        _WaveScale ("Ripple Scale", Range(0.05, 2.0)) = 0.28
        _WaveSpeed ("Ripple Speed", Range(0.1, 4.0)) = 1.15
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+2" }
        Cull Off
        ZWrite On

        Pass
        {
            Name "WhiteFluidForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float  fogFactor   : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _CrestColor;
                float _HDRIntensity;
                float _WaveScale;
                float _WaveSpeed;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(OUT.positionWS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.positionWS.xz * _WaveScale;
                float t = _Time.y * _WaveSpeed;

                // Layered interference ripples for a stark, flowing white surface
                float w1 = sin(p.x * 1.3 + t) * cos(p.y * 1.1 - t * 0.8);
                float w2 = sin((p.x + p.y) * 0.85 - t * 1.35);
                float w3 = cos((p.x * 0.7 - p.y * 1.4) + t * 0.95);

                float ripple = saturate((w1 + w2 + w3) * 0.25 + 0.5);
                float crest = smoothstep(0.62, 0.95, ripple);

                half3 col = lerp(_BaseColor.rgb, _CrestColor.rgb, crest) * _HDRIntensity;
                col = MixFog(col, IN.fogFactor);

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}