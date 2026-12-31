Shader "OpenWorldCar/RiverWaterURP"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.24, 0.46, 0.49, 0.80)
        _DeepColor ("Deep Color", Color) = (0.10, 0.25, 0.36, 0.95)
        _FoamColor ("Shore Foam Color", Color) = (0.94, 0.96, 0.98, 1.0)
        _UnderwaterSkyTint ("Underwater Snell Window Tint", Color) = (0.62, 0.86, 0.90, 1.0)
        _UnderwaterRimColor ("Underwater Total-Reflection Rim", Color) = (0.05, 0.19, 0.24, 1.0)
        _BumpMap ("Ripple Normal Map", 2D) = "bump" {}
        _NormalTiling ("Normal Tiling", Float) = 1.15
        _NormalStrength ("Normal Strength", Range(0.05, 1.5)) = 0.32
        _FlowSpeed ("Flow Speed", Range(0.0, 2.0)) = 0.26
        _MaxDepth ("Baked Max Depth (m)", Float) = 6.5
        _ShoreFadeDepth ("Shore Alpha Fade Depth (m)", Range(0.05, 1.5)) = 0.58
        _FoamDepth ("Foam Depth Threshold (m)", Range(0.05, 1.5)) = 0.52
        _FoamStrength ("Foam Strength", Range(0.0, 1.0)) = 0.48
        _FresnelPower ("Fresnel Power", Range(1.0, 8.0)) = 3.6
        _ReflectionStrength ("Reflection Strength", Range(0.0, 1.5)) = 0.90
        _SpecularPower ("Sun Specular Power", Range(16.0, 512.0)) = 220.0
        _SpecularIntensity ("Sun Specular Intensity", Range(0.0, 4.0)) = 1.25
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "RiverForwardDoubleSided"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                half4 _UnderwaterSkyTint;
                half4 _UnderwaterRimColor;
                float4 _BumpMap_ST;
                float _NormalTiling;
                half _NormalStrength;
                float _FlowSpeed;
                half _MaxDepth;
                half _ShoreFadeDepth;
                half _FoamDepth;
                half _FoamStrength;
                half _FresnelPower;
                half _ReflectionStrength;
                half _SpecularPower;
                half _SpecularIntensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float2 uv          : TEXCOORD1;
                float3 tangentWS   : TEXCOORD2;
                float3 bitangentWS : TEXCOORD3;
                float3 normalWS    : TEXCOORD4;
                half   depth01     : TEXCOORD5;
                half   fogFactor   : TEXCOORD6;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.uv          = IN.uv;
                OUT.tangentWS   = normInputs.tangentWS;
                OUT.bitangentWS = normInputs.bitangentWS;
                OUT.normalWS    = normInputs.normalWS;
                OUT.depth01     = IN.color.r;
                OUT.fogFactor   = (half)ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                half depth01 = saturate(IN.depth01);
                half depthMeters = depth01 * _MaxDepth;

                // Non-harmonic multi-angle scrolling ripples (37 deg rotation + 1.0 : 1.73 prime ratio + subtle broad swell)
                // Completely eliminates checkerboard tiling across wide calm sheets like Pine Lake & South Ocean!
                float t = _Time.y * _FlowSpeed;
                float2 baseUV = IN.uv * _NormalTiling;
                float2 uv1 = baseUV + float2(t * 0.08, -t);

                // Rotate layer 2 by 37 degrees (cos=0.7986, sin=0.6018) at prime-ratio scale 1.73
                const float c37 = 0.7986355;
                const float s37 = 0.6018150;
                float2 rotUV2 = float2(baseUV.x * c37 - baseUV.y * s37, baseUV.x * s37 + baseUV.y * c37);
                float2 uv2 = rotUV2 * 1.73 + float2(-t * 0.13 + 0.37, -t * 0.69 + 0.19);

                // Broad slow organic swell rotated -23 degrees (cos=0.9205, sin=-0.3907) at scale 0.41
                const float c23 = 0.9205049;
                const float s23 = -0.3907311;
                float2 rotUV3 = float2(baseUV.x * c23 - baseUV.y * s23, baseUV.x * s23 + baseUV.y * c23);
                float2 uv3 = rotUV3 * 0.41 + float2(t * 0.05 + 0.61, -t * 0.29 + 0.43);

                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv1), _NormalStrength * 0.78h);
                half3 n2Raw = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv2), _NormalStrength * 0.68h);
                half3 n3Raw = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv3), _NormalStrength * 0.45h);

                // Rotate sampled XY normals back into mesh tangent space for physically accurate reflections & sun glint
                half2 n2xy = half2(n2Raw.x * (half)c37 + n2Raw.y * (half)s37, -n2Raw.x * (half)s37 + n2Raw.y * (half)c37);
                half2 n3xy = half2(n3Raw.x * (half)c23 + n3Raw.y * (half)s23, -n3Raw.x * (half)s23 + n3Raw.y * (half)c23);
                half3 n2 = half3(n2xy, n2Raw.z);
                half3 normalTS = normalize(half3(n1.xy + n2xy + n3xy, n1.z * n2Raw.z));

                half3x3 tbn = half3x3(normalize(IN.tangentWS), normalize(IN.bitangentWS), normalize(IN.normalWS));
                half3 normalWS = normalize(mul(normalTS, tbn));

                half3 viewDirWS = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                half3 lightDir = normalize(mainLight.direction);

                // =========================================================================
                // UNDERWATER CEILING VIEW (looking UP at surface from below, 1 draw call)
                // =========================================================================
                if (!isFrontFace)
                {
                    // Flip normal downward toward the submerged camera
                    half3 uwNormal = normalize(half3(-normalWS.x * 1.35h, -abs(normalWS.y), -normalWS.z * 1.35h));
                    half NdotV_uw = saturate(dot(uwNormal, viewDirWS));

                    // Snell's window: bright refracted sky & sun glow overhead inside critical angle
                    half snellWindow = smoothstep(0.26h, 0.76h, NdotV_uw);

                    // Sample sky/probe upward through distorted wave ripples
                    half3 refractedSkyDir = normalize(half3(-viewDirWS.x + normalWS.x * 0.45h, max(0.25h, -viewDirWS.y + 0.35h), -viewDirWS.z + normalWS.z * 0.45h));
                    half4 encodedSky = SAMPLE_TEXTURECUBE(unity_SpecCube0, samplerunity_SpecCube0, refractedSkyDir);
                    half3 skyGlow = DecodeHDREnvironment(encodedSky, unity_SpecCube0_HDR) * _UnderwaterSkyTint.rgb;

                    // Shimmering sun caustic sparkle transmitted through the ripple ceiling
                    half sunTransmit = pow(saturate(dot(-viewDirWS, normalize(lightDir + normalWS * 0.35h))), 24.0h);
                    half3 sunGlint = mainLight.color * (sunTransmit * 1.45h + 0.18h) * snellWindow;

                    // Scale rim brightness slightly by main light luminance so night stays dark & moody
                    half lightLum = saturate(dot(mainLight.color, half3(0.3h, 0.59h, 0.11h)) * 0.45h + 0.25h);
                    half3 rimCol = _UnderwaterRimColor.rgb * lightLum;

                    half3 uwColor = lerp(rimCol, skyGlow + sunGlint, snellWindow);
                    half shoreEdge = smoothstep(0.0h, 0.25h, depthMeters);
                    half uwAlpha = saturate(lerp(0.94h, 0.78h, snellWindow) * shoreEdge);

                    // Blend smoothly into RenderSettings underwater fog near edges/distance
                    uwColor = MixFog(uwColor, IN.fogFactor);
                    return half4(uwColor, uwAlpha);
                }

                // =========================================================================
                // ABOVE-WATER VIEW (exact polished ripples, depth tint, foam & reflections)
                // =========================================================================
                half NdotV = saturate(dot(normalWS, viewDirWS));
                half depthGrad = smoothstep(0.0h, 0.72h, depth01);
                half3 waterBody = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthGrad);

                half NdotL = saturate(dot(normalWS, lightDir));
                waterBody *= lerp(0.58h, 1.08h, NdotL);

                half3 halfDir = normalize(lightDir + viewDirWS);
                half spec = pow(saturate(dot(normalWS, halfDir)), _SpecularPower) * _SpecularIntensity;
                half3 sunSparkle = mainLight.color * spec;

                half3 reflectDir = reflect(-viewDirWS, normalWS);
                half4 encodedRefl = SAMPLE_TEXTURECUBE(unity_SpecCube0, samplerunity_SpecCube0, reflectDir);
                half3 envRefl = DecodeHDREnvironment(encodedRefl, unity_SpecCube0_HDR);
                half fresnel = pow(1.0h - NdotV, _FresnelPower);
                half reflFactor = saturate(lerp(0.14h, 0.90h, fresnel) * _ReflectionStrength);

                half3 color = lerp(waterBody, envRefl, reflFactor) + sunSparkle;

                half waveBreakup = saturate(0.5h + (n1.x - n2.y) * 1.45h + sin(IN.uv.y * 14.0 - _Time.y * 2.2) * 0.18h);
                half foamBand = (1.0h - smoothstep(0.02h, _FoamDepth, depthMeters)) * smoothstep(0.0h, 0.10h, depthMeters);
                half foamMask = smoothstep(0.36h, 0.72h, foamBand * (0.55h + waveBreakup * 0.85h)) * _FoamStrength;
                half3 litFoam = _FoamColor.rgb * lerp(0.70h, 1.05h, NdotL);
                color = lerp(color, litFoam, foamMask);

                half bodyAlpha = lerp(_ShallowColor.a, _DeepColor.a, depthGrad);
                half shoreFade = smoothstep(0.0h, _ShoreFadeDepth, depthMeters);
                half finalAlpha = saturate(max(bodyAlpha, foamMask * 0.92h) * shoreFade);

                color = MixFog(color, IN.fogFactor);
                return half4(color, finalAlpha);
            }
            ENDHLSL
        }
    }
}
