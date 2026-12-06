#ifndef ANGLE_TRICK_OCEAN_REFRACTION_INCLUDED
#define ANGLE_TRICK_OCEAN_REFRACTION_INCLUDED

struct OceanRefraction
{
    float2 uv;
    OceanSceneDepth scene;
    OceanWaterDepth depth;
    bool attempted;
    bool valid;
};

OceanRefraction OceanEvaluateRefraction(float2 uv, float rawSurfaceDepth, float3 positionWS,
    float3 normalWS, OceanWave wave, OceanSceneDepth scene, OceanWaterDepth depth, float visibility, float time)
{
    OceanRefraction result;
    result.uv = uv;
    result.scene = scene;
    result.depth = depth;
    result.attempted = false;
    result.valid = false;
    // 消えかけの物体の輪郭が、屈折先の浅い深度を拾って再び現れるのを抑える。
    float strength = _RefractionStrength * visibility;
    if (strength <= 0.0 || !depth.hasSubmergedGeometry)
    {
        return result;
    }

    // 波の法線と位相が異なる小さな揺れを、ビュー空間の XY に投影する。
    float2 phase = TWO_PI * max(_RefractionScale, 0.0)
        * (positionWS.xz - time * _RefractionSpeed * float2(0.61, -0.79));
    float2 ripple = 0.075 * sin(float2(phase.x + phase.y * 0.40, phase.y - phase.x * 0.27));
    float3 disturbance = normalWS - float3(0, 1, 0) + float3(ripple.x, 0, ripple.y);
    float2 screenSlope = TransformWorldToViewDir(disturbance, false).xy;
    float2 screenSize = GetScaledScreenParams().xy;
    screenSlope.x *= screenSize.y / screenSize.x;
    screenSlope.y *= _ProjectionParams.x;
#if UNITY_UV_STARTS_AT_TOP
    screenSlope.y = -screenSlope.y;
#endif

    float depthFade = _RefractionDepthInfluence > 0.0
        ? smoothstep(0.0, _RefractionDepthInfluence, depth.optical) : 1.0;
    float2 borderDistance = min(uv, 1.0 - uv);
    float edge = min(borderDistance.x, borderDistance.y);
    float edgeFade = smoothstep(0.0, max(_RefractionEdgeFade, 1e-4), edge);
    float2 offset = screenSlope * (strength * depthFade * edgeFade);
    if (dot(offset * screenSize, offset * screenSize) < 0.0625)
    {
        return result;
    }

    result.attempted = true;
    float2 candidateUV = uv + offset;
    float2 halfTexel = max(_CameraOpaqueTexture_TexelSize.xy, rcp(screenSize)) * 0.5;
    if (any(candidateUV < halfTexel) || any(candidateUV > 1.0 - halfTexel))
    {
        return result;
    }

    OceanSceneDepth candidate = OceanReadSceneDepth(candidateUV);
    if (!candidate.hasGeometry)
    {
        return result;
    }

    // サンプル先の視線と変位後の水面の接平面を交差させる。
    // 元の水面と同じデバイス深度で視線上の一点を再構築するので、平行投影にも対応する。
    float2 displacedSlope = _VertexDisplacement > 0.5 ? wave.slopeXZ : float2(0, 0);
    float3 planeNormal = normalize(float3(-displacedSlope.x, 1.0, -displacedSlope.y));
    float3 rayPoint = OceanReconstructPosition(candidateUV, rawSurfaceDepth);
    float3 rayDirection = -normalize(GetWorldSpaceViewDir(rayPoint));
    float entryDenominator = dot(planeNormal, rayDirection);
    if (entryDenominator >= -0.05)
    {
        return result;
    }
    float3 entryWS = rayPoint + rayDirection * (dot(planeNormal, positionWS - rayPoint) / entryDenominator);
    OceanWaterDepth candidateDepth = OceanMeasureDepth(candidate, entryWS, -rayDirection);
    if (!candidateDepth.hasSubmergedGeometry)
    {
        return result;
    }

    // 水面の接平面は近似なので、物体の真上の波高にも照合する。描画中の水面高を基準にする。
    if (!OceanIsBelowSurface(candidate.positionWS, positionWS, wave, time))
    {
        return result;
    }

    result.uv = candidateUV;
    result.scene = candidate;
    result.depth = candidateDepth;
    result.valid = true;
    return result;
}

#endif
