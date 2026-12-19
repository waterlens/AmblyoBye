// The patches of the Gabor training as a picture on a page, from the same formulas as in the arena. Both eyes see it. For a
// RawImage with the default UV rect; _DegreesAcross is the width of the window in degrees of the arena.
Shader "AmblyoBye/UI/Gabor Preview"
{
    Properties
    {
        [PerRendererData] _MainTex ("Unused", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _Cpd ("Cycles per degree", Float) = 3
        _OrientationDeg ("Orientation (degrees, 0 = upright bars)", Float) = 0
        _FlankerLambda ("Distance of the flankers (wavelengths, 0 = none)", Float) = 3
        _TargetContrast ("Contrast of the target", Range(0, 1)) = 0.3
        _FlankerContrast ("Contrast of the flankers", Range(0, 1)) = 0.45
        _DegreesAcross ("Width of the window (degrees)", Float) = 6
        _Radius ("Corner Radius (canvas units)", Float) = 12

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255

        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "GaborCore.hlsl"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 position : TEXCOORD1;
                float4 mask : TEXCOORD2;
                nointerpolation uint seed : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;
            float _Cpd;
            float _OrientationDeg;
            float _FlankerLambda;
            float _TargetContrast;
            float _FlankerContrast;
            float _DegreesAcross;
            float _Radius;
            float4 _ClipRect;
            float _UIMaskSoftnessX;
            float _UIMaskSoftnessY;
            int _UIVertexColorAlwaysGammaSpace;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.position = v.vertex.xy;
                o.seed = GaborSeed(asuint(_Time.y), 0u);

                float2 pixelSize = o.vertex.w;
                pixelSize /= float2(1, 1) * abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 clampedRect = clamp(_ClipRect, -2e10, 2e10);
                o.mask = float4(v.vertex.xy * 2 - clampedRect.xy - clampedRect.zw,
                    0.25 / (0.25 * half2(_UIMaskSoftnessX, _UIMaskSoftnessY) + abs(pixelSize.xy)));

                if (_UIVertexColorAlwaysGammaSpace && !IsGammaSpace())
                {
                    v.color.rgb = UIGammaToLinear(v.color.rgb);
                }

                o.color = v.color * _Color;
                return o;
            }

            float RoundedCornerAlpha(float2 uv, float2 halfSize, float pixelSize)
            {
                float radius = clamp(_Radius, 0, min(halfSize.x, halfSize.y));
                float2 q = (abs(uv * 2 - 1) - 1) * halfSize + radius;
                float distanceToEdge = length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
                return saturate(0.5 - distanceToEdge / max(pixelSize, 1e-5));
            }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // UV runs from 0 to 1 across the window, so the change of position per change of UV is its size.
                float2 halfSize = 0.5 * fwidth(i.position) / max(fwidth(i.uv), 1e-8);
                float pixelSize = 0.5 * (length(ddx(i.position)) + length(ddy(i.position)));
                float degreesPerUnit = _DegreesAcross / (2 * halfSize.x);

                float angle = _OrientationDeg / GABOR_DEGREES_PER_RADIAN;
                float modulation = GaborModulation(
                    (i.uv * 2 - 1) * halfSize * degreesPerUnit,
                    float2(cos(angle), sin(angle)),
                    _Cpd,
                    _FlankerLambda / _Cpd,
                    _TargetContrast,
                    _FlankerContrast);

                // Seen from far away the bars get finer than the pixels. They fade then instead of showing a false pattern.
                modulation *= smoothstep(2.0, 3.0, 1.0 / (_Cpd * degreesPerUnit * pixelSize));

                float grey = GaborDither(GABOR_L0 * (1 + modulation), GaborNoise((uint2)i.vertex.xy, i.seed), GABOR_NOISE_SPREAD);
                float4 color = float4(grey, grey, grey, RoundedCornerAlpha(i.uv, halfSize, pixelSize)) * i.color;

                #ifdef UNITY_UI_CLIP_RECT
                half2 m = saturate((_ClipRect.zw - _ClipRect.xy - abs(i.mask.xy)) * i.mask.zw);
                color.a *= m.x * m.y;
                #endif

                color.rgb *= color.a;
                return color;
            }
            ENDCG
        }
    }
}
