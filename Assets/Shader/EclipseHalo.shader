Shader "BlackSquare/EclipseHalo"
{
    Properties
    {
        _GlowColor ("Corona Color", Color) = (1, 1, 1, 1)
        _Intensity ("HDR Intensity", Range(0.5, 8.0)) = 3.2
        _Falloff ("Corona Falloff", Range(1.0, 8.0)) = 3.5
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-1" }
        Blend One One
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _GlowColor;
                float _Intensity;
                float _Falloff;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 centered = (IN.uv - 0.5) * 2.0;
                float dist = length(centered);
                float corona = pow(saturate(1.0 - dist), _Falloff);
                return half4(_GlowColor.rgb * corona * _Intensity, 1.0);
            }
            ENDHLSL
        }
    }
}