// Default URP shader for rigid fragments drawn at their rigid group pose, with URP Light Layers
// filtering and Single Pass Instanced / Multiview XR support (ParticleRendering 1.2.0 REND-02,
// REND-06). The world-space object matrix of every instance comes from ParticleRigidInstancing.hlsl
// (including _SimulationOrigin), so one instanced draw per mesh variant poses all fragments on the
// GPU. Shading shares ShadeParticleUrp with ArticulatedMesh, filtering main and additional lights
// by _ParticleRenderingLayerMask; a URP Shader Graph can replace it by calling
// ParticleRigidInstancing.hlsl from a Custom Function.
Shader "Yu5h1Lib/Particles/RigidMesh"
{
    Properties
    {
        [HideInInspector] _ParticleDrawKind ("Particle draw kind", Float) = 4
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
        #pragma never_use_dxc
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.yu5h1.motion/Runtime/Particles/Rendering/Shaders/ParticleDrawCommon.hlsl"
        #include "Packages/com.yu5h1.motion/Runtime/Particles/Rendering/Shaders/ParticleRigidInstancing.hlsl"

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
            #pragma instancing_options procedural:ParticleRigidInstancingSetup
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
                half3 ambient : TEXCOORD4;
                half fogFactor : TEXCOORD5;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                PARTICLE_SETUP_INSTANCE(v);
                Varyings o = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 worldPosition = TransformObjectToWorld(v.positionOS.xyz);
                float3 worldNormal = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(worldPosition);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.positionWS = worldPosition;
                o.normalWS = (half3)worldNormal;
            #if defined(_NORMALMAP)
                float3 worldTangent = TransformObjectToWorldDir(v.tangentOS.xyz);
                float handedness = dot(
                    cross(unity_ObjectToWorld._m00_m10_m20, unity_ObjectToWorld._m01_m11_m21),
                    unity_ObjectToWorld._m02_m12_m22) < 0.0 ? -1.0 : 1.0;
                o.tangentWS = half4((half3)worldTangent, (half)((v.tangentOS.w < 0.0 ? -1.0 : 1.0) * handedness));
            #endif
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
                    baseColor.rgb,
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
            #pragma instancing_options procedural:ParticleRigidInstancingSetup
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

                float3 worldPosition = TransformObjectToWorld(v.positionOS.xyz);
                float3 worldNormal = TransformObjectToWorldNormal(v.normalOS);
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
