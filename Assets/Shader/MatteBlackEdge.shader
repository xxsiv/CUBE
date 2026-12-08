Shader "BlackSquare/MatteBlackEdge"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.04, 0.04, 0.04, 1)
        _EdgeColor ("Edge Highlight Color", Color) = (0.38, 0.38, 0.38, 1)
        _EdgeThickness ("Edge Thickness (px)", Range(0.5, 3.0)) = 1.25
        _LightTint ("Subtle Face Shading", Range(0.0, 0.25)) = 0.08
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Off

        Pass
        {
            Name "ForwardUnlitEdge"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR; // r=-U, g=+U, b=-V, a=+V (1 = hide shared edge)
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float2 uv          : TEXCOORD1;
                float4 edgeHide    : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _EdgeColor;
                float _EdgeThickness;
                float _LightTint;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.edgeHide = IN.color;
                OUT.fogFactor = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
                // Sliced backfaces inside a portal's oblique clip plane render solid matte black
                float front = IS_FRONT_VFACE(isFrontFace, 1.0, 0.0);
                if (front < 0.5)
                {
                    half3 backCol = MixFog(_BaseColor.rgb, IN.fogFactor);
                    return half4(backCol, 1.0);
                }

                Light mainLight = GetMainLight();
                float ndotl = saturate(dot(normalize(IN.normalWS), normalize(mainLight.direction)));
                half3 faceColor = _BaseColor.rgb + (ndotl * _LightTint);

                float2 pw = max(fwidth(IN.uv), 0.0001);
                float2 lineW = pw * _EdgeThickness;

                float eLeft   = (1.0 - smoothstep(lineW.x - pw.x * 0.5, lineW.x + pw.x * 0.5, IN.uv.x))       * (1.0 - IN.edgeHide.r);
                float eRight  = (1.0 - smoothstep(lineW.x - pw.x * 0.5, lineW.x + pw.x * 0.5, 1.0 - IN.uv.x)) * (1.0 - IN.edgeHide.g);
                float eBottom = (1.0 - smoothstep(lineW.y - pw.y * 0.5, lineW.y + pw.y * 0.5, IN.uv.y))       * (1.0 - IN.edgeHide.b);
                float eTop    = (1.0 - smoothstep(lineW.y - pw.y * 0.5, lineW.y + pw.y * 0.5, 1.0 - IN.uv.y)) * (1.0 - IN.edgeHide.a);

                float edgeMask = max(max(eLeft, eRight), max(eBottom, eTop));

                half3 col = lerp(faceColor, _EdgeColor.rgb, edgeMask);
                col = MixFog(col, IN.fogFactor);

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}