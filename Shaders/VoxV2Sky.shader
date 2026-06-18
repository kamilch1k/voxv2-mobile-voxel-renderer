// VoxV2 - procedural skybox.
//
// Smooth three-stop gradient (Bottom -> Mid -> Top) controlled by a power curve so
// there's no visible horizon seam. Defaults: bright violet at dir.y=-1, mid blue-violet
// at dir.y=0, bright "alive" sky-blue at dir.y=+1. A warm sun + halo sits on top.
// Optional voxel-quantised cloud layer via _CLOUDS_ON keyword.
Shader "VoxV2/Sky"
{
    Properties
    {
        [Header(Gradient)]
        _BottomColor ("Bottom (dir.y = -1)", Color) = (0.85, 0.92, 1.00, 1)
        _MidColor    ("Mid (dir.y = 0)",     Color) = (0.55, 0.75, 1.00, 1)
        _TopColor    ("Top (dir.y = +1)",    Color) = (0.25, 0.55, 0.95, 1)
        _GradientPower ("Gradient Power", Range(0.4, 4.0)) = 1.4

        [Header(Sun)]
        _SunDirection ("Sun Direction", Vector) = (0.45, 0.55, 0.35, 0)
        _SunColor     ("Sun Color",  Color) = (1.0, 0.92, 0.72, 1)
        _SunHaloColor ("Sun Halo",   Color) = (1.0, 0.78, 0.55, 1)
        _SunSize      ("Sun Size",     Range(0.95, 0.9999)) = 0.997
        _SunSoft      ("Sun Softness", Range(0.0, 0.05))    = 0.004
        _SunHaloSize  ("Sun Halo Reach", Range(0.5, 0.999)) = 0.92
        _SunHaloStrength ("Halo Strength", Range(0, 1)) = 0.50

        [Header(Clouds)]
        [Toggle(_CLOUDS_ON)] _CloudsEnable ("Enable Clouds", Float) = 1
        _CloudColor    ("Cloud Color",    Color) = (1, 1, 1, 1)
        _CloudDensity  ("Cloud Density Threshold", Range(0.2, 0.9)) = 0.62
        _CloudScale    ("Cloud Cell Scale", Range(2, 40)) = 14
        _CloudSpeed    ("Cloud Drift Speed", Range(0, 2)) = 0.22
        _CloudHeight   ("Cloud Plane Height", Range(0.5, 4)) = 1.4
        _CloudFade     ("Cloud Horizon Fade", Range(0.0, 0.6)) = 0.18
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _CLOUDS_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // Every property in the Properties block must also be in UnityPerMaterial for
            // SRP Batcher compatibility — even unused-by-the-shader keyword backers like
            // _CloudsEnable. Missing entries make URP fall back to per-material draws.
            CBUFFER_START(UnityPerMaterial)
                float4 _BottomColor;
                float4 _MidColor;
                float4 _TopColor;
                float  _GradientPower;
                float4 _SunDirection;
                float4 _SunColor;
                float4 _SunHaloColor;
                float  _SunSize;
                float  _SunSoft;
                float  _SunHaloSize;
                float  _SunHaloStrength;
                float  _CloudsEnable;
                float4 _CloudColor;
                float  _CloudDensity;
                float  _CloudScale;
                float  _CloudSpeed;
                float  _CloudHeight;
                float  _CloudFade;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings   { float4 positionHCS : SV_POSITION; float3 dirOS : TEXCOORD0; };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.dirOS = IN.positionOS.xyz;
                return OUT;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            #if defined(_CLOUDS_ON)
                float SampleClouds(float3 dir)
                {
                    float upFade = smoothstep(_CloudFade, _CloudFade + 0.25, dir.y);
                    if (upFade <= 0.0) return 0.0;

                    float2 cloudUV = dir.xz / max(0.05, dir.y) * (1.0 / _CloudHeight);
                    cloudUV += _Time.y * _CloudSpeed * float2(0.07, 0.04);

                    float2 cell  = floor(cloudUV * _CloudScale);
                    float  n     = Hash21(cell);
                    float  n2    = Hash21(cell + 17.3);

                    float dense  = step(_CloudDensity, n);
                    float wisp   = step(_CloudDensity - 0.12, n) * (1.0 - dense) * 0.45;
                    float subOk  = step(0.25, n2);
                    return (dense + wisp) * upFade * subOk;
                }
            #endif

            half4 Frag(Varyings IN) : SV_Target
            {
                float3 dir = normalize(IN.dirOS);

                // Smooth gradient. t=0 at dir.y=-1 (bottom), t=1 at dir.y=+1 (top).
                float t = saturate((dir.y + 1.0) * 0.5);
                float tPow = pow(t, _GradientPower);

                half3 col;
                if (tPow < 0.5)
                    col = lerp(_BottomColor.rgb, _MidColor.rgb, tPow * 2.0);
                else
                    col = lerp(_MidColor.rgb, _TopColor.rgb, (tPow - 0.5) * 2.0);

                // Sun + halo.
                float3 sunDir = normalize(_SunDirection.xyz);
                float sunDot  = dot(dir, sunDir);
                float halo = smoothstep(_SunHaloSize, _SunSize, sunDot) * _SunHaloStrength;
                col += _SunHaloColor.rgb * halo;
                float disc = smoothstep(_SunSize - _SunSoft, _SunSize + _SunSoft, sunDot);
                col = lerp(col, _SunColor.rgb, disc);

                #if defined(_CLOUDS_ON)
                    float clouds = SampleClouds(dir);
                    col = lerp(col, _CloudColor.rgb, clouds);
                #endif

                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    // Fallback magenta-prevention: if URP isn't available for some reason, render plain
    // blue so the user can tell the shader is alive but the SubShader picker missed URP.
    FallBack "Sprites/Default"
}
