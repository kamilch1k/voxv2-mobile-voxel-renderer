// VoxV2 — water. Uses the baked light value just like the opaque shader so water still
// gets the per-face shading + AO darkening at edges. Adds:
// - vertex Y wave (low amplitude, no fillrate cost) so the surface ripples
// - UV scroll (per-fragment but just a single madd, free on mobile)
// - fog mix so distant water blends into the horizon instead of popping
Shader "VoxV2/Water"
{
    Properties
    {
        [MainTexture] _BaseMap ("Block Array (Tex2DArray)", 2DArray) = "white" {}
        [MainColor]   _BaseColor ("Tint", Color) = (0.4, 0.6, 0.95, 0.75)

        _WaveAmplitude ("Wave Amplitude (world Y)", Range(0, 0.2)) = 0.04
        _WaveFrequency ("Wave Frequency (world units)", Range(0.05, 1.0)) = 0.35
        _WaveSpeed     ("Wave Speed", Range(0, 4)) = 1.2
        _UVScroll      ("UV Scroll (x,y per second)", Vector) = (0.04, 0.02, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma require 2darray
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderVariablesFunctions.hlsl"

            TEXTURE2D_ARRAY(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float  _WaveAmplitude;
                float  _WaveFrequency;
                float  _WaveSpeed;
                float4 _UVScroll;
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
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                float3 worldPos = TransformObjectToWorld(IN.positionOS.xyz);

                // Tiny sin wave on Y based on world XZ + time. 3 ALU ops, no fillrate cost.
                float t = _Time.y * _WaveSpeed;
                float phase = (worldPos.x + worldPos.z) * _WaveFrequency + t;
                worldPos.y += sin(phase) * _WaveAmplitude;

                OUT.positionHCS = TransformWorldToHClip(worldPos);
                OUT.uv          = IN.uv;
                OUT.light       = IN.light;
                OUT.fogFactor   = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                float2 scrolledUV = IN.uv.xy + _UVScroll.xy * _Time.y;
                float slice = floor(IN.uv.z + 0.5);
                half4 c = SAMPLE_TEXTURE2D_ARRAY(_BaseMap, sampler_BaseMap, scrolledUV, slice);
                c.rgb *= _BaseColor.rgb * IN.light;
                c.a   *= _BaseColor.a;
                c.rgb = MixFog(c.rgb, IN.fogFactor);
                return c;
            }
            ENDHLSL
        }
    }
}
