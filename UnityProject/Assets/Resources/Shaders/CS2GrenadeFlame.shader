Shader "CS2/GrenadeFlame"
{
    Properties
    {
        _MainTex ("CS2 fire sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Variation ("Flame variation", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "GrenadeFlame"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Color;
                float _Variation;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float fogFactor : TEXCOORD1;
            };
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                float height = input.uv.y;
                float horizontal = input.uv.x - 0.5;
                float sway = (sin(_Time.y * 6.2 + height * 8.3 +
                    _Variation * 1.7) * 0.06 +
                    sin(_Time.y * 10.8 - height * 13.0 +
                    _Variation * 2.3) * 0.025) *
                    height * height;
                float x = horizontal - sway;
                float width = lerp(0.40 +
                    0.055 * sin(_Variation * 2.6), 0.075,
                    smoothstep(0.08, 0.96, height));
                float waviness = 0.025 * sin(x * 31.0 +
                    height * 14.0 - _Time.y * 9.0 + _Variation * 3.1);
                float side = 1.0 - smoothstep(width - 0.08 + waviness,
                    width + waviness, abs(x));
                float top = 0.66 + 0.11 * sin(_Variation * 1.4) +
                    0.14 * sin(x * (12.0 +
                        3.0 * sin(_Variation)) - _Time.y * 7.4 +
                        _Variation * 2.2) +
                    0.09 * sin(x * 27.0 + _Time.y * 11.7 -
                        _Variation * 1.8);
                float tip = 1.0 - smoothstep(top - 0.12,
                    top + 0.025, height);
                float baseFade = smoothstep(0.0, 0.045, height);
                float2 spriteUv = float2(input.uv.x - sway * 0.7 +
                    0.07 * sin(_Variation), height);
                half4 source = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex,
                    spriteUv * _MainTex_ST.xy + _MainTex_ST.zw);
                float detail = 0.16 + 0.84 * source.a;
                float heat = pow(saturate(1.0 - height), 1.2);
                half3 orange = half3(1.0, 0.28, 0.035);
                half3 yellow = half3(1.0, 0.83, 0.25);
                half3 flame = lerp(orange, yellow, heat);
                flame *= 0.54 + 0.46 * source.rgb;
                half4 color = half4(flame * _Color.rgb,
                    side * tip * baseFade * detail * _Color.a);
                color.rgb = MixFog(color.rgb, input.fogFactor);
                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
