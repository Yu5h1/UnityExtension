// Instance, stereo and URP lighting helpers shared by Motion particle drawing shaders
// (ParticleRendering 1.2.0 REND-01, REND-02, REND-05, REND-06). Include UnityCG.cginc or URP
// Core.hlsl first. The draws are DrawMeshInstancedProcedural calls whose instance number picks a
// body, an entity or a rigid group, so the number has to survive Single Pass Instanced rendering,
// where Unity doubles the instance count and the low bit selects the eye: PARTICLE_INSTANCE_INDEX
// returns the real instance number in every stereo mode, so a shader never reads SV_InstanceID
// directly.
//
// Vertex stage order: declare PARTICLE_VERTEX_INSTANCE_ID in the vertex input and
// UNITY_VERTEX_OUTPUT_STEREO in the vertex output; call PARTICLE_SETUP_INSTANCE(v) first, then
// zero-initialise the output and call UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o). Fragment stage:
// UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i) first, so per-eye values such as
// _WorldSpaceCameraPos are right.
//
// Re-including this file after URP Lighting.hlsl makes ApplyParticleNormalMap and ShadeParticleUrp
// available to ForwardLit passes, filtering main and additional lights by _ParticleRenderingLayerMask
// when URP Light Layers (_LIGHT_LAYERS) is enabled.

#ifndef YU5H1LIB_PARTICLE_DRAW_COMMON
#define YU5H1LIB_PARTICLE_DRAW_COMMON

#if defined(UNITY_INSTANCING_ENABLED) || defined(UNITY_PROCEDURAL_INSTANCING_ENABLED) || defined(UNITY_STEREO_INSTANCING_ENABLED)
    #define PARTICLE_DRAW_UNITY_INSTANCING 1
#endif

#ifdef PARTICLE_DRAW_UNITY_INSTANCING
    #define PARTICLE_VERTEX_INSTANCE_ID UNITY_VERTEX_INPUT_INSTANCE_ID
    #define PARTICLE_INSTANCE_INDEX(v) ((uint)unity_InstanceID)
    #define PARTICLE_SETUP_INSTANCE(v) UNITY_SETUP_INSTANCE_ID(v)
#else
    #define PARTICLE_VERTEX_INSTANCE_ID uint instanceID : SV_InstanceID;
    #define PARTICLE_INSTANCE_INDEX(v) ((uint)(v).instanceID)
    #define PARTICLE_SETUP_INSTANCE(v)
#endif

#ifndef YU5H1LIB_PARTICLE_RENDERING_LAYER_MASK
#define YU5H1LIB_PARTICLE_RENDERING_LAYER_MASK
uint _ParticleRenderingLayerMask;
#endif

#endif

#if defined(UNIVERSAL_LIGHTING_INCLUDED) && !defined(YU5H1LIB_PARTICLE_URP_LIGHTING)
#define YU5H1LIB_PARTICLE_URP_LIGHTING

half3 ApplyParticleNormalMap(
    half3 normalWS,
    half4 tangentWS,
    half4 packedNormal,
    half bumpScale,
    float2 baseMapScale)
{
    half3 normalTS = UnpackNormalScale(packedNormal, bumpScale);
    normalTS.x *= baseMapScale.x < 0.0 ? -1.0 : 1.0;
    normalTS.y *= baseMapScale.y < 0.0 ? -1.0 : 1.0;
    half3 unitTangentWS = (half3)SafeNormalize((float3)tangentWS.xyz);
    half3 bitangentWS = cross(normalWS, unitTangentWS) * tangentWS.w;
    return (half3)SafeNormalize((float3)TransformTangentToWorld(
        normalTS,
        half3x3(unitTangentWS, bitangentWS, normalWS)));
}

half3 ShadeParticleUrp(
    float3 positionWS,
    float4 positionCS,
    half3 normalWS,
    half3 albedo,
    half metallic,
    half smoothness,
    half specularStrength,
    half shadeStrength,
    half3 ambient,
    half fogFactor)
{
    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);
    half3 lightDirWS = _MainLightPosition.xyz;
    half3 lightColor = _MainLightColor.rgb;
#if defined(_LIGHT_LAYERS)
    if (!IsMatchingLightLayer(_MainLightLayerMask, _ParticleRenderingLayerMask))
        lightColor = 0;
#endif
    half mainNdotLRaw = dot(normalWS, lightDirWS);
    half NdotL = saturate(mainNdotLRaw);
    half mainDiffuse = saturate(lerp(1.0, mainNdotLRaw, shadeStrength));

    half3 diffuseColor = albedo * (1.0 - 0.96 * metallic);
    half3 specularColor = lerp(half3(0.04, 0.04, 0.04), albedo, metallic);

    float specularPower = exp2(10.0 * smoothness + 1.0);
    float NdotH = saturate(dot((float3)normalWS, SafeNormalize((float3)lightDirWS + (float3)viewDirWS)));
    half specular = (half)(pow(NdotH, specularPower) * (specularPower + 8.0) * 0.125);

    half3 color =
        diffuseColor * (ambient + lightColor * mainDiffuse) +
        specularColor * lightColor * (specular * NdotL * specularStrength);

#if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX) || defined(_CLUSTER_LIGHT_LOOP)
    {
        InputData inputData = (InputData)0;
        inputData.positionWS = positionWS;
        inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);

        uint lightsCount = GetAdditionalLightsCount();
        LIGHT_LOOP_BEGIN(lightsCount)
            Light light = GetAdditionalLight(lightIndex, positionWS);
            half3 addColor = light.color * light.distanceAttenuation;
        #if defined(_LIGHT_LAYERS)
            if (!IsMatchingLightLayer(light.layerMask, _ParticleRenderingLayerMask))
                addColor = 0;
        #endif
            half addNdotLRaw = dot(normalWS, light.direction);
            half addNdotL = saturate(addNdotLRaw);
            half addDiffuse = saturate(lerp(1.0, addNdotLRaw, shadeStrength));
            float addNdotH = saturate(dot((float3)normalWS, SafeNormalize((float3)light.direction + (float3)viewDirWS)));
            half addSpecular = (half)(pow(addNdotH, specularPower) * (specularPower + 8.0) * 0.125);
            color += addColor * (
                diffuseColor * addDiffuse +
                specularColor * (addSpecular * addNdotL * specularStrength));
        LIGHT_LOOP_END
    }
#endif

#if !defined(_ENVIRONMENTREFLECTIONS_OFF)
    half perceptualRoughness = 1.0 - smoothness;
    half roughness = perceptualRoughness * perceptualRoughness;
    half3 reflectDirWS = reflect(-viewDirWS, normalWS);
    half4 encoded = SAMPLE_TEXTURECUBE_LOD(
        _GlossyEnvironmentCubeMap,
        sampler_GlossyEnvironmentCubeMap,
        reflectDirWS,
        PerceptualRoughnessToMipmapLevel(perceptualRoughness));
    half3 environment = DecodeHDREnvironment(encoded, _GlossyEnvironmentCubeMap_HDR);
    half fresnelBase = 1.0 - saturate(dot(normalWS, viewDirWS));
    half fresnel = fresnelBase * fresnelBase * fresnelBase * fresnelBase;
    half grazing = saturate(smoothness + lerp(0.04, 1.0, metallic));
    color += environment * lerp(specularColor, half3(grazing, grazing, grazing), fresnel) / (roughness * roughness + 1.0);
#endif

    return MixFog(color, fogFactor);
}

#endif
