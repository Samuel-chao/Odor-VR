Shader "OdorStudy/ArtStudy/IllustratedSky"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.38, 0.68, 0.87, 1)
        _Horizon ("Horizon", Color) = (0.81, 0.91, 0.87, 1)
        _CloudLight ("Cloud Light", Color) = (1, 0.985, 0.91, 1)
        _CloudShade ("Cloud Shade", Color) = (0.70, 0.83, 0.88, 1)
        _SkyRampHeight ("Height of Blue Sky", Range(0.25, 1)) = 0.72
        _CloudScale ("Cloud Scale", Range(0.5, 2)) = 1
        _CloudDensityShift ("Thin Cloud Layers", Range(-0.1, 0.1)) = 0
        _CloudFeather ("Cloud Edge Width", Range(0.025, 0.15)) = 0.11
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Zenith;
                half4 _Horizon;
                half4 _CloudLight;
                half4 _CloudShade;
                float _SkyRampHeight;
                float _CloudScale;
                float _CloudDensityShift;
                float _CloudFeather;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            float Hash(float2 coord)
            {
                float3 value = frac(coord.xyx * float3(0.1031, 0.1030, 0.0973));
                value += dot(value, value.yzx + 33.33);
                return frac((value.x + value.y) * value.z);
            }

            float Noise(float2 coord)
            {
                float2 cell = floor(coord);
                float2 weight = frac(coord);
                weight *= weight * (3.0 - 2.0 * weight);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), weight.x),
                            lerp(Hash(cell + float2(0, 1)), Hash(cell + float2(1, 1)), weight.x), weight.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 direction = normalize(input.direction);
                float elevation = saturate(direction.y);
                half3 sky = lerp(_Horizon.rgb, _Zenith.rgb, smoothstep(0.0, _SkyRampHeight, elevation));
                // A fixed cloud bank projected in world directions.
                float2 plane = direction.xz / max(direction.y + 0.36, 0.20);
                float2 position = plane * float2(2.2, 2.6) * _CloudScale + float2(4.82, 7.41);
                float density = Noise(position) * .65 + Noise(position * 2.04 + 7.2) * .24
                              + Noise(position * 4.13 + 2.7) * .11;
                float cloudEdge = .56 + _CloudDensityShift;
                float coverage = smoothstep(cloudEdge, cloudEdge + _CloudFeather, density)
                    * smoothstep(.04, .17, elevation);
                float lit = smoothstep(.57, .77, density + .14 * elevation - _CloudDensityShift);
                half3 clouds = lerp(_CloudShade.rgb, _CloudLight.rgb, lit);
                return half4(lerp(sky, clouds, coverage * .91), 1);
            }
            ENDHLSL
        }
    }
}
