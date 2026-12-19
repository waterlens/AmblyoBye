// What one eye sees of the movie: the picture with the filter of DichopticMovieUnlit.shader on top. _PreviewEye alone
// chooses the eye; the window itself is shown to both eyes of the viewer. For a RawImage with the default UV rect.
Shader "AmblyoBye/UI/Dichoptic Preview"
{
    Properties
    {
        [PerRendererData] _MainTex ("Picture", 2D) = "black" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _PreviewEye ("Eye (0 = left, 1 = right)", Float) = 0
        _CornerRadius ("Corner Radius (canvas units)", Float) = 12

        _BlobClipping("BlobClipping", Range(0.0, 1.0)) = 0.5
        _BlobScale("BlobScale", Range(0.0, 15.0)) = 1.0
        _BlobOffset("BlobOffset", Vector) = (0.0, 0.0, 0.0, 0.0)
        _BlobStretch("BlobStretch", Vector) = (1.8, 1.0, 0.0, 0.0)
        _BlobColor("BlobColor", Color) = (0.63137257, 0.63137257, 0.63137257, 0.0)
        _Luminance("Luminance", Range(0.0, 1.0)) = 1.0
        _PrevBlobOffset("PrevBlobOffset", Vector) = (0.0, 0.0, 0.0, 0.0)
        _BlobMorph("BlobMorph", Range(0.0, 1.0)) = 1.0
        _MasterFade("MasterFade", Range(0.0, 1.0)) = 1.0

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
            #pragma target 3.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "DichopticCore.hlsl"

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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            half4 _Color;
            float _PreviewEye;
            float _CornerRadius;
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

            // The movie has no mipmaps and is several times larger than the window. One sample per pixel would shimmer.
            float3 SamplePicture(float2 uv)
            {
                float2 x = ddx(uv);
                float2 y = ddy(uv);
                return 0.25 * (tex2D(_MainTex, uv + 0.125 * x + 0.375 * y).rgb
                    + tex2D(_MainTex, uv + 0.375 * x - 0.125 * y).rgb
                    + tex2D(_MainTex, uv - 0.125 * x - 0.375 * y).rgb
                    + tex2D(_MainTex, uv - 0.375 * x + 0.125 * y).rgb);
            }

            // UV runs from 0 to 1 across the window, so the change of position per change of UV is its size.
            float RoundedCornerAlpha(float2 uv, float2 position)
            {
                float2 halfSize = 0.5 * fwidth(position) / max(fwidth(uv), 1e-8);
                float radius = clamp(_CornerRadius, 0, min(halfSize.x, halfSize.y));
                float2 q = (abs(uv * 2 - 1) - 1) * halfSize + radius;
                float distanceToEdge = length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
                float pixelSize = 0.5 * (length(ddx(position)) + length(ddy(position)));
                return saturate(0.5 - distanceToEdge / max(pixelSize, 1e-5));
            }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // The same blending as in front of the movie, in linear space.
                float4 blobs = DichopticFilter(i.uv, _PreviewEye);
                float4 color = float4(lerp(SamplePicture(i.uv), blobs.rgb, blobs.a), 1) * i.color;
                color.a *= RoundedCornerAlpha(i.uv, i.position);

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
