Shader "AmblyoBye/Dichoptic Movie Unlit"
{
    Properties
    {
        _BlobClipping("BlobClipping", Range(0.0, 1.0)) = 0.5
        _BlobScale("BlobScale", Range(0.0, 15.0)) = 1.0
        _BlobOffset("BlobOffset", Vector) = (0.0, 0.0, 0.0, 0.0)
        _BlobStretch("BlobStretch", Vector) = (0.0, 0.0, 0.0, 0.0)
        _BlobColor("BlobColor", Color) = (0.63137257, 0.63137257, 0.63137257, 0.0)
        _Luminance("Luminance", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "UniversalMaterialType" = "Unlit"
            "IgnoreProjector" = "True"
        }

        LOD 100
        Cull Back

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Hashes.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _BlobClipping;
            float _BlobScale;
            float2 _BlobOffset;
            float2 _BlobStretch;
            float4 _BlobColor;
            float _Luminance;
        CBUFFER_END

        static const float DICHOPTIC_FEATHER_HALF_WIDTH = 0.05;
        static const float DICHOPTIC_OVERLAP = 0.01;

        struct DichopticAttributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct DichopticVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        float2 DichopticGradientDirection(float2 lattice)
        {
            float hash;
            Hash_LegacyMod_2_1_float(lattice, hash);
            return normalize(float2(hash - floor(hash + 0.5), abs(hash) - 0.5));
        }

        float DichopticGradientNoise(float2 uv, float scale)
        {
            float2 position = uv * scale;
            float2 lattice = floor(position);
            float2 fraction = frac(position);

            float d00 = dot(DichopticGradientDirection(lattice), fraction);
            float d01 = dot(DichopticGradientDirection(lattice + float2(0.0, 1.0)),
                fraction - float2(0.0, 1.0));
            float d10 = dot(DichopticGradientDirection(lattice + float2(1.0, 0.0)),
                fraction - float2(1.0, 0.0));
            float d11 = dot(DichopticGradientDirection(lattice + float2(1.0, 1.0)),
                fraction - float2(1.0, 1.0));

            fraction = fraction * fraction * fraction *
                (fraction * (fraction * 6.0 - 15.0) + 10.0);

            return lerp(lerp(d00, d01, fraction.y), lerp(d10, d11, fraction.y), fraction.x) + 0.5;
        }

        float DichopticEyeIndex()
        {
        #if defined(UNITY_SINGLE_PASS_STEREO) || defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
            return (float)unity_StereoEyeIndex;
        #else
            return 0.0;
        #endif
        }

        DichopticVaryings DichopticVertex(DichopticAttributes input)
        {
            DichopticVaryings output;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            output.uv = input.uv;
            return output;
        }

        float4 DichopticFragment(DichopticVaryings input) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

            float eyeIndex = DichopticEyeIndex();
            float threshold = 1.0 - _BlobClipping;
            float transitionCenter = lerp(
                threshold + DICHOPTIC_OVERLAP,
                threshold - DICHOPTIC_OVERLAP,
                eyeIndex);
            float lowerEdge = transitionCenter - DICHOPTIC_FEATHER_HALF_WIDTH;
            float upperEdge = transitionCenter + DICHOPTIC_FEATHER_HALF_WIDTH;

            float2 noiseUV = input.uv * _BlobStretch + _BlobOffset;
            float noise = DichopticGradientNoise(noiseUV, _BlobScale);
            float transition = smoothstep(lowerEdge, upperEdge, noise);
            float blobMask = 1.0 - distance(eyeIndex, transition);

            float backgroundAlpha = distance(eyeIndex, _BlobClipping) < 0.5
                ? 1.0 - _Luminance
                : 0.0;
            float alpha = lerp(backgroundAlpha, 1.0, blobMask);
            float3 color = _BlobColor.rgb * blobMask;

            return float4(color, alpha);
        }
        ENDHLSL

        Pass
        {
            Name "DichopticUnlit"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DichopticVertex
            #pragma fragment DichopticFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }
    }

    FallBack Off
}
