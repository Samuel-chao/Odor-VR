Shader "OdorStudy/ArtStudy/ToonEnvironment"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _TextureStrength("Texture Strength", Range(0, 1)) = 1
        _VertexColorStrength("Vertex Color Strength", Range(0, 1)) = 0
        [Toggle(_TOON_NORMALMAP)] _UseNormalMap("Use Normal Map", Float) = 0
        [Normal] _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Strength", Range(0, 2)) = 0.45
        _ShadeTint("Cool Shadow", Color) = (0.64, 0.70, 0.82, 1)
        _MiddleTint("Middle Tone", Color) = (0.86, 0.89, 0.88, 1)
        _LightTint("Warm Sun", Color) = (1.00, 0.97, 0.89, 1)
        _ShadeThreshold("Shadow Band Center", Range(0, 1)) = 0.30
        _LightThreshold("Sun Band Center", Range(0, 1)) = 0.67
        _BandSoftness("Band Transition Width", Range(0.005, 0.25)) = 0.052
        _DiffuseWrap("Diffuse Wrap", Range(0, 0.7)) = 0.30
        _SkyFill("Upward Fill", Range(0, 0.5)) = 0.12
        _SunColorInfluence("Scene Sun Color", Range(0, 1)) = 0.32
        _RimTint("Rim Tint", Color) = (0.92, 0.96, 0.83, 1)
        _RimStrength("Rim Strength", Range(0, 0.3)) = 0.075
        _RimThreshold("Rim Width", Range(0.2, 0.95)) = 0.69
        _SheenStrength("Sun Sheen", Range(0, 0.3)) = 0.055
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]
        ZWrite On

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _TextureStrength;
            half _VertexColorStrength;
            half4 _ShadeTint;
            half4 _MiddleTint;
            half4 _LightTint;
            half4 _RimTint;
            half _BumpScale;
            half _UseNormalMap;
            half _ShadeThreshold;
            half _LightThreshold;
            half _BandSoftness;
            half _DiffuseWrap;
            half _SkyFill;
            half _SunColorInfluence;
            half _RimStrength;
            half _RimThreshold;
            half _SheenStrength;
            half _Cull;
        CBUFFER_END

        struct PositionAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct DepthVaryings
        {
            float4 positionCS : SV_POSITION;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        half4 WriteDepth(DepthVaryings input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            return 0;
        }
        ENDHLSL

        Pass
        {
            Name "PaintedForward"
            Tags { "LightMode" = "UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex EnvironmentVertex
            #pragma fragment EnvironmentFragment
            #pragma shader_feature_local_fragment _TOON_NORMALMAP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct EnvironmentAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct EnvironmentVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half4 tangentWS : TEXCOORD3;
                half fog : TEXCOORD4;
                half3 color : TEXCOORD6;
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                float4 screenPosition : TEXCOORD5;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            EnvironmentVaryings EnvironmentVertex(EnvironmentAttributes input)
            {
                EnvironmentVaryings output = (EnvironmentVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.tangentWS = half4(TransformObjectToWorldDir(input.tangentOS.xyz, false),
                    input.tangentOS.w * GetOddNegativeScale());
                output.fog = ComputeFogFactor(position.positionCS.z);
                output.color = input.color.rgb;
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                output.screenPosition = position.positionNDC;
                #endif
                return output;
            }

            half3 MaterialNormal(EnvironmentVaryings input)
            {
                half3 normal = normalize(input.normalWS);
                #if defined(_TOON_NORMALMAP)
                // Custom scenery meshes may carry no tangent when they have no UV layout.
                float3 tangentWS = input.tangentWS.xyz - normal * dot(normal, input.tangentWS.xyz);
                if (dot(tangentWS, tangentWS) > 0.00001 && abs(input.tangentWS.w) > 0.5)
                {
                    tangentWS = normalize(tangentWS);
                    float3 bitangentWS = cross(normal, tangentWS) * input.tangentWS.w;
                    half3 mapped = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv),
                        _BumpScale);
                    normal = normalize(mapped.x * tangentWS + mapped.y * bitangentWS + mapped.z * normal);
                }
                #endif
                return normal;
            }

            half4 EnvironmentFragment(EnvironmentVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half3 normal = MaterialNormal(input);
                half3 view = SafeNormalize(GetWorldSpaceViewDir(input.positionWS));
                half3 textureColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half3 albedo = lerp(half3(1, 1, 1), textureColor, _TextureStrength) * _BaseColor.rgb;
                albedo *= lerp(half3(1, 1, 1), input.color, _VertexColorStrength);

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                float4 shadowCoord = input.screenPosition;
                #else
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                Light sun = GetMainLight(shadowCoord);
                half occlusion = saturate(sun.shadowAttenuation);
                half wrapped = saturate((dot(normal, sun.direction) + _DiffuseWrap) / (1.0h + _DiffuseWrap));
                half feather = max(0.005h, _BandSoftness);
                half middle = smoothstep(_ShadeThreshold - feather, _ShadeThreshold + feather, wrapped);
                half bright = smoothstep(_LightThreshold - feather, _LightThreshold + feather, wrapped);

                half3 tint = lerp(_ShadeTint.rgb, _MiddleTint.rgb, middle * occlusion);
                tint = lerp(tint, _LightTint.rgb, bright * occlusion);
                half3 neutral = half3(1.0h, 1.0h, 1.0h);
                tint *= lerp(neutral, min(sun.color, half3(1.25h, 1.25h, 1.25h)),
                    _SunColorInfluence * middle * occlusion);
                half sky = saturate(0.5h + 0.5h * normal.y);
                half3 shaded = albedo * tint * (1.0h + _SkyFill * (sky - 0.45h));

                // Keep the rim and specular strokes on lit edges so plant silhouettes do not glow.
                half rim = smoothstep(_RimThreshold - 0.07h, _RimThreshold + 0.07h,
                    1.0h - saturate(dot(normal, view)));
                half sheen = smoothstep(0.91h, 0.99h, saturate(dot(normal, SafeNormalize(view + sun.direction))));
                shaded += albedo * _RimTint.rgb * (_RimStrength * rim * middle * occlusion);
                shaded += _LightTint.rgb * (_SheenStrength * sheen * bright * occlusion);
                return half4(MixFog(shaded, input.fog), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex CastEnvironmentShadow
            #pragma fragment WriteDepth
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            DepthVaryings CastEnvironmentShadow(PositionAttributes input)
            {
                DepthVaryings output = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 world = TransformObjectToWorld(input.positionOS.xyz);
                float3 normal = TransformObjectToWorldNormal(input.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 direction = normalize(_LightPosition - world);
                #else
                float3 direction = _LightDirection;
                #endif
                float4 clip = TransformWorldToHClip(ApplyShadowBias(world, normal, direction));
                #if UNITY_REVERSED_Z
                clip.z = min(clip.z, UNITY_NEAR_CLIP_VALUE);
                #else
                clip.z = max(clip.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                output.positionCS = clip;
                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex EnvironmentDepth
            #pragma fragment WriteDepth
            #pragma multi_compile_instancing

            DepthVaryings EnvironmentDepth(PositionAttributes input)
            {
                DepthVaryings output = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
