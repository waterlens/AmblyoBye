// The dichoptic filter: what it lays over one point of the picture for one eye. DichopticMovieUnlit.shader draws it in
// front of the movie and DichopticPreview.shader shows it in the therapy tab, so a change here changes both.
// Include the shader library of the render pipeline or UnityCG.cginc first.
#ifndef AMBLYOBYE_DICHOPTIC_CORE_INCLUDED
#define AMBLYOBYE_DICHOPTIC_CORE_INCLUDED

CBUFFER_START(UnityPerMaterial)
    float _BlobClipping;
    float _BlobScale;
    float2 _BlobOffset;
    float2 _BlobStretch;
    float4 _BlobColor;
    float _Luminance;
    float _BlobMorph;
    float2 _PrevBlobOffset;
    float _MasterFade;
CBUFFER_END

static const float DICHOPTIC_FEATHER_HALF_WIDTH = 0.05;
static const float DICHOPTIC_OVERLAP = 0.0;

// Hash_LegacyMod_2_1_float from the Core RP Library, copied because its file does not compile in a UI shader.
float DichopticHash(float2 i)
{
    i = i % 289;
    float x = float(34 * i.x + 1) * i.x % 289 + i.y;
    x = (34 * x + 1) * x % 289;
    return frac(x / 41) * 2 - 1;
}

float2 DichopticGradientDirection(float2 lattice)
{
    float hash = DichopticHash(lattice);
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

// The noise on its way from the previous blob pattern to the next one. Dividing by the length of the two weights keeps
// its contrast: a plain lerp is flatter half way, and an eye that sees little would then see almost nothing.
float DichopticMorph(float previousNoise, float nextNoise)
{
    float weight = smoothstep(0.0, 1.0, _BlobMorph);
    float contrast = sqrt(weight * weight + (1.0 - weight) * (1.0 - weight));
    return 0.5 + (lerp(previousNoise, nextNoise, weight) - 0.5) / contrast;
}

// Colour and opacity of the filter. Eye index 0 is the left eye, 1 the right eye.
float4 DichopticFilter(float2 uv, float eyeIndex)
{
    float threshold = 1.0 - _BlobClipping;
    float transitionCenter = lerp(
        threshold + DICHOPTIC_OVERLAP,
        threshold - DICHOPTIC_OVERLAP,
        eyeIndex);
    float lowerEdge = transitionCenter - DICHOPTIC_FEATHER_HALF_WIDTH;
    float upperEdge = transitionCenter + DICHOPTIC_FEATHER_HALF_WIDTH;

    float noise = DichopticGradientNoise(uv * _BlobStretch + _BlobOffset, _BlobScale);

    UNITY_BRANCH
    if (_BlobMorph < 1.0)
    {
        noise = DichopticMorph(DichopticGradientNoise(uv * _BlobStretch + _PrevBlobOffset, _BlobScale), noise);
    }

    float transition = smoothstep(lowerEdge, upperEdge, noise);
    float blobMask = 1.0 - distance(eyeIndex, transition);

    float backgroundAlpha = distance(eyeIndex, _BlobClipping) < 0.5
        ? 1.0 - _Luminance
        : 0.0;
    float alpha = lerp(backgroundAlpha, 1.0, blobMask);
    float3 color = _BlobColor.rgb * blobMask;

    return float4(color, alpha * _MasterFade);
}

#endif
