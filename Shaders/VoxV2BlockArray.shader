// VoxV2 — single-pass mobile-first chunk shader.
//
// Vertex format (from VoxMesher): position OS, TEXCOORD0 (uv.xy = face uv, uv.z = slice
// index), TEXCOORD1 (baked face_shade × AO). 28 B/vert.
//
// Optional features behind shader_feature_local keywords — when off, the corresponding
// math is COMPILED OUT, not just zeroed at runtime. With every keyword off the fragment
// shader reduces to the original baseline: texture sample × baked light × fog mix.
//   _GRASSTINT_ON      — per-fragment world-XZ noise tint on grass slices
//   _WINDSWAY_ON       — per-vertex horizontal sway on foliage block ids
//   _GODRAYS_ON        — per-fragment sun-direction halo
//   _RECEIVE_SHADOWS_ON — sample MainLight shadowmap; otherwise skip shadow coord + sample
//
// VoxV2LookSettings drives EnableKeyword / DisableKeyword on the chunk materials when the
// matching toggle in the settings panel flips, so the runtime cost is exactly what's on.
Shader "VoxV2/BlockArray"
{
    Properties
    {
        [MainTexture] _BaseMap ("Block Array (Tex2DArray)", 2DArray) = "white" {}
        [MainColor]   _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _AlphaClip ("Alpha Clip", Range(0, 1)) = 0.5
        [Toggle(_ALPHACUTOUT_ON)] _AlphaCutout ("Alpha Cutout", Float) = 0

        [Toggle(_GRASSTINT_ON)] _GrassTintEnable ("Grass Tint Enable", Float) = 0
        _GrassTintStrength ("Grass Tint Strength", Range(0, 0.5)) = 0.12
        _GrassTintScale    ("Grass Tint Scale (world units)", Range(0.005, 0.5)) = 0.04
        _GrassTintWarm     ("Grass Tint Warm",  Color) = (1.05, 1.00, 0.78, 1)
        _GrassTintCool     ("Grass Tint Cool",  Color) = (0.70, 0.95, 0.65, 1)

        [Toggle(_WINDSWAY_ON)] _WindEnable ("Wind Sway Enable", Float) = 0
        _WindAmplitude ("Wind Amplitude", Range(0, 0.2)) = 0.04
        _WindSpeed     ("Wind Speed", Range(0, 4)) = 1.5

        _MainLightStrength ("Main Light Brightness", Range(0.3, 2.5)) = 1.0

        [Toggle(_RECEIVE_SHADOWS_ON)] _ReceiveShadowsEnable ("Receive Shadows", Float) = 0
        _ShadowStrength ("Shadow Strength", Range(0, 1)) = 0.75
        _ShadowFloor    ("Shadow Floor", Range(0.1, 1)) = 0.45

        [Toggle(_GODRAYS_ON)] _GodRaysEnable ("God Rays Enable", Float) = 0
        _GodRaysStrength  ("God Rays Strength", Range(0, 1)) = 0.35
        _GodRaysSharpness ("God Rays Sharpness", Range(1, 32)) = 8
        _GodRaysColor     ("God Rays Color", Color) = (1.0, 0.85, 0.55, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma require 2darray
            #pragma shader_feature_local _ALPHACUTOUT_ON
            #pragma shader_feature_local _GRASSTINT_ON
            #pragma shader_feature_local _WINDSWAY_ON
            #pragma shader_feature_local _GODRAYS_ON
            #pragma shader_feature_local _RECEIVE_SHADOWS_ON
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #if defined(_RECEIVE_SHADOWS_ON) || defined(_GODRAYS_ON)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #endif
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderVariablesFunctions.hlsl"

            TEXTURE2D_ARRAY(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float  _AlphaClip;
                float  _GrassTintStrength;
                float  _GrassTintScale;
                float4 _GrassTintWarm;
                float4 _GrassTintCool;
                float  _WindAmplitude;
                float  _WindSpeed;
                float  _MainLightStrength;
                float  _ShadowStrength;
                float  _ShadowFloor;
                float  _GodRaysStrength;
                float  _GodRaysSharpness;
                float4 _GodRaysColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 uv         : TEXCOORD0;
                float  light      : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 uv          : TEXCOORD0;
                float  light       : TEXCOORD1;
                float  fogFactor   : TEXCOORD2;
                #if defined(_GRASSTINT_ON)
                    float2 worldXZ : TEXCOORD3;
                #endif
                #if defined(_GODRAYS_ON) || defined(_RECEIVE_SHADOWS_ON)
                    float3 worldPos : TEXCOORD4;
                #endif
                #if defined(_RECEIVE_SHADOWS_ON)
                    float4 shadowCoord : TEXCOORD5;
                #endif
            };

            #if defined(_GRASSTINT_ON)
                float Hash2D(float2 p)
                {
                    p = frac(p * float2(123.34, 456.21));
                    p += dot(p, p + 45.32);
                    return frac(p.x * p.y);
                }

                float Noise2D(float2 p)
                {
                    float2 i = floor(p);
                    float2 f = frac(p);
                    f = f * f * (3.0 - 2.0 * f);
                    float a = Hash2D(i);
                    float b = Hash2D(i + float2(1, 0));
                    float c = Hash2D(i + float2(0, 1));
                    float d = Hash2D(i + float2(1, 1));
                    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
                }
            #endif

            #if defined(_WINDSWAY_ON)
                float IsFoliage(float blockId)
                {
                    float a = step(9.5, blockId)  * step(blockId, 12.5);
                    float b = step(13.5, blockId) * step(blockId, 15.5);
                    float c = step(23.5, blockId) * step(blockId, 26.5);
                    return saturate(a + b + c);
                }
            #endif

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                float3 worldPos = TransformObjectToWorld(IN.positionOS.xyz);

                #if defined(_WINDSWAY_ON)
                    float slice = floor(IN.uv.z + 0.5);
                    float blockId = floor(slice * (1.0 / 6.0)) + 1.0;
                    float foliage = IsFoliage(blockId);
                    float t = _Time.y * _WindSpeed;
                    worldPos.x += sin(t + worldPos.x * 0.3 + worldPos.z * 0.5) * _WindAmplitude * foliage;
                    worldPos.z += cos(t * 0.8 + worldPos.z * 0.3) * _WindAmplitude * 0.6 * foliage;
                #endif

                OUT.positionHCS = TransformWorldToHClip(worldPos);
                OUT.uv          = IN.uv;
                OUT.light       = IN.light;
                OUT.fogFactor   = ComputeFogFactor(OUT.positionHCS.z);

                #if defined(_GRASSTINT_ON)
                    OUT.worldXZ = worldPos.xz;
                #endif
                #if defined(_GODRAYS_ON) || defined(_RECEIVE_SHADOWS_ON)
                    OUT.worldPos = worldPos;
                #endif
                #if defined(_RECEIVE_SHADOWS_ON)
                    OUT.shadowCoord = TransformWorldToShadowCoord(worldPos);
                #endif
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                float slice = floor(IN.uv.z + 0.5);
                half4 c = SAMPLE_TEXTURE2D_ARRAY(_BaseMap, sampler_BaseMap, IN.uv.xy, slice);
                c.rgb *= _BaseColor.rgb;

                #ifdef _ALPHACUTOUT_ON
                    clip(c.a - _AlphaClip);
                #endif

                #if defined(_GRASSTINT_ON)
                    float blockId = floor(slice * (1.0 / 6.0)) + 1.0;
                    float tintMask = 1.0 - saturate(abs(blockId - 1.0));
                    float n = Noise2D(IN.worldXZ * _GrassTintScale);
                    half3 tint = lerp(_GrassTintCool.rgb, _GrassTintWarm.rgb, n);
                    c.rgb = lerp(c.rgb, c.rgb * tint, _GrassTintStrength * tintMask);
                #endif

                float lit = IN.light * _MainLightStrength;

                #if defined(_RECEIVE_SHADOWS_ON)
                    Light mainLight = GetMainLight(IN.shadowCoord, IN.worldPos, half4(1, 1, 1, 1));
                    float shadowAtten = mainLight.shadowAttenuation;
                    float shadowFactor = lerp(1.0, lerp(_ShadowFloor, 1.0, shadowAtten), _ShadowStrength);
                    lit *= shadowFactor;
                #endif

                c.rgb *= lit;

                #if defined(_GODRAYS_ON)
                    Light gr = GetMainLight();
                    float3 viewDir = normalize(IN.worldPos - _WorldSpaceCameraPos.xyz);
                    float sunDot = saturate(dot(viewDir, -gr.direction));
                    float halo = pow(sunDot, _GodRaysSharpness);
                    c.rgb += _GodRaysColor.rgb * (halo * _GodRaysStrength);
                #endif

                c.rgb = MixFog(c.rgb, IN.fogFactor);
                return c;
            }
            ENDHLSL
        }

        // ── ShadowCaster pass — chunks contribute to the main-light shadow map ───
        // Only rendered when MeshRenderer.shadowCastingMode != Off AND the directional
        // light has shadows enabled. VoxV2LookSettings flips the renderer flags only
        // when the Soft Sun Shadows toggle goes ON, so this pass is dead weight in the
        // default state — no perf cost.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma require 2darray
            #pragma shader_feature_local _ALPHACUTOUT_ON
            #pragma shader_feature_local _WINDSWAY_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D_ARRAY(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float  _AlphaClip;
                float  _GrassTintStrength;
                float  _GrassTintScale;
                float4 _GrassTintWarm;
                float4 _GrassTintCool;
                float  _WindAmplitude;
                float  _WindSpeed;
                float  _MainLightStrength;
                float  _ShadowStrength;
                float  _ShadowFloor;
                float  _GodRaysStrength;
                float  _GodRaysSharpness;
                float4 _GodRaysColor;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttr
            {
                float4 positionOS : POSITION;
                float3 uv         : TEXCOORD0;
                float  light      : TEXCOORD1;
            };

            struct ShadowVary
            {
                float4 positionCS : SV_POSITION;
                #ifdef _ALPHACUTOUT_ON
                    float3 uv : TEXCOORD0;
                #endif
            };

            float4 GetShadowPositionHClip(float3 positionOS, float3 uvSlice)
            {
                float3 worldPos = TransformObjectToWorld(positionOS);

                #if defined(_WINDSWAY_ON)
                    float slice = floor(uvSlice.z + 0.5);
                    float blockId = floor(slice * (1.0 / 6.0)) + 1.0;
                    float a = step(9.5, blockId)  * step(blockId, 12.5);
                    float b = step(13.5, blockId) * step(blockId, 15.5);
                    float c = step(23.5, blockId) * step(blockId, 26.5);
                    float foliage = saturate(a + b + c);
                    float t = _Time.y * _WindSpeed;
                    worldPos.x += sin(t + worldPos.x * 0.3 + worldPos.z * 0.5) * _WindAmplitude * foliage;
                    worldPos.z += cos(t * 0.8 + worldPos.z * 0.3) * _WindAmplitude * 0.6 * foliage;
                #endif

                float3 normalWS = float3(0, 1, 0);
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(worldPos, normalWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return positionCS;
            }

            ShadowVary ShadowVert(ShadowAttr IN)
            {
                ShadowVary OUT;
                OUT.positionCS = GetShadowPositionHClip(IN.positionOS.xyz, IN.uv);
                #ifdef _ALPHACUTOUT_ON
                    OUT.uv = IN.uv;
                #endif
                return OUT;
            }

            half4 ShadowFrag(ShadowVary IN) : SV_Target
            {
                #ifdef _ALPHACUTOUT_ON
                    float slice = floor(IN.uv.z + 0.5);
                    half a = SAMPLE_TEXTURE2D_ARRAY(_BaseMap, sampler_BaseMap, IN.uv.xy, slice).a;
                    clip(a - _AlphaClip);
                #endif
                return 0;
            }
            ENDHLSL
        }
    }
}
