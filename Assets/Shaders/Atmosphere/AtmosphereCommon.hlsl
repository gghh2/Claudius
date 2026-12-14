#ifndef CLAUDIUS_ATMOSPHERE_COMMON_INCLUDED
#define CLAUDIUS_ATMOSPHERE_COMMON_INCLUDED

// Shared sky model for the skybox, the aerial-perspective fog and the clouds.
// The scattering is a straight port of Unity's built-in "Skybox/Procedural"
// (high-quality sun disk variant) so the sky looks exactly like before, but
// every system evaluates the SAME function: distant terrain and clouds fade
// into the very colour the sky has in that direction.
// Mirrored on the CPU by AtmosphereSkyModel.cs (keep both in sync).
//
// Globals (set every frame by AtmosphereController):
float4 _AtmoSunDir;      // xyz: direction towards the sun
float4 _AtmoSunColor;    // rgb: sun light colour * intensity (sun disk / glow)
float4 _AtmoMoonDir;     // xyz: direction towards the moon
float4 _AtmoMoonSky;     // rgb: moonlit sky multiplier (tint * brightness * night)
float4 _AtmoSkyParams;   // x: exposure, y: atmosphere thickness, z: sun size, w: sun size convergence
float4 _AtmoSkyTint;     // rgb: sky tint (gamma space, as authored on the material)
float4 _AtmoGroundColor; // rgb: ground colour (linear)

#define ATMO_OUTER_RADIUS 1.025
static const float kAtmoOuterRadius2 = ATMO_OUTER_RADIUS * ATMO_OUTER_RADIUS;
static const float kAtmoInnerRadius = 1.0;
static const float kAtmoInnerRadius2 = 1.0;
static const float kAtmoCameraHeight = 0.0001;
static const float kAtmoMie = 0.0010;
static const float kAtmoSunBrightness = 20.0;
static const float kAtmoMaxScatter = 50.0;
static const float kAtmoKmESun = 0.0010 * 20.0;
static const float kAtmoKm4PI = 0.0010 * 4.0 * 3.14159265;
static const float kAtmoScale = 1.0 / (ATMO_OUTER_RADIUS - 1.0);
static const float kAtmoScaleDepth = 0.25;
static const float kAtmoScaleOverScaleDepth = (1.0 / (ATMO_OUTER_RADIUS - 1.0)) / 0.25;
static const float kAtmoSamples = 2.0;
static const float kAtmoMieG = -0.990;
static const float kAtmoMieG2 = 0.9801;
static const float kAtmoSkyGroundThreshold = 0.02;

float AtmoScaleFn(float inCos)
{
    float x = 1.0 - inCos;
    return 0.25 * exp(-0.00287 + x * (0.459 + x * (3.83 + x * (-6.80 + x * 5.25))));
}

// In-scattered light (cIn) and sun attenuation (cOut) along eyeRay, for a light at lightDir.
void AtmoScatter(float3 eyeRay, float3 lightDir, out float3 cIn, out float3 cOut)
{
    float3 wavelength = lerp(float3(0.65, 0.57, 0.475) - 0.15, float3(0.65, 0.57, 0.475) + 0.15, 1.0 - _AtmoSkyTint.rgb);
    float3 invWavelength = 1.0 / pow(wavelength, 4.0);
    float rayleigh = lerp(0.0, 0.0025, pow(max(_AtmoSkyParams.y, 0.0), 2.5));
    float krESun = rayleigh * kAtmoSunBrightness;
    float kr4PI = rayleigh * 4.0 * 3.14159265;
    float3 cameraPos = float3(0.0, kAtmoInnerRadius + kAtmoCameraHeight, 0.0);

    if (eyeRay.y >= 0.0)
    {
        float far = sqrt(kAtmoOuterRadius2 + kAtmoInnerRadius2 * eyeRay.y * eyeRay.y - kAtmoInnerRadius2) - kAtmoInnerRadius * eyeRay.y;
        float height = kAtmoInnerRadius + kAtmoCameraHeight;
        float depth = exp(kAtmoScaleOverScaleDepth * (-kAtmoCameraHeight));
        float startAngle = dot(eyeRay, cameraPos) / height;
        float startOffset = depth * AtmoScaleFn(startAngle);
        float sampleLength = far / kAtmoSamples;
        float scaledLength = sampleLength * kAtmoScale;
        float3 sampleRay = eyeRay * sampleLength;
        float3 samplePoint = cameraPos + sampleRay * 0.5;
        float3 frontColor = 0.0;
        [unroll]
        for (int i = 0; i < 2; i++)
        {
            float h = length(samplePoint);
            float d = exp(kAtmoScaleOverScaleDepth * (kAtmoInnerRadius - h));
            float lightAngle = dot(lightDir, samplePoint) / h;
            float cameraAngle = dot(eyeRay, samplePoint) / h;
            float scatter = startOffset + d * (AtmoScaleFn(lightAngle) - AtmoScaleFn(cameraAngle));
            float3 attenuate = exp(-clamp(scatter, 0.0, kAtmoMaxScatter) * (invWavelength * kr4PI + kAtmoKm4PI));
            frontColor += attenuate * (d * scaledLength);
            samplePoint += sampleRay;
        }
        cIn = frontColor * (invWavelength * krESun);
        cOut = frontColor * kAtmoKmESun;
    }
    else
    {
        float far = (-kAtmoCameraHeight) / min(-0.001, eyeRay.y);
        float3 pos = cameraPos + far * eyeRay;
        float depth = exp((-kAtmoCameraHeight) * (1.0 / kAtmoScaleDepth));
        float cameraAngle = dot(-eyeRay, pos);
        float lightAngle = dot(lightDir, pos);
        float cameraScale = AtmoScaleFn(cameraAngle);
        float lightScale = AtmoScaleFn(lightAngle);
        float cameraOffset = depth * cameraScale;
        float temp = lightScale + cameraScale;
        float sampleLength = far;
        float scaledLength = sampleLength * kAtmoScale;
        float3 sampleRay = eyeRay * sampleLength;
        float3 samplePoint = cameraPos + sampleRay * 0.5;
        float h = length(samplePoint);
        float d = exp(kAtmoScaleOverScaleDepth * (kAtmoInnerRadius - h));
        float scatter = d * temp - cameraOffset;
        float3 attenuate = exp(-clamp(scatter, 0.0, kAtmoMaxScatter) * (invWavelength * kr4PI + kAtmoKm4PI));
        float3 frontColor = attenuate * (d * scaledLength);
        cIn = frontColor * (invWavelength * krESun + kAtmoKmESun);
        cOut = saturate(attenuate);
    }
}

