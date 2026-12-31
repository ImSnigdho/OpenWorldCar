Shader "OpenWorldCar/RiverWaterURP"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.28, 0.72, 0.70, 0.84)
        _DeepColor ("Deep Color", Color) = (0.08, 0.23, 0.34, 0.96)
        _FoamColor ("Shore Foam Color", Color) = (0.94, 0.96, 0.98, 1.0)
        _BumpMap ("Ripple Normal Map", 2D) = "bump" {}
        _NormalTiling ("Normal Tiling", Float) = 1.15
        _NormalStrength ("Normal Strength", Range(0.05, 1.5)) = 0.55
        _FlowSpeed ("Flow Speed", Range(0.0, 2.0)) = 0.28
        _MaxDepth ("Baked Max Depth (m)", Float) = 6.5
        _ShoreFadeDepth ("Shore Alpha Fade Depth (m)", Range(0.05, 1.5)) = 0.32
        _FoamDepth ("Foam Depth Threshold (m)", Range(0.05, 1.5)) = 0.55
        _FoamStrength ("Foam Strength", Range(0.0, 1.0)) = 0.62
        _FresnelPower ("Fresnel Power", Range(1.0, 8.0)) = 3.6
        _ReflectionStrength ("Reflection Strength", Range(0.0, 1.5)) = 0.92
        _SpecularPower ("Sun Specular Power", Range(16.0, 512.0)) = 180.0
        _SpecularIntensity ("Sun Specular Intensity", Range(0.0, 4.0)) = 1.65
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
            Name "RiverForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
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

            half4 frag(Varyings IN) : SV_Target
            {
                // Local depth in meters from baked vertex color R (zero _CameraDepthTexture cost)
                half depth01 = saturate(IN.depth01);
                half depthMeters = depth01 * _MaxDepth;

                // Dual counter-scrolling ripple normals flowing downstream along +V
                float t = _Time.y * _FlowSpeed;
                float2 uv1 = IN.uv * _NormalTiling + float2(t * 0.08, -t);
                float2 uv2 = IN.uv * (_NormalTiling * 1.43) + float2(-t * 0.11 + 0.37, -t * 0.74 + 0.19);

                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv1), _NormalStrength);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv2), _NormalStrength * 0.85h);
                half3 normalTS = normalize(half3(n1.xy + n2.xy, n1.z * n2.z));

                half3x3 tbn = half3x3(normalize(IN.tangentWS), normalize(IN.bitangentWS), normalize(IN.normalWS));
                half3 normalWS = normalize(mul(normalTS, tbn));

                half3 viewDirWS = normalize(GetWorldSpaceViewDir(IN.positionWS));
                half NdotV = saturate(dot(normalWS, viewDirWS));

                // Shallow turquoise-teal -> rich deep slate-blue body color
                half depthGrad = smoothstep(0.0h, 0.72h, depth01);
                half3 waterBody = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthGrad);

                // Main directional light diffuse + crisp golden sun sparkle
                Light mainLight = GetMainLight();
                half3 lightDir = normalize(mainLight.direction);
                half NdotL = saturate(dot(normalWS, lightDir));
                waterBody *= lerp(0.58h, 1.08h, NdotL);

                half3 halfDir = normalize(lightDir + viewDirWS);
                half spec = pow(saturate(dot(normalWS, halfDir)), _SpecularPower) * _SpecularIntensity;
                half3 sunSparkle = mainLight.color * spec;

                // Fresnel reflection sampling ValleyReflectionProbe / Skybox cubemap
                half3 reflectDir = reflect(-viewDirWS, normalWS);
                half4 encodedRefl = SAMPLE_TEXTURECUBE(unity_SpecCube0, samplerunity_SpecCube0, reflectDir);
                half3 envRefl = DecodeHDREnvironment(encodedRefl, unity_SpecCube0_HDR);
                half fresnel = pow(1.0h - NdotV, _FresnelPower);
                half reflFactor = saturate(lerp(0.14h, 0.90h, fresnel) * _ReflectionStrength);

                half3 color = lerp(waterBody, envRefl, reflFactor) + sunSparkle;

                // Subtle animated organic shoreline foam (broken up by ripple normals so never a rigid stripe)
                half waveBreakup = saturate(0.5h + (n1.x - n2.y) * 1.45h + sin(IN.uv.y * 14.0 - _Time.y * 2.2) * 0.18h);
                half foamBand = (1.0h - smoothstep(0.02h, _FoamDepth, depthMeters)) * smoothstep(0.0h, 0.10h, depthMeters);
                half foamMask = smoothstep(0.36h, 0.72h, foamBand * (0.55h + waveBreakup * 0.85h)) * _FoamStrength;
                half3 litFoam = _FoamColor.rgb * lerp(0.70h, 1.05h, NdotL);
                color = lerp(color, litFoam, foamMask);

                // Smooth shoreline alpha fade into sand (eliminates hard mesh seam)
                half bodyAlpha = lerp(_ShallowColor.a, _DeepColor.a, depthGrad);
                half shoreFade = smoothstep(0.0h, _ShoreFadeDepth, depthMeters);
                half finalAlpha = saturate(max(bodyAlpha, foamMask * 0.92h) * shoreFade);

                // Distance fog integration
                color = MixFog(color, IN.fogFactor);

                return half4(color, finalAlpha);
            }
            ENDHLSL
        }
    }
}
