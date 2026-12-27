// A mesh bent along the head, middle and tail frames of a body, one instance per body, shaded with
// URP lighting and Light Layers filtering while preserving Single Pass Instanced and Multiview XR
// rendering (ParticleRendering 1.2.0 REND-02, REND-05). Ported from Unified-Solver
// SolverArticulatedMesh.shader: the frames come from ParticleBodyFrame.hlsl, each vertex blends
// the tail and middle frames or the middle and head frames by smoothstep of its position along the
// forward axis (mapped by proper rotation so X and Z forward meshes keep outward winding), tangents
// deform with the same frames and are re-orthogonalised for normal mapping, a lifecycle hidden
// fraction collapses the mesh onto the middle frame centre, and the world's _SimulationOrigin is
// added once at the end. _BodyIndices maps the stereo-resolved instance index to _Bodies and
// _Lifecycle. Albedo is texture * _BaseColor * appearance _Color * body colour.
Shader "Yu5h1Lib/Particles/ArticulatedMesh"
{
    Properties
    {
        [HideInInspector] _ParticleDrawKind ("Particle draw kind", Float) = 3
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _SpecularStrength ("Specular Strength", Range(0, 4)) = 1
        _ShadeStrength ("Shade Strength", Range(0, 1)) = 1
        [ToggleUI] _EnvironmentReflections ("Environment Reflections", Float) = 1
        [ToggleUI] _AlphaClip ("Alpha Clip", Float) = 0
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
        #define PARTICLE_WORLD_READ_ONLY
        #include "Packages/com.yu5h1.motion/Runtime/Particles/Shaders/ParticleWorldData.hlsl"
        #include "Packages/com.yu5h1.motion/Runtime/Particles/Shaders/ParticleBodyFrame.hlsl"
        #include "Packages/com.yu5h1.motion/Runtime/Particles/Rendering/Shaders/ParticleDrawCommon.hlsl"

        StructuredBuffer<ParticleBody> _Bodies;
        StructuredBuffer<uint> _BodyIndices;
        StructuredBuffer<float4> _Lifecycle;
        uint _HasLifecycle;

        float3 _MeshCenter;
        float3 _MeshSize;
        float3 _VisualScale;
        float _FitToDimensions;
        int _MeshForwardAxis;
        float _MeshAxisMin;
        float _MeshAxisLength;
        float _MeshFlipForward;
        float4 _Color;

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);
        TEXTURE2D(_MetallicGlossMap);
        SAMPLER(sampler_MetallicGlossMap);

        CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _BaseColor;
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
                return float3(value.z, value.x, value.y);
            if (_MeshForwardAxis == 1)
                return value;
            return float3(-value.x, value.z, value.y);
        }

        float3 CanonicalScaleToMesh(float3 value)
        {
            if (_MeshForwardAxis == 0)
                return float3(value.y, value.z, value.x);
            if (_MeshForwardAxis == 1)
                return value;
            return float3(value.x, value.z, value.y);
        }

        float3 BaseVisualScale(float3 dimensions)
        {
            if (_FitToDimensions < 0.5)
                return _VisualScale;
            float3 target = CanonicalScaleToMesh(dimensions);
            return target / max(_MeshSize, float3(0.000001, 0.000001, 0.000001)) * _VisualScale;
        }

        float3 FramePosition(float3 localPosition, float restCenter, BodyFrame frame)
        {
            return frame.center +
                frame.side * localPosition.x +
                frame.tangent * (localPosition.y - restCenter) +
                frame.normal * localPosition.z;
        }

        float3 FrameNormal(float3 localNormal, BodyFrame frame)
        {
            return normalize(
                frame.side * localNormal.x +
                frame.tangent * localNormal.y +
                frame.normal * localNormal.z);
        }

        void DeformVertex(
            float3 meshPosition,
            float3 meshNormal,
            float4 meshTangent,
            uint instanceIndex,
            out float3 worldPosition,
            out float3 worldNormal,
            out float4 worldTangent,
            out float4 color)
        {
            uint bodyIndex = _BodyIndices[instanceIndex];
            ParticleBody body = _Bodies[bodyIndex];
            BodyFrame head = GetBodyFrame(body, 0u);
            BodyFrame middle = GetBodyFrame(body, 1u);
            BodyFrame tail = GetBodyFrame(body, 2u);

            float3 meshScale = CanonicalScaleToMesh(body.scale.xyz);
            float3 baseVisualScale = BaseVisualScale(body.dimensions);
            float3 combinedScale = baseVisualScale * meshScale;
            float3 localPosition = MeshToCanonical((meshPosition - _MeshCenter) * combinedScale);
            float3 localNormal = normalize(MeshToCanonical(
                meshNormal / max(abs(combinedScale), float3(0.0001, 0.0001, 0.0001))));
            float3 localTangent = SafeNormalize(MeshToCanonical(meshTangent.xyz * combinedScale));
            float longitudinal = saturate(
                (AxisCoordinate(meshPosition) - _MeshAxisMin) / max(_MeshAxisLength, 0.000001));
            if (_MeshFlipForward > 0.5)
            {
                longitudinal = 1.0 - longitudinal;
                localPosition.xy = -localPosition.xy;
                localNormal.xy = -localNormal.xy;
                localTangent.xy = -localTangent.xy;
            }
            float spacing = body.topology == BODY_SINGLE
                ? 0.0
                : body.dimensions.y * body.scale.y * (body.topology == BODY_ARTICULATED_12 ? 0.333333333 : 0.5);

            if (longitudinal < 0.5)
            {
                float blend = smoothstep(0.0, 1.0, longitudinal * 2.0);
                worldPosition = lerp(
                    FramePosition(localPosition, -spacing, tail),
                    FramePosition(localPosition, 0.0, middle),
                    blend);
                worldNormal = normalize(lerp(
                    FrameNormal(localNormal, tail),
                    FrameNormal(localNormal, middle),
                    blend));
                worldTangent.xyz = lerp(
                    FrameNormal(localTangent, tail),
                    FrameNormal(localTangent, middle),
                    blend);
            }
            else
            {
                float blend = smoothstep(0.0, 1.0, (longitudinal - 0.5) * 2.0);
                worldPosition = lerp(
                    FramePosition(localPosition, 0.0, middle),
                    FramePosition(localPosition, spacing, head),
                    blend);
                worldNormal = normalize(lerp(
                    FrameNormal(localNormal, middle),
                    FrameNormal(localNormal, head),
                    blend));
                worldTangent.xyz = lerp(
                    FrameNormal(localTangent, middle),
                    FrameNormal(localTangent, head),
                    blend);
            }

            worldTangent.xyz -= worldNormal * dot(worldTangent.xyz, worldNormal);
            float frameHandedness = dot(cross(middle.side, middle.tangent), middle.normal) < 0.0 ? -1.0 : 1.0;
            worldTangent.w = (meshTangent.w < 0.0 ? -1.0 : 1.0) * frameHandedness;

            float visible = _HasLifecycle != 0u ? saturate(1.0 - _Lifecycle[bodyIndex].z) : 1.0;
            worldPosition = lerp(middle.center, worldPosition, visible) + _SimulationOrigin;
            color = BodyColor(body);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _METALLICGLOSSMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.yu5h1.motion/Runtime/Particles/Rendering/Shaders/ParticleDrawCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                PARTICLE_VERTEX_INSTANCE_ID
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
                half4 color : TEXCOORD4;
                half3 ambient : TEXCOORD5;
                half fogFactor : TEXCOORD6;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                PARTICLE_SETUP_INSTANCE(v);
                Varyings o = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 worldPosition;
                float3 worldNormal;
                float4 worldTangent;
                float4 color;
                DeformVertex(
                    v.positionOS.xyz,
                    v.normalOS,
                    v.tangentOS,
                    PARTICLE_INSTANCE_INDEX(v),
                    worldPosition,
                    worldNormal,
                    worldTangent,
                    color);
                o.positionCS = TransformWorldToHClip(worldPosition);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.positionWS = worldPosition;
                o.normalWS = (half3)worldNormal;
            #if defined(_NORMALMAP)
                o.tangentWS = (half4)worldTangent;
            #endif
                o.color = (half4)color;
                o.ambient = SampleSH(worldNormal);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                half4 baseColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor * (half4)_Color;
            #if defined(_ALPHATEST_ON)
                clip(baseColor.a - _Cutoff);
            #endif
                half3 albedo = baseColor.rgb * i.color.rgb;

            #if defined(_METALLICGLOSSMAP)
                half4 metallicGloss = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, i.uv);
                half metallic = metallicGloss.r;
                half smoothness = metallicGloss.a * _Smoothness;
            #else
                half metallic = _Metallic;
                half smoothness = _Smoothness;
            #endif

                half3 normalWS = normalize(i.normalWS);
            #if defined(_NORMALMAP)
                normalWS = ApplyParticleNormalMap(
                    normalWS,
                    i.tangentWS,
                    SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv),
                    _BumpScale,
                    _BaseMap_ST.xy);
            #endif

                half3 lit = ShadeParticleUrp(
                    i.positionWS,
                    i.positionCS,
                    normalWS,
                    albedo,
                    metallic,
                    smoothness,
                    _SpecularStrength,
                    _ShadeStrength,
                    i.ambient,
                    i.fogFactor);
                return half4(lit, 1.0);
            }
            ENDHLSL
        }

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
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma shader_feature_local_fragment _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct AttributesShadow
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                PARTICLE_VERTEX_INSTANCE_ID
            };

            struct VaryingsShadow
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            VaryingsShadow vertShadow(AttributesShadow v)
            {
                PARTICLE_SETUP_INSTANCE(v);
                VaryingsShadow o = (VaryingsShadow)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 worldPosition;
                float3 worldNormal;
                float4 worldTangent;
                float4 color;
                DeformVertex(
                    v.positionOS.xyz,
                    v.normalOS,
                    float4(1.0, 0.0, 0.0, 1.0),
                    PARTICLE_INSTANCE_INDEX(v),
                    worldPosition,
                    worldNormal,
                    worldTangent,
                    color);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - worldPosition);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(worldPosition, worldNormal, lightDirectionWS));
                o.positionCS = ApplyShadowClamping(positionCS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half4 fragShadow(VaryingsShadow i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            #if defined(_ALPHATEST_ON)
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * _BaseColor.a * (half)_Color.a;
                clip(alpha - _Cutoff);
            #endif
                return 0;
            }
            ENDHLSL
        }
    }
}