float AtmoMiePhase(float eyeCos, float eyeCos2)
{
    float temp = 1.0 + kAtmoMieG2 - 2.0 * kAtmoMieG * eyeCos;
    temp = pow(max(temp, 1.0e-6), pow(max(_AtmoSkyParams.z, 1.0e-4), 0.65) * 10.0);
    temp = max(temp, 1.0e-4);
    return 1.5 * ((1.0 - kAtmoMieG2) / (2.0 + kAtmoMieG2)) * (1.0 + eyeCos2) / temp;
}

float AtmoSunAttenuation(float3 lightDir, float3 eyeRay)
{
    float focusedEyeCos = pow(saturate(dot(lightDir, eyeRay)), _AtmoSkyParams.w);
    return AtmoMiePhase(-focusedEyeCos, focusedEyeCos * focusedEyeCos);
}

// Procedural sky colour (HDR, linear) seen along eyeRay, lit by one light.
// maxSunAttenuation limits the sun disk: huge for the skybox, small for fog
// (keeps the broad glow around the sun, drops the disk itself).
float3 AtmoProceduralSky(float3 eyeRay, float3 lightDir, float3 lightColor, float maxSunAttenuation)
{
    float3 cIn, cOut;
    AtmoScatter(eyeRay, lightDir, cIn, cOut);
    float exposure = _AtmoSkyParams.x;
    float3 ground = exposure * (cIn + _AtmoGroundColor.rgb * cOut);
    float eyeCos = dot(lightDir, eyeRay);
    float3 sky = exposure * (cIn * (0.75 + 0.75 * eyeCos * eyeCos));
    float3 col = lerp(sky, ground, saturate(-eyeRay.y / kAtmoSkyGroundThreshold));
    if (eyeRay.y > 0.0 && maxSunAttenuation > 0.0)
    {
        float lightIntensity = clamp(length(lightColor), 0.25, 1.0);
        float3 sunColor = 15.0 * saturate(cOut) * lightColor / lightIntensity;
        col += sunColor * min(AtmoSunAttenuation(lightDir, eyeRay), maxSunAttenuation);
    }
    return col;
}

// Full sky: sun-lit + moon-lit scattering (no stars / moon disk).
float3 AtmoSky(float3 eyeRay, float maxSunAttenuation)
{
    float3 col = AtmoProceduralSky(eyeRay, _AtmoSunDir.xyz, _AtmoSunColor.rgb, maxSunAttenuation);
    col += AtmoProceduralSky(eyeRay, _AtmoMoonDir.xyz, 0.0, 0.0) * _AtmoMoonSky.rgb;
    return col;
}

// Colour that distant geometry fades into: the sky right behind it, but
// never below the horizon (the ground colour of the procedural sky).
float3 AtmoHorizonColor(float3 dir)
{
    float3 h = normalize(float3(dir.x, max(dir.y, 0.02), dir.z));
    return AtmoSky(h, 1.5);
}

// In-scattered colour of the aerial perspective: the sky a little above the
// horizon (the horizon band itself is near white at noon, which turned
// distant ranges into white cut-outs; real aerial haze is blue-grey).
float3 AtmoAerialColor(float3 dir)
{
    float3 h = normalize(float3(dir.x, max(dir.y, 0.07), dir.z));
    float3 c = AtmoSky(h, 1.5);
    // Humid tropical haze is pale blue-grey, not saturated sky blue.
    return lerp(c, dot(c, float3(0.2126, 0.7152, 0.0722)).xxx, 0.35);
}

#endif
