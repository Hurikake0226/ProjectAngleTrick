#ifndef ANGLE_TRICK_OCEAN_INPUT_INCLUDED
#define ANGLE_TRICK_OCEAN_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

TEXTURE2D(_NormalMapA);
SAMPLER(sampler_NormalMapA);
TEXTURE2D(_NormalMapB);
SAMPLER(sampler_NormalMapB);
TEXTURE2D(_FoamTexture);
SAMPLER(sampler_FoamTexture);

// 描画パスで共有するマテリアルの定数。描画条件によらずレイアウトを固定する。
CBUFFER_START(UnityPerMaterial)
    float4 _ShallowColor, _DeepColor, _AbyssColor, _SurfaceTint;
    float4 _WaveDirection, _WaveDirectionB;
    float4 _FoamColor, _CausticsColor;
    float _VertexDisplacement, _WaveStrength;
    float _WaveAmplitude, _WaveLength, _WaveSpeed;
    float _WaveAmplitudeB, _WaveLengthB, _WaveSpeedB;
    float _NormalStrength, _NormalTiling, _NormalSpeed;
    float _FoamWidth, _FoamIntensity, _FoamOpacity, _FoamSoftness;
    float _FoamNoiseScale, _FoamNoiseSpeed, _FoamDistortion, _FoamPulseStrength, _UseFoamTexture;
    float _RefractionStrength, _RefractionScale, _RefractionSpeed, _RefractionDepthInfluence, _RefractionEdgeFade;
    float _DepthColorDistance, _AbsorptionDensity, _VisibilityDistance, _DepthFadeStrength;
    float _SubmergedFadeStart, _SubmergedFadeEnd;
    float _Smoothness, _SpecularStrength, _FresnelPower, _ReflectionStrength, _ReceiveShadows;
    float _EnableCaustics, _CausticsScale, _CausticsSpeed, _CausticsIntensity, _CausticsDepthFade;
    float _DebugMode;
CBUFFER_END

#endif
