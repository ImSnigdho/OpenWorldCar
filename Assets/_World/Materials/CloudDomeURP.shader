Shader "OpenWorldCar/CloudDomeURP"
{
    Properties
    {
        _BaseMap ("Seamless Cloud Noise (Tileable XY)", 2D) = "white" {}
        _BaseColor ("Cloud Tint", Color) = (1.06, 1.05, 1.04, 0.90)
        _UndersideColor ("Cloud Underside Tint", Color) = (0.72, 0.78, 0.87, 1.0)
        _CloudScale ("Sky Plane Scale", Float) = 0.24
        _Coverage ("Cloud Coverage", Range(0.1, 0.9)) = 0.46
        _Softness ("Edge Softness", Range(0.05, 0.6)) = 0.28
        _HorizonFadeStart ("Horizon Fade Start", Range(0.0, 0.25)) = 0.03
        _HorizonFadeEnd ("Horizon Fade End", Range(0.06, 0.5)) = 0.20
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-10"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CloudDomeSkyPlane"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _UndersideColor;
                float _CloudScale;
                half _Coverage;
                half _Softness;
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

            // Quintic smootherstep for ultra-clean cloud edge falloff with zero low-bit stepping
            half SmootherStep(half e0, half e1, half x)
            {
                half t = saturate((x - e0) / max(0.0001h, e1 - e0));
                return t * t * t * (t * (t * 6.0h - 15.0h) + 10.0h);
            }

            // Interleaved gradient noise for invisible screen-space anti-banding dithering at Night
            half InterleavedGradientNoise(float2 screenPos)
            {
                float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
                return (half)frac(magic.z * frac(dot(screenPos, magic.xy)));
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
                float3 dir = normalize(IN.positionWS - _WorldSpaceCameraPos);
                if (dir.y <= 0.001) return half4(0, 0, 0, 0);

                // Curved sky-plane projection: zero pole pinching, natural perspective toward horizon
                float2 skyUV = dir.xz / (max(dir.y, 0.0) + 0.18);
                float2 drift = _BaseMap_ST.zw;

                // Three rotated octaves eliminate any grid/boxy stepping even on dim Night wisps
                float2 rot1 = float2(skyUV.x * 0.7986 - skyUV.y * 0.6018, skyUV.x * 0.6018 + skyUV.y * 0.7986);
                float2 rot2 = float2(skyUV.x * 0.4226 + skyUV.y * 0.9063, -skyUV.x * 0.9063 + skyUV.y * 0.4226);

                float2 uvA = skyUV * _CloudScale + drift;
                float2 uvB = rot1  * (_CloudScale * 1.85) + drift * 1.35 + float2(0.37, 0.61);
                float2 uvC = rot2  * (_CloudScale * 3.40) + drift * 0.80 + float2(0.73, 0.19);

                half4 sA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvA);
                half4 sB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvB);
                half4 sC = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvC);

                half cumulus = sA.r * 0.64h + sB.r * 0.26h + sC.r * 0.10h;
                half cirrus  = sB.g * 0.55h + sA.g * 0.30h + sC.g * 0.15h;

                half cumMask = SmootherStep(_Coverage, _Coverage + _Softness, cumulus);
                half cirMask = SmootherStep(0.54h, 0.88h, cirrus) * 0.28h;
                half density = saturate(max(cumMask, cirMask));

                half lit = saturate(sA.b * 0.62h + sB.b * 0.28h + sC.b * 0.10h + (1.0h - cumMask) * 0.24h);
                half3 baseRgb = lerp(_UndersideColor.rgb * _BaseColor.rgb, _BaseColor.rgb, lit);

                // Anti-banding dither removes 8-bit quantization steps on dark Night clouds
                half dither = (InterleavedGradientNoise(IN.positionHCS.xy) - 0.5h) * (1.5h / 255.0h);
                baseRgb = max(half3(0, 0, 0), baseRgb + dither);

                half horizonFade = SmootherStep(_HorizonFadeStart, _HorizonFadeEnd, (half)dir.y);
                half finalAlpha = saturate(density * _BaseColor.a * horizonFade + dither * 0.5h);

                return half4(baseRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
