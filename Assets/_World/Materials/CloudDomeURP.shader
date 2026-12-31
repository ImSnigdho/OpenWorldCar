Shader "OpenWorldCar/CloudDomeURP"
{
    Properties
    {
        _BaseMap ("Seamless Cloud Noise (Tileable XY)", 2D) = "white" {}
        _BaseColor ("Cloud Tint", Color) = (1.06, 1.05, 1.04, 0.90)
        _UndersideColor ("Cloud Underside Tint", Color) = (0.72, 0.78, 0.87, 1.0)
        _CloudScale ("Sky Plane Scale", Float) = 0.24
        _Coverage ("Cloud Coverage", Range(0.1, 0.9)) = 0.48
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
                // Pure view-direction shading: zero UV pole pinching, zero dome parallax
                float3 dir = normalize(IN.positionWS - _WorldSpaceCameraPos);
                if (dir.y <= 0.001) return half4(0, 0, 0, 0);

                // Curved sky-plane projection: natural perspective receding cleanly toward horizon
                float2 skyUV = dir.xz / (max(dir.y, 0.0) + 0.18);
                float2 drift = _BaseMap_ST.zw;

                // Rotate second octave by ~37 deg to eliminate any axis-aligned grid artifacts overhead
                float2 rotSky = float2(skyUV.x * 0.7986 - skyUV.y * 0.6018, skyUV.x * 0.6018 + skyUV.y * 0.7986);

                float2 uvA = skyUV  * _CloudScale + drift;
                float2 uvB = rotSky * (_CloudScale * 1.85) + drift * 1.35 + float2(0.37, 0.61);

                half4 sA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvA);
                half4 sB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvB);

                // R = smooth FBM cumulus density, G = wispy cirrus detail, B = directional top-lit shading
                half cumulus = sA.r * 0.72h + sB.r * 0.28h;
                half cirrus  = sB.g * 0.65h + sA.g * 0.35h;

                half cumMask = smoothstep(_Coverage, _Coverage + _Softness, cumulus);
                half cirMask = smoothstep(0.56h, 0.86h, cirrus) * 0.32h;
                half density = saturate(max(cumMask, cirMask));

                // Sunlit bright tops + soft blue-grey undersides modulated by _BaseColor (TimeOfDayController)
                half lit = saturate(sA.b * 0.65h + sB.b * 0.35h + (1.0h - cumMask) * 0.25h);
                half3 baseRgb = lerp(_UndersideColor.rgb * _BaseColor.rgb, _BaseColor.rgb, lit);

                // Soft horizon fade so clouds dissolve seamlessly into the sky haze
                half horizonFade = smoothstep(_HorizonFadeStart, _HorizonFadeEnd, (half)dir.y);
                half finalAlpha = density * _BaseColor.a * horizonFade;

                return half4(baseRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
