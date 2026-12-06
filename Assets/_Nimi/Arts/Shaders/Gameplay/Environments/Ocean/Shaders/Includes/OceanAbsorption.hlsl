#ifndef ANGLE_TRICK_OCEAN_ABSORPTION_INCLUDED
#define ANGLE_TRICK_OCEAN_ABSORPTION_INCLUDED

struct OceanAbsorption
{
    float3 waterColor;
    float transmission;
};

// 視線距離による吸収に加え、垂直水深を基準に輪郭が見えなくなる範囲を指定する。
float OceanEvaluateSubmergedFade(OceanWaterDepth water)
{
    float endDepth = max(_SubmergedFadeEnd, 0.01);
    float startDepth = clamp(_SubmergedFadeStart, 0.0, endDepth - 0.01);
    return _SubmergedFadeEnd > 0.0 ? smoothstep(startDepth, endDepth, water.vertical) : 0.0;
}

OceanAbsorption OceanEvaluateAbsorption(OceanSceneDepth scene, OceanWaterDepth water, float submergedFade)
{
    OceanAbsorption result;
    float colorDistance = max(_DepthColorDistance, 0.01);
    float depthRatio = water.vertical / colorDistance;
    // 色の段階は垂直水深、光の吸収は視線方向の通過距離で決める。
    result.waterColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, smoothstep(0.0, 1.0, depthRatio));
    result.waterColor = lerp(result.waterColor, _AbyssColor.rgb, smoothstep(1.0, 3.0, depthRatio));
    float farFade = smoothstep(0.4, 1.0, water.optical / max(_VisibilityDistance, 0.01));
    result.transmission = exp(-max(_AbsorptionDensity, 0.0) * water.optical)
        * (1.0 - _DepthFadeStrength * farFade);
    // 背景の明暗と水深による色差を一緒に消し、最後は周囲の深海と同じ色にする。
    result.waterColor = lerp(result.waterColor, _AbyssColor.rgb, submergedFade);
    result.transmission *= 1.0 - submergedFade;
    if (!scene.hasGeometry)
    {
        result.waterColor = _AbyssColor.rgb;
        result.transmission = 0.0;
    }
    return result;
}

#endif
