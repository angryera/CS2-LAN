Shader "CS2/SniperGlass"
{
    Properties
    {
        _GlassColor ("Glass tint", Color) = (0.035, 0.085, 0.11, 1)
        _ReflectionColor ("Reflection", Color) = (0.2, 0.3, 0.35, 1)
        _CenterOpacity ("Center opacity", Range(0, 1)) = 0.58
        _EdgeOpacity ("Edge opacity", Range(0, 1)) = 0.8
        _DirtStrength ("Subtle lens wear", Range(0, 1)) = 0.075
        _SceneBrightness ("Forward view brightness", Range(0, 1)) = 0.24
        _SceneMix ("Scene visibility", Range(0, 1)) = 1
        _ScopeView ("Forward optic view", 2D) = "black" {}
        _ScopeDot ("Reticle", 2D) = "black" {}
        _DotColor ("Reticle color", Color) = (1, 1, 1, 1)
        _DotStrength ("Reticle strength", Range(0, 1)) = 0
        _DotScale ("Reticle scale", Float) = 5
    }
    SubShader
    {
        // Draw after the solid weapon. The scene sample must replace the
        // optic's opaque inner geometry rather than blend over it.
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+450" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            // Keep the scope housing in front of the lens. Ignoring depth
            // projected the map onto metal parts at oblique viewing angles.
            ZTest LEqual
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_ScopeView);
            SAMPLER(sampler_ScopeView);
            TEXTURE2D(_ScopeDot);
            SAMPLER(sampler_ScopeDot);

            float4 _GlassColor;
            float4 _ReflectionColor;
            float _CenterOpacity;
            float _EdgeOpacity;
            float _DirtStrength;
            float _SceneBrightness;
            float _SceneMix;
            float4 _DotColor;
            float _DotStrength;
            float _DotScale;
            float4 _LensCenterWS;
            float4 _LensRightWS;
            float4 _LensUpWS;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 345.45));
                p += dot(p, p + 34.345);
                return frac(p.x * p.y);
            }

            float SmoothNoise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(cell), Hash21(cell + float2(1, 0)), f.x),
                    lerp(Hash21(cell + float2(0, 1)),
                         Hash21(cell + float2(1, 1)), f.x), f.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normal = normalize(input.normalWS);
                float3 view = normalize(GetWorldSpaceViewDir(input.positionWS));
                float facing = saturate(abs(dot(normal, view)));
                float fresnel = pow(1.0 - facing, 3.0);
                float3 reflected = reflect(-view, normal);
                float horizon = smoothstep(-0.25, 0.65, reflected.y);
                float softbox = pow(saturate(dot(reflected,
                    normalize(float3(-0.35, 0.68, 0.64)))), 20.0);
                float3 color = _GlassColor.rgb + _ReflectionColor.rgb *
                    (0.12 * horizon + 0.35 * fresnel + 0.32 * softbox);
                // The optic camera looks forward along the animated rifle.
                // Map each lens point into that view instead of copying the
                // screen pixel that happens to sit behind the weapon.
                float3 offset = input.positionWS - _LensCenterWS.xyz;
                float2 lensUV = 0.5 + 0.5 * float2(
                    dot(offset, _LensRightWS.xyz),
                    dot(offset, _LensUpWS.xyz));
                float3 scene = SAMPLE_TEXTURE2D(_ScopeView,
                    sampler_ScopeView, saturate(lensUV)).rgb * _SceneBrightness;
                float radial = saturate(length(lensUV - 0.5) * 2.0);
                float rim = smoothstep(0.58, 1.0, radial);
                float wear = SmoothNoise(lensUV * 7.0) * 0.6 +
                    SmoothNoise(lensUV * 23.0) * 0.4;
                float dust = step(0.93, Hash21(floor(lensUV * 105.0)));
                float opacity = lerp(_CenterOpacity, _EdgeOpacity,
                    saturate(rim + fresnel * 0.4));
                opacity = saturate(opacity + _DirtStrength *
                    (wear * 0.7 + dust * 0.3) * (0.35 + rim * 0.65));
                float3 lensColor = lerp(color, lerp(scene, color, opacity), _SceneMix);
                // The additive dot is clipped by the lens mesh and its depth,
                // so it follows recoil, sway, and the authored ironsight pose.
                float2 dotUV = 0.5 + (lensUV - 0.5) * _DotScale;
                float dot = SAMPLE_TEXTURE2D(_ScopeDot, sampler_ScopeDot,
                    saturate(dotUV)).r;
                lensColor += _DotColor.rgb * dot * _DotStrength;
                return half4(lensColor, 1.0);
            }
            ENDHLSL
        }
    }
}
