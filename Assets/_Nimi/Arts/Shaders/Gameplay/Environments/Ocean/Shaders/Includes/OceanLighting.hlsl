#ifndef ANGLE_TRICK_OCEAN_LIGHTING_INCLUDED
#define ANGLE_TRICK_OCEAN_LIGHTING_INCLUDED

Light OceanGetMainLight(float3 positionWS)
{
    Light light = GetMainLight();
    [branch] if (_ReceiveShadows > 0.5)
    {
        // 透過オブジェクトとしてシャドウマップを直接参照し、水底のスクリーン空間影を避ける。
        light.shadowAttenuation = SampleMainLightRealtimeShadow(TransformWorldToShadowCoord(positionWS, true), true);
    }
    return light;
}

float3 OceanApplyLighting(float3 color, float3 positionWS, float2 screenUV,
    float3 normalWS, float3 viewDirWS, Light mainLight)
{
    float attenuation = mainLight.distanceAttenuation * mainLight.shadowAttenuation;
    float mainLightFacing = saturate(dot(normalWS, mainLight.direction));
    [branch] if (_ReflectionStrength > 0.0)
    {
        float facing = saturate(dot(normalWS, viewDirWS));
        // 水と空気の境界の正面反射率は約 2%。斜めからは Fresnel により反射が強くなる。
        float fresnel = 0.02 + 0.98 * pow(1.0 - facing, max(_FresnelPower, 0.01));
        float3 reflected = reflect(-viewDirWS, normalWS);
        half3 environment = GlossyEnvironmentReflection(reflected, positionWS, 1.0 - _Smoothness, 1.0, screenUV, true);
        color = lerp(color, environment, saturate(_ReflectionStrength * fresnel));
    }
    [branch] if (_SpecularStrength > 0.0)
    {
        float3 halfway = SafeNormalize(mainLight.direction + viewDirWS);
        float concentration = exp2(lerp(3.0, 10.0, _Smoothness));
        float highlight = pow(saturate(dot(normalWS, halfway)), concentration);
        color += mainLight.color * (mainLightFacing * highlight * attenuation * _SpecularStrength);
    }
    return color;
}

#endif
