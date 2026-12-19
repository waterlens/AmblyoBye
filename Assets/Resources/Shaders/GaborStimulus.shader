// The arena of the Gabor training. Without the keyword: the plane with the patches and the fixation lines, for a flat mesh
// in metres whose centre is _Distance away from the head. With GABOR_DOME: the same grey and nothing else, for what
// surrounds it. Both write the same dithered grey, so that an eye that gets no pattern cannot tell the plane from the dome.
Shader "AmblyoBye/Gabor Stimulus"
{
    Properties
    {
        _Distance("Distance of the plane (metres)", Float) = 2.0
        _Axis("Cosine and sine of the orientation", Vector) = (1.0, 0.0, 0.0, 0.0)
        _Cpd("Cycles per degree", Float) = 3.0
        _FlankerDistance("Distance of the flankers (degrees, 0 = none)", Float) = 1.0
        _TargetContrast("Contrast of the target", Float) = 0.0
        _FlankerContrast("Contrast of the flankers", Float) = 0.0
        _FixationRadius("Where the fixation lines begin (degrees)", Float) = 1.8
        _FixationStrength("Strength of the fixation lines", Float) = 0.0
        _EyeWeights("Left and right eye see the pattern", Vector) = (1.0, 1.0, 0.0, 0.0)
        _Frame("Number of the frame", Float) = 0.0
        _PlainNoise("Noise of Allard and Faubert (1, only for comparisons)", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Background"
            "Queue" = "Background"
            "UniversalMaterialType" = "Unlit"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "GaborStimulus"
            Tags { "LightMode" = "UniversalForward" }

            Blend Off
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex GaborVertex
            #pragma fragment GaborFragment
            #pragma multi_compile_instancing
            // Not shader_feature: no material asset uses the keyword, so the build would leave the dome out.
            #pragma multi_compile_local _ GABOR_DOME

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "GaborCore.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Distance;
                float4 _Axis;
                float _Cpd;
                float _FlankerDistance;
                float _TargetContrast;
                float _FlankerContrast;
                float _FixationRadius;
                float _FixationStrength;
                float4 _EyeWeights;
                float _Frame;
                float _PlainNoise;
            CBUFFER_END

            struct GaborAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct GaborVaryings
            {
                float4 positionCS : SV_POSITION;
                // What depends on the eye comes from the vertices and is not interpolated. The eye index of the fragment stage is
                // an interpolated 1.0 cut to a whole number, and a pixel where it became 0 would show the pattern to the wrong eye.
                nointerpolation uint seed : TEXCOORD0;
            #if !defined(GABOR_DOME)
                nointerpolation float weight : TEXCOORD1;
                float2 tangent : TEXCOORD2;
            #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            GaborVaryings GaborVertex(GaborAttributes input)
            {
                GaborVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

            #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                uint eyeIndex = (uint)unity_StereoEyeIndex;
                float weight = eyeIndex == 0u ? _EyeWeights.x : _EyeWeights.y;
            #else
                // One picture for everybody, as in the Editor: it shows what the trained eye sees.
                uint eyeIndex = 0u;
                float weight = max(_EyeWeights.x, _EyeWeights.y);
            #endif

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.seed = GaborSeed((uint)_Frame, eyeIndex);
            #if !defined(GABOR_DOME)
                output.weight = weight;
                output.tangent = input.positionOS.xy / _Distance;
            #endif
                return output;
            }

            float4 GaborFragment(GaborVaryings input) : SV_Target
            {
                float modulation = 0.0;

            #if !defined(GABOR_DOME)
                float2 degrees = GaborToDegrees(input.tangent);
                float pixel = 0.5 * (length(ddx(degrees)) + length(ddy(degrees)));
                modulation = input.weight * (
                    GaborModulation(degrees, _Axis.xy, _Cpd, _FlankerDistance, _TargetContrast, _FlankerContrast)
                    + GABOR_FIXATION_CONTRAST * _FixationStrength * GaborFixation(degrees, _FixationRadius, pixel));
            #endif

                float2 noise = GaborNoise((uint2)input.positionCS.xy, input.seed);
                // Nothing in a release build writes _PlainNoise.
                float spread = _PlainNoise > 0.5 ? 0.0 : GABOR_NOISE_SPREAD;
                float grey = GaborDither(GABOR_L0 * (1.0 + modulation), noise, spread);
                return float4(grey, grey, grey, 1.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
