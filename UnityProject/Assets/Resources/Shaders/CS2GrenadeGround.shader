Shader "CS2/GrenadeGround"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Mode ("Burn patch or shock ring", Float) = 0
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
            Name "GrenadeGround"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Mode;
                float _FireCellCount;
                float4 _FireCells[16];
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
                float2 worldXZ : TEXCOORD2;
            };
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                output.worldXZ = TransformObjectToWorld(input.positionOS.xyz).xz;
                return output;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise21(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(cell), Hash21(cell + float2(1, 0)), f.x),
                    lerp(Hash21(cell + float2(0, 1)),
                        Hash21(cell + float2(1, 1)), f.x), f.y);
            }

            float SmoothUnion(float a, float b, float width)
            {
                float h = saturate(0.5 + 0.5 * (b - a) / width);
                return lerp(b, a, h) - width * h * (1.0 - h);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 p = (input.uv - 0.5) * 2.0;
                float radius = length(p);
                float angle = atan2(p.y, p.x);
                float irregular = sin(angle * 7.0 + 1.4) * 0.035 +
                    sin(angle * 13.0 - 0.8) * 0.025 +
                    sin(angle * 23.0 + 2.1) * 0.013;
                float edge = 0.84 + irregular;
                float grain = 0.5 + 0.5 * sin(p.x * 23.0 + p.y * 13.0) *
                    sin(p.y * 26.0 - p.x * 9.0);
                half4 color;
                if (_Mode < 0.5)
                {
                    // Smoothly join the authoritative burning cells into one
                    // patch. The noise is in world space, so the edge never
                    // reveals the bounding quad or a row of identical disks.
                    float distanceToFire = 100.0;
                    [unroll]
                    for (int i = 0; i < 16; i++)
                    {
                        if (i >= _FireCellCount) break;
                        float growth = _FireCells[i].z;
                        if (growth <= 0.001) continue;
                        float radiusVariation = 0.79 + 0.14 *
                            Hash21(_FireCells[i].xy * 1.73);
                        float cellDistance = length(input.worldXZ -
                            _FireCells[i].xy) - radiusVariation * growth;
                        distanceToFire = SmoothUnion(distanceToFire,
                            cellDistance, 0.55);
                    }
                    float2 moving = input.worldXZ * 3.2 +
                        float2(_Time.y * 0.73, -_Time.y * 0.48);
                    float largeNoise = Noise21(input.worldXZ * 1.7);
                    float fineNoise = Noise21(input.worldXZ * 6.6);
                    float edgeDistance = distanceToFire +
                        (largeNoise - 0.5) * 0.42 +
                        (fineNoise - 0.5) * 0.14;
                    float coverage = 1.0 - smoothstep(-0.09, 0.17,
                        edgeDistance);
                    float flameNoise = Noise21(moving);
                    float hotEdge = (1.0 - smoothstep(0.02, 0.30,
                        abs(edgeDistance + 0.18))) *
                        smoothstep(0.48, 0.76, flameNoise);
                    float hotPatches = saturate((flameNoise - 0.68) * 3.0) *
                        smoothstep(-1.5, -0.2, edgeDistance);
                    float heat = saturate(hotEdge * 0.52 +
                        hotPatches * 0.32);
                    half3 charred = half3(0.028, 0.023, 0.021);
                    half3 ember = half3(0.36, 0.075, 0.014);
                    half3 yellow = half3(0.72, 0.28, 0.035);
                    color.rgb = lerp(charred, ember, heat);
                    color.rgb = lerp(color.rgb, yellow,
                        saturate((heat - 0.70) * 1.8));
                    color.a = coverage * (0.42 + fineNoise * 0.11) *
                        _Color.a;
                }
                else if (_Mode < 1.5)
                {
                    float brokenEdge = edge +
                        (Noise21(p * 8.0) - 0.5) * 0.08;
                    float ring = smoothstep(brokenEdge - 0.26,
                        brokenEdge - 0.055, radius) *
                        (1.0 - smoothstep(brokenEdge + 0.015,
                            brokenEdge + 0.14, radius));
                    float dust = (1.0 - smoothstep(0.0,
                        brokenEdge * 0.9, radius)) *
                        (0.20 + 0.10 * grain);
                    color.rgb = half3(0.88, 0.73, 0.58);
                    color.a = (ring * 0.74 + dust) * _Color.a;
                }
                else
                {
                    // Height-varying cells use small local scorch cards so
                    // the joined plane never floats above a step or clips it.
                    float edgeNoise = Noise21(p * 5.0);
                    float localRadius = radius +
                        (edgeNoise - 0.5) * 0.12 + irregular;
                    float coverage = 1.0 - smoothstep(0.65, 0.91,
                        localRadius);
                    float emberNoise = Noise21(p * 9.0 +
                        float2(_Time.y * 0.6, -_Time.y * 0.4));
                    float embers = saturate((emberNoise - 0.68) * 2.6) *
                        (1.0 - smoothstep(0.24, 0.9, radius));
                    color.rgb = lerp(half3(0.028, 0.023, 0.021),
                        half3(0.34, 0.07, 0.012), embers);
                    color.a = coverage * (0.41 + 0.09 * embers) *
                        _Color.a;
                }
                color.rgb *= _Color.rgb;
                color.rgb = MixFog(color.rgb, input.fogFactor);
                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
