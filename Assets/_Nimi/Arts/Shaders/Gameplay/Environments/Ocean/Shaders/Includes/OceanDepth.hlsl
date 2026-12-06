#ifndef ANGLE_TRICK_OCEAN_DEPTH_INCLUDED
#define ANGLE_TRICK_OCEAN_DEPTH_INCLUDED

// 深度バッファのクリア値と、水面上の判定に使う許容誤差（m）。
static const float OceanDepthClearEpsilon = 1e-7;
static const float OceanSurfaceEpsilon = 0.002;

struct OceanSceneDepth
{
    float3 positionWS;
    float rawDepth;
    bool hasGeometry;
};

struct OceanWaterDepth
{
    float vertical;
    float optical;
    bool hasSubmergedGeometry;
};

float3 OceanReconstructPosition(float2 uv, float rawDepth)
{
    // OpenGL 系の NDC は near が -1。D3D の reversed Z は取得値をそのまま使う。
#if !UNITY_REVERSED_Z
    rawDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
#endif
    return ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
}

OceanSceneDepth OceanReadSceneDepth(float2 uv)
{
    OceanSceneDepth scene = (OceanSceneDepth)0;
    scene.rawDepth = SampleSceneDepth(uv);
#if UNITY_REVERSED_Z
    scene.hasGeometry = scene.rawDepth > OceanDepthClearEpsilon;
#else
    scene.hasGeometry = scene.rawDepth < 1.0 - OceanDepthClearEpsilon;
#endif
    // クリア値では水中の物体がない。遠平面上の位置は以降の計算に使わない。
    [branch] if (scene.hasGeometry)
    {
        scene.positionWS = OceanReconstructPosition(uv, scene.rawDepth);
    }
    return scene;
}

OceanWaterDepth OceanMeasureDepth(OceanSceneDepth scene, float3 entryWS, float3 viewDirWS)
{
    OceanWaterDepth water = (OceanWaterDepth)0;
    float3 toScene = scene.positionWS - entryWS;
    water.vertical = max(-toScene.y, 0.0);
    // 同じピクセルの水面から不透明面までを、視線に沿った符号付き距離で測る。
    water.optical = max(dot(toScene, -viewDirWS), 0.0);
    // 水面付近の非水没面を弾く。上にある面が水の背後に投影されても泡は出ない。
    water.hasSubmergedGeometry = scene.hasGeometry &&
        water.vertical > OceanSurfaceEpsilon && water.optical > OceanSurfaceEpsilon;
    if (!water.hasSubmergedGeometry)
    {
        water.vertical = 0.0;
        water.optical = 0.0;
    }
    return water;
}

#endif
