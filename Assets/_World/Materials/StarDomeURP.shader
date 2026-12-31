Shader "OpenWorldCar/StarDomeURP"
{
    Properties
    {
        _BaseColor ("Star Tint", Color) = (1, 1, 1, 1)
        _StarAlpha ("Star Alpha", Range(0, 1.5)) = 0.0
        _PrimaryDensity ("Primary Star Grid", Float) = 125.0
        _SecondaryDensity ("Fine Star Grid", Float) = 245.0
        _HorizonFadeStart ("Horizon Fade Start", Range(0.0, 0.3)) = 0.04
        _HorizonFadeEnd ("Horizon Fade End", Range(0.08, 0.5)) = 0.22
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-20"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "StarDomeProcedural3D"
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _StarAlpha;
                float _PrimaryDensity;
                float _SecondaryDensity;
                half _HorizonFadeStart;
                half _HorizonFadeEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
            };

            // Fast, deterministic 3D integer-cell hash -> [0, 1]^3 (zero UV seams, zero pole pinching)
            float3 Hash33(float3 p3)
            {
                p3 = frac(p3 * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yxz + 33.33);
                return frac((p3.xxy + p3.yxx) * p3.zyx);
            }

            half3 EvalStarLayer(float3 dir, float gridScale, float densityThreshold, float starRadius, float seedOffset)
            {
                float3 scaled = dir * gridScale;
                float3 cell = floor(scaled);
                float3 rnd = Hash33(cell + seedOffset);

                // Keep only a clean sparse subset of 3D surface voxels as stars
                if (rnd.x < densityThreshold) return half3(0, 0, 0);

                // Jitter star center inside the voxel, then project onto unit sphere for exact circular dots
                float3 starPos = cell + lerp(float3(0.22, 0.22, 0.22), float3(0.78, 0.78, 0.78), rnd);
                float3 starDir = normalize(starPos);
                float angDist = length(dir - starDir) * gridScale;

                // Razor-sharp pinpoint core with tiny soft anti-aliased halo
                half spot = (half)smoothstep(starRadius, starRadius * 0.12, angDist);
                if (spot <= 0.001h) return half3(0, 0, 0);

                // Varied brightness + gentle twinkle
                float mag01 = saturate((rnd.x - densityThreshold) / max(0.001, 1.0 - densityThreshold));
                half brightness = (half)(0.35 + 0.95 * mag01 * mag01);
                half twinkle = (half)(0.86 + 0.14 * sin(_Time.y * (1.8 + rnd.y * 3.2) + rnd.z * 31.4));

                // Subtle realistic star color temperature (cool sapphire-white, crisp white, warm pale gold)
                half3 tint = rnd.z < 0.35
                    ? half3(0.78h, 0.88h, 1.00h)
                    : (rnd.z < 0.75 ? half3(1.00h, 1.00h, 1.00h) : half3(1.00h, 0.93h, 0.80h));

                return tint * (spot * brightness * twinkle);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = pos.positionCS;
                OUT.positionWS  = pos.positionWS;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (_StarAlpha <= 0.001h) return half4(0, 0, 0, 0);

                float3 dir = normalize(IN.positionWS - _WorldSpaceCameraPos);
                if (dir.y <= 0.001) return half4(0, 0, 0, 0);

                half3 primary   = EvalStarLayer(dir, _PrimaryDensity,   0.925, 0.135, 11.7);
                half3 secondary = EvalStarLayer(dir, _SecondaryDensity, 0.910, 0.145, 73.3) * 0.58h;

                half horizonFade = smoothstep(_HorizonFadeStart, _HorizonFadeEnd, (half)dir.y);
                half3 col = (primary + secondary) * _BaseColor.rgb;
                half alpha = saturate(max(col.r, max(col.g, col.b))) * _BaseColor.a * _StarAlpha * horizonFade;

                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
