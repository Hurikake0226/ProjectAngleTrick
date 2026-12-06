#ifndef ANGLE_TRICK_OCEAN_CAUSTICS_INCLUDED
#define ANGLE_TRICK_OCEAN_CAUSTICS_INCLUDED

// 方向の異なる周期場を干渉させ、焦線を描く。フィルタ幅は画面上の位相変化から求める。
float OceanCausticsRidge(float2 coordinate, float2 direction, float phase)
{
    float wave = sin(dot(coordinate, direction) + phase + 0.55 * sin(coordinate.y + phase));
    float smoothing = min(fwidth(wave), 0.30);
    return 1.0 - smoothstep(0.02, 0.18 + smoothing, abs(wave));
}

float3 OceanEvaluateCaustics(OceanRefraction refraction, Light mainLight, float time)
{
    if (_EnableCaustics <= 0.5 || _CausticsIntensity <= 0.0)
    {
        return 0.0;
    }
    OceanWaterDepth depth = refraction.depth;
    float lightHeight = saturate(mainLight.direction.y);
    float projectionFade = smoothstep(0.06, 0.28, lightHeight);
    float depthFade = 1.0 - smoothstep(0.0, max(_CausticsDepthFade, 0.01), depth.vertical);
    float offsetDepth = min(depth.vertical, _CausticsDepthFade);
    // 不透明物のワールド XZ に投影し、斜めからの光に合わせて光源方向にずらす。
    float2 projected = refraction.scene.positionWS.xz + mainLight.direction.xz * (offsetDepth / max(lightHeight, 0.20));
    float2 coordinate = projected * (TWO_PI * max(_CausticsScale, 0.01));
    float phase = time * _CausticsSpeed * _CausticsScale * TWO_PI;
    float a = OceanCausticsRidge(coordinate, float2(0.74, 0.43), phase);
    float b = OceanCausticsRidge(coordinate.yx, float2(-0.34, 0.86), -phase * 0.73);
    float pattern = saturate(a * b + 0.18 * (a + b));
    return pattern * depthFade * projectionFade * (depth.hasSubmergedGeometry ? 1.0 : 0.0)
        * _CausticsIntensity * _CausticsColor.rgb * mainLight.color
        * mainLight.distanceAttenuation * mainLight.shadowAttenuation;
}

#endif
