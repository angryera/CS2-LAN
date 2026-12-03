Shader "CS2/GrenadeUtilityBurst"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Mode ("0 star, 1 ring, 2 ray", Float) = 0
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
        Blend One One

        Pass
        {
            Name "UtilityBurst"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Mode;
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
            };
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                float2 p = input.uv * 2.0 - 1.0;
                float r2 = dot(p, p);
                float mask;
                if (_Mode < 0.5)
                {
                    // Compact hot centre with the sharp horizontal and short
                    // diagonal streaks seen around an overexposed flash.
                    float core = exp(-r2 * 34.0);
                    float horizontal = exp(-p.y * p.y * 300.0) *
                        exp(-p.x * p.x * 2.8);
                    float vertical = exp(-p.x * p.x * 210.0) *
                        exp(-p.y * p.y * 9.0);
                    float diagonal = exp(-pow(p.y - p.x * 0.72, 2.0) * 175.0) *
                        exp(-r2 * 5.5);
                    mask = core * 1.3 + horizontal * 0.76 +
                        vertical * 0.27 + diagonal * 0.18;
                }
                else if (_Mode < 1.5)
                {
                    // Thin, expanding contact wave on the nearest surface.
                    float radius = length(p);
                    float ripple = 0.012 * sin(atan2(p.y, p.x) * 11.0);
                    mask = exp(-pow((radius - 0.72 - ripple) * 32.0, 2.0)) *
                        (0.82 + 0.18 * sin(atan2(p.y, p.x) * 7.0));
                }
                else
                {
                    // Tapered directional streak, soft enough to avoid a
                    // geometric spike when viewed close to the detonation.
                    float width = lerp(0.22, 0.015, input.uv.y);
                    mask = exp(-pow(p.x / width, 2.0) * 2.2) *
                        smoothstep(0.0, 0.20, input.uv.y) *
                        (1.0 - smoothstep(0.68, 1.0, input.uv.y));
                }
                return half4(_Color.rgb * mask * _Color.a, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
