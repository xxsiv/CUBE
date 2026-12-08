Shader "BlackSquare/ManifoldPortal"
{
    Properties
    {
        _MainTex ("Portal Render Texture", 2D) = "black" {}
        _EdgeColor ("Aperture Edge Glow", Color) = (0.75, 0.75, 0.75, 1)
        _FrameBaseColor ("Exit Frame Color", Color) = (0.04, 0.04, 0.04, 1)
        _FrameEdgeColor ("Exit Frame Edge Color", Color) = (0.38, 0.38, 0.38, 1)
        _EdgeWidth ("Edge Width", Range(0.0, 0.08)) = 0.014
        _ExitApertureScale ("Exit Aperture Scale (XY)", Vector) = (1, 1, 0, 0)
        _ViewingBackside ("Viewing Backside", Float) = 0
        _IsBoundary ("Is Invisible Boundary", Float) = 0
        _FadeAlpha ("Boundary Fade Alpha", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+1" }
        Cull Off
        ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float4 screenPos   : TEXCOORD0;
                float2 uv          : TEXCOORD1;
                float3 normalOS    : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _EdgeColor;
                half4 _FrameBaseColor;
                half4 _FrameEdgeColor;
                float _EdgeWidth;
                float4 _ExitApertureScale;
                float _ViewingBackside;
                float _IsBoundary;
                float _FadeAlpha;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.screenPos = ComputeScreenPos(OUT.positionHCS);
                OUT.uv = IN.uv;
                OUT.normalOS = IN.normalOS;
                OUT.fogFactor = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 0.0001);
                half4 portalCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, screenUV);

                if (_IsBoundary > 0.5)
                {
                    return half4(portalCol.rgb, _FadeAlpha);
                }

                // Side walls of the near-clip extruded box always sample the seamless portal view
                // so oblique crossings never flash a black border
                if (abs(IN.normalOS.z) < 0.5)
                {
                    return half4(portalCol.rgb, 1.0);
                }

                // Normalized distance from portal center (0 at center, 1 at entry frame edge)
                float2 centeredUV = abs(IN.uv - 0.5) * 2.0;
                float2 aperture = clamp(_ExitApertureScale.xy, 0.05, 1.0);

                // Regions outside the exit portal's projected aperture render the exit portal's frame
                if (centeredUV.x > aperture.x || centeredUV.y > aperture.y)
                {
                    float2 distToOuter = 1.0 - centeredUV;
                    float2 distToInner = abs(centeredUV - aperture);
                    float2 pw = max(fwidth(centeredUV), 0.0005);

                    float outerLine = 1.0 - smoothstep(pw.x * 1.0, pw.x * 2.2, min(distToOuter.x, distToOuter.y));
                    float innerLine = 1.0 - smoothstep(pw.x * 1.0, pw.x * 2.2, min(distToInner.x, distToInner.y));
                    float frameEdge = max(outerLine, innerLine);

                    half3 frameCol = lerp(_FrameBaseColor.rgb, _FrameEdgeColor.rgb, frameEdge);
                    frameCol = MixFog(frameCol, IN.fogFactor);
                    return half4(frameCol, 1.0);
                }

                // Crisp aperture rim (slightly softer on the backside for clear spatial orientation)
                float2 distToAperture = aperture - centeredUV;
                float minDist = min(distToAperture.x, distToAperture.y);
                float rimMask = 1.0 - smoothstep(0.0, _EdgeWidth * 2.0, minDist);
                float rimStrength = (_ViewingBackside > 0.5) ? 0.45 : 0.65;

                half3 finalCol = lerp(portalCol.rgb, _EdgeColor.rgb, rimMask * rimStrength);
                return half4(finalCol, 1.0);
            }
            ENDHLSL
        }
    }
}