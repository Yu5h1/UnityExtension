Shader "Yu5h1/UnifiedSolver/ArticulatedMesh"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1
        // R = metallic, A = smoothness, as URP Lit reads it.
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _SpecularStrength ("Specular Strength", Range(0, 4)) = 1
        // How dark the side turned away from a light gets. 1 is plain
        // Lambert, 0.5 is Half-Lambert, 0 lights every side evenly, as the
        // camera-facing particle fish are lit.
        _ShadeStrength ("Shade Strength", Range(0, 1)) = 1
        _EnvironmentReflections ("Environment Reflections", Float) = 1
        _AlphaClip ("Alpha Clip", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Opaque"
            "Queue"="Geometry"
            "RenderPipeline"="UniversalPipeline"
        }
        LOD 100

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "SolverBodyFrameTypes.hlsl"

        StructuredBuffer<Particle> _Particles;
        float4 _SolverOrigin;   // the solver's simulation origin (world, global); particles hold positions relative to it
        StructuredBuffer<SolverInstance> _Instances;
        // float4(life state, phase, hidden, rate). Only `hidden` is read here.
        // The emitter zeroes it, so with no bounds effect in the scene this is
        // an all-zero buffer that costs one read and hides nothing.
        StructuredBuffer<float4> _Lifecycle;

        #include "SolverBodyFrame.hlsl"

        float3 _MeshCenter;
        float3 _BaseVisualScale;
        float3 _BaseDimensions;
        int _MeshForwardAxis;
        float _MeshAxisMin;
        float _MeshAxisLength;
        // Which end of the supplied mesh is the head. Nothing in the geometry
        // says, so it has to be told.
        float _MeshFlipForward;
        // URP rendering layers of this draw, from the Render Profile. Read
        // instead of unity_RenderingLayer, which this draw call cannot set.
        uint _SolverRenderingLayerMask;

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);
        TEXTURE2D(_MetallicGlossMap);
        SAMPLER(sampler_MetallicGlossMap);

        CBUFFER_START(UnityPerMaterial)
        // Shared by all three maps: they are drawn on the same layout.
        float4 _BaseMap_ST;
        half4 _Tint;
        half _BumpScale;
        half _Metallic;
        half _Smoothness;
        half _SpecularStrength;
        half _ShadeStrength;
        half _EnvironmentReflections;
        half _AlphaClip;
        half _Cutoff;
        half _Cull;
        CBUFFER_END

        float AxisCoordinate(float3 value)
        {
            if (_MeshForwardAxis == 0)
                return value.x;
            if (_MeshForwardAxis == 1)
                return value.y;
            return value.z;
        }

        float3 MeshToCanonical(float3 value)
        {
            if (_MeshForwardAxis == 0)
                return float3(value.y, value.x, value.z);
            if (_MeshForwardAxis == 1)
                return value;
            return float3(value.x, value.z, value.y);
        }

        float3 CanonicalScaleToMesh(float3 value)
        {
            if (_MeshForwardAxis == 0)
                return float3(value.y, value.x, value.z);
            if (_MeshForwardAxis == 1)
                return value;
            return float3(value.x, value.z, value.y);
        }

        float3 FramePosition(
            float3 localPosition,
            float restCenter,
            ControlFrame frame)
        {
            return
                frame.center +
                frame.side * localPosition.x +
                frame.tangent *
                    (localPosition.y - restCenter) +
                frame.normal * localPosition.z;
        }

        float3 FrameNormal(
            float3 localNormal,
            ControlFrame frame)
        {
            return normalize(
                frame.side * localNormal.x +
                frame.tangent * localNormal.y +
                frame.normal * localNormal.z);
        }

        // The tangent is carried for the normal map. It is a direction along
        // the surface, so it scales with the mesh (unlike the normal, which
        // scales inversely) and then turns with the same frames. Passes that do
        // not use it get it optimised away.
        void DeformVertex(
            float3 meshPosition,
            float3 meshNormal,
            float4 meshTangent,
            uint instanceID,
            out float3 worldPosition,
            out float3 worldNormal,
            out float4 worldTangent,
            out float3 color)
        {
            SolverInstance instance =
                _Instances[instanceID];
            ControlFrame head =
                GetFrame(instance, 0u);
            ControlFrame middle =
                GetFrame(instance, 1u);
            ControlFrame tail =
                GetFrame(instance, 2u);

            float3 meshScale =
                CanonicalScaleToMesh(instance.scale);
            float3 localPosition =
                MeshToCanonical(
                    (meshPosition - _MeshCenter) *
                    _BaseVisualScale *
                    meshScale);
            float3 localNormal =
                normalize(
                    MeshToCanonical(
                        meshNormal /
                        max(
                            abs(
                                _BaseVisualScale *
                                meshScale),
                            float3(
                                0.0001,
                                0.0001,
                                0.0001))));
            // Safe because a mesh imported without tangents supplies zeroes.
            float3 localTangent =
                SafeNormalize(
                    MeshToCanonical(
                        meshTangent.xyz *
                        _BaseVisualScale *
                        meshScale));
            float longitudinal = saturate(
                (AxisCoordinate(meshPosition) -
                 _MeshAxisMin) /
                max(_MeshAxisLength, 0.000001));
            // Turn the mesh end for end, not merely its skinning weights.
            //
            // Flipping `longitudinal` alone only decides which control frame a
            // vertex binds to. The vertex still carries its own offset along the
            // body axis, so a nose vertex re-bound to the head frame was placed
            // half a body length *behind* that frame's centre while a tail
            // vertex was thrown out in front of the tail: the mesh came out
            // turned inside out rather than turned around, which is why setting
            // the flag looked like it did nothing useful.
            //
            // A half turn about the body's normal is the missing half. It
            // negates the side and tangent components and leaves the normal
            // alone, so handedness survives and the same flank of the texture
            // stays facing outward. Mirroring the tangent component on its own
            // would be a reflection, and the far side of the fish would show.
            if (_MeshFlipForward > 0.5)
            {
                longitudinal = 1.0 - longitudinal;
                localPosition.xy = -localPosition.xy;
                localNormal.xy = -localNormal.xy;
                localTangent.xy = -localTangent.xy;
            }
            float spacing =
                instance.topology ==
                TOPOLOGY_SINGLE
                    ? 0.0
                    : _BaseDimensions.y *
                      instance.scale.y *
                      (instance.topology ==
                        TOPOLOGY_ARTICULATED_12
                        ? 0.333333333
                        : 0.5);

            if (longitudinal < 0.5)
            {
                float blend = smoothstep(
                    0.0,
                    1.0,
                    longitudinal * 2.0);
                worldPosition = lerp(
                    FramePosition(
                        localPosition,
                        -spacing,
                        tail),
                    FramePosition(
                        localPosition,
                        0.0,
                        middle),
                    blend);
                worldNormal = normalize(
                    lerp(
                        FrameNormal(
                            localNormal,
                            tail),
                        FrameNormal(
                            localNormal,
                            middle),
                        blend));
                worldTangent.xyz = lerp(
                    FrameNormal(
                        localTangent,
                        tail),
                    FrameNormal(
                        localTangent,
                        middle),
                    blend);
            }
            else
            {
                float blend = smoothstep(
                    0.0,
                    1.0,
                    (longitudinal - 0.5) * 2.0);
                worldPosition = lerp(
                    FramePosition(
                        localPosition,
                        0.0,
                        middle),
                    FramePosition(
                        localPosition,
                        spacing,
                        head),
                    blend);
                worldNormal = normalize(
                    lerp(
                        FrameNormal(
                            localNormal,
                            middle),
                        FrameNormal(
                            localNormal,
                            head),
                        blend));
                worldTangent.xyz = lerp(
                    FrameNormal(
                        localTangent,
                        middle),
                    FrameNormal(
                        localTangent,
                        head),
                    blend);
            }

            // Re-orthogonalise against the blended normal. The two lerps drift
            // apart slightly between frames, and a skewed basis tilts the
            // normal map. Not normalised here: the fragment does it once.
            worldTangent.xyz -=
                worldNormal *
                dot(worldTangent.xyz, worldNormal);

            // The bitangent sign has to follow any mirroring on the way to
            // world space, or the normal map's V detail comes out inverted.
            // Two sources can mirror: the axis swap in MeshToCanonical (an
            // odd permutation for the X and Z forward axes) and the frame
            // basis itself, whose handedness the solver does not promise.
            float frameHandedness =
                dot(
                    cross(middle.side, middle.tangent),
                    middle.normal) < 0.0
                    ? -1.0
                    : 1.0;
            float swapHandedness =
                _MeshForwardAxis == 1 ? 1.0 : -1.0;
            worldTangent.w =
                (meshTangent.w < 0.0 ? -1.0 : 1.0) *
                frameHandedness *
                swapHandedness;

            // Fade by collapsing the body onto its own middle, not by alpha.
            //
            // Alpha would mean a transparent queue, and with it sorting, a lost
            // depth prepass and a different shadow path -- a rendering decision
            // smuggled in by a gameplay feature. Shrinking stays opaque, needs
            // no material change, and at zero the triangles are degenerate so
            // nothing is drawn at all.
            //
            // The middle frame's centre is the pivot because the body already
            // turns about it; collapsing onto each frame's own centre would
            // thin the body without shortening it, leaving a line rather than a
            // vanishing fish.
            float visible = saturate(
                1.0 - _Lifecycle[instanceID].z);
            worldPosition = lerp(
                middle.center,
                worldPosition,
                visible);
            // Every position above is an affine combination of particle
            // positions (weights summing to one), so the simulation origin the
            // particles are relative to is added once, here.
            worldPosition += _SolverOrigin.xyz;

            color =
                _Particles[
                    instance.particleOffset].color;
        }
        ENDHLSL

        // Blinn-Phong instead of GGX, ambient from the probe per vertex, one
        // cube sample for reflections and no shadow lookup. That is about the
        // cheapest model that still reads as the particle fish's URP
        // Particles/Lit: same maps, same metallic/smoothness meaning, a
        // highlight that moves with the light. Additional lights are summed
        // per pixel without shadows, because at night they are most of the
        // light a school receives.
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 5.0

            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _METALLICGLOSSMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma multi_compile_fog
            // Additional lights: per-object lists in Forward, the cluster
            // loop in Forward+. Same keywords URP's own Lit shaders use.
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
            #if defined(_NORMALMAP)
                half4 tangentWS : TEXCOORD3;
            #endif
                half3 color : TEXCOORD4;
                half3 ambient : TEXCOORD5;
                half fogFactor : TEXCOORD6;
            };

            Varyings vert(
                Attributes v,
                uint instanceID : SV_InstanceID)
            {
                Varyings o;
                float3 worldPosition;
                float3 worldNormal;
                float4 worldTangent;
                float3 color;
                DeformVertex(
                    v.positionOS.xyz,
                    v.normalOS,
                    v.tangentOS,
                    instanceID,
                    worldPosition,
                    worldNormal,
                    worldTangent,
                    color);
                o.positionCS =
                    TransformWorldToHClip(worldPosition);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.positionWS = worldPosition;
                o.normalWS = worldNormal;
            #if defined(_NORMALMAP)
                o.tangentWS = worldTangent;
            #endif
                o.color = color;
                o.ambient = SampleSH(worldNormal);
                o.fogFactor =
                    ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 baseColor =
                    SAMPLE_TEXTURE2D(
                        _BaseMap,
                        sampler_BaseMap,
                        i.uv) *
                    _Tint;
            #if defined(_ALPHATEST_ON)
                clip(baseColor.a - _Cutoff);
            #endif
                half3 albedo = baseColor.rgb * i.color;

                // Same reading as URP Lit: with a map, metallic is its red
                // channel and _Metallic is ignored; smoothness is its alpha
                // scaled by _Smoothness.
            #if defined(_METALLICGLOSSMAP)
                half4 metallicGloss =
                    SAMPLE_TEXTURE2D(
                        _MetallicGlossMap,
                        sampler_MetallicGlossMap,
                        i.uv);
                half metallic = metallicGloss.r;
                half smoothness =
                    metallicGloss.a * _Smoothness;
            #else
                half metallic = _Metallic;
                half smoothness = _Smoothness;
            #endif

                half3 normalWS = normalize(i.normalWS);
            #if defined(_NORMALMAP)
                half3 normalTS = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(
                        _BumpMap,
                        sampler_BumpMap,
                        i.uv),
                    _BumpScale);
                // A negative tiling mirrors the picture on the surface, so the
                // relief has to be mirrored with it. The mesh tangents only
                // know the mesh's own UV direction.
                normalTS.x *= _BaseMap_ST.x < 0.0 ? -1.0 : 1.0;
                normalTS.y *= _BaseMap_ST.y < 0.0 ? -1.0 : 1.0;
                half3 tangentWS = normalize(i.tangentWS.xyz);
                half3 bitangentWS =
                    cross(normalWS, tangentWS) *
                    i.tangentWS.w;
                normalWS = normalize(
                    TransformTangentToWorld(
                        normalTS,
                        half3x3(
                            tangentWS,
                            bitangentWS,
                            normalWS)));
            #endif

                half3 viewDirWS =
                    GetWorldSpaceNormalizeViewDir(
                        i.positionWS);
                half3 lightDirWS = _MainLightPosition.xyz;
                half3 lightColor = _MainLightColor.rgb;
            #if defined(_LIGHT_LAYERS)
                // Same test as URP Lit: a light on none of this body's
                // rendering layers adds neither diffuse nor highlight.
                if (!IsMatchingLightLayer(
                        _MainLightLayerMask,
                        _SolverRenderingLayerMask))
                {
                    lightColor = 0;
                }
            #endif
                half mainNdotLRaw = dot(normalWS, lightDirWS);
                half NdotL = saturate(mainNdotLRaw);
                // Diffuse only. The highlight keeps the plain NdotL, or a
                // softened back would catch a highlight it cannot see.
                half mainDiffuse = saturate(
                    lerp(1.0, mainNdotLRaw, _ShadeStrength));

                half3 diffuseColor =
                    albedo * (1.0 - 0.96 * metallic);
                half3 specularColor = lerp(
                    half3(0.04, 0.04, 0.04),
                    albedo,
                    metallic);

                // Normalised Blinn-Phong. Without the (n + 8) / 8 factor a
                // glossy surface spreads the same energy over a tiny lobe and
                // the highlight all but disappears, which is why plain
                // SimpleLit looks flatter than Lit. Float, not half: at this
                // exponent half precision bands the lobe.
                float specularPower =
                    exp2(10.0 * smoothness + 1.0);
                float NdotH = saturate(
                    dot(
                        (float3)normalWS,
                        SafeNormalize(
                            (float3)lightDirWS +
                            (float3)viewDirWS)));
                half specular = (half)(
                    pow(NdotH, specularPower) *
                    (specularPower + 8.0) *
                    0.125);

                half3 color =
                    diffuseColor *
                        (i.ambient + lightColor * mainDiffuse) +
                    specularColor *
                        lightColor *
                        (specular * NdotL * _SpecularStrength);

                // Point and spot lights, such as the fire that lights the
                // school at night. Without them the fish only saw the moon and
                // read far darker than the particle fish beside them, whose
                // URP Particles/Lit does take these lights. Same diffuse and
                // highlight as the main light, without shadows.
            #if defined(_ADDITIONAL_LIGHTS) || \
                defined(_ADDITIONAL_LIGHTS_VERTEX) || \
                defined(_CLUSTER_LIGHT_LOOP)
                {
                    // LIGHT_LOOP_BEGIN reads inputData in Forward+.
                    InputData inputData = (InputData)0;
                    inputData.positionWS = i.positionWS;
                    inputData.normalizedScreenSpaceUV =
                        GetNormalizedScreenSpaceUV(i.positionCS);

                    uint lightsCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightsCount)
                        Light light = GetAdditionalLight(
                            lightIndex,
                            i.positionWS);
                        half3 addColor =
                            light.color *
                            light.distanceAttenuation;
                    #if defined(_LIGHT_LAYERS)
                        if (!IsMatchingLightLayer(
                                light.layerMask,
                                _SolverRenderingLayerMask))
                        {
                            addColor = 0;
                        }
                    #endif
                        half addNdotLRaw =
                            dot(normalWS, light.direction);
                        half addNdotL = saturate(addNdotLRaw);
                        half addDiffuse = saturate(
                            lerp(1.0, addNdotLRaw, _ShadeStrength));
                        float addNdotH = saturate(
                            dot(
                                (float3)normalWS,
                                SafeNormalize(
                                    (float3)light.direction +
                                    (float3)viewDirWS)));
                        half addSpecular = (half)(
                            pow(addNdotH, specularPower) *
                            (specularPower + 8.0) *
                            0.125);
                        color +=
                            addColor *
                            (diffuseColor * addDiffuse +
                             specularColor *
                                 (addSpecular * addNdotL *
                                  _SpecularStrength));
                    LIGHT_LOOP_END
                }
            #endif

            #if !defined(_ENVIRONMENTREFLECTIONS_OFF)
                // The global sky cube rather than per-object probes: the whole
                // school is one draw, so a probe picked at its bounds centre
                // would be no more correct and costs the blending.
                half perceptualRoughness = 1.0 - smoothness;
                half roughness =
                    perceptualRoughness *
                    perceptualRoughness;
                half3 reflectDirWS =
                    reflect(-viewDirWS, normalWS);
                half4 encoded = SAMPLE_TEXTURECUBE_LOD(
                    _GlossyEnvironmentCubeMap,
                    sampler_GlossyEnvironmentCubeMap,
                    reflectDirWS,
                    PerceptualRoughnessToMipmapLevel(
                        perceptualRoughness));
                half3 environment =
                    DecodeHDREnvironment(
                        encoded,
                        _GlossyEnvironmentCubeMap_HDR);
                half fresnelBase = 1.0 - saturate(
                    dot(normalWS, viewDirWS));
                half fresnel =
                    fresnelBase * fresnelBase *
                    fresnelBase * fresnelBase;
                half grazing = saturate(
                    smoothness +
                    lerp(0.04, 1.0, metallic));
                color +=
                    environment *
                    lerp(
                        specularColor,
                        half3(grazing, grazing, grazing),
                        fresnel) /
                    (roughness * roughness + 1.0);
            #endif

                color = MixFog(color, i.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        // URP's own bias path. The built-in TRANSFER_SHADOW_CASTER macros read
        // unity_LightShadowBias, which URP does not set.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma target 5.0
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct AttributesShadow
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            float4 vertShadow(
                AttributesShadow v,
                uint instanceID : SV_InstanceID) : SV_POSITION
            {
                float3 worldPosition;
                float3 worldNormal;
                float4 worldTangent;
                float3 color;
                DeformVertex(
                    v.positionOS.xyz,
                    v.normalOS,
                    float4(1.0, 0.0, 0.0, 1.0),
                    instanceID,
                    worldPosition,
                    worldNormal,
                    worldTangent,
                    color);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS =
                    normalize(_LightPosition - worldPosition);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(
                    ApplyShadowBias(
                        worldPosition,
                        worldNormal,
                        lightDirectionWS));
                return ApplyShadowClamping(positionCS);
            }

            half4 fragShadow() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
