#ifndef ANGLE_TRICK_OCEAN_FORWARD_PASS_INCLUDED
#define ANGLE_TRICK_OCEAN_FORWARD_PASS_INCLUDED

#include "OceanInput.hlsl"
#include "OceanDepth.hlsl"
#include "OceanAbsorption.hlsl"
#include "OceanWave.hlsl"
#include "OceanFoam.hlsl"
#include "OceanRefraction.hlsl"
#include "OceanCaustics.hlsl"
#include "OceanLighting.hlsl"

struct OceanAttributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct OceanVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    UNITY_VERTEX_OUTPUT_STEREO
};

OceanVaryings OceanVertex(OceanAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    OceanVaryings output = (OceanVaryings)0;
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    // 水平 XZ メッシュをワールド Y に変位。補間後の座標をフラグメントの水面として使う。
    output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
    [branch] if (_VertexDisplacement > 0.5)
    {
        output.positionWS.y += OceanEvaluateWaves(output.positionWS.xz, _Time.y).height;
    }
    output.positionCS = TransformWorldToHClip(output.positionWS);
    return output;
}

float4 OceanFragment(OceanVaryings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
    float3 waterPositionWS = input.positionWS;
    // 平行投影は全ピクセルで同じ視線、透視投影は各ピクセルからカメラへの視線。
    float3 viewDirWS = normalize(GetWorldSpaceViewDir(waterPositionWS));
    float time = _Time.y;
    int debug = (int)_DebugMode;
    OceanSceneDepth scene = OceanReadSceneDepth(uv);

    // 列挙値は OceanDebugMode と対応。水深は屈折前、吸収は採用した視線で表示する。
    if (debug == 2) { return float4(scene.rawDepth.xxx, 1); }
    if (debug == 3) { return float4(scene.hasGeometry ? frac(scene.positionWS) : 0.0, 1); }
    OceanWave wave = OceanEvaluateWaves(waterPositionWS.xz, time);
    OceanWaterDepth depth = OceanMeasureDepth(scene, waterPositionWS, viewDirWS);
    // 波の谷にある水上の面が、手前の山越しに見える場合も浅瀬や泡に含めない。
    if (depth.hasSubmergedGeometry && !OceanIsBelowSurface(scene.positionWS, waterPositionWS, wave, time))
    {
        depth = (OceanWaterDepth)0;
    }
    if (debug == 4) { return float4(saturate(depth.vertical / max(_DepthColorDistance, 0.01)).xxx, 1); }
    if (debug == 5) { return float4(saturate(depth.optical / max(_VisibilityDistance, 0.01)).xxx, 1); }

    float foam = OceanEvaluateFoam(waterPositionWS.xz, depth, time);
    if (debug == 6) { return float4(foam.xxx, 1); }

    float3 normalWS = OceanSurfaceNormal(waterPositionWS.xz, wave, time);
    if (debug == 1) { return float4(normalWS * 0.5 + 0.5, 1); }
    float submergedFade = OceanEvaluateSubmergedFade(depth);
    OceanRefraction refraction = OceanEvaluateRefraction(uv, input.positionCS.z,
        waterPositionWS, normalWS, wave, scene, depth, 1.0 - submergedFade, time);
    if (debug == 7)
    {
        return float4(saturate(0.5 + (refraction.uv - uv) / max(_RefractionStrength, 1e-4)), 0.5, 1);
    }
    if (debug == 8)
    {
        return float4(refraction.valid ? float3(0, 1, 0) : float3(refraction.attempted ? 1 : 0, 0, 0), 1);
    }

    // 屈折が成立したときは、実際に採用した背景の深さで色と透過率を決める。
    if (refraction.valid)
    {
        submergedFade = OceanEvaluateSubmergedFade(refraction.depth);
    }
    OceanAbsorption absorption = OceanEvaluateAbsorption(refraction.scene, refraction.depth, submergedFade);
    if (debug == 9) { return float4((1.0 - absorption.transmission).xxx, 1); }
    Light mainLight = OceanGetMainLight(waterPositionWS);
    float3 caustics = OceanEvaluateCaustics(refraction, mainLight, time);
    if (debug == 10) { return float4(caustics, 1); }

    float3 background = 0.0;
    [branch] if (absorption.transmission > 0.0)
    {
        background = SampleSceneColor(refraction.uv) + caustics;
    }
    float3 waterColor = absorption.waterColor * _SurfaceTint.rgb;
    // 水中の光を重ねてから吸収させ、濁りと反射を含む最終色を一度だけ書く。
    float3 color = lerp(waterColor, background, absorption.transmission);
    color = OceanApplyLighting(color, waterPositionWS, uv, normalWS, viewDirWS, mainLight);
    float3 foamColor = _FoamColor.rgb * lerp(0.76, 1.0, mainLight.shadowAttenuation);
    return float4(lerp(color, foamColor, foam), 1);
}

#endif
