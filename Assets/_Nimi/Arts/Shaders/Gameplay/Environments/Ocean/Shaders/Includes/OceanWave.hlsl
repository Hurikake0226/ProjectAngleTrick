#ifndef ANGLE_TRICK_OCEAN_WAVE_INCLUDED
#define ANGLE_TRICK_OCEAN_WAVE_INCLUDED

struct OceanWave
{
    float height;
    float2 slopeXZ;
};

float2 OceanDirection(float2 direction)
{
    float lengthSquared = dot(direction, direction);
    return lengthSquared > 1e-6 ? direction * rsqrt(lengthSquared) : float2(1.0, 0.0);
}

// 位相はワールド XZ と秒から計算する。タイルの原点やカメラに依存しない。
OceanWave OceanEvaluateWave(float2 positionXZ, float time, float2 direction, float amplitude,
    float wavelength, float speed)
{
    float wavenumber = TWO_PI / max(wavelength, 0.05);
    float phase = wavenumber * (dot(positionXZ, direction) - speed * time);
    float sine, cosine;
    sincos(phase, sine, cosine);
    OceanWave wave;
    wave.height = amplitude * sine;
    // 高さの XZ 偏微分を法線と屈折時の水面推定に共用する。
    wave.slopeXZ = amplitude * wavenumber * cosine * direction;
    return wave;
}

OceanWave OceanEvaluateWaves(float2 positionXZ, float time)
{
    OceanWave a = OceanEvaluateWave(positionXZ, time, OceanDirection(_WaveDirection.xy),
        _WaveAmplitude, _WaveLength, _WaveSpeed);
    OceanWave b = OceanEvaluateWave(positionXZ, time, OceanDirection(_WaveDirectionB.xy),
        _WaveAmplitudeB, _WaveLengthB, _WaveSpeedB);
    OceanWave wave;
    wave.height = (a.height + b.height) * _WaveStrength;
    wave.slopeXZ = (a.slopeXZ + b.slopeXZ) * _WaveStrength;
    return wave;
}

bool OceanIsBelowSurface(float3 objectWS, float3 waterPositionWS, OceanWave surfaceWave, float time)
{
    float surfaceHeight = waterPositionWS.y;
    if (_VertexDisplacement > 0.5)
    {
        // 描画中のメッシュ高を基準にし、物体の真上との波高の差だけを加える。
        surfaceHeight -= surfaceWave.height;
        float amplitude = abs(_WaveStrength) * (abs(_WaveAmplitude) + abs(_WaveAmplitudeB));
        // 波の範囲を外れる深さでは、追加の波の評価を省略できる。
        float heightDifference = objectWS.y + OceanSurfaceEpsilon - surfaceHeight;
        [branch] if (abs(heightDifference) <= amplitude)
        {
            surfaceHeight += OceanEvaluateWaves(objectWS.xz, time).height;
        }
    }
    return objectWS.y + OceanSurfaceEpsilon < surfaceHeight;
}

float3 OceanSurfaceNormal(float2 positionXZ, OceanWave wave, float time)
{
    float2 normalXZ = -wave.slopeXZ;
    [branch] if (_NormalStrength > 0.0)
    {
        float2 uvA = (positionXZ - OceanDirection(_WaveDirection.xy) * time * _NormalSpeed) * _NormalTiling;
        // B の周波数をずらし、模様の規則的な重なりを減らす。
        float2 uvB = (positionXZ - OceanDirection(_WaveDirectionB.xy) * time * _NormalSpeed) * (_NormalTiling * 1.37);
        float3 normalA = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMapA, sampler_NormalMapA, uvA));
        float3 normalB = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMapB, sampler_NormalMapB, uvB));
        normalXZ += (normalA.xy + normalB.xy) * (0.5 * _NormalStrength);
    }
    return normalize(float3(normalXZ.x, 1.0, normalXZ.y));
}

#endif
