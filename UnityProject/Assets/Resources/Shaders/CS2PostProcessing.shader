Shader "Hidden/CS2/PostProcessing"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Exposure ("Exposure", Float) = 0
        _Contrast ("Contrast", Float) = 1.02
        _Saturation ("Saturation", Float) = 1.02
        _Sharpen ("Sharpen", Float) = 0.08
        _EdgeAntiAliasing ("Edge Anti-Aliasing", Float) = 0.75
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off ZWrite Off ZTest Always
        Fog { Mode Off }

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment PostFragment
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Exposure;
            float _Contrast;
            float _Saturation;
            float _Sharpen;
            float _EdgeAntiAliasing;

            float Luma(float3 color)
            {
                return dot(color, float3(0.299, 0.587, 0.114));
            }

            float3 EdgeAA(float2 uv, float3 center)
            {
                float2 texel = _MainTex_TexelSize.xy;
                float3 northwest = tex2D(_MainTex, uv + texel * float2(-1, 1)).rgb;
                float3 northeast = tex2D(_MainTex, uv + texel * float2(1, 1)).rgb;
                float3 southwest = tex2D(_MainTex, uv + texel * float2(-1, -1)).rgb;
                float3 southeast = tex2D(_MainTex, uv + texel * float2(1, -1)).rgb;

                float lumaCenter = Luma(center);
                float lumaNW = Luma(northwest);
                float lumaNE = Luma(northeast);
                float lumaSW = Luma(southwest);
                float lumaSE = Luma(southeast);
                float lumaMin = min(lumaCenter, min(min(lumaNW, lumaNE), min(lumaSW, lumaSE)));
                float lumaMax = max(lumaCenter, max(max(lumaNW, lumaNE), max(lumaSW, lumaSE)));

                // A relative threshold keeps flat map textures and fine text
                // from being softened. Silhouette and masked-foliage edges
                // remain eligible for smoothing.
                if (lumaMax - lumaMin < max(0.0312, lumaMax * 0.125))
                    return center;

                float2 direction;
                direction.x = -((lumaNW + lumaNE) - (lumaSW + lumaSE));
                direction.y = ((lumaNW + lumaSW) - (lumaNE + lumaSE));
                float reduction = max((lumaNW + lumaNE + lumaSW + lumaSE) * 0.03125, 0.0078125);
                float inverse = 1.0 / (min(abs(direction.x), abs(direction.y)) + reduction);
                direction = clamp(direction * inverse, -8.0, 8.0) * texel;

                float3 inner = 0.5 * (
                    tex2D(_MainTex, uv + direction * -0.16666667).rgb +
                    tex2D(_MainTex, uv + direction * 0.16666667).rgb);
                float3 outer = 0.5 * inner + 0.25 * (
                    tex2D(_MainTex, uv - direction * 0.5).rgb +
                    tex2D(_MainTex, uv + direction * 0.5).rgb);
                float outerLuma = Luma(outer);
                float3 smoothed = (outerLuma < lumaMin || outerLuma > lumaMax) ? inner : outer;
                return lerp(center, smoothed, saturate(_EdgeAntiAliasing));
            }

            float4 PostFragment(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                float4 source = tex2D(_MainTex, uv);
                float3 color = source.rgb;

                if (_EdgeAntiAliasing > 0.001)
                    color = EdgeAA(uv, color);

                if (_Sharpen > 0.001)
                {
                    float2 texel = _MainTex_TexelSize.xy;
                    float3 surround = 0.25 * (
                        tex2D(_MainTex, uv + float2(texel.x, 0)).rgb +
                        tex2D(_MainTex, uv - float2(texel.x, 0)).rgb +
                        tex2D(_MainTex, uv + float2(0, texel.y)).rgb +
                        tex2D(_MainTex, uv - float2(0, texel.y)).rgb);
                    color = max(0.0, color + (color - surround) * _Sharpen);
                }

                // Keep the grade mild; the source materials and lightmaps
                // already establish each map's color palette.
                color *= exp2(_Exposure);
                color = (color - 0.5) * _Contrast + 0.5;
                float luminance = Luma(color);
                color = lerp(float3(luminance, luminance, luminance), color, _Saturation);
                return float4(max(0.0, color), source.a);
            }
            ENDCG
        }
    }

    Fallback Off
}
