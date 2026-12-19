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
        _PrevBlobOffset("PrevBlobOffset", Vector) = (0.0, 0.0, 0.0, 0.0)
        _BlobMorph("BlobMorph", Range(0.0, 1.0)) = 1.0
        _MasterFade("MasterFade", Range(0.0, 1.0)) = 1.0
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
        #include "DichopticCore.hlsl"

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

            return DichopticFilter(input.uv, DichopticEyeIndex());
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
