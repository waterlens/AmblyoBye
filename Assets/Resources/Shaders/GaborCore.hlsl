// The Gabor patches of the perceptual training: what one point of the visual field looks like, in degrees of visual angle,
// and how that luminance gets onto 8 bits without bias. GaborStimulus.shader draws it in the arena and GaborPreview.shader
// shows it on the training page, so a change here changes both.
// Full precision everywhere: the faintest pattern is 0.15 % of the grey, and "half" knows nothing that small.
#ifndef AMBLYOBYE_GABOR_CORE_INCLUDED
#define AMBLYOBYE_GABOR_CORE_INCLUDED

#define GABOR_L0 0.214              // linear luminance of the grey, sRGB 0.50
#define GABOR_MODULATION_LIMIT 0.98
#define GABOR_FIXATION_CONTRAST 0.22
#define GABOR_FIXATION_HALF_WIDTH 0.03  // degrees
#define GABOR_FIXATION_LENGTH 0.6       // degrees
// How far the noise of GaborDither reaches beyond the one level of Allard and Faubert, in levels to both sides. Their noise is
// right for what is shown as it is. Here the compositor of the headset filters the eye texture and rounds to 8 bits once more,
// and that swallows part of a faint pattern: in pictures from behind the compositor (Quest 3, December 2026) 1 % at 3 cycles
// per degree had lost 14 % against a strong pattern. With one level more nothing is lost (+1 %, measured to 3 %). The mean is
// the same.
#define GABOR_NOISE_SPREAD 1.0
#define GABOR_TWO_PI 6.28318530718
#define GABOR_DEGREES_PER_RADIAN 57.2957795131

// From a point of a plane that the viewer looks at squarely, in units of its distance, to degrees of visual angle.
float2 GaborToDegrees(float2 tangent)
{
    float radius = length(tangent);
    float radiansPerTangent = radius > 1e-5 ? atan(radius) / radius : 1.0;
    return tangent * (radiansPerTangent * GABOR_DEGREES_PER_RADIAN);
}

// One patch: an even cosine under a Gaussian whose sigma is one wavelength. Position in wavelengths, x across the bars.
float GaborPatch(float2 position)
{
    float phase = position.x - floor(position.x + 0.5);
    return cos(GABOR_TWO_PI * phase) * exp(-0.5 * dot(position, position));
}

// Modulation of the grey by target and flankers. axis = (cos, sin) of the orientation: at 0 degrees the bars are upright. The
// flankers lie on the axis along the bars, so that the bars of all three patches continue each other. Distances in degrees;
// flankerDistance 0 = no flankers.
float GaborModulation(float2 degrees, float2 axis, float cpd, float flankerDistance, float targetContrast,
    float flankerContrast)
{
    float2 position = cpd * float2(
        dot(degrees, axis),
        dot(degrees, float2(-axis.y, axis.x)));
    float2 flanker = float2(0.0, cpd * flankerDistance);
    float modulation = targetContrast * GaborPatch(position);
    if (flankerDistance > 0.0)
    {
        modulation += flankerContrast * (GaborPatch(position - flanker) + GaborPatch(position + flanker));
    }

    return clamp(modulation, -GABOR_MODULATION_LIMIT, GABOR_MODULATION_LIMIT);
}

// Share of a pixel that lies between two edges.
float GaborCoverage(float position, float from, float to, float pixel)
{
    float low = max(position - 0.5 * pixel, from);
    float high = min(position + 0.5 * pixel, to);
    return max(high - low, 0.0) / pixel;
}

// Four short hairlines that lead the eye to the centre without touching it: 0 outside of them, 1 on them.
// pixel = degrees per pixel.
float GaborFixation(float2 degrees, float innerRadius, float pixel)
{
    float2 distances = abs(degrees);
    float along = max(distances.x, distances.y);
    float across = min(distances.x, distances.y);
    return GaborCoverage(across, -GABOR_FIXATION_HALF_WIDTH, GABOR_FIXATION_HALF_WIDTH, pixel)
        * GaborCoverage(along, innerRadius, innerRadius + GABOR_FIXATION_LENGTH, pixel);
}

// One step of the generator PCG (RXS-M-XS): every bit of the input changes every bit of the result.
uint GaborHash(uint value)
{
    uint state = value * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

// Different for each frame and each eye, the same for a whole picture.
uint GaborSeed(uint frame, uint eyeIndex)
{
    return GaborHash(2u * frame + eyeIndex);
}

// Two numbers evenly distributed in [0, 1), independent from pixel to pixel. 16 bits each: so the sum with a level of up to
// 255 is still exact, and the noise can never reach the next level by rounding.
float2 GaborNoise(uint2 pixel, uint seed)
{
    uint hash = GaborHash(pixel.x + GaborHash(pixel.y + seed));
    return float2(float(hash >> 16u), float(hash & 65535u)) * (1.0 / 65536.0);
}

// The exact curve in both directions. abs() changes nothing, it only stops a warning of the compiler.
float GaborToSrgb(float luminance)
{
    return luminance <= 0.0031308
        ? 12.92 * luminance
        : 1.055 * pow(abs(luminance), 1.0 / 2.4) - 0.055;
}

float GaborToLinear(float srgb)
{
    return srgb <= 0.04045
        ? srgb / 12.92
        : pow(abs((srgb + 0.055) / 1.055), 2.4);
}

// The "noisy bit" of Allard and Faubert (2008): the upper or the lower of the two nearest levels, at random, so that the mean
// is the wanted luminance. The result is exactly one of the 256 levels, in linear light; writing it to an sRGB texture
// encodes it back to this level. The texture must not blend, scale or filter it on the way.
// spread = 0 is that formula; else the value is moved at random by up to so many levels in both directions first, which leaves
// the mean as it is. Everything that is shown uses GABOR_NOISE_SPREAD.
float GaborDither(float luminance, float2 noise, float spread)
{
    float level = 255.0 * GaborToSrgb(luminance) + spread * (2.0 * noise.y - 1.0);
    return GaborToLinear(floor(level + noise.x) / 255.0);
}

#endif
