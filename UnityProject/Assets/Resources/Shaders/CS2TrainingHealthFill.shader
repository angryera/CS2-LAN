Shader "CS2/TrainingHealthFill"
{
    Properties
    {
        _DamageFraction ("Damage fraction", Range(0, 1)) = 0
        _BottomY ("Body bottom", Float) = 0
        _TopY ("Body top", Float) = 1.8
        _Pulse ("Hit pulse", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+1" "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "TrainingHealthFill"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _DamageFraction;
                float _BottomY;
                float _TopY;
                float _Pulse;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float worldY : TEXCOORD0;
            };
            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 world = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(world);
                output.worldY = world.y;
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                float height = saturate((input.worldY - _BottomY) /
                    max(0.1, _TopY - _BottomY));
                clip(_DamageFraction - height);
                float edge = 1.0 - smoothstep(0.0, 0.025,
                    _DamageFraction - height);
                half3 red = lerp(half3(0.55, 0.045, 0.035),
                    half3(1.0, 0.20, 0.12), edge);
                return half4(red, 0.58 + edge * 0.18 + _Pulse * 0.10);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
