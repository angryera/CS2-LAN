Shader "CS2/StaticOverlayMultiply"
{
    Properties
    {
        [MainColor] baseColorFactor ("Overlay Tint", Color) = (1,1,1,1)
        [MainTexture] baseColorTexture ("Overlay Color", 2D) = "white" {}
    }

    SubShader
    {
        // Source 2 static overlays are mesh decals. URP only draws a pass tagged
        // SRPDefaultUnlit, so this stays an unlit multiply instead of a projector.
        Tags
        {
            "Queue" = "Transparent+1"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Back
        ZWrite Off
        ZTest LEqual
        Offset -1, -1
        ColorMask RGB
        // Source 2 F_BLEND_MODE=3 is a two-times multiply blend.
        Blend DstColor SrcColor

        Pass
        {
            Name "OverlayMultiply"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 baseColorFactor;
                float4 baseColorTexture_ST;
            CBUFFER_END

            TEXTURE2D(baseColorTexture);
            SAMPLER(sampler_baseColorTexture);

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
                output.uv = input.uv * baseColorTexture_ST.xy + baseColorTexture_ST.zw;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(baseColorTexture, sampler_baseColorTexture, input.uv);
#ifndef UNITY_COLORSPACE_GAMMA
                // These modulation maps use encoded 128 gray as their neutral
                // value. Unity samples color PNGs in linear space, so recover
                // that encoded value before the two-times multiply blend.
                color.rgb = LinearToSRGB(color.rgb);
#endif
                color *= baseColorFactor;
                // Multiplying by 0.5 twice leaves the destination untouched.
                // Fade toward that neutral value where the source decal is clear.
                color.rgb = lerp(half3(0.5, 0.5, 0.5), color.rgb, saturate(color.a));
                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
