#ifndef ANGLE_TRICK_OCEAN_FOAM_INCLUDED
#define ANGLE_TRICK_OCEAN_FOAM_INCLUDED

// 連続する値ノイズで、ワールドに固定された泡の輪郭を作る。
float OceanFoamHash(float2 cell)
{
    float3 seed = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
    seed += dot(seed, seed.yzx + 33.33);
    return frac((seed.x + seed.y) * seed.z);
}

float OceanFoamNoise(float2 position)
{
    float2 cell = floor(position);
    float2 blend = frac(position);
    blend = blend * blend * (3.0 - 2.0 * blend);
    return lerp(lerp(OceanFoamHash(cell), OceanFoamHash(cell + float2(1, 0)), blend.x),
        lerp(OceanFoamHash(cell + float2(0, 1)), OceanFoamHash(cell + 1.0), blend.x), blend.y);
}

float OceanEvaluateFoam(float2 positionXZ, OceanWaterDepth depth, float time)
{
    if (!depth.hasSubmergedGeometry || _FoamWidth <= 0.0 || _FoamIntensity <= 0.0 || _FoamOpacity <= 0.0)
    {
        return 0.0;
    }
    // 垂直水深を主に使い、低い俯角で泡が遠方まで伸びる場合だけ通過距離で制限する。
    float distanceToWater = max(depth.vertical, depth.optical * 0.20);
    if (distanceToWater >= _FoamWidth * (1.0 + _FoamPulseStrength) * (1.0 + 0.65 * _FoamDistortion))
    {
        return 0.0;
    }

    float2 coordinates = positionXZ * max(_FoamNoiseScale, 0.01);
    float drift = time * _FoamNoiseSpeed;
    float broad = OceanFoamNoise(coordinates + drift * float2(0.71, -0.47));
    float fine = OceanFoamNoise(coordinates * 2.2 + drift * float2(-0.48, 0.83));
    float pulse = 1.0 + _FoamPulseStrength * (2.0 * broad - 1.0);
    float width = _FoamWidth * pulse * (1.0 + 0.65 * _FoamDistortion * (2.0 * fine - 1.0));
    float envelope = 1.0 - smoothstep(width * (1.0 - _FoamSoftness), width, distanceToWater);
    float pattern = smoothstep(0.18, 0.83, lerp(broad, fine, 0.56));
    [branch] if (_UseFoamTexture > 0.5)
    {
        pattern *= SAMPLE_TEXTURE2D(_FoamTexture, sampler_FoamTexture, coordinates * 0.5 + drift * 0.10).r;
    }
    return saturate(envelope * (0.30 + 0.70 * pattern) * _FoamIntensity) * _FoamOpacity;
}

#endif
