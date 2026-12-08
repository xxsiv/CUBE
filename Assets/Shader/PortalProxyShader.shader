Shader "BlackSquare/PortalProxyClip"
{
    Properties
    {
        _BaseMap ("Albedo Texture", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _ClipPlane ("World Clip Plane (xyz = normal, w = -dot(n, p))", Vector) = (0, 1, 0, 10000)
        _LightTint ("Directional Shading", Range(0.0, 1.0)) = 0.45
        _AmbientFloor ("Minimum Ambient", Range(0.0, 1.0)) = 0.35
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Off

        Pass
        {
            Name "PortalProxyForward"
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
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float2 uv          : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                float4 _ClipPlane;
                float  _LightTint;
                float  _AmbientFloor;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
                // Oblique world-space plane clip at the exit portal aperture
                float signedDist = dot(IN.positionWS, _ClipPlane.xyz) + _ClipPlane.w;
                clip(signedDist);

                // Interior cross-section backfaces render solid black so the cut looks solid
                float front = IS_FRONT_VFACE(isFrontFace, 1.0, 0.0);
                if (front < 0.5)
                {
                    half3 cutCol = MixFog(half3(0.02, 0.02, 0.02), IN.fogFactor);
                    return half4(cutCol, 1.0);
                }

                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;
                Light mainLight = GetMainLight();
                float ndotl = saturate(dot(normalize(IN.normalWS), normalize(mainLight.direction)));
                float shade = lerp(_AmbientFloor, 1.0, ndotl * _LightTint + (1.0 - _LightTint));

                half3 col = texCol.rgb * shade;
                col = MixFog(col, IN.fogFactor);

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}