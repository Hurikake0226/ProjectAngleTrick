Shader "Angle Trick/Ocean"
{
    Properties
    {
        [Header(Surface)]
        _ShallowColor ("Shallow Color", Color) = (0.20, 0.80, 0.74, 1)
        _DeepColor ("Deep Color", Color) = (0.04, 0.34, 0.63, 1)
        _AbyssColor ("Abyss Color", Color) = (0.025, 0.13, 0.29, 1)
        _SurfaceTint ("Surface Tint", Color) = (0.80, 0.98, 1, 1)

        [Header(Waves)]
        [ToggleUI] _VertexDisplacement ("Vertex Displacement", Float) = 1
        _WaveStrength ("Wave Strength", Range(0,2)) = 1
        _WaveAmplitude ("Wave Amplitude A (m)", Range(0,1)) = 0.085
        _WaveLength ("Wave Length A (m)", Float) = 3.8
        _WaveSpeed ("Wave Speed A (m/s)", Float) = 0.85
        _WaveDirection ("Wave Direction A (world XZ)", Vector) = (1, 0.35, 0, 0)
        _WaveAmplitudeB ("Wave Amplitude B (m)", Range(0,1)) = 0.045
        _WaveLengthB ("Wave Length B (m)", Float) = 2.0
        _WaveSpeedB ("Wave Speed B (m/s)", Float) = 0.62
        _WaveDirectionB ("Wave Direction B (world XZ)", Vector) = (-0.55, 1, 0, 0)
        [Normal][NoScaleOffset] _NormalMapA ("Normal Map A", 2D) = "bump" {}
        [Normal][NoScaleOffset] _NormalMapB ("Normal Map B", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Range(0,2)) = 0.32
        _NormalTiling ("Normal Tiling (cycles/m)", Float) = 0.50
        _NormalSpeed ("Normal Scroll Speed (m/s)", Float) = 0.23

        [Header(Foam)]
        _FoamColor ("Foam Color", Color) = (0.93, 1, 1, 1)
        _FoamWidth ("Foam Width (m)", Range(0,2)) = 0.34
        _FoamIntensity ("Foam Intensity", Range(0,3)) = 1.50
        _FoamOpacity ("Foam Opacity", Range(0,1)) = 0.88
        _FoamSoftness ("Foam Softness", Range(0.05,1)) = 0.80
        _FoamNoiseScale ("Foam Noise Scale (cells/m)", Float) = 3.1
        _FoamNoiseSpeed ("Foam Noise Speed (cells/s)", Float) = 0.44
        _FoamDistortion ("Foam Distortion", Range(0,1)) = 0.60
        _FoamPulseStrength ("Foam Pulse Strength", Range(0,0.75)) = 0.22
        [ToggleUI] _UseFoamTexture ("Use Foam Texture", Float) = 0
        [NoScaleOffset] _FoamTexture ("Foam Texture (R)", 2D) = "white" {}

        [Header(Refraction)]
        _RefractionStrength ("Refraction Strength (fraction of viewport height)", Range(0,0.1)) = 0.030
        _RefractionScale ("Refraction Scale (cycles/m)", Float) = 1.1
        _RefractionSpeed ("Refraction Speed (m/s)", Float) = 0.40
        _RefractionDepthInfluence ("Refraction Depth Influence (m)", Range(0,5)) = 0.65
        _RefractionEdgeFade ("Refraction Edge Fade (viewport fraction)", Range(0,0.3)) = 0.075

        [Header(Depth and Absorption)]
        _DepthColorDistance ("Depth Color Distance (m)", Float) = 3.8
        _AbsorptionDensity ("Absorption Density (1/m)", Float) = 0.44
        _VisibilityDistance ("Visibility Distance (m)", Float) = 10
        _DepthFadeStrength ("Depth Fade Strength", Range(0,1)) = 0.85
        _SubmergedFadeStart ("Submerged Fade Start (m)", Float) = 0
        _SubmergedFadeEnd ("Submerged Fade End (m, 0 = Off)", Float) = 0

        [Header(Lighting)]
        _Smoothness ("Smoothness", Range(0,1)) = 0.84
        _SpecularStrength ("Specular Strength", Range(0,3)) = 0.70
        _FresnelPower ("Fresnel Power", Range(0.5,10)) = 4.5
        _ReflectionStrength ("Reflection Strength", Range(0,2)) = 0.55
        [ToggleUI] _ReceiveShadows ("Receive Main Light Shadows", Float) = 1

        [Header(Caustics)]
        [ToggleUI] _EnableCaustics ("Enable Caustics", Float) = 1
        [HDR] _CausticsColor ("Caustics Color", Color) = (0.46, 0.88, 0.98, 1)
        _CausticsScale ("Caustics Scale (cycles/m)", Float) = 1.45
        _CausticsSpeed ("Caustics Speed (m/s)", Float) = 0.32
        _CausticsIntensity ("Caustics Intensity", Range(0,3)) = 0.75
        _CausticsDepthFade ("Caustics Depth Fade (m)", Float) = 2.0

        [Header(Debug)]
        [Enum(AT.Ocean.Editor.OceanDebugMode)] _DebugMode ("Debug Mode", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-100" }
        Pass
        {
            Name "OceanForward"
            Tags { "LightMode" = "UniversalForwardOnly" }
            // 不透明カラーとの合成済みの色で置換し、カメラへの深度書き込みは行わない。
            Blend Off
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OceanVertex
            #pragma fragment OceanFragment
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #define _SCREENSPACEREFLECTIONS_OFF 1
            #include "Includes/OceanForwardPass.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}
