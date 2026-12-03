Shader "CS2/GrenadeTransparent"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Shape ("Effect shape", Float) = 0
        _SmokeTex ("Smoke texture", 2D) = "white" {}
        _SmokeTexNext ("Next smoke texture", 2D) = "white" {}
        _SmokeBodyTex ("Smoke body texture", 2D) = "white" {}
        _SmokeBlend ("Smoke frame blend", Range(0, 1)) = 0
        _SmokeShotCount ("Smoke shot count", Float) = 0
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
        LOD 100

        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "GrenadeTransparent"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_SmokeTex);
            SAMPLER(sampler_SmokeTex);
            TEXTURE2D(_SmokeTexNext);
            SAMPLER(sampler_SmokeTexNext);
            TEXTURE2D(_SmokeBodyTex);
            SAMPLER(sampler_SmokeBodyTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Shape;
                float _SmokeBlend;
                float _SmokeShotCount;
                float4 _SmokeShotStart[16];
                float4 _SmokeShotEnd[16];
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
                float3 positionWS : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 color = _Color;
                float2 centered = input.uv * 2.0 - 1.0;
                float radiusSquared = dot(centered, centered);
                if (_Shape > 2.5)
                {
                    // Blend adjacent bundled Source smoke frames so a dense
                    // cloud moves without stepping between texture images.
                    half4 smokeA = SAMPLE_TEXTURE2D(_SmokeTex,
                        sampler_SmokeTex, input.uv);
                    half4 smokeB = SAMPLE_TEXTURE2D(_SmokeTexNext,
                        sampler_SmokeTexNext, input.uv);
                    half4 smoke = lerp(smokeA, smokeB, _SmokeBlend);
                    half4 body = SAMPLE_TEXTURE2D(_SmokeBodyTex,
                        sampler_SmokeBodyTex, input.uv);
                    // The broad bundled smoke texture gives the cloud a solid
                    // volume. The animated Source frames break up its outline
                    // and internal density instead of leaving isolated wisps.
                    float detail = saturate(smoke.a);
                    float bodyDensity = saturate(body.a);
                    float edge = 1.0 - smoothstep(0.62, 1.0,
                        radiusSquared);
                    float density = bodyDensity * (0.62 + 1.30 * detail);
                    if (_Shape > 3.5) density *= 0.72;
                    color.a *= saturate(density) * edge;
                    // A soft skylight and brighter silhouette give the many
                    // translucent cards a readable, rounded volume.
                    float skylight = saturate(0.44 + input.uv.y * 0.46 -
                        input.uv.x * 0.16);
                    float silhouette = 1.0 - smoothstep(0.20, 0.82,
                        bodyDensity);
                    color.rgb *= 0.76 + 0.28 * skylight +
                        0.14 * silhouette - 0.08 * detail;
                }
                else if (_Shape > 1.5)
                {
                    // The upright fire card fades at its edges and narrows at the tip.
                    float halfWidth = lerp(0.75, 0.12, input.uv.y);
                    float sides = 1.0 - smoothstep(halfWidth * 0.55, halfWidth, abs(centered.x));
                    float bottom = smoothstep(0.0, 0.12, input.uv.y);
                    float tip = 1.0 - smoothstep(0.65, 1.0, input.uv.y);
                    color.a *= sides * bottom * tip;
                    color.rgb = lerp(color.rgb, half3(1.0, 0.8, 0.2),
                        saturate(1.0 - input.uv.y * 1.4) * 0.75);
                }
                else if (_Shape > 0.5)
                {
                    // Soft cards avoid the hard spherical outline of the old effects.
                    color.a *= 1.0 - smoothstep(0.12, 1.0, radiusSquared);
                }
                if (_SmokeShotCount > 0.5)
                {
                    // Each recent shot removes only a thin finite corridor. The
                    // product lets intersecting shots clear the same area further.
                    [loop] for (int i = 0; i < 16; i++)
                    {
                        if (i >= _SmokeShotCount) break;
                        float3 start = _SmokeShotStart[i].xyz;
                        float3 segment = _SmokeShotEnd[i].xyz - start;
                        float t = saturate(dot(input.positionWS - start, segment) /
                            max(dot(segment, segment), 0.0001));
                        float3 fromShot = input.positionWS - (start + t * segment);
                        float distanceSquared = dot(fromShot, fromShot);
                        float outerRadius = _SmokeShotEnd[i].w;
                        float innerRadius = outerRadius * 0.35;
                        float cleared = (1.0 - smoothstep(innerRadius * innerRadius,
                            outerRadius * outerRadius, distanceSquared)) *
                            _SmokeShotStart[i].w;
                        color.a *= 1.0 - cleared;
                    }
                }
                clip(color.a - 0.003);
                color.rgb = MixFog(color.rgb, input.fogFactor);
                return color;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
